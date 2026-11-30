using System.Globalization;
using Microsoft.Extensions.Options;
using Octokit;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Remediations;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The verifylocalclone members of <see cref="DashboardService"/>.</summary>
public partial class DashboardService
{
	/// <summary>
	/// Confirms the local clone really is the repository this row refers to, before anything is written
	/// to it. Returns null when it is, or the reason when it is not — including when that cannot be
	/// established. The reason is both written to the output and handed back, so a caller can show it.
	/// </summary>
	/// <remarks>
	/// Paths are now qualified by owner, so this is no longer the only thing standing between a fix and
	/// the wrong repository — but a directory's name still does not prove what is checked out in it, and
	/// the operations that follow edit files, commit and push. An unverifiable remote is therefore
	/// treated as a mismatch: refusing to act is recoverable, pushing to the wrong repository is not.
	/// </remarks>
	private async Task<string?> VerifyLocalCloneAsync(
		RepositoryDashboardRow row,
		string repoIdentity,
		Action<string>? onOutput,
		CancellationToken cancellationToken)
	{
		var expected = NormaliseRepoIdentity(row.RepositoryFullName);
		if (expected is null)
		{
			return Refuse($"No repository is known for {row.RepositoryFullName}, so nothing can be applied to it.", onOutput);
		}

		var origin = await _localRepo.GetOriginUrlAsync(repoIdentity, cancellationToken).ConfigureAwait(false);
		var actual = NormaliseRepoIdentity(origin);

		if (actual is null)
		{
			return Refuse(
				$"The origin remote of {_localRepo.GetLocalPath(repoIdentity)} cannot be read, so it cannot be confirmed as {row.RepositoryFullName}. Refusing to write to it.",
				onOutput);
		}

		if (!string.Equals(actual, expected, StringComparison.Ordinal))
		{
			return Refuse(
				$"{_localRepo.GetLocalPath(repoIdentity)} is a clone of {actual}, not {expected}. Refusing to write to the wrong repository.",
				onOutput);
		}

		return null;
	}

	/// <summary>
	/// Reports a guard's refusal to the output and returns it, so the one wording serves both.
	/// </summary>
	private static string Refuse(string reason, Action<string>? onOutput)
	{
		onOutput?.Invoke($"❌ {reason}");
		return reason;
	}

	/// <summary>
	/// Confirms the clone has no uncommitted changes before the app starts making its own. Returns
	/// false — and says why — when it does, or when the state cannot be established.
	/// </summary>
	/// <remarks>
	/// The commit that follows a remediation stages with <c>git add -A</c>, so anything already modified
	/// in the working tree would be swept into it and pushed. Nothing the app does needs to begin from a
	/// dirty tree, so an unexplained change is treated as a reason to stop: whatever it is, it did not
	/// come from here, and committing it under a governance message would misattribute it. An
	/// indeterminate answer fails closed for the same reason the identity check does.
	/// </remarks>
	private async Task<bool> VerifyCleanWorkingTreeAsync(
		RepositoryDashboardRow row,
		string repoIdentity,
		Action<string>? onOutput,
		CancellationToken cancellationToken)
	{
		var isClean = await _localRepo.IsWorkingTreeCleanAsync(repoIdentity, cancellationToken).ConfigureAwait(false);
		row.IsWorkingTreeClean = isClean;

		if (isClean == true)
		{
			return true;
		}

		if (isClean is null)
		{
			onOutput?.Invoke($"❌ {row.RepositoryFullName}: cannot determine whether {_localRepo.GetLocalPath(repoIdentity)} has uncommitted changes. Refusing to write to it.");
			return false;
		}

		var preview = await _localRepo
			.GetWorkingTreeStatusPreviewAsync(repoIdentity, 3, cancellationToken)
			.ConfigureAwait(false);

		// Deliberately says nothing about whose changes these are, because it cannot tell: a fix applied
		// and not yet committed looks the same as somebody else's work in progress. Either way the answer
		// is the same, so the message says what to do rather than guessing at what happened.
		onOutput?.Invoke(
			$"❌ {row.RepositoryFullName}: {_localRepo.GetLocalPath(repoIdentity)} has uncommitted changes, which a governance commit would stage and push along with its own. Commit or discard them first.");

		foreach (var line in preview)
		{
			onOutput?.Invoke($"    {line}");
		}

		return false;
	}

	/// <summary>
	/// Confirms origin has not moved on since the changes about to be committed were decided. Returns
	/// false, having said why, when it has — or when that cannot be established.
	/// </summary>
	/// <remarks>
	/// This is where staleness is caught, rather than before each fix or prompt, and deliberately so.
	/// Applying a fix edits files in a clone of the app's own and generating a prompt produces text: both
	/// are undoable and invisible to anybody else, so checking them would add friction in several places
	/// to prevent damage that can only happen in one. A push is the single step that cannot be taken back.
	///
	/// What it prevents specifically: a fix decided from an assessment of an older tree being committed on
	/// top of work pushed since — which at best duplicates a fix somebody already made, and at worst
	/// commits a change whose reason no longer holds. Left to itself, the commit would have rebased onto
	/// that newer work and pushed regardless, quietly.
	/// </remarks>
	private async Task<string?> VerifyNotBehindOriginAsync(
		RepositoryDashboardRow row,
		string repoIdentity,
		Action<string>? onOutput,
		CancellationToken cancellationToken)
	{
		var behind = await _localRepo.CountCommitsBehindOriginAsync(repoIdentity, cancellationToken).ConfigureAwait(false);

		if (behind is null)
		{
			// Fails closed, for the same reason the identity check does: not knowing is not a licence.
			return Refuse(
				$"Whether origin has moved on cannot be established for {row.RepositoryFullName}, so nothing was pushed. Check the repository can reach origin, then Sync.",
				onOutput);
		}

		if (behind > 0)
		{
			row.IsSyncedWithOrigin = false;
			row.SyncStatusCheckedAtUtc = DateTimeOffset.UtcNow;

			var reason =
				$"Origin has {behind} commit(s) that {row.RepositoryFullName}'s clone does not, added since these changes were worked out. "
				+ "Nothing was pushed, because the changes were decided against a repository that has moved on.";

			// Discarded rather than left for the user to deal with: they were derived from an assessment of
			// a tree that has been superseded, so they cannot be salvaged into something correct — and
			// leaving them would only block the next fix on the clean-tree gate. Re-applying after a sync
			// is cheap, and may turn out to be unnecessary.
			var (discardSuccess, discarded) = await _localRepo
				.DiscardLocalChangesAsync(repoIdentity, cancellationToken)
				.ConfigureAwait(false);

			if (discardSuccess)
			{
				row.IsWorkingTreeClean = true;
				reason += $"\n\nThe {discarded.Count} local change(s) have been discarded. Sync, then apply the fix again — it may no longer be needed.";

				onOutput?.Invoke($"❌ {reason}");
				foreach (var line in discarded)
				{
					onOutput?.Invoke($"   ↩️ discarded {line}");
				}

				return reason;
			}

			reason += "\n\nThe local changes could not be discarded, so Sync will need them cleared first.";
			return Refuse(reason, onOutput);
		}

		return null;
	}
}
