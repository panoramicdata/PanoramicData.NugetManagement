using System.Globalization;
using Microsoft.Extensions.Options;
using Octokit;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Remediations;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The commitandpush members of <see cref="DashboardService"/>.</summary>
public partial class DashboardService
{
	/// <summary>
	/// Commits all local changes to a governance branch, pushes the branch and opens a pull request into
	/// main that GitHub merges once the required checks pass. Main itself is never pushed.
	/// Does not change the row status (preserves current workflow state).
	/// </summary>
	/// <remarks>
	/// Refuses, and reverts the uncommitted changes, when the clone does not build with them. The token
	/// stops the checks and the build only; the delivery itself is never cancelled.
	/// </remarks>
	/// <param name="row">The repository.</param>
	/// <param name="commitMessage">The commit subject.</param>
	/// <param name="github">Opens and merges the pull request.</param>
	/// <param name="onOutput">Receives progress, including the pull request's URL.</param>
	/// <param name="cancellationToken">Stops the checks and the build.</param>
	public async Task<CommitAndPushOutcome> CommitAndPushAsync(
		RepositoryDashboardRow row,
		string commitMessage,
		IGitHubWriteApi github,
		Action<string>? onOutput,
		CancellationToken cancellationToken)
	{
		var repoIdentity = RepoIdentity(row);
		if (repoIdentity is null)
		{
			var reason = $"No repository is known for {row.RepositoryFullName}, so there is nothing to push to.";
			onOutput?.Invoke($"❌ {reason}");
			return CommitAndPushOutcome.Refused(reason);
		}

		// The last line of defence, and the one that matters most: everything before this is local and
		// recoverable, whereas a push is not. Each guard's reason travels back so the caller can put it
		// in front of the user, rather than leaving it in a console they may not have open.
		var identityRefusal = await VerifyLocalCloneAsync(row, repoIdentity, onOutput, cancellationToken).ConfigureAwait(false);
		if (identityRefusal is not null)
		{
			return CommitAndPushOutcome.Refused(identityRefusal);
		}

		var staleRefusal = await VerifyNotBehindOriginAsync(row, repoIdentity, onOutput, cancellationToken).ConfigureAwait(false);
		if (staleRefusal is not null)
		{
			return CommitAndPushOutcome.Refused(staleRefusal);
		}

		var buildRefusal = await VerifyChangesBuildAsync(row, repoIdentity, onOutput, cancellationToken).ConfigureAwait(false);
		if (buildRefusal is not null)
		{
			if (buildRefusal.ChangesReverted)
			{
				row.RemediatedRuleIds.Clear();
			}

			return buildRefusal;
		}

		// Not cancellable: a push killed mid-ref-update cannot be tidied up afterwards.
		var delivery = await _localRepo.CommitToPullRequestBranchAsync(repoIdentity, commitMessage, [.. row.RemediatedRuleIds], onOutput, CancellationToken.None).ConfigureAwait(false);

		return await FinishDeliveryAsync(row, repoIdentity, delivery, github, onOutput, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// Opens the pull request for a pushed branch and records where the clone now stands.
	/// </summary>
	/// <remarks>
	/// No regression guard is queued: required CI on the pull request now keeps a breakage out of main,
	/// and a guard run before the merge would build a main that does not yet hold the change.
	/// </remarks>
	private async Task<CommitAndPushOutcome> FinishDeliveryAsync(
		RepositoryDashboardRow row,
		string repoIdentity,
		BranchDelivery delivery,
		IGitHubWriteApi github,
		Action<string>? onOutput,
		CancellationToken cancellationToken)
	{
		if (!delivery.Success)
		{
			onOutput?.Invoke($"❌ Nothing was delivered for {row.RepositoryFullName}: {delivery.Output.Trim()}");
			return CommitAndPushOutcome.Failed;
		}

		var outcome = delivery.NothingToDeliver
			? CommitAndPushOutcome.NothingDelivered
			: await PullRequestLander.OpenAndLandAsync(github, repoIdentity, delivery, onOutput).ConfigureAwait(false);

		if (outcome.PullRequest is not null)
		{
			row.RemediatedRuleIds.Clear();
		}

		// Local main is origin's main again, so nothing is ahead of it; knowledge with an age, like any other.
		row.CurrentBranch = await _localRepo.GetCurrentBranchAsync(repoIdentity, cancellationToken).ConfigureAwait(false);
		row.IsWorkingTreeClean = await _localRepo.IsWorkingTreeCleanAsync(repoIdentity, cancellationToken).ConfigureAwait(false);
		row.HasUnpushedCommits = false;
		row.IsSyncedWithOrigin = true;
		row.SyncStatusCheckedAtUtc = DateTimeOffset.UtcNow;

		return outcome;
	}

	// ── Repository identity: making sure we act on the repository we think we are ──

	/// <summary>
	/// The clone URL for a row, taken from the repository the row actually points at.
	/// </summary>
	/// <remarks>
	/// This used to be built from AppSettings:GitHubOrganization plus the repository name, which is
	/// wrong whenever a package's repository is not owned by the organisation it was discovered under —
	/// and that is not rare: a vendored or forked package is published by one organisation while its
	/// repository lives under another. Worse, it failed silently rather than loudly, because a
	/// same-named repository often does exist under the configured organisation, so the app would clone
	/// that one and push to it.
	/// </remarks>
	private static string? BuildCloneUrl(RepositoryDashboardRow row)
		=> row.RepositoryFullName is null
			? null
			: $"https://github.com/{row.RepositoryFullName}.git";

	/// <summary>
	/// The <c>owner/name</c> identity that locates this row's repository, both on GitHub and on disk.
	/// </summary>
	/// <remarks>
	/// Everything that touches the local clone goes through here. It used to derive a bare repository
	/// name from the URL and discard the owner, which is what let two organisations owning a same-named
	/// repository share one directory.
	/// </remarks>
	private static string? RepoIdentity(RepositoryDashboardRow row) => row.RepositoryFullName;

	/// <summary>
	/// Reduces a git remote URL to <c>owner/name</c>, lower-cased, so an https remote and an ssh one
	/// for the same repository compare equal.
	/// </summary>
	private static string? NormaliseRepoIdentity(string? remoteOrFullName)
	{
		if (string.IsNullOrWhiteSpace(remoteOrFullName))
		{
			return null;
		}

		var value = remoteOrFullName.Trim();

		var fromUrl = LocalRepoService.ParseRepoIdentity(value);
		if (fromUrl is not null)
		{
			return fromUrl.ToLowerInvariant();
		}

		// Not a URL. The two sides of the comparison are not the same shape: a clone's origin is a URL,
		// but a row carries its repository as a bare owner/name — so that form has to be accepted here,
		// or the guard rejects every row it is asked about and no fix is ever applied.
		var segments = value.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
		return segments.Length == 2 ? $"{segments[0]}/{segments[1]}".ToLowerInvariant() : null;
	}
}
