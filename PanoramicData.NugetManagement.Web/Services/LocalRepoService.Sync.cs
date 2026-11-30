using System.Text.RegularExpressions;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Web.Services;

public partial class LocalRepoService
{
	/// <summary>
	/// Runs dotnet build on the repository. The build skips restore for speed, but a repository that
	/// has never been restored (a fresh clone) has no assets file, and MSBuild fails on that alone —
	/// so that one failure is retried with a restore rather than reported as a broken repository.
	/// </summary>
	public async Task<(bool Success, string Output)> BuildAsync(
		string repoIdentity,
		Action<string>? onOutput,
		CancellationToken cancellationToken,
		bool restore)
	{
		var path = GetLocalPath(repoIdentity);
		_logger.LogInformation("Building in {Path}", path);

		if (restore)
		{
			// Asked for explicitly because what the project references has just changed.
			return await RunCommandWithStreamingAsync(path, "dotnet", ["build", "--verbosity", "normal"], onOutput, cancellationToken, null).ConfigureAwait(false);
		}

		var result = await RunCommandWithStreamingAsync(path, "dotnet", ["build", "--no-restore", "--verbosity", "normal"], onOutput, cancellationToken, null).ConfigureAwait(false);
		if (result.Success || cancellationToken.IsCancellationRequested || !IsMissingRestoreFailure(result.Output))
		{
			return result;
		}

		_logger.LogInformation("Build in {Path} had no restore; restoring and rebuilding", path);
		onOutput?.Invoke("Nothing has been restored here yet; rebuilding with a restore.");
		return await RunCommandWithStreamingAsync(path, "dotnet", ["build", "--verbosity", "normal"], onOutput, cancellationToken, null).ConfigureAwait(false);
	}

	/// <summary>
	/// Whether a build failed only because the restore is absent (NETSDK1004) or for another framework
	/// (NETSDK1005, what a retarget leaves behind).
	/// </summary>
	internal static bool IsMissingRestoreFailure(string output)
		=> output.Contains("NETSDK1004", StringComparison.Ordinal)
			|| output.Contains("NETSDK1005", StringComparison.Ordinal);

	/// <summary>
	/// Runs a full dotnet build (with restore) on the repository. Used by the regression guard so a
	/// stale/absent restore never produces a false build failure (and a false rollback).
	/// </summary>
	public async Task<(bool Success, string Output)> BuildWithRestoreAsync(
		string repoIdentity,
		Action<string>? onOutput,
		CancellationToken cancellationToken)
	{
		var path = GetLocalPath(repoIdentity);
		_logger.LogInformation("Building (with restore) in {Path}", path);
		return await RunCommandWithStreamingAsync(path, "dotnet", ["build", "--verbosity", "quiet"], onOutput, cancellationToken, null).ConfigureAwait(false);
	}

