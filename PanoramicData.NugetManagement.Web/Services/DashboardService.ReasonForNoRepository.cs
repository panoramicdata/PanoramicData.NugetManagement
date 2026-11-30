using System.Globalization;
using Microsoft.Extensions.Options;
using Octokit;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Remediations;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The reasonfornorepository members of <see cref="DashboardService"/>.</summary>
public partial class DashboardService
{
	/// <summary>
	/// Why a package with no repository has none — distinguishing a nuspec that declares nothing from
	/// one we never managed to read.
	/// </summary>
	private static string ReasonForNoRepository(NuGetPackageInfo package)
		=> package.ResolutionOutcome is RepositoryResolutionOutcome.LookupFailed
			? $"{UngovernedPackage.LookupFailedReasonPrefix} (network) — rediscover to try again."
			: "The package declares no repository in its nuspec.";

	/// <summary>
	/// Re-derives each row's local clone facts from what is actually on disk, leaving its assessment
	/// alone. Returns the number of rows whose cloned state changed.
	/// </summary>
	/// <remarks>
	/// The cache stores whether a repository was cloned, but nothing kept that in step with the disk: a
	/// folder deleted (or a clone root reconfigured) since the last refresh left rows claiming a checkout
	/// that is not there, and the toolbar offering to build and push it. The write guards fail closed on
	/// such a row, so the risk was a misleading display rather than a bad write — but "cloned" is exactly
	/// the count the estate view leads on, so it should be true.
	/// </remarks>
	public async Task<int> ReconcileLocalStateAsync(
		IEnumerable<RepositoryDashboardRow> rows,
		CancellationToken cancellationToken)
	{
		var changed = 0;

		var governed = _runtimeSettings.Organizations;

		foreach (var row in rows)
		{
			// Rules change, and a cached row can predate the ones in force. Re-judging here means a
			// repository that stopped being ours cannot keep its clone facts — and so its buttons —
			// merely by having been governed when the cache was written.
			GovernanceScope.Apply(row, governed);

			// Cached rows carry what GitHub said about them, so archived and fork repositories are
			// excluded from the first render rather than only after the next discovery.
			_runtimeSettings.SetAutoExcluded(row.RepositoryFullName, row.AutoExclusionReason);

			var repoIdentity = RepoIdentity(row);
			if (repoIdentity is null || !row.IsGoverned)
			{
				continue;
			}

			row.LocalPath = _localRepo.GetLocalPath(repoIdentity);

			var isCloned = _localRepo.IsClonedLocally(repoIdentity);
			if (isCloned == row.IsClonedLocally)
			{
				continue;
			}

			row.IsClonedLocally = isCloned;
			row.SlnxPath = isCloned ? _localRepo.FindSlnxFile(repoIdentity) : null;
			changed++;

			if (isCloned)
			{
				// Read the facts the toolbar gates on, or a newly-found clone would sit there with an
				// unknown branch and every local action refusing to run until something else filled it in.
				row.CurrentBranch = await _localRepo.GetCurrentBranchAsync(repoIdentity, cancellationToken).ConfigureAwait(false);
				row.IsWorkingTreeClean = await _localRepo.IsWorkingTreeCleanAsync(repoIdentity, cancellationToken).ConfigureAwait(false);
				row.HasUnpushedCommits = await _localRepo.HasUnpushedCommitsAsync(repoIdentity, cancellationToken).ConfigureAwait(false);
			}
			else
			{
				// Everything below was read out of a checkout that is no longer there.
				row.CurrentBranch = null;
				row.IsWorkingTreeClean = null;
				row.HasUnpushedCommits = null;
				row.IsSyncedWithOrigin = null;
				row.SyncStatusCheckedAtUtc = null;
				row.LatestTag = null;
			}
		}

		return changed;
	}
}
