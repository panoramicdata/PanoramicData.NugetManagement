using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The getnextversion members of <see cref="LocalRepoService"/>.</summary>
public partial class LocalRepoService
{
	/// <summary>
	/// Returns the version Nerdbank.GitVersioning would give a release built from this clone as it
	/// stands, or null when that cannot be established.
	/// </summary>
	/// <param name="repoIdentity">The repository.</param>
	/// <param name="cancellationToken">Cancellation.</param>
	/// <remarks>
	/// Asks nbgv rather than computing the height here, because its rules — versionHeightOffset, which
	/// refs count as public releases, when the height resets — are subtle enough that an independent
	/// calculation would eventually disagree with what a release actually publishes, and a number that
	/// disagrees is worse than no number in an informational finding. Every failure is null for the
	/// same reason: no nbgv on the machine, no version.json, a repository it will not read.
	/// </remarks>
	public async Task<string?> GetNextVersionAsync(string repoIdentity, CancellationToken cancellationToken)
	{
		var path = GetLocalPath(repoIdentity);
		if (!Directory.Exists(path))
		{
			return null;
		}

		var executable = NbgvVersionReader.ResolveExecutable(
			Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
			File.Exists);

		try
		{
			var (exitCode, output) = await RunCommandAsync(
				path, executable, ["get-version", "-f", "json"], cancellationToken).ConfigureAwait(false);

			return exitCode == 0 ? NbgvVersionReader.ReadVersion(output) : null;
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			// A machine without nbgv fails at the launch itself rather than with an exit code.
			_logger.LogDebug(ex, "Could not read the nbgv version for {Repo}.", repoIdentity);
			return null;
		}
	}

	/// <summary>
	/// Checks whether the local branch has commits that origin has not, without contacting origin.
	/// </summary>
	/// <param name="repoIdentity">The repository.</param>
	/// <param name="cancellationToken">Cancellation.</param>
	/// <returns>
	/// True when HEAD is ahead of the remote-tracking ref, false when it is not, and null when there
	/// is no clone, no remote-tracking ref, or git would not answer.
	/// </returns>
	/// <remarks>
	/// Deliberately no fetch, unlike <see cref="IsSyncedWithOriginAsync"/>: whether this clone holds
	/// commits nobody else has is answerable from the refs already on disk, and the answer cannot go
	/// stale behind the app's back the way "origin has moved on" can — only something done to this
	/// checkout changes it. That makes it cheap enough to re-read on a few-second cycle, which is what
	/// lets Commit &amp; Push grey itself out the moment there is nothing left to send.
	/// </remarks>
	public async Task<bool?> HasUnpushedCommitsAsync(string repoIdentity, CancellationToken cancellationToken)
	{
		// @{u} is the branch's own upstream, whatever it is called — not an assumption that it is
		// origin/<same name>. A detached HEAD or a branch never pushed has none, and git exits
		// non-zero, which is the null answer rather than a false one.
		var output = await GitOutputAsync(repoIdentity, ["rev-list", "--count", "@{u}..HEAD"], cancellationToken).ConfigureAwait(false);

		return int.TryParse(output?.Trim(), out var ahead) ? ahead > 0 : null;
	}

	/// <summary>
	/// Checks whether the local branch is in sync with its origin counterpart.
	/// Performs a git fetch first, then compares HEAD against origin/{branch}.
	/// Returns true if HEAD matches origin/{branch} (not behind and not ahead).
	/// </summary>
	public async Task<bool?> IsSyncedWithOriginAsync(string repoIdentity, CancellationToken cancellationToken)
	{
		// Fetch latest from origin, then read the current branch.
		if (await FetchAndGetBranchAsync(repoIdentity, cancellationToken).ConfigureAwait(false) is not var (path, branch))
		{
			return null;
		}

		// Behind, then ahead of origin; either failing means the remote tracking branch may not exist.
		var behind = await CountCommitsAsync(path, $"HEAD..origin/{branch}", cancellationToken).ConfigureAwait(false);
		var ahead = behind is null ? null : await CountCommitsAsync(path, $"origin/{branch}..HEAD", cancellationToken).ConfigureAwait(false);
		if (behind is null || ahead is null)
		{
			return null;
		}

		return behind == 0 && ahead == 0;
	}

	private static async Task<int?> CountCommitsAsync(string path, string range, CancellationToken cancellationToken)
	{
		var (exit, output) = await RunCommandAsync(path, "git", ["rev-list", "--count", range], cancellationToken).ConfigureAwait(false);
		if (exit != 0)
		{
			return null;
		}

		return int.TryParse(output.Trim(), out var count) ? count : -1;
	}
}
