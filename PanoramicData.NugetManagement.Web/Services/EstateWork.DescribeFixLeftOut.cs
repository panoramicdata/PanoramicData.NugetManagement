using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The describefixleftout members of <see cref="EstateWork"/>.</summary>
public static partial class EstateWork
{
	private static List<RepositoryDashboardRow> DescribeFixLeftOut(
		IReadOnlyList<RepositoryDashboardRow> eligible,
		List<RepositoryDashboardRow> withoutWork,
		Func<RuleResult, bool> isAutoRemediable,
		List<string> sentences)
	{
		var blocked = eligible.Where(row => HasBlockedRemediations(row, isAutoRemediable)).ToList();
		if (blocked.Count > 0)
		{
			sentences.Add($"Auto-fixes in {Names(blocked)} wait until {(blocked.Count == 1 ? "it is" : "they are")} "
				+ "on main and not behind origin.");
		}

		var unknown = withoutWork.Except(blocked).Where(row => row.Assessment is null || !row.OpenIssuesKnown).ToList();
		if (unknown.Count > 0)
		{
			sentences.Add($"{unknown.Count} {Repositories(unknown.Count)} {Is(unknown.Count)} "
				+ "not fully assessed yet, so Fix cannot tell what to do there: Re-assess first.");
		}

		return [.. withoutWork.Except(blocked).Except(unknown)];
	}

	private static string DescribeFix(
		IReadOnlyList<RepositoryDashboardRow> withWork,
		Func<RuleResult, bool> isAutoRemediable)
	{
		var fixing = withWork.Where(row => RemediationCount(row, isAutoRemediable) > 0).ToList();
		var triaging = withWork.Where(row => DependabotPullRequestCount(row) > 0).ToList();
		var clauses = new List<string>();

		if (fixing.Count > 0)
		{
			var fixes = fixing.Sum(row => RemediationCount(row, isAutoRemediable));
			clauses.Add($"apply {fixes} auto-{(fixes == 1 ? "fix" : "fixes")} in {Names(fixing)}");
		}

		if (triaging.Count > 0)
		{
			var pullRequests = triaging.Sum(DependabotPullRequestCount);
			clauses.Add($"triage {pullRequests} Dependabot pull {(pullRequests == 1 ? "request" : "requests")} in {Names(triaging)}");
		}

		return $"Fix will {string.Join(", and ", clauses)}.";
	}

	private static List<RuleResult> RemediableFailures(RepositoryDashboardRow row, Func<RuleResult, bool> isAutoRemediable)
		=> row.Assessment?.RuleResults
			.Where(r => !r.Passed && !DependabotIssueSynthesizer.IsSynthetic(r.RuleId) && isAutoRemediable(r))
			.ToList() ?? [];

	// The same gate the single-repository Fix applies: REPO-06 moves the clone onto main itself, and
	// every other remediation needs a clone on main that is not behind origin.

	private static bool CanApplyRemediations(RepositoryDashboardRow row, List<RuleResult> failures)
		=> row.IsClonedLocally
			&& (failures.Any(r => r.RuleId == "REPO-06")
				|| (row.CurrentBranch == "main" && row.IsSyncedWithOrigin != false));
}
