using Octokit;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Remediations;

namespace PanoramicData.NugetManagement.Web.Services;

public sealed partial class WorkExecutors
{
	private static string? TriageRefusal(RepositoryDashboardRow row)
	{
		if (row.Assessment is null)
		{
			return $"⚠️ {row.RepositoryFullName} has no assessment yet — assess it first, then triage.";
		}

		return row.OpenIssuesKnown
			? null
			: $"⚠️ {row.RepositoryFullName}'s open pull requests are not known — re-assess it first.";
	}

	/// <summary>
	/// Classifies one repository's open Dependabot pull requests and acts on the verdicts.
	/// </summary>
	/// <remarks>
	/// The only work that mutates GitHub. Every intended comment and close is said before it is made,
	/// so this item's output is the audit trail for it.
	/// <para>
	/// Needs a current assessment, because coverage is decided from which rules are failing. Without
	/// one it says so and stops, rather than guessing that nothing is failing and closing on that
	/// basis — an unassessed repository would otherwise look like one where nothing is covered, and
	/// raise a gap issue for every dependency Dependabot had ever mentioned.
	/// </para>
	/// </remarks>
	/// <param name="item">The item naming the repository to triage.</param>
	/// <param name="cancellationToken">Signalled when the user stops the item.</param>
	private async Task TriageDependabotAsync(
		WorkItem item,
		CancellationToken cancellationToken)
	{
		var row = RowFor(item);

		if (row is null)
		{
			SayRepositoryGone(item);
			return;
		}

		if (TriageRefusal(row) is { } refusal)
		{
			Say(refusal);
			return;
		}

		var dependabotPullRequests = row.OpenIssues
			.Where(issue => issue.IsPullRequest)
			.ToList();

		if (dependabotPullRequests.Count == 0)
		{
			Say($"✅ {row.RepositoryFullName} has no open pull requests to triage.");
			return;
		}

		Say($"▶ Triaging {dependabotPullRequests.Count} open pull request(s) for {row.RepositoryFullName}...");

		var github = await CreateGitHubClientAsync().ConfigureAwait(false);
		var context = await dashboard
			.BuildContextAsync(row, github, cancellationToken)
			.ConfigureAwait(false);

		var triages = new DependabotTriageService().Triage(
			dependabotPullRequests,
			context,
			row.Assessment!.RuleResults,
			ruleId => remediations.Get(ruleId) is not null);

		var adopter = AdopterFor(row);

		var outcome = await triageRunner
			.RunAsync(
				new OctokitGitHubIssueApi(github),
				new OctokitGitHubWriteApi(github),
				row.RepositoryFullName,
				triages,
				Say,
				cancellationToken,
				adopter)
			.ConfigureAwait(false);

		await ReportTriageOutcomeAsync(row, outcome, triages, cancellationToken).ConfigureAwait(false);
	}

	private CloneBumpAdopter? AdopterFor(RepositoryDashboardRow row)
	{
		// Adoption writes files, which triage has never done. No clone means no adoption: the verdicts
		// are still reached and reported, and every adoptable pull request is left open saying why. The
		// guard matches the one the Fix lane uses, rather than inventing a second opinion about when a
		// clone can be written to.
		if (row is { IsClonedLocally: true, LocalPath: not null })
		{
			return new CloneBumpAdopter(row.LocalPath);
		}

		Say($"ℹ️ {row.RepositoryFullName} is not cloned locally, so nothing can be adopted this pass.");
		return null;
	}

	private async Task ReportTriageOutcomeAsync(RepositoryDashboardRow row, DependabotTriageOutcome outcome, IReadOnlyList<DependabotTriage> triages, CancellationToken cancellationToken)
	{
		Say($"✅ {row.RepositoryFullName}: closed {outcome.Closed}, adopted {outcome.Adopted}, "
			+ $"closed {outcome.Obsolete} for dependencies it no longer references, "
			+ $"{outcome.Covered} awaiting an existing fix, {outcome.Uncovered} with no fix available, "
			+ $"{outcome.Unrecognised} left alone.");

		if (outcome.Adopted > 0)
		{
			// The adopted versions are sitting uncommitted in the clone. Saying so here is the only
			// warning anybody gets: the pull requests are already closed, so an unpushed clone is how
			// the bumps get lost.
			Say($"⚠️ {outcome.Adopted} adopted bump(s) are uncommitted in {row.LocalPath} — "
				+ "commit and push them, or the closed pull requests take the changes with them.");

			await dashboard.RefreshGitStatusAsync(row, cancellationToken).ConfigureAwait(false);
		}

		// The closed ones have left the open list, and the survivors now carry their verdicts.
		row.OpenIssues = [.. DependabotTriageRunner.Restamp(row.OpenIssues, triages)];

		cache.UpsertRow(row);
	}

	/// <summary>
	/// Adopts Dependabot bumps into one repository's local clone.
	/// </summary>
	/// <param name="localPath">The root of the clone.</param>
	/// <remarks>
	/// The whole of the runner's file-system dependency, so the runner itself keeps no knowledge of
	/// working trees and stays testable without one.
	/// </remarks>
	private sealed class CloneBumpAdopter(string localPath) : IBumpAdopter
	{
		/// <inheritdoc />
		public IReadOnlyList<string> Adopt(DependabotAdoptionPlan plan, Action<string> onOutput)
			=> DependabotAdoptionRemediation.Adopt(localPath, plan, onOutput);
	}
}
