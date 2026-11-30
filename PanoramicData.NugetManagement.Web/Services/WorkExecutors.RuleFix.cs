using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Services.AiChange;

namespace PanoramicData.NugetManagement.Web.Services;

public sealed partial class WorkExecutors
{
	/// <summary>
	/// Has the local model fix one rule that no deterministic remediation covers.
	/// </summary>
	/// <remarks>
	/// Runs on the repository's own lane rather than a lane of its own, so that nothing else can be
	/// writing to the same working tree while the model is. What bounds the load on the model's server is
	/// <see cref="OllamaGate"/>, which is a separate concern from keeping one clone to one writer.
	/// <para>
	/// On failure the clone is reverted. Half-finished edits from a model that misunderstood the task are
	/// worse than no attempt: somebody has to unpick them, and the transcript in this item's output says
	/// what was tried either way.
	/// </para>
	/// </remarks>
	/// <param name="item">The item naming the repository and the rule.</param>
	/// <param name="progress">Unused: the transcript goes to the console.</param>
	/// <param name="cancellationToken">Signalled when the user stops the item.</param>
	private async Task FixWithAiRuleAsync(
		WorkItem item,
		IProgress<string> progress,
		CancellationToken cancellationToken)
	{
		if (await PrepareRuleFixAsync(item, progress, cancellationToken).ConfigureAwait(false) is not { } fix)
		{
			return;
		}

		try
		{
			await RunRuleFixSessionAsync(fix, cancellationToken).ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{
			Say($"⏹️ Stopped {fix.RuleId} on {fix.Row.RepositoryFullName}.");
			throw;
		}
		finally
		{
			await FinishRuleFixAsync(fix, cancellationToken).ConfigureAwait(false);
		}
	}

	/// <summary>Everything one AI rule fix knows and gathers as it goes, so its phases can be separate methods.</summary>
	private sealed class RuleFixContext(WorkItem item, IProgress<string> progress, RepositoryDashboardRow row, string ruleId, string? targetPath, OllamaOptions ollama, RuleResult result)
	{
		public WorkItem Item { get; } = item;

		public IProgress<string> Progress { get; } = progress;

		public RepositoryDashboardRow Row { get; } = row;

		public string RuleId { get; } = ruleId;

		public string? TargetPath { get; } = targetPath;

		public OllamaOptions Ollama { get; } = ollama;

		public RuleResult Result { get; } = result;

		public bool Succeeded { get; set; }

		public Func<int>? UndoWrites { get; set; }

		public Func<Task<string?>>? ProgressWorthKeeping { get; set; }

		// What the governance ledger needs once the session is over, gathered as it goes because the
		// session's own variables are out of scope by the time it is recorded.
		public AiFixRequest? RecordedRequest { get; private set; }

		public AiFixOutcome? RecordedOutcome { get; set; }

		public AiFixToolbox? Toolbox { get; set; }

		public string? RecordedLogPath { get; private set; }

		public bool CoverageMode { get; set; }

		public CoverageRun? Baseline { get; set; }

		// The latest coverage figure, shown in the pane's status line next to the turn and the clock.
		public string? CoverageNow { get; set; }

		public IReadOnlyList<string> TestFolders { get; set; } = [];

		public IReadOnlyList<string> TestProjects { get; set; } = [];

		public IReadOnlySet<string> KnownFailures { get; set; } = new HashSet<string>();

		public DuplicationReport? DuplicationBefore { get; set; }

		public bool RemotelyGraded { get; private set; }

		public bool BuildWasBroken { get; set; }

		public bool VerifyTests { get; set; }

		public void RecordSessionLog(string? path) => RecordedLogPath = path;

		public void RecordRequest(AiFixRequest request) => RecordedRequest = request;

		public void RecordRemotelyGraded(bool remotelyGraded) => RemotelyGraded = remotelyGraded;

		public IReadOnlySet<string> TestBaseline { get; set; } = new HashSet<string>();

		public IRuleAiPlaybook? Playbook { get; set; }
	}

	/// <summary>Checks that the fix can go ahead and gathers what it needs, saying why and returning null when it cannot.</summary>
	private async Task<RuleFixContext?> PrepareRuleFixAsync(WorkItem item, IProgress<string> progress, CancellationToken cancellationToken)
	{
		var row = RowFor(item);

		if (row is null)
		{
			SayRepositoryGone(item);
			return null;
		}

		var ruleId = item.Descriptor.Parameter("ruleId")!;
		var targetPath = item.Descriptor.Parameter("path");
		var ollama = runtimeSettings.Ollama;

		if (UnstartableReason(row, ollama, ruleId, out var result) is { } reason)
		{
			Say(reason);
			return null;
		}

		if (await RefuseUndeliverableAsync(row, cancellationToken).ConfigureAwait(false))
		{
			return null;
		}

		return await ConfirmStillFailingAsync(new RuleFixContext(item, progress, row, ruleId, targetPath, ollama, result), cancellationToken).ConfigureAwait(false);
	}

	/// <summary>Why the fix cannot start at all, or null; <paramref name="result"/> is the failing rule when it can.</summary>
	private string? UnstartableReason(RepositoryDashboardRow row, OllamaOptions ollama, string ruleId, out RuleResult result)
	{
		result = null!;

		if (!ollama.IsConfigured)
		{
			return "⚠️ No Ollama server is configured — set one under Settings, Ollama Config.";
		}

		if (row.LocalPath is null || !row.IsClonedLocally)
		{
			return $"⏭️ {row.RepositoryFullName} is not cloned locally, and the model edits files on disk.";
		}

		var found = FindRule(row, ruleId);

		if (found is null || found.Passed)
		{
			return $"⏭️ {ruleId} is no longer failing on {row.RepositoryFullName}.";
		}

		result = found;

		// Fix and Fix with AI are disjoint. A rule that gained a remediation since this item was queued
		// belongs to Fix now, and doing it here would spend a GPU on work a function can do exactly.
		return remediations.Get(ruleId) is not null
			? $"⏭️ {ruleId} now has an automatic remediation — use Fix instead."
			: null;
	}

	/// <summary>Says so and returns true when the clone holds changes the session did not make.</summary>
	private async Task<bool> RefuseUndeliverableAsync(RepositoryDashboardRow row, CancellationToken cancellationToken)
	{
		// A fix is delivered as a pull request, and delivery refuses a clone holding changes the session did not
		// make. So a session started on a dirty clone could only end with its work left uncommitted, and the next
		// one would find more of it: Aruba.Api and AlienFx.Api collected dozens of "successful" sessions that way
		// and never changed a grade. Said now, before minutes of model time are spent on a result that cannot go.
		await dashboard.RefreshGitStatusAsync(row, cancellationToken).ConfigureAwait(false);

		if (row.IsWorkingTreeClean != false)
		{
			return false;
		}

		Say($"⏭️ {row.RepositoryFullName} has uncommitted changes, so a fix made now could not be delivered. "
			+ "Press Fix with AI again: it first gets the clone out from behind them (builds and tests them, "
			+ "commits what passes, repairs or sets aside what does not), and this fix is queued behind that.");
		return true;
	}

	/// <summary>Re-reads a Codacy-graded rule and declines when Codacy's findings describe an older commit than the clone's.</summary>
	private async Task<RuleFixContext?> ConfirmStillFailingAsync(RuleFixContext fix, CancellationToken cancellationToken)
	{
		var row = fix.Row;
		var ruleId = fix.RuleId;
		var result = fix.Result;

		// Codacy's findings describe the commit it last analysed, and a clone that has moved on may already have
		// fixed them. A model given a finding that is already fixed changes something else instead: AlienFx.Api's
		// CQ-05 session renamed a parameter back to the name a merged commit had just replaced, and opened a pull
		// request that would have undone the fix. Declined here, before any model time is spent.
		var headSha = await localRepo.GetHeadShaAsync(row.RepositoryFullName, cancellationToken).ConfigureAwait(false);

		// The cached assessment may be hours old, or older than the freshness facts it would need to be judged by, so a
		// Codacy-graded rule is read again now. The session is then given what Codacy says today, and the gate below has
		// something to compare. TST-10 is excluded: it is measured locally and never describes a commit.
		if (IsRemotelyGraded(ruleId) && !string.Equals(ruleId, "TST-10", StringComparison.OrdinalIgnoreCase))
		{
			var current = await EvaluateRuleAsync(row, ruleId, cancellationToken).ConfigureAwait(false);

			if (current.Passed)
			{
				Say($"⏭️ {ruleId} is no longer failing on {row.RepositoryFullName}: Codacy has caught up with a fix.");
				return null;
			}

			result = current;
		}

		if (CodacyAnalysisGate.Refusal(result.Advisory?.Data, headSha) is { } notCurrent)
		{
			Say($"⏭️ {ruleId}: {notCurrent}");
			return null;
		}

		return new RuleFixContext(fix.Item, fix.Progress, row, ruleId, fix.TargetPath, fix.Ollama, result);
	}

	/// <summary>Runs the model against the rule and delivers the change when it succeeds.</summary>
	private async Task RunRuleFixSessionAsync(RuleFixContext fix, CancellationToken cancellationToken)
	{
		var row = fix.Row;

		// Queued behind whatever else wants the model. Entered before any file is touched, so a wait
		// for the server never leaves a half-edited clone lying around.
		Say($"⏳ Waiting for the model ({fix.Ollama.Model})...");
		using var hold = await ollamaGate.EnterAsync(cancellationToken).ConfigureAwait(false);

		using var client = CreateOllamaClient(fix.Ollama);

		// Before anything below can touch the clone: what is already changed is not this session's doing.
		await RecordPreExistingChangesAsync(fix.Item, row.LocalPath!, cancellationToken).ConfigureAwait(false);

		if (!await PrepareCoverageAsync(fix, cancellationToken).ConfigureAwait(false))
		{
			return;
		}

		await PrepareDuplicationAsync(fix, cancellationToken).ConfigureAwait(false);

		fix.Toolbox = CreateRuleToolbox(fix);
		fix.UndoWrites = fix.Toolbox.Undo;
		fix.ProgressWorthKeeping = CreateProgressCheck(fix);

		await PrepareTestBaselineAsync(fix, cancellationToken).ConfigureAwait(false);

		var outcome = await RunModelAsync(fix, client, cancellationToken).ConfigureAwait(false);
		fix.Succeeded = outcome.Succeeded;
		fix.RecordedOutcome = outcome;

		await ReportOutcomeAsync(fix, outcome, hold, cancellationToken).ConfigureAwait(false);
	}


	/// <summary>Says what the session achieved and, when it succeeded, hands the change on for delivery.</summary>
	private async Task ReportOutcomeAsync(RuleFixContext fix, AiFixOutcome outcome, IDisposable hold, CancellationToken cancellationToken)
	{
		var row = fix.Row;
		var ruleId = fix.RuleId;
		var toolbox = fix.Toolbox!;

		if (fix.Succeeded && fix.RemotelyGraded)
		{
			// Deliberately no ReplaceRuleResult: the rule still says what Codacy last told it, and
			// painting it green here would claim a verdict nothing has issued.
			Say($"✅ {string.Join(", ", toolbox.FilesWritten)} changed and the build still passes. "
				+ $"{ruleId} stays as it is until Codacy re-grades the merged branch.");
		}
		else if (fix.Succeeded)
		{
			// The one rule is re-evaluated rather than the whole repository: it is the only thing that
			// can have changed, and a full re-assessment here would cost far more than the fix did.
			var after = await ReEvaluateAsync(row, ruleId, cancellationToken).ConfigureAwait(false);
			ReplaceRuleResult(row, ruleId, after);

			Say($"✅ {outcome.Summary}");
		}

		if (!fix.Succeeded)
		{
			return;
		}

		// The model is finished, so its server is released before delivery: running the suite and
		// waiting for CI can take half an hour, and nobody else's fix should queue behind that.
		hold.Dispose();

		// Handed on rather than left for review: the tests, a pull request and CI are the evidence
		// now, and the pipeline names whichever gate stopped it.
		var delivered = await DeliverAiChangeAsync(
			fix.Item,
			row,
			AiChangeKind.RuleFix,
			$"rule {ruleId}",
			$"Fix {ruleId}: {fix.Result.RuleName}",
			toolbox.FilesWritten,
			new HashSet<string>(fix.KnownFailures.Concat(fix.TestBaseline), StringComparer.Ordinal),
			cancellationToken).ConfigureAwait(false);

		if (delivered.Kind == AiChangeOutcomeKind.Refused)
		{
			Say("↩️ The edits are still in the working tree: they were not delivered, and nothing else was touched.");
		}

		await dashboard.RefreshGitStatusAsync(row, CancellationToken.None).ConfigureAwait(false);
		cache.UpsertRow(row);
	}

	/// <summary>Whatever happened, puts back what a failed session wrote (or keeps real progress) and records the session.</summary>
	private async Task FinishRuleFixAsync(RuleFixContext fix, CancellationToken cancellationToken)
	{
		var row = fix.Row;

		// Taken before anything is put back: Undo forgets what the session wrote, and the diff of a
		// reverted change is exactly what a reviewer most wants to see.
		var writtenFiles = fix.Toolbox?.FilesWritten.Order(StringComparer.OrdinalIgnoreCase).ToList() ?? [];
		var sessionDiff = await CaptureSessionDiffAsync(row, writtenFiles).ConfigureAwait(false);

		string? keptProgress = null;

		if (!fix.Succeeded)
		{
			keptProgress = await RevertOrKeepAsync(fix, cancellationToken).ConfigureAwait(false);
		}

		RecordSession(fix, keptProgress, writtenFiles, sessionDiff, cancellationToken.IsCancellationRequested);
	}

	private async Task<string> CaptureSessionDiffAsync(RepositoryDashboardRow row, List<string> writtenFiles)
		=> governance is not null && row.LocalPath is not null && writtenFiles.Count > 0
			? await governance.CaptureDiffAsync(row.LocalPath, writtenFiles, CancellationToken.None).ConfigureAwait(false)
			: string.Empty;

	private void RecordSession(RuleFixContext fix, string? keptProgress, List<string> writtenFiles, string sessionDiff, bool cancelled)
	{
		if (governance is null || fix.RecordedRequest is null)
		{
			return;
		}

		governance.RecordAiSession(
			fix.Item,
			fix.RecordedRequest,
			runtimeSettings.Ollama.Model,
			fix.RecordedOutcome,
			SessionVerdict(fix.Succeeded, keptProgress, cancelled),
			writtenFiles,
			sessionDiff,
			fix.RecordedLogPath);
	}

	internal static string SessionVerdict(bool succeeded, string? keptProgress, bool cancelled)
	{
		if (succeeded)
		{
			return "applied";
		}

		if (cancelled)
		{
			return "cancelled";
		}

		return keptProgress is not null ? "kept" : "reverted";
	}

	/// <returns>What progress was kept, or null when the session's writes were put back.</returns>
	private async Task<string?> RevertOrKeepAsync(RuleFixContext fix, CancellationToken cancellationToken)
	{
		// Not on a stop the user asked for: that is a request to put things back as they were.
		var keptProgress = fix.ProgressWorthKeeping is not null && !cancellationToken.IsCancellationRequested
			? await fix.ProgressWorthKeeping().ConfigureAwait(false)
			: null;

		if (keptProgress is not null)
		{
			Say($"📈 Coverage went from {keptProgress} — short of the target, but the tests compile and pass, "
				+ "so they are kept. Run it again to carry on from here.");
		}
		else
		{
			// Only what this session wrote, not everything the clone has changed. Discarding the lot
			// also destroys an earlier fix still waiting to be reviewed, which is how a failed run on
			// one rule came to threaten the successful run on another.
			var undone = fix.UndoWrites?.Invoke() ?? 0;

			Say(undone == 0
				? "↩️ Nothing this session wrote needed putting back."
				: $"↩️ Put back {undone} file(s) this session had written; other changes in the clone were left alone.");
		}

		await dashboard.RefreshGitStatusAsync(fix.Row, CancellationToken.None).ConfigureAwait(false);
		return keptProgress;
	}
}
