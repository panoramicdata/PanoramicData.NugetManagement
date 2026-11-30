using System.Globalization;
using Microsoft.Extensions.Options;
using Octokit;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Remediations;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The listgithubrepositories members of <see cref="DashboardService"/>.</summary>
public partial class DashboardService
{
	/// <summary>
	/// Lists each organisation's repositories, one entry per organisation asked.
	/// </summary>
	/// <param name="organizations">The organisations being discovered.</param>
	/// <param name="list">Lists one organisation's repositories, or null when GitHub is unavailable.</param>
	/// <param name="logger">Where a failure is reported.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <remarks>
	/// A failure never propagates: the organisation maps to null so <see cref="BuildRows"/> falls back to
	/// the package-only behaviour and keeps what it already had. Cancellation does propagate.
	/// </remarks>
	internal static async Task<Dictionary<string, IReadOnlyList<GitHubRepositoryInfo>?>> ListGitHubRepositoriesAsync(
		IEnumerable<string> organizations,
		Func<string, CancellationToken, Task<IReadOnlyList<GitHubRepositoryInfo>>>? list,
		ILogger logger,
		CancellationToken cancellationToken)
	{
		var result = new Dictionary<string, IReadOnlyList<GitHubRepositoryInfo>?>(StringComparer.OrdinalIgnoreCase);

		foreach (var organization in organizations)
		{
			if (list is null)
			{
				result[organization] = null;
				continue;
			}

			try
			{
				result[organization] = await list(organization, cancellationToken).ConfigureAwait(false);
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				logger.LogWarning(ex, "Could not list GitHub repositories for {Organization}; showing package-derived repositories only.", organization);
				result[organization] = null;
			}
		}

		return result;
	}

	private static async Task<GitHubRepositoryInfo> DescribeRepositoryAsync(
		IGitHubClient github,
		Repository repository,
		IReadOnlySet<string> published,
		DeclaredPackageIdCache packageIdCache,
		ILogger logger,
		CancellationToken cancellationToken)
	{
		IReadOnlyList<string>? declared = null;

		if (!repository.Archived
			&& !repository.Fork
			&& !published.Contains(repository.FullName))
		{
			declared = repository.PushedAt is { } pushedAt
				&& packageIdCache.TryGet(repository.FullName, pushedAt, out var remembered)
					? remembered
					: await ReadDeclaredPackageIdsAsync(github, repository, packageIdCache, logger, cancellationToken).ConfigureAwait(false);
		}

		return new GitHubRepositoryInfo(
			repository.FullName,
			repository.HtmlUrl,
			repository.Archived,
			repository.Fork,
			declared);
	}

	private static async Task<IReadOnlyList<string>?> ReadDeclaredPackageIdsAsync(
		IGitHubClient github,
		Repository repository,
		DeclaredPackageIdCache packageIdCache,
		ILogger logger,
		CancellationToken cancellationToken)
	{
		try
		{
			var declared = await DeclaredPackageIds
				.ReadAsync(github, repository.Owner.Login, repository.Name, repository.DefaultBranch ?? "HEAD", cancellationToken)
				.ConfigureAwait(false);

			// A repository with no push time (nothing in it yet) is read each time: there is
			// nothing to tell a changed answer from an unchanged one.
			if (repository.PushedAt is { } readAt)
			{
				packageIdCache.Set(repository.FullName, readAt, declared);
			}

			return declared;
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			logger.LogWarning(ex, "Could not read the declared package ids of {Repository}.", repository.FullName);
			return null;
		}
	}

