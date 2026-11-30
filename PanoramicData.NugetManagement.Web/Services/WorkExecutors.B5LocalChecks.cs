using System.Globalization;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

public sealed partial class WorkExecutors
{
	private async Task<AiRuleCheck> CheckLocalChangeAsync(
		RepositoryDashboardRow row,
		AiFixToolbox toolbox,
		IReadOnlySet<string>? testBaseline,
		CancellationToken cancellationToken,
		(DuplicationReport Before, string Target)? duplication)
	{
		if (toolbox.FilesWritten.Count == 0)
		{
			return new AiRuleCheck(false, "Nothing was written, so nothing changed.");
		}

		if (await RunBuildCheckAsync(row, cancellationToken).ConfigureAwait(false) is { } buildFailure)
		{
			return buildFailure;
		}

		if (testBaseline is not null && await CheckTestsAgainstBaselineAsync(row, toolbox, testBaseline, cancellationToken).ConfigureAwait(false) is { } testFailure)
		{
			return testFailure;
		}

		if (duplication is { } measure && await CheckDuplicationAsync(row, measure.Before, measure.Target, cancellationToken).ConfigureAwait(false) is { } duplicationFailure)
		{
			return duplicationFailure;
		}

		return new AiRuleCheck(true, $"{toolbox.FilesWritten.Count} file(s) changed and the build succeeded.");
	}

	/// <summary>Builds the clone, records the outcome against the row, and returns it with the captured output.</summary>
	private async Task<(bool Built, List<string> Captured)> BuildAndRememberAsync(
		RepositoryDashboardRow row,
		CancellationToken cancellationToken)
	{
		var captured = new List<string>();
		await dashboard.BuildAsync(row, captured.Add, cancellationToken, restore: true).ConfigureAwait(false);

		var built = row.Status == PackageStatus.BuildSucceeded;

		RememberBuildResult(row, built ? RepositoryBuildState.Succeeded : RepositoryBuildState.Failed);
		return (built, captured);
	}

	/// <summary>Builds the clone and returns a failing check when it does not build, otherwise null.</summary>
	private async Task<AiRuleCheck?> RunBuildCheckAsync(RepositoryDashboardRow row, CancellationToken cancellationToken)
	{
		// Captured rather than said, for the reason SummariseRun gives: a verbose build streamed into
		// the transcript pushes the session out of it.
		var (built, captured) = await BuildAndRememberAsync(row, cancellationToken).ConfigureAwait(false);

		var summary = SummariseRun("Build", built, captured);
		Say(built ? $"   ✓ {summary}" : $"   ⚠️ {summary}");

		return built ? null : new AiRuleCheck(false, summary);
	}

	/// <summary>Runs the tests and returns a failing check when any test that passed before now fails, otherwise null.</summary>
	private async Task<AiRuleCheck?> CheckTestsAgainstBaselineAsync(
		RepositoryDashboardRow row,
		AiFixToolbox toolbox,
		IReadOnlySet<string> testBaseline,
		CancellationToken cancellationToken)
	{
		// A change that compiles can still break behaviour: refactoring duplicated tests to satisfy Codacy
		// once left a test failing, and a build-only check pushed it. So the tests run too, in the sandbox,
		// and only a test that passed before and fails now counts against the session — the ones already
		// failing here need a credential CI has and this run withholds.
		var testOutput = new List<string>();

		// When the session touched nothing but test source, only the classes in those files can have
		// changed behaviour, so only they are run. In a library whose tests call a live service the
		// whole suite takes five to twenty-five minutes and fails on its own account now and then; one
		// session was told that tests in an unrelated class had broken, and spent its last attempt on it.
		var scope = TestClassesAffectedBy(row.LocalPath!, toolbox.FilesWritten);

		if (scope is not null)
		{
			Say($"   🧪 Running only the classes in the changed test file(s): {string.Join(", ", scope)}.");
		}

		await dashboard.RunTestsAsync(row, testOutput.Add, cancellationToken, sandbox: true, testClasses: scope).ConfigureAwait(false);

		var broken = CoverageMeasurement.ParseFailedTests(string.Join('\n', testOutput))
			.Where(name => !testBaseline.Contains(name))
			.Order(StringComparer.Ordinal)
			.ToList();

		if (broken.Count > 0)
		{
			Say($"   ⚠️ {broken.Count.ToString(CultureInfo.InvariantCulture)} test(s) that passed before now fail.");

			return new AiRuleCheck(
				false,
				"Your change builds, but these tests passed before you started and fail now: "
				+ $"{string.Join(", ", broken.Take(10))}. Fix them without undoing what you changed.\n"
				+ SummariseRun("Tests", false, testOutput));
		}

		Say("   ✓ No test that passed before fails now.");
		return null;
	}

