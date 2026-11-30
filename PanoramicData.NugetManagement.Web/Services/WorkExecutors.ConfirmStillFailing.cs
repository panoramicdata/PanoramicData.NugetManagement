using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Services.AiChange;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The confirmstillfailing members of <see cref="WorkExecutors"/>.</summary>
public partial class WorkExecutors
{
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
}
