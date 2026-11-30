using System.Globalization;
using Microsoft.Extensions.Options;
using Octokit;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Remediations;

namespace PanoramicData.NugetManagement.Web.Services;

public partial class DashboardService
{
	/// <summary>
	/// Builds a local repository.
	/// </summary>
	/// <param name="row">The repository.</param>
	/// <param name="onOutput">Where the build's output goes.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <param name="restore">
	/// Whether to restore packages first. Off by default, for speed. A caller that has just changed what
	/// is referenced — a model swapping one package for another — has to turn it on, because a build that
	/// skips restore compiles against the old references, passes, and is then followed by a test run
	/// against assemblies that never matched the project files.
	/// </param>
	public async Task BuildAsync(
		RepositoryDashboardRow row,
		Action<string>? onOutput,
		CancellationToken cancellationToken,
		bool restore)
	{
		var repoIdentity = RepoIdentity(row);
		if (repoIdentity is null)
		{
			row.Status = PackageStatus.Error;
			row.StatusMessage = "Cannot determine repo name.";
			return;
		}

		row.Status = PackageStatus.Building;
		row.StatusMessage = "Building...";

		var (success, _) = await _localRepo.BuildAsync(repoIdentity, onOutput, cancellationToken, restore).ConfigureAwait(false);

		row.Status = success ? PackageStatus.BuildSucceeded : PackageStatus.BuildFailed;
		row.StatusMessage = success ? "Build succeeded." : "Build failed.";
	}

	/// <summary>
	/// Brings a local repository up to date with remote (fetch, fast-forward); it never pushes. Returns
	/// whether the sync worked.
	/// </summary>
	/// <remarks>
	/// The result matters to callers that write to the clone afterwards: a failure here can mean there
	/// is no clone at all — a clone into a directory that already exists and is not empty fails — and
	/// remediations create the directories they write into, so a caller that carries on regardless
	/// fills a bare directory with plausible-looking files belonging to no repository.
	/// </remarks>
	public async Task<bool> GitSyncAsync(
		RepositoryDashboardRow row,
		Action<string>? onOutput,
		CancellationToken cancellationToken)
	{
		var repoIdentity = RepoIdentity(row);
		if (repoIdentity is null)
		{
			row.Status = PackageStatus.Error;
			row.StatusMessage = "Cannot determine repo name.";
			return false;
		}

		if (!await EnsureClonedAsync(row, repoIdentity, onOutput, cancellationToken).ConfigureAwait(false))
		{
			return false;
		}

		row.Status = PackageStatus.GitSyncing;
		row.StatusMessage = "Syncing with remote...";

		var (success, _) = await _localRepo.GitSyncAsync(repoIdentity, onOutput, cancellationToken).ConfigureAwait(false);

		await RefreshGitStatusAsync(row, cancellationToken).ConfigureAwait(false);

		row.Status = success ? PackageStatus.GitSynced : PackageStatus.Error;
		row.StatusMessage = success ? "Synced with remote." : "Git sync failed.";

		return success;
	}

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
	/// <param name="pullRequests">
	/// Finds governance pull requests already open for the same rules, so a fix that is only waiting on
	/// one is not delivered a second time.
	/// </param>
	/// <param name="onOutput">Receives progress, including the pull request's URL.</param>
	/// <param name="cancellationToken">Stops the checks and the build.</param>
	public async Task<CommitAndPushOutcome> CommitAndPushAsync(
		RepositoryDashboardRow row,
		string commitMessage,
		IGitHubWriteApi github,
		GovernancePullRequestCheck pullRequests,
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

		var pending = await SetAsideIfPendingAsync(row, repoIdentity, pullRequests, onOutput, cancellationToken).ConfigureAwait(false);
		if (pending is not null)
		{
			return pending;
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

		return await FinishDeliveryAsync(row, repoIdentity, delivery, github, pullRequests.Cache, onOutput, cancellationToken).ConfigureAwait(false);
	}
}
