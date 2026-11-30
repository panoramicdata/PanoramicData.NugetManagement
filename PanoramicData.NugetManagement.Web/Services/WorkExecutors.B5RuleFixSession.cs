using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

public sealed partial class WorkExecutors
{
	private async Task<AiFixOutcome> RunModelAsync(RuleFixContext fix, Ollama.Api.OllamaClient client, CancellationToken cancellationToken)
	{
		var row = fix.Row;
		var ollama = fix.Ollama;
		var ruleId = fix.RuleId;

		SayStart(fix);

		var fixOptions = BuildRuleFixOptions(fix);

		using var sessionLog = OpenSessionLog(row.RepositoryFullName, ruleId);
		fix.RecordedLogPath = sessionLog.Path;

		var session = new AiFixSession(
			new OllamaChatModel(client, ollama.Model!, ollama.ContextWindow, ollama.ToDirect()),
			fix.Toolbox!,
			fixOptions,
			Say,
			// Straight into this item's transcript rather than through Say: a token is a fragment,
			// not a line, and the shared console has no way to render a hundred of them a second.
			AiTranscriptSink.For(fix.Item.Transcript),
			sessionLog,
			onStatus: fix.Progress.Report,
			statusDetail: () => fix.CoverageNow);

		var request = BuildRuleFixRequest(fix);

		fix.RecordedRequest = request;
		LogSessionStart(sessionLog, request, ollama, fixOptions, writablePaths: fix.CoverageMode ? fix.TestFolders : null);

		// Into the transcript before the first turn, so the pane reads in the order the model saw
		// things. Not through Say: the shared console is not the place for two pages of prompt.
		fix.Item.Transcript.Append(WorkLineKind.Prompt, $"System prompt:\n{request.SystemPrompt}");
		fix.Item.Transcript.Append(WorkLineKind.Prompt, $"Task:\n{request.Task}");

		return await session
			.RunAsync(request, token => CheckRuleFixAsync(fix, token), cancellationToken)
			.ConfigureAwait(false);
	}

	private void SayStart(RuleFixContext fix)
	{
		var targetPath = fix.TargetPath;

		Say($"▶ {fix.RuleId} on {fix.Row.RepositoryFullName} via {fix.Ollama.Model}"
			+ $"{(targetPath is { Length: > 0 } ? $", in {targetPath}" : string.Empty)}"
			+ $"{(fix.Playbook is null ? " (no playbook — using the advisory)" : string.Empty)}.");

		if (fix.CoverageMode)
		{
			Say($"ℹ️ {fix.RuleId} is graded by Codacy on the published branch, so this run is judged on local line "
				+ "coverage from the same tests. Codacy re-grades after you push.");
		}
		else if (fix.RemotelyGraded)
		{
			Say($"ℹ️ {fix.RuleId} is graded on the published branch, so this run is judged on whether the "
				+ "change builds. Codacy re-grades after you push.");
		}
	}

	private static AiFixOptions BuildRuleFixOptions(RuleFixContext fix)
	{
		var ollama = fix.Ollama;
		var coverageMode = fix.CoverageMode;

		return new AiFixOptions
		{
			// Writing tests is many small steps — read a file, write a test, measure — where a one-line fix
			// is one or two, and a budget sized for the second starves the first.
			MaxTurnsPerAttempt = coverageMode ? Math.Max(ollama.MaxTurnsPerAttempt, _coverageTurnsPerAttempt) : ollama.MaxTurnsPerAttempt,

			// A coverage figure is fresh feedback every attempt, unlike a remote verdict that repeats itself.
			// A remote verdict repeats itself, so a second attempt would be told nothing new — unless the
			// tests are being checked, which gives it something specific to fix.
			MaxAttempts = fix.RemotelyGraded && !coverageMode && !fix.VerifyTests ? 1 : ollama.MaxAttemptsPerRule,

			// A clock as well as a turn count: a turn that writes a whole test file takes most of a minute.
			TimeBudget = coverageMode ? _coverageTimeBudget : _sessionTimeBudget
		};
	}

	private static AiFixRequest BuildRuleFixRequest(RuleFixContext fix)
	{
		var row = fix.Row;
		var baseline = fix.Baseline;
		var duplicationBefore = fix.DuplicationBefore;

		return new AiFixRequest(
			row.RepositoryFullName,
			fix.RuleId,
			fix.Result.RuleName,
			AiFixPrompt.BuildTask(fix.Result, row.RepositoryFullName, fix.Playbook, fix.TargetPath)
				+ (baseline?.Report is not null
					? $"\nTest project folder (the only place you may write): {string.Join(", ", fix.TestFolders)}\n"
						+ "Existing files there are read-only: add new test files, with new names.\n"
						+ $"Measured now:\n{DescribeCoverage(baseline, fix.KnownFailures)}\n"
					: string.Empty)
				+ (duplicationBefore is not null
					? $"\n{DuplicationMeasurement.Describe(duplicationBefore, 8)}"
						+ "The same code appears in more than one file, so changing only this file cannot remove it. "
						+ $"You may edit this file and these files that share it: {string.Join(", ", duplicationBefore.PeerFiles)}. "
						+ "You may also add one new file in the same folder to hold the shared code. "
						+ "Joining lines, moving braces or renaming does not reduce duplication and will not be counted: "
						+ "put each repeated run in one place and use it from every copy.\n"
					: string.Empty),
			AiFixPrompt.SystemPrompt);
	}

	private Task<AiRuleCheck> CheckRuleFixAsync(RuleFixContext fix, CancellationToken token)
	{
		var row = fix.Row;

		if (fix.CoverageMode)
		{
			return CheckCoverageAsync(row, fix.Toolbox!, fix.KnownFailures, status => fix.CoverageNow = status, token);
		}

		if (!fix.RemotelyGraded)
		{
			return ReEvaluateAndBuildAsync(row, fix.RuleId, fix.Toolbox!, fix.BuildWasBroken, token);
		}

		var duplicationBefore = fix.DuplicationBefore;

		return CheckLocalChangeAsync(
			row,
			fix.Toolbox!,
			fix.VerifyTests ? fix.TestBaseline : null,
			token,
			duplicationBefore is null ? null : (duplicationBefore, fix.TargetPath!));
	}
}