	/// <summary>Measures repeated code again and returns a failing check when it has not meaningfully dropped, otherwise null.</summary>
	private async Task<AiRuleCheck?> CheckDuplicationAsync(
		RepositoryDashboardRow row,
		DuplicationReport before,
		string target,
		CancellationToken cancellationToken)
	{
		// Last, because it is the cheap check and the others are the ones that can fail for reasons the model can
		// fix quickly; but it is the one that says whether the change did anything about the grade.
		var after = await Task.Run(() => DuplicationMeasurement.Measure(row.LocalPath!, target, DuplicationMeasurement.DefaultMinTokens), cancellationToken)
			.ConfigureAwait(false);

		if (after is null)
		{
			return null;
		}

		Say($"   📏 Repeated code in {target}: "
			+ $"{before.Percent.ToString("0", CultureInfo.InvariantCulture)}% → "
			+ $"{after.Percent.ToString("0", CultureInfo.InvariantCulture)}%.");

		return DuplicationMeasurement.IsMeaningfulImprovement(before, after)
			? null
			: new AiRuleCheck(
				false,
				$"The build passes, but {target} is still {after.Percent.ToString("0", CultureInfo.InvariantCulture)}% "
				+ $"repeated (it was {before.Percent.ToString("0", CultureInfo.InvariantCulture)}%). "
				+ "Reformatting or joining lines does not change that: it is the same code in more than one place. "
				+ "Put a repeated run in one shared place — a base interface, a helper method, a new file in the "
				+ "same folder — and use it from each copy.\n"
				+ DuplicationMeasurement.Describe(after, 8));
	}

	/// <summary>
	/// The rule's verdict, and — when the rule is satisfied by something that can break compilation —
	/// whether the repository still builds.
	/// </summary>
	/// <remarks>
	/// A rule that reads project or package files passes the moment the text is right, whatever that did
	/// to the code. The first session to exercise this swapped a package reference, satisfied PKG-12, and
	/// left the test project unable to compile; the next session's build check then failed for a reason
	/// it had no part in. Making the build part of the answer sends that failure back to the session
	/// that caused it, with the compiler's errors, while it is still in the room.
	/// </remarks>
	private async Task<AiRuleCheck> ReEvaluateAndBuildAsync(
		RepositoryDashboardRow row,
		string ruleId,
		AiFixToolbox toolbox,
		bool buildWasBroken,
		CancellationToken cancellationToken)
	{
		var check = await ReEvaluateAsync(row, ruleId, cancellationToken).ConfigureAwait(false);

		if (!check.Passed || buildWasBroken || toolbox.FilesWritten.Count == 0)
		{
			return check;
		}

		var (built, captured) = await BuildAndRememberAsync(row, cancellationToken).ConfigureAwait(false);

		if (built)
		{
			return check;
		}

		var summary = SummariseRun("Build", false, captured);
		Say($"   ⚠️ {summary}");

		return new AiRuleCheck(
			false,
			"The rule is now satisfied, but your change stopped the repository building. Fix the build "
			+ $"without undoing what satisfied the rule.\n{summary}");
	}

	/// <summary>
	/// Evaluates one rule against the repository's clone as it now stands.
	/// </summary>
	/// <remarks>
	/// A fresh context each time. A cached one would report the repository as it was before the model
	/// edited it, so every attempt would look like a failure and the loop would exhaust its retries
	/// against its own stale reading.
	/// </remarks>
	private async Task<AiRuleCheck> ReEvaluateAsync(
		RepositoryDashboardRow row,
		string ruleId,
		CancellationToken cancellationToken)
	{
		var result = await EvaluateRuleAsync(row, ruleId, cancellationToken).ConfigureAwait(false);

		return new AiRuleCheck(result.Passed, result.Message);
	}

	/// <summary>
	/// Evaluates one rule against the repository as it now stands and returns everything it said, advisory included.
	/// </summary>
	private async Task<PanoramicData.NugetManagement.Models.RuleResult> EvaluateRuleAsync(
		RepositoryDashboardRow row,
		string ruleId,
		CancellationToken cancellationToken)
	{
		var github = await CreateGitHubClientAsync().ConfigureAwait(false);
		var context = await dashboard.BuildContextAsync(row, github, cancellationToken).ConfigureAwait(false);

		var rule = PanoramicData.NugetManagement.Services.RuleRegistry.Rules
			.First(r => string.Equals(r.RuleId, ruleId, StringComparison.OrdinalIgnoreCase));

		return await rule.EvaluateAsync(context, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// Swaps one rule's result in the cached assessment, so the tree reflects the fix without a full
	/// re-assessment.
	/// </summary>
	private static void ReplaceRuleResult(RepositoryDashboardRow row, string ruleId, AiRuleCheck check)
	{
		if (row.Assessment is null)
		{
			return;
		}

		var index = row.Assessment.RuleResults.FindIndex(r =>
			string.Equals(r.RuleId, ruleId, StringComparison.OrdinalIgnoreCase));

		if (index < 0)
		{
			return;
		}

		var existing = row.Assessment.RuleResults[index];

		row.Assessment.RuleResults[index] = new PanoramicData.NugetManagement.Models.RuleResult
		{
			RuleId = existing.RuleId,
			RuleName = existing.RuleName,
			Category = existing.Category,
			Severity = existing.Severity,
			IsApplicable = existing.IsApplicable,
			Passed = check.Passed,
			Message = check.Message,
			Advisory = check.Passed ? null : existing.Advisory
		};
	}

	private static RuleResult? FindRule(RepositoryDashboardRow row, string ruleId)
		=> row.Assessment?.RuleResults
			.FirstOrDefault(r => string.Equals(r.RuleId, ruleId, StringComparison.OrdinalIgnoreCase));
}
