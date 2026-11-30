using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The headbranchfromremoteshow members of <see cref="LocalRepoService"/>.</summary>
public partial class LocalRepoService
{
	private static string? HeadBranchFromRemoteShow(string showOutput)
	{
		var headBranchLine = showOutput
			.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
			.FirstOrDefault(line => line.Contains("HEAD branch:", StringComparison.OrdinalIgnoreCase));

		var idx = headBranchLine?.IndexOf(':') ?? -1;
		if (headBranchLine is null || idx < 0)
		{
			return null;
		}

		var remoteHeadBranch = headBranchLine[(idx + 1)..].Trim();
		return string.IsNullOrWhiteSpace(remoteHeadBranch)
			|| string.Equals(remoteHeadBranch, "(unknown)", StringComparison.OrdinalIgnoreCase)
				? null
				: remoteHeadBranch;
	}

	private static string? BranchFromSymbolicRef(string headOutput)
	{
		var full = headOutput.Trim();
		if (string.IsNullOrWhiteSpace(full))
		{
			return null;
		}

		return full.StartsWith("origin/", StringComparison.OrdinalIgnoreCase)
			? full["origin/".Length..]
			: full;
	}

	/// <summary>
	/// Checks whether the working tree is clean.
	/// </summary>
	public async Task<bool?> IsWorkingTreeCleanAsync(string repoIdentity, CancellationToken cancellationToken)
	{
		if (await RunGitInCloneAsync(repoIdentity, ["status", "--porcelain"], cancellationToken).ConfigureAwait(false) is not var (exitCode, output))
		{
			return null;
		}

		if (exitCode != 0)
		{
			_logger.LogWarning("Failed to determine working tree cleanliness for {RepoName}. git status exit code: {ExitCode}", repoIdentity, exitCode);
			return null;
		}

		return string.IsNullOrWhiteSpace(output);
	}

	/// <summary>
	/// Gets a preview of git status porcelain lines for dirty working tree diagnostics.
	/// </summary>
	public async Task<IReadOnlyList<string>> GetWorkingTreeStatusPreviewAsync(
		string repoIdentity,
		int maxLines,
		CancellationToken cancellationToken)
	{
		if (maxLines <= 0)
		{
			return [];
		}

		var output = await GitOutputAsync(repoIdentity, ["status", "--porcelain"], cancellationToken).ConfigureAwait(false);
		if (string.IsNullOrWhiteSpace(output))
		{
			return [];
		}

		return output
			.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
			.Take(maxLines)
			.ToArray();
	}
}
