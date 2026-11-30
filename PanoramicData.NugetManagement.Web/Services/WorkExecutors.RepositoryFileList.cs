using System.Globalization;
using Octokit;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Services.AiChange;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The repositoryfilelist members of <see cref="WorkExecutors"/>.</summary>
public partial class WorkExecutors
{
	/// <summary>
	/// The repository's file paths, for an analysis that is given paths and never contents.
	/// </summary>
	private static IReadOnlyList<string> RepositoryFileList(RepositoryDashboardRow row)
	{
		if (row.LocalPath is null || !Directory.Exists(row.LocalPath))
		{
			return [];
		}

		var root = Path.GetFullPath(row.LocalPath);

		return
		[
			.. Directory
				.EnumerateFiles(root, "*", SearchOption.AllDirectories)
				.Where(path => !path.Contains($"{Path.DirectorySeparatorChar}.git{Path.DirectorySeparatorChar}",
						StringComparison.OrdinalIgnoreCase)
					&& !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
						StringComparison.OrdinalIgnoreCase)
					&& !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
						StringComparison.OrdinalIgnoreCase))
				.Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
				.Order(StringComparer.OrdinalIgnoreCase)
				.Take(IssueAnalysisSession.MaxFilesListed)
		];
	}

	/// <summary>
	/// The files a deterministic remediation already maintains, which an issue fix may not also write.
	/// </summary>
	/// <remarks>
	/// Two writers for one file means a rule and an issue undoing each other's work on alternate runs,
	/// and the rule is the one with a specification behind it.
	/// </remarks>
	private IReadOnlyCollection<string> RemediationOwnedPaths(RepositoryDashboardRow row)
		=> [.. (row.Assessment?.RuleResults ?? [])
			.Where(result => !result.Passed && remediations.Get(result.RuleId) is not null)
			.SelectMany(result => result.Advisory?.Targets?.Select(target => target.Path) ?? [])
			.Where(path => !string.IsNullOrWhiteSpace(path))
			.Distinct(StringComparer.OrdinalIgnoreCase)];

	private static (string Owner, string Name) SplitFullName(string repositoryFullName)
	{
		var parts = repositoryFullName.Split('/');
		return (parts[0], parts.Length > 1 ? parts[1] : string.Empty);
	}

	/// <summary>
	/// Discards whatever a stopped fix had half-written and reports what came of it.
	/// </summary>
	/// <param name="row">The repository whose part-applied changes to discard.</param>
	private async Task RevertPartAppliedFixAsync(RepositoryDashboardRow row)
	{
		var (success, discarded) = await localRepo.DiscardLocalChangesAsync(row.RepositoryFullName, CancellationToken.None).ConfigureAwait(false);
		Say(success
			? discarded.Count == 0
				? "↩️ Stopped before anything was written."
				: $"↩️ Reverted {discarded.Count} change(s) written before the stop."
			: "⚠️ Could not revert the part-applied changes — check the clone by hand.");

		await dashboard.RefreshGitStatusAsync(row, CancellationToken.None).ConfigureAwait(false);
	}
}
