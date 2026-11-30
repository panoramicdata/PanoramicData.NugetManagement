using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

public partial class LocalRepoService
{
	/// <summary>
	/// Finds the first .slnx file in a local repository, or null if none exists.
	/// </summary>
	public string? FindSlnxFile(string repoIdentity)
	{
		var path = GetLocalPath(repoIdentity);
		if (!Directory.Exists(path))
		{
			return null;
		}

		try
		{
			return Directory.EnumerateFiles(path, "*.slnx", SearchOption.TopDirectoryOnly).FirstOrDefault();
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Failed to search for .slnx in {Path}", path);
			return null;
		}
	}

	/// <summary>
	/// Gets the current branch name for a local repository.
	/// </summary>
	public async Task<string?> GetCurrentBranchAsync(string repoIdentity, CancellationToken cancellationToken)
	{
		var output = await GitOutputAsync(repoIdentity, ["rev-parse", "--abbrev-ref", "HEAD"], cancellationToken).ConfigureAwait(false);
		return output?.Trim();
	}

	/// <summary>
	/// Gets the commit HEAD points at, or null when the repository is not on disk or git fails.
	/// </summary>
	/// <remarks>
	/// Lets CQ-06 tell grades measured on the checked-out commit from grades measured on an older one.
	/// Null is a real answer — "we do not know" — and the rules keep the comparison unmade rather than
	/// reporting a staleness they cannot see.
	/// </remarks>
	public async Task<string?> GetHeadShaAsync(string repoIdentity, CancellationToken cancellationToken)
	{
		return await GitTrimmedOutputAsync(repoIdentity, ["rev-parse", "HEAD"], cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// Gets the remote default branch name for origin when available.
	/// </summary>
	public async Task<string?> GetRemoteDefaultBranchAsync(string repoIdentity, CancellationToken cancellationToken)
	{
		var path = GetLocalPath(repoIdentity);
		if (!Directory.Exists(path))
		{
			return null;
		}

		_ = await RunCommandAsync(path, "git", ["fetch", "--prune", "origin"], cancellationToken).ConfigureAwait(false);
		_ = await RunCommandAsync(path, "git", ["remote", "set-head", "origin", "-a"], cancellationToken).ConfigureAwait(false);

		var (showExitCode, showOutput) = await RunCommandAsync(path, "git", ["remote", "show", "origin"], cancellationToken).ConfigureAwait(false);
		if (showExitCode == 0 && HeadBranchFromRemoteShow(showOutput) is { } remoteHeadBranch)
		{
			return remoteHeadBranch;
		}

		var (headExitCode, headOutput) = await RunCommandAsync(path, "git", ["symbolic-ref", "--quiet", "--short", "refs/remotes/origin/HEAD"], cancellationToken).ConfigureAwait(false);
		return headExitCode == 0 ? BranchFromSymbolicRef(headOutput) : null;
	}

	/// <summary>
	/// Runs git in a clone and returns its output, or null when there is no clone or git exits non-zero.
	/// </summary>
	private async Task<string?> GitOutputAsync(string repoIdentity, string[] args, CancellationToken cancellationToken)
	{
		var path = GetLocalPath(repoIdentity);
		if (!Directory.Exists(path))
		{
			return null;
		}

		var (exitCode, output) = await RunCommandAsync(path, "git", args, cancellationToken).ConfigureAwait(false);

		return exitCode == 0 ? output : null;
	}

	/// <summary>
	/// As <see cref="GitOutputAsync"/>, but trimmed, and null when git printed nothing.
	/// </summary>
	private async Task<string?> GitTrimmedOutputAsync(string repoIdentity, string[] args, CancellationToken cancellationToken)
	{
		var output = await GitOutputAsync(repoIdentity, args, cancellationToken).ConfigureAwait(false);

		return string.IsNullOrWhiteSpace(output) ? null : output.Trim();
	}
}
