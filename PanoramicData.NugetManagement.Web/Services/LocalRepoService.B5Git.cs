namespace PanoramicData.NugetManagement.Web.Services;

public partial class LocalRepoService
{
	/// <summary>
	/// Runs one git command in a clone, or returns null when the clone is not on disk.
	/// </summary>
	private async Task<(int ExitCode, string Output)?> RunGitInCloneAsync(
		string repoIdentity,
		IReadOnlyList<string> arguments,
		CancellationToken cancellationToken)
	{
		var path = GetLocalPath(repoIdentity);
		if (!Directory.Exists(path))
		{
			return null;
		}

		return await RunCommandAsync(path, "git", arguments, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// Fetches a clone and returns its path and current branch, or null when the clone is missing or
	/// either git step fails.
	/// </summary>
	private async Task<(string Path, string Branch)?> FetchAndGetBranchAsync(
		string repoIdentity,
		CancellationToken cancellationToken)
	{
		var path = GetLocalPath(repoIdentity);
		if (!Directory.Exists(path))
		{
			return null;
		}

		var (fetchExit, _) = await RunCommandAsync(path, "git", ["fetch", "--prune"], cancellationToken).ConfigureAwait(false);
		if (fetchExit != 0)
		{
			return null;
		}

		var (branchExit, branchOutput) = await RunCommandAsync(path, "git", ["rev-parse", "--abbrev-ref", "HEAD"], cancellationToken).ConfigureAwait(false);
		return branchExit != 0 ? null : (path, branchOutput.Trim());
	}
}
