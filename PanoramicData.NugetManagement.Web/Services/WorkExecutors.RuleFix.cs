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
}