	/// <summary>
	/// Gets the most recent commits (hash + subject line), newest first.
	/// </summary>
	public async Task<IReadOnlyList<GitCommit>> GetRecentCommitsAsync(
		string repoIdentity,
		int count,
		CancellationToken cancellationToken)
	{
		var path = GetLocalPath(repoIdentity);
		var format = $"--pretty=format:%H%x1f%s%x1f%(trailers:key={GovernanceCommitMessage.TrailerKey},valueonly,separator=%x2C)%x1e";
		var (ok, output) = await RunCommandWithStreamingAsync(
			path, "git", ["log", "-n", count.ToString(System.Globalization.CultureInfo.InvariantCulture), format], null, cancellationToken, null).ConfigureAwait(false);
		if (!ok)
		{
			return [];
		}

		var commits = new List<GitCommit>();
		foreach (var record in output.Split('\u001e', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			var parts = record.Split('\u001f');
			if (parts.Length == 3)
			{
				var trailer = parts[2].Trim();
				commits.Add(new GitCommit(parts[0].Trim(), parts[1].Trim(), trailer.Length == 0 ? null : trailer));
			}
		}

		return commits;
	}

	/// <summary>
	/// Builds the repository at a specific commit (detached HEAD), always restoring the original
	/// branch afterwards. Used to confirm whether a build regression was introduced by our commits.
	/// </summary>
	public async Task<(bool Success, string Output)> BuildAtCommitAsync(
		string repoIdentity,
		string commitHash,
		Action<string>? onOutput,
		CancellationToken cancellationToken)
	{
		var path = GetLocalPath(repoIdentity);
		var branch = await GetCurrentBranchAsync(repoIdentity, cancellationToken).ConfigureAwait(false);

		var (ok, output) = await RunCommandWithStreamingAsync(path, "git", ["checkout", commitHash], onOutput, cancellationToken, null).ConfigureAwait(false);
		if (!ok)
		{
			return (false, output);
		}

		try
		{
			// Use a full build (with restore) since dependencies may differ at the parent commit.
			return await RunCommandWithStreamingAsync(path, "dotnet", ["build", "--verbosity", "quiet"], onOutput, cancellationToken, null).ConfigureAwait(false);
		}
		finally
		{
			if (!string.IsNullOrWhiteSpace(branch))
			{
				await RunCommandWithStreamingAsync(path, "git", ["checkout", branch], onOutput, cancellationToken, null).ConfigureAwait(false);
			}
		}
	}

	/// <summary>
	/// Brings a local repository up to date with its remote: fetch, then fast-forward. Never pushes
	/// main; local commits that origin lacks are reported and left for Commit &amp; push to deliver as a
	/// pull request.
	/// </summary>
	/// <remarks>
	/// A main that has diverged from origin's, which a fast-forward can never fix, is first freed by
	/// <see cref="RecoverStrandedMainAsync"/>: its own commits are pushed to a <c>gov/recovered-</c>
	/// branch, and main goes back to origin's.
	/// </remarks>
	public async Task<(bool Success, string Output)> GitSyncAsync(
		string repoIdentity,
		Action<string>? onOutput,
		CancellationToken cancellationToken)
	{
		var path = GetLocalPath(repoIdentity);
		_logger.LogInformation("Git syncing {Path}", path);

		var (ok, output) = await RunNetworkGitWithRetryAsync(path, ["fetch", "--prune"], onOutput, cancellationToken).ConfigureAwait(false);
		if (!ok)
		{
			return (false, output);
		}

		// A main that has diverged cannot fast-forward; its own commits go to a branch on origin first.
		var (proceed, recovery) = await RecoverStrandedMainAsync(path, repoIdentity, onOutput, cancellationToken).ConfigureAwait(false);
		if (!proceed)
		{
			return (false, recovery);
		}

		// Fast-forward only: a rebase would replay local commits, which only a pull request may deliver.
		(ok, output) = await RunCommandWithStreamingAsync(path, "git", ["pull", "--ff-only"], onOutput, cancellationToken, null).ConfigureAwait(false);
		if (!ok)
		{
			return (false, output);
		}

		var ahead = await CountCommitsAsync(path, "@{u}..HEAD", cancellationToken).ConfigureAwait(false);
		if (ahead > 0)
		{
			onOutput?.Invoke($"ℹ️ {ahead} local commit(s) are not on origin. Nothing was pushed: Commit & push will deliver them as a pull request.");
		}

		return (true, recovery.Length == 0 ? output : $"{recovery}\n{output}");
	}

	private async Task<string> DescribeStagedChangeAsync(
		string path,
		string commitSubject,
		IReadOnlyCollection<string> ruleIds,
		CancellationToken cancellationToken)
	{
		var (namesOk, names) = await RunCommandWithStreamingAsync(path, "git", ["diff", "--cached", "--name-only"], null, cancellationToken, null).ConfigureAwait(false);
		string[] projectFiles = ["*.csproj", "*.props", "*.targets"];
		var (diffOk, diff) = await RunCommandWithStreamingAsync(path, "git", ["diff", "--cached", "-U0", "--", .. projectFiles], null, cancellationToken, null).ConfigureAwait(false);

		var files = namesOk
			? names.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
			: [];
		var moves = diffOk ? GovernanceCommitMessage.PackageMoves(diff) : [];

		return GovernanceCommitMessage.Compose(commitSubject, ruleIds, files, moves);
	}
}