	/// <summary>
	/// Lists one organisation's repositories, reading the declared package ids of each one that might
	/// be an unpublished package repository.
	/// </summary>
	/// <param name="github">The GitHub client.</param>
	/// <param name="organization">The organisation to list.</param>
	/// <param name="published">
	/// Repositories that already publish packages: they are in the tree regardless, so their project
	/// files are not read.
	/// </param>
	/// <param name="packageIdCache">
	/// What was found last time, reused for a repository nobody has pushed to since, so a discovery
	/// costs GitHub calls only for the repositories that changed.
	/// </param>
	/// <param name="logger">Where a repository whose project files could not be read is reported.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <remarks>
	/// Archived repositories and forks are not read either: they publish nothing, and nothing would be
	/// done to them if they did. A repository whose files cannot be read is listed with its ids unknown,
	/// so <see cref="BuildRows"/> keeps what it knew rather than dropping it, and nothing is remembered
	/// for it, so the next discovery tries again.
	/// </remarks>
	private static async Task<IReadOnlyList<GitHubRepositoryInfo>> ListOrganizationRepositoriesAsync(
		IGitHubClient github,
		string organization,
		IReadOnlySet<string> published,
		DeclaredPackageIdCache packageIdCache,
		ILogger logger,
		CancellationToken cancellationToken)
	{
		var repositories = await github.Repository
			.GetAllForOrg(organization, new ApiOptions { PageSize = 100 })
			.WaitAsync(cancellationToken)
			.ConfigureAwait(false);

		var result = new GitHubRepositoryInfo[repositories.Count];

		await Parallel.ForEachAsync(
			Enumerable.Range(0, repositories.Count),
			new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = cancellationToken },
			async (index, ct) => result[index] = await DescribeRepositoryAsync(github, repositories[index], published, packageIdCache, logger, ct).ConfigureAwait(false)).ConfigureAwait(false);

		packageIdCache.Save();

		// Repositories that packages point at but that the list does not show under that name: renamed, and
		// in this organisation's habit archived by being renamed. Asked for by the old name, GitHub says what
		// it is now, so one that is archived is known to be, whatever it is called today.
		var moved = await UnlistedRepositoryResolver.ResolveAsync(
			organization,
			published,
			result,
			(fullName, ct) => LookUpRepositoryAsync(github, fullName, ct),
			logger,
			cancellationToken).ConfigureAwait(false);

		return [.. result, .. moved];
	}

	/// <summary>
	/// What GitHub says a repository is now, following a rename, or null when it does not exist.
	/// </summary>
	/// <param name="github">The GitHub client.</param>
	/// <param name="fullName">The repository as <c>owner/name</c>, which may be a name it has since left.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	private static async Task<ResolvedRepository?> LookUpRepositoryAsync(
		IGitHubClient github,
		string fullName,
		CancellationToken cancellationToken)
	{
		var slash = fullName.IndexOf('/', StringComparison.Ordinal);

		try
		{
			var repository = await github.Repository
				.Get(fullName[..slash], fullName[(slash + 1)..])
				.WaitAsync(cancellationToken)
				.ConfigureAwait(false);

			return new ResolvedRepository(repository.FullName, repository.Archived, repository.Fork);
		}
		catch (NotFoundException)
		{
			return null;
		}
	}

	/// <summary>
	/// The repository a package belongs to, or null when it belongs to none we can name.
	/// </summary>
	private static string? IdentifyRepository(
		NuGetPackageInfo package,
		Dictionary<string, string> previousByPackageId)
	{
		if (package.RepositoryName is not null)
		{
			return $"{package.RepositoryOwner ?? package.Organization}/{package.RepositoryName}";
		}

		return package.ResolutionOutcome is RepositoryResolutionOutcome.LookupFailed
			&& previousByPackageId.TryGetValue(package.PackageId, out var previous)
				? previous
				: null;
	}

	/// <summary>
	/// Returns a short preview of dirty working tree lines for diagnostics in UI output.
	/// </summary>
	public async Task<IReadOnlyList<string>> GetWorkingTreeStatusPreviewAsync(
		RepositoryDashboardRow row,
		int maxLines,
		CancellationToken cancellationToken)
	{
		var repoIdentity = RepoIdentity(row);
		if (repoIdentity is null || !row.IsClonedLocally)
		{
			return [];
		}

		return await _localRepo.GetWorkingTreeStatusPreviewAsync(repoIdentity, maxLines, cancellationToken).ConfigureAwait(false);
	}
}
