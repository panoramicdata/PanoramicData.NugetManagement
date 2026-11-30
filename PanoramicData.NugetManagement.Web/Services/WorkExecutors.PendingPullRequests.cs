using Octokit;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The members of <see cref="WorkExecutors"/> that treat a rule on an open pull request as pending.</summary>
public partial class WorkExecutors
{
	/// <summary>
	/// Whether a rule's fix is already on an open governance pull request, having said so when it is.
	/// </summary>
	/// <remarks>
	/// Local main goes back to origin's as soon as the pull request is opened, so the rule reads as failing
	/// until it merges. A sweep or autopilot pass that fixed it again would only deliver a second pull
	/// request for the same change. A lookup that fails says so and lets the fix go ahead.
	/// </remarks>
	/// <param name="row">The repository.</param>
	/// <param name="ruleId">The rule about to be fixed.</param>
	/// <param name="cancellationToken">Signalled when the user stops the item.</param>
	private async Task<bool> IsPendingOnPullRequestAsync(RepositoryDashboardRow row, string ruleId, CancellationToken cancellationToken)
	{
		var source = new DeferredGovernancePullRequestSource(CreateGitHubClientAsync);
		var lookup = await cache.GovernancePullRequests.FindAsync(source, row.RepositoryFullName, cancellationToken).ConfigureAwait(false);

		if (!lookup.Succeeded)
		{
			Say($"⚠️ Could not check for a pending governance pull request ({lookup.Error}); fixing {ruleId} anyway.");
			return false;
		}

		var pending = GovernancePullRequestCache.Covering(lookup.PullRequests, [ruleId]);
		if (pending.Count == 0)
		{
			return false;
		}

		Say($"⏳ {ruleId} is already fixed on {GovernancePullRequestCache.Describe(pending)}: not fixing it again before that merges.");
		return true;
	}

	/// <summary>Makes the GitHub client only when the cache has no fresh answer and GitHub must be asked.</summary>
	private sealed class DeferredGovernancePullRequestSource(Func<Task<IGitHubClient>> client) : IGovernancePullRequestSource
	{
		public async Task<IReadOnlyList<GovernancePullRequest>> GetOpenAsync(string owner, string name, CancellationToken cancellationToken)
		{
			var source = new OctokitGovernancePullRequestSource(await client().ConfigureAwait(false));
			return await source.GetOpenAsync(owner, name, cancellationToken).ConfigureAwait(false);
		}
	}
}
