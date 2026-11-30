using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The members of <see cref="DashboardService"/> that keep one fix to one pull request.</summary>
public partial class DashboardService
{
	/// <summary>
	/// Sets the clone's changes aside, and returns the pending outcome, when every rule they apply is
	/// already on an open governance pull request; otherwise returns null and the delivery goes ahead.
	/// </summary>
	/// <remarks>
	/// Local main goes back to origin's once a pull request is opened, so the rule keeps failing locally
	/// until it merges, and a second sweep fixes it again. Delivering that would open a second pull
	/// request for the same change. A lookup that fails does not hold the fix back: a possible duplicate
	/// is the lesser harm. Nor does a clone with commits of its own, which only a delivery can carry.
	/// The changes are stashed rather than discarded, as the build gate does.
	/// </remarks>
	private async Task<CommitAndPushOutcome?> SetAsideIfPendingAsync(
		RepositoryDashboardRow row,
		string repoIdentity,
		GovernancePullRequestCheck pullRequests,
		Action<string>? onOutput,
		CancellationToken cancellationToken)
	{
		var pending = await FindPendingAsync(repoIdentity, [.. row.RemediatedRuleIds], pullRequests, onOutput, cancellationToken).ConfigureAwait(false);
		if (pending.Count == 0)
		{
			return null;
		}

		if (await _localRepo.HasUnpushedCommitsAsync(repoIdentity, cancellationToken).ConfigureAwait(false) != false)
		{
			onOutput?.Invoke($"ℹ️ These rules are on {GovernancePullRequestCache.Describe(pending)}, but the clone has commits of its own, so everything is delivered.");
			return null;
		}

		var description = GovernancePullRequestCache.Describe(pending);
		var (stashed, stashOutput) = await _localRepo
			.StashLocalChangesAsync(repoIdentity, $"NugetManagement: duplicate of {description}", cancellationToken)
			.ConfigureAwait(false);

		row.RemediatedRuleIds.Clear();
		row.IsWorkingTreeClean = await _localRepo.IsWorkingTreeCleanAsync(repoIdentity, cancellationToken).ConfigureAwait(false);

		onOutput?.Invoke(stashed
			? $"⏳ Already on {description}: no second pull request was opened, and the duplicate change was set aside in the stash."
			: $"⏳ Already on {description}: no second pull request was opened. The duplicate change could not be set aside ({stashOutput.Trim()}).");

		return CommitAndPushOutcome.Pending(pending);
	}

	/// <summary>
	/// The open governance pull requests that between them carry every one of the rules; empty when any
	/// rule is on none, when there are no rules, or when GitHub could not be asked.
	/// </summary>
	private static async Task<IReadOnlyList<GovernancePullRequest>> FindPendingAsync(
		string repoIdentity,
		IReadOnlyCollection<string> ruleIds,
		GovernancePullRequestCheck pullRequests,
		Action<string>? onOutput,
		CancellationToken cancellationToken)
	{
		if (ruleIds.Count == 0)
		{
			return [];
		}

		var lookup = await pullRequests.Cache.FindAsync(pullRequests.Source, repoIdentity, cancellationToken).ConfigureAwait(false);
		if (!lookup.Succeeded)
		{
			onOutput?.Invoke($"⚠️ Could not check {repoIdentity} for a pending governance pull request ({lookup.Error}); delivering anyway.");
			return [];
		}

		return GovernancePullRequestCache.Covering(lookup.PullRequests, ruleIds);
	}

	/// <summary>
	/// Remembers a pull request just opened, so the next sweep treats its rules as pending without asking
	/// GitHub. One merged straight away is not pending and is not remembered.
	/// </summary>
	private static void RememberIfPending(
		GovernancePullRequestCache pullRequests,
		string repoIdentity,
		BranchDelivery delivery,
		PullRequestDelivery pullRequest)
	{
		var rules = GovernanceCommitMessage.ReadTrailerRuleIds(delivery.Message);
		if (pullRequest.Landing != PullRequestLanding.Merged && rules.Count > 0)
		{
			pullRequests.Record(repoIdentity, new GovernancePullRequest(pullRequest.Number, pullRequest.Url, pullRequest.Branch, rules));
		}
	}
}
