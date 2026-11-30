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
		GovernancePullRequestCache pullRequests,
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
			RememberIfPending(pullRequests, repoIdentity, delivery, outcome.PullRequest);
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

	private async Task<bool> EnsureClonedAsync(RepositoryDashboardRow row, string repoIdentity, Action<string>? onOutput, CancellationToken cancellationToken)
	{
		if (!_localRepo.IsClonedLocally(repoIdentity))
		{
			return await CloneAsync(row, repoIdentity, onOutput, cancellationToken).ConfigureAwait(false);
		}

		if (await VerifyLocalCloneAsync(row, repoIdentity, onOutput, cancellationToken).ConfigureAwait(false) is null)
		{
			return true;
		}

		// An existing folder of the right name holding the wrong repository: syncing it would pull
		// somebody else's history into what this row believes is its checkout.
		row.Status = PackageStatus.Error;
		row.StatusMessage = "Local folder holds a different repository.";
		return false;
	}

	private async Task<bool> CloneAsync(RepositoryDashboardRow row, string repoIdentity, Action<string>? onOutput, CancellationToken cancellationToken)
	{
		var cloneUrl = BuildCloneUrl(row);
		if (cloneUrl is null)
		{
			row.Status = PackageStatus.Error;
			row.StatusMessage = "No repository known for this package.";
			onOutput?.Invoke($"❌ {row.RepositoryFullName}: no repository is known for this package, so there is nothing to clone.");
			return false;
		}

		onOutput?.Invoke($"Cloning {row.RepositoryFullName}...");
		var (cloneSuccess, cloneOutput) = await _localRepo.CloneAsync(cloneUrl, repoIdentity, onOutput, cancellationToken).ConfigureAwait(false);
		if (!cloneSuccess)
		{
			row.Status = PackageStatus.Error;
			row.StatusMessage = "Git sync failed.";
			onOutput?.Invoke(cloneOutput);
			return false;
		}

		row.IsClonedLocally = true;
		row.LocalPath = _localRepo.GetLocalPath(repoIdentity);
		onOutput?.Invoke($"Cloned to {row.LocalPath}");
		return true;
	}
}
