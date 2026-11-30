using System.Globalization;
using Microsoft.Extensions.Options;
using Octokit;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Remediations;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The verifychangesbuild members of <see cref="DashboardService"/>.</summary>
public partial class DashboardService
{
	/// <summary>
	/// Builds the clone before anything in it is committed or pushed, and refuses when it does not build.
	/// Returns null when the push may go ahead.
	/// </summary>
	/// <remarks>
	/// #196: a BLD-02 remediation committed to Rundeck.Cli's main without building and left it red for days.
	/// Uncommitted changes that break the build are stashed, so the clone is restored and the rule stays
	/// failing; unpushed commits are left alone and only refused.
	/// </remarks>
	private async Task<CommitAndPushOutcome?> VerifyChangesBuildAsync(
		RepositoryDashboardRow row,
		string repoIdentity,
		Action<string>? onOutput,
		CancellationToken cancellationToken)
	{
		var isClean = await _localRepo.IsWorkingTreeCleanAsync(repoIdentity, cancellationToken).ConfigureAwait(false);
		var isAhead = await _localRepo.HasUnpushedCommitsAsync(repoIdentity, cancellationToken).ConfigureAwait(false);
		if (isClean == true && isAhead == false)
		{
			return null;
		}

		onOutput?.Invoke($"🔎 Verifying {row.RepositoryFullName} builds before committing...");
		var build = await PushBuildGate.BuildAsync(() => _localRepo.BuildWithRestoreAsync(repoIdentity, onOutput, cancellationToken)).ConfigureAwait(false);
		if (build.Success)
		{
			return null;
		}

		var changed = await _localRepo.GetWorkingTreeStatusPreviewAsync(repoIdentity, int.MaxValue, cancellationToken).ConfigureAwait(false);
		var reason = $"Nothing was committed or pushed: {row.RepositoryFullName} does not build with these changes.";

		if (changed.Count == 0)
		{
			return CommitAndPushOutcome.Refused(Refuse(reason + " Its unpushed commits were left in place for a person to look at.", onOutput));
		}

		var stamp = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
		var (stashed, stashOutput) = await _localRepo
			.StashLocalChangesAsync(repoIdentity, $"build gate {stamp} UTC: changes that did not build", CancellationToken.None)
			.ConfigureAwait(false);

		reason += $"\nChanged: {string.Join(", ", changed.Select(line => line.Trim()))}";
		if (!stashed)
		{
			return CommitAndPushOutcome.Refused(Refuse($"{reason}\nThe changes could not be set aside ({stashOutput.Trim()}), so clear the clone by hand.", onOutput));
		}

		row.IsWorkingTreeClean = true;
		reason += $"\nThey were reverted and kept in `git stash list` in {_localRepo.GetLocalPath(repoIdentity)}.";
		return CommitAndPushOutcome.Refused(Refuse(reason, onOutput)) with { ChangesReverted = true };
	}

	/// <summary>
	/// The single gate every write to a local clone passes through: it is the repository we think it is,
	/// it has nothing uncommitted in it, and it is not behind origin. Returns false — having said why — if
	/// any of those does not hold.
	/// </summary>
	private async Task<bool> VerifyWritableCloneAsync(
		RepositoryDashboardRow row,
		Action<string>? onOutput,
		CancellationToken cancellationToken)
	{
		var repoIdentity = RepoIdentity(row);
		if (repoIdentity is null)
		{
			onOutput?.Invoke($"❌ {row.RepositoryFullName}: no repository is known for this package, so nothing can be applied to it.");
			return false;
		}

		return await VerifyLocalCloneAsync(row, repoIdentity, onOutput, cancellationToken).ConfigureAwait(false) is null
			&& await VerifyCleanWorkingTreeAsync(row, repoIdentity, onOutput, cancellationToken).ConfigureAwait(false)
			&& await CatchUpWithOriginAsync(row, repoIdentity, onOutput, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// Fast-forwards a clean clone that is behind origin, so a fix is applied to the tree it will be
	/// pushed onto. Returns false, having said why, when the clone has diverged and cannot be.
	/// </summary>
	/// <remarks>
	/// Without this a fix applied to a stale clone could never be pushed: <see cref="VerifyNotBehindOriginAsync"/>
	/// refuses the push and discards the fix, and applying it again repeats the same cycle, because
	/// nothing in between brings the clone up to date. When origin cannot be reached the fix goes ahead
	/// against what the clone has — it is local and undoable — and the push gate fails closed as before.
	/// </remarks>
	private async Task<bool> CatchUpWithOriginAsync(
		RepositoryDashboardRow row,
		string repoIdentity,
		Action<string>? onOutput,
		CancellationToken cancellationToken)
	{
		var (caughtUp, behind) = await _localRepo.FastForwardToOriginAsync(repoIdentity, cancellationToken).ConfigureAwait(false);

		if (behind is null or 0)
		{
			return true;
		}

		if (!caughtUp)
		{
			onOutput?.Invoke(
				$"❌ {row.RepositoryFullName}: origin has {behind} commit(s) this clone does not, and the clone has commits of its own, so it cannot simply be brought up to date. Sync it, then apply the fix again.");
			return false;
		}

		onOutput?.Invoke($"↻ {row.RepositoryFullName}: brought the clone up to date with origin ({behind} new commit(s)) before applying.");
		await RefreshGitStatusAsync(row, cancellationToken).ConfigureAwait(false);
		return true;
	}

	// ── Issue-centric ("dimensional flip") view + bulk apply across repositories ──
}
