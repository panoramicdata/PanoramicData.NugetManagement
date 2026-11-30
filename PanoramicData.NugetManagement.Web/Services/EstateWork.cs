using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>
/// Which repositories an estate-wide press of a step has known work in, and what that work is.
/// </summary>
/// <remarks>
/// A repository is left out only when the app positively knows there is nothing to do; an unknown
/// state counts as work, because finding out is part of what the step does.
/// </remarks>
public static partial class EstateWork
{
	private const int NamesShown = 8;

	/// <summary>
	/// How many auto-fixes Fix could apply to this repository right now, leaving out the synthesised
	/// Dependabot findings, which triage handles.
	/// </summary>
	/// <param name="row">The repository.</param>
	/// <param name="isAutoRemediable">Whether a failing rule has an auto-remediation.</param>
	public static int RemediationCount(RepositoryDashboardRow row, Func<RuleResult, bool> isAutoRemediable)
	{
		var failures = RemediableFailures(row, isAutoRemediable);
		return CanApplyRemediations(row, failures) ? failures.Count : 0;
	}

	/// <summary>
	/// Whether the repository has auto-fixes that its branch or sync state stops Fix applying.
	/// </summary>
	/// <param name="row">The repository.</param>
	/// <param name="isAutoRemediable">Whether a failing rule has an auto-remediation.</param>
	public static bool HasBlockedRemediations(RepositoryDashboardRow row, Func<RuleResult, bool> isAutoRemediable)
	{
		var failures = RemediableFailures(row, isAutoRemediable);
		return failures.Count > 0 && row.IsClonedLocally && !CanApplyRemediations(row, failures);
	}

	/// <summary>
	/// How many open Dependabot pull requests triage would judge, or zero when the inbox is unread or
	/// there is no assessment to judge them against.
	/// </summary>
	/// <param name="row">The repository.</param>
	public static int DependabotPullRequestCount(RepositoryDashboardRow row)
		=> row.Assessment is null || !row.OpenIssuesKnown
			? 0
			: row.OpenIssues.Count(issue =>
				issue.IsPullRequest
				&& string.Equals(issue.AuthorLogin, "dependabot[bot]", StringComparison.OrdinalIgnoreCase));

	/// <summary>
	/// Whether pressing <paramref name="step"/> would do anything in this repository.
	/// </summary>
	/// <param name="step">The step.</param>
	/// <param name="row">The repository.</param>
	/// <param name="isAutoRemediable">Whether a failing rule has an auto-remediation.</param>
	/// <param name="nowUtc">The moment to age a remembered sync answer against.</param>
	public static bool HasWork(
		WorkflowStep step,
		RepositoryDashboardRow row,
		Func<RuleResult, bool> isAutoRemediable,
		DateTimeOffset nowUtc) => step switch
		{
			WorkflowStep.Fix => RemediationCount(row, isAutoRemediable) > 0 || DependabotPullRequestCount(row) > 0,
			WorkflowStep.GitSync => !row.IsClonedLocally || !RepositoryGitState.IsRecentlyConfirmedInSync(row, nowUtc),
			WorkflowStep.CommitAndPush => !RepositoryGitState.IsPorcelain(row),

			// Build and Test always have work: a remembered result is not cleared by edits made outside
			// the app, so it cannot prove the current tree builds.
			_ => true
		};

	/// <summary>
	/// What an estate-wide press of <paramref name="step"/> will do, naming the repositories, and what
	/// it leaves out and why.
	/// </summary>
	/// <param name="step">The step.</param>
	/// <param name="stepName">The step's label, as the button shows it.</param>
	/// <param name="eligible">The ticked repositories the step may act on, before work is considered.</param>
	/// <param name="selectedCount">How many repositories are ticked.</param>
	/// <param name="isAutoRemediable">Whether a failing rule has an auto-remediation.</param>
	/// <param name="nowUtc">The moment to age a remembered sync answer against.</param>
	public static string Describe(
		WorkflowStep step,
		string stepName,
		IReadOnlyList<RepositoryDashboardRow> eligible,
		int selectedCount,
		Func<RuleResult, bool> isAutoRemediable,
		DateTimeOffset nowUtc)
	{
		if (selectedCount == 0)
		{
			return $"{stepName}: tick repositories to act on them.";
		}

		var withWork = eligible.Where(row => HasWork(step, row, isAutoRemediable, nowUtc)).ToList();
		var sentences = new List<string>();

		if (withWork.Count == 0)
		{
			sentences.Add($"{stepName} has nothing to do in the {selectedCount} ticked {Repositories(selectedCount)}.");
		}
		else
		{
			sentences.Add(step == WorkflowStep.Fix
				? DescribeFix(withWork, isAutoRemediable)
				: $"{stepName} will {Action(step, stepName)} {withWork.Count} {Repositories(withWork.Count)}"
					+ $"{Qualifier(step)}: {Names(withWork)}.");
		}

		var withoutWork = eligible.Except(withWork).ToList();

		if (step == WorkflowStep.Fix)
		{
			withoutWork = DescribeFixLeftOut(eligible, withoutWork, isAutoRemediable, sentences);
		}

		if (withoutWork.Count > 0)
		{
			sentences.Add($"{withoutWork.Count} {Repositories(withoutWork.Count)} {AlreadyDone(step, withoutWork.Count)}.");
		}

		var skipped = selectedCount - eligible.Count;
		if (skipped > 0)
		{
			sentences.Add($"{skipped} ticked {Repositories(skipped)} skipped: excluded, not governed, or not cloned locally.");
		}

		return string.Join(" ", sentences);
	}

	// Says which repositories Fix is blocked in or cannot judge, and returns those that truly have nothing to fix.
}
