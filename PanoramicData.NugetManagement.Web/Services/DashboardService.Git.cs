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
