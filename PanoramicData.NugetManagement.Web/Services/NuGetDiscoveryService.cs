using Microsoft.Extensions.Options;
using NuGet.Common;
using NuGet.Protocol;
using NuGet.Protocol.Core.Types;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>
/// Discovers NuGet packages belonging to the configured organization.
/// </summary>
public class NuGetDiscoveryService
{
	private readonly AppSettings _settings;
	private readonly NuspecRepositoryResolver _resolver;
	private readonly ILogger<NuGetDiscoveryService> _logger;

	/// <summary>
	/// Initializes a new instance of the <see cref="NuGetDiscoveryService"/> class.
	/// </summary>
	/// <param name="settings">The application settings.</param>
	/// <param name="resolver">Reads each package's declared repository from its nuspec.</param>
	/// <param name="logger">The logger.</param>
	public NuGetDiscoveryService(
		IOptions<AppSettings> settings,
		NuspecRepositoryResolver resolver,
		ILogger<NuGetDiscoveryService> logger)
	{
		_settings = settings.Value;
		_resolver = resolver;
		_logger = logger;
	}

	/// <summary>
	/// Searches NuGet for all packages owned by the given organization, or by the configured
	/// organization when <paramref name="organization"/> is null or blank.
	/// Returns package IDs with their latest versions and repository URLs.
	/// </summary>
	public async Task<List<NuGetPackageInfo>> DiscoverOrganizationPackagesAsync(
		string? organization,
		CancellationToken cancellationToken,
		ICanonicalRepositoryLookup? canonicalNames)
	{
		var owner = string.IsNullOrWhiteSpace(organization) ? _settings.NuGetOrganization : organization.Trim();
		_logger.LogInformation("Discovering NuGet packages for owner '{Owner}'...", owner);

		var repository = NuGet.Protocol.Core.Types.Repository.Factory.GetCoreV3("https://api.nuget.org/v3/index.json");
		// Nullable as of NuGet.Protocol 7.9.0: the source may not offer the resource at all.
		var searchResource = await repository.GetResourceAsync<PackageSearchResource>(cancellationToken).ConfigureAwait(false);
		if (searchResource is null)
		{
			_logger.LogWarning("NuGet source does not provide package search; cannot discover packages for '{Owner}'.", owner);
			return [];
		}

		var results = await SearchAllAsync(searchResource, owner, canonicalNames, cancellationToken).ConfigureAwait(false);

		// Retired packages are not part of the estate. The search API includes unlisted packages in its
		// answer and offers no field saying which, so each one is asked.
		var listed = await KeepListedAsync(results, package => package.PackageId, IsPackageListedAsync, cancellationToken)
			.ConfigureAwait(false);

		LogOutcome(owner, results, listed);

		_logger.LogInformation("Found {Count} packages for owner '{Owner}'.", listed.Count, owner);
		return [.. listed.OrderBy(p => p.PackageId, StringComparer.OrdinalIgnoreCase)];
	}

	private async Task<List<NuGetPackageInfo>> SearchAllAsync(
		PackageSearchResource searchResource,
		string owner,
		ICanonicalRepositoryLookup? canonicalNames,
		CancellationToken cancellationToken)
	{
		var results = new List<NuGetPackageInfo>();
		var skip = 0;
		const int take = 100;

		while (true)
		{
			var searchResults = await searchResource.SearchAsync(
				$"owner:{owner}",
				new SearchFilter(includePrerelease: false),
				skip,
				take,
				NullLogger.Instance,
				cancellationToken).ConfigureAwait(false);

			var batch = searchResults.ToList();
			if (batch.Count == 0)
			{
				break;
			}

			results.AddRange(await ResolveBatchAsync(batch, owner, canonicalNames, cancellationToken).ConfigureAwait(false));

			skip += take;

			if (batch.Count < take)
			{
				break;
			}
		}

		return results;
	}

	/// <summary>
	/// Resolves where each package of a batch lives. Throttled so a burst of per-package requests does
	/// not look like an attack.
	/// </summary>
	private async Task<NuGetPackageInfo[]> ResolveBatchAsync(
		List<IPackageSearchMetadata> batch,
		string owner,
		ICanonicalRepositoryLookup? canonicalNames,
		CancellationToken cancellationToken)
	{
		var resolved = new NuGetPackageInfo[batch.Count];

		await Parallel.ForEachAsync(
			Enumerable.Range(0, batch.Count),
			new ParallelOptions
			{
				MaxDegreeOfParallelism = 8,
				CancellationToken = cancellationToken
			},
			async (index, token) => resolved[index] = await DescribePackageAsync(batch[index], owner, canonicalNames, token).ConfigureAwait(false))
			.ConfigureAwait(false);

		return resolved;
	}

	private async Task<NuGetPackageInfo> DescribePackageAsync(
		IPackageSearchMetadata result,
		string owner,
		ICanonicalRepositoryLookup? canonicalNames,
		CancellationToken cancellationToken)
	{
		var resolution = await _resolver.ResolveAsync(
			result.Identity.Id,
			result.Identity.Version.ToNormalizedString(),
			result.ProjectUrl?.ToString(),
			cancellationToken).ConfigureAwait(false);

		var declaredOwner = GitHubRepositoryUrl.Owner(resolution.RepositoryUrl);
		var declaredName = GitHubRepositoryUrl.Name(resolution.RepositoryUrl);

		var canonical = await FindCanonicalNameAsync(declaredOwner, declaredName, canonicalNames, cancellationToken).ConfigureAwait(false);
		var (repositoryOwner, repositoryName) = SplitCanonical(canonical, declaredOwner, declaredName);

		return new NuGetPackageInfo
		{
			PackageId = result.Identity.Id,
			LatestVersion = result.Identity.Version.ToNormalizedString(),
			Organization = owner,
			RepositoryUrl = canonical is null
				? resolution.RepositoryUrl
				: $"https://github.com/{canonical}",
			RepositoryOwner = repositoryOwner,
			RepositoryName = repositoryName,
			DeclaredRepositoryUrl = resolution.RepositoryUrl,
			ResolutionOutcome = resolution.Outcome,
			ResolutionError = resolution.Error
		};
	}

	/// <summary>
	/// What the package declared is what somebody typed. What GitHub answers is what the
	/// repository is called, and the Codacy lookup, the clone directory and the clone's
	/// remote all inherit whichever one of those we keep.
	/// </summary>
	private static async Task<string?> FindCanonicalNameAsync(
		string? declaredOwner,
		string? declaredName,
		ICanonicalRepositoryLookup? canonicalNames,
		CancellationToken cancellationToken)
		=> declaredOwner is null || declaredName is null || canonicalNames is null
			? null
			: await canonicalNames
				.GetFullNameAsync(declaredOwner, declaredName, cancellationToken)
				.ConfigureAwait(false);

	private static (string? Owner, string? Name) SplitCanonical(string? canonical, string? declaredOwner, string? declaredName)
	{
		var parts = canonical?.Split('/');

		return parts is { Length: 2 } ? (parts[0], parts[1]) : (declaredOwner, declaredName);
	}

	private void LogOutcome(string owner, List<NuGetPackageInfo> results, List<NuGetPackageInfo> listed)
	{
		if (listed.Count < results.Count)
		{
			_logger.LogInformation(
				"Ignored {Count} unlisted package(s) for owner '{Owner}': {Packages}",
				results.Count - listed.Count,
				owner,
				string.Join(", ", results.Select(p => p.PackageId).Except(listed.Select(p => p.PackageId))));
		}

		// Reported against what survived the listing filter: a retired package whose nuspec could not be
		// read is not something anyone needs to act on.
		var unresolved = listed
			.Where(p => p.ResolutionOutcome is RepositoryResolutionOutcome.LookupFailed)
			.Select(p => p.PackageId)
			.ToList();

		if (unresolved.Count > 0)
		{
			_logger.LogWarning(
				"Could not read the nuspec for {Count} package(s) of '{Owner}': {Packages}. Their repositories are unchanged from the last successful discovery; rediscover to try again.",
				unresolved.Count,
				owner,
				string.Join(", ", unresolved));
		}
	}

	/// <summary>
	/// How many listing checks run at once. nuget.org is a shared resource, and a hundred simultaneous
	/// connections is not a reasonable way to ask it a hundred questions.
	/// </summary>
	public static int MaxConcurrentListingChecks { get; } = 8;

	/// <summary>
	/// Keeps only the packages still listed on NuGet, in the order they arrived.
	/// </summary>
	/// <remarks>
	/// The search API answers <c>owner:</c> with unlisted packages included and offers no field saying
	/// so, which is why this costs a call per package rather than being read off the search result.
	/// Retired packages arrived in the estate and were judged as though somebody still had to act on
	/// them: PanoramicData.OData.V3.Client and V4.Client, unlisted and superseded by
	/// PanoramicData.OData.Client, were two of them.
	///
	/// A check that throws keeps its package. Failing open matters more than the tidiness: an estate
	/// that empties itself because nuget.org was briefly unreachable is far worse than one carrying a
	/// package that has been retired.
	/// </remarks>
	public static async Task<List<T>> KeepListedAsync<T>(
		IReadOnlyList<T> packages,
		Func<T, string> packageId,
		Func<string, CancellationToken, Task<bool>> isListed,
		CancellationToken cancellationToken)
	{
		using var concurrency = new SemaphoreSlim(MaxConcurrentListingChecks);

		var listed = await Task.WhenAll(packages.Select(async package =>
		{
			await concurrency.WaitAsync(cancellationToken).ConfigureAwait(false);

			try
			{
				return await isListed(packageId(package), cancellationToken).ConfigureAwait(false);
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				return true;
			}
			finally
			{
				concurrency.Release();
			}
		})).ConfigureAwait(false);

		// Indexed rather than filtered as the results arrive, so the order the caller gave survives the
		// concurrency.
		return [.. packages.Where((_, index) => listed[index])];
	}

	/// <summary>
	/// Checks whether a package is still listed (not deprecated/de-listed) on NuGet.
	/// </summary>
	public Task<bool> IsPackageListedAsync(string packageId)
		=> IsPackageListedAsync(packageId, CancellationToken.None);

	/// <summary>
	/// Checks whether a package is still listed (not deprecated/de-listed) on NuGet.
	/// </summary>
	public async Task<bool> IsPackageListedAsync(string packageId, CancellationToken cancellationToken)
	{
		try
		{
			var repository = NuGet.Protocol.Core.Types.Repository.Factory.GetCoreV3("https://api.nuget.org/v3/index.json");
			var metadataResource = await repository.GetResourceAsync<PackageMetadataResource>(cancellationToken).ConfigureAwait(false);
			if (metadataResource is null)
			{
				// Cannot verify, so assume still listed to avoid accidental removal.
				return true;
			}

			var metadata = await metadataResource.GetMetadataAsync(
				packageId,
				includePrerelease: false,
				includeUnlisted: false,
				new SourceCacheContext(),
				NullLogger.Instance,
				cancellationToken).ConfigureAwait(false);

			return metadata.Any();
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Failed to check NuGet listing status for {PackageId}", packageId);
			// If we can't verify, assume it's still listed to avoid accidental removal
			return true;
		}
	}
}

/// <summary>
/// Information about a NuGet package discovered from the NuGet API.
/// </summary>
public class NuGetPackageInfo
{
	/// <summary>
	/// The NuGet package identifier.
	/// </summary>
	public required string PackageId { get; init; }

	/// <summary>
	/// The latest stable version.
	/// </summary>
	public required string LatestVersion { get; init; }

	/// <summary>
	/// The organisation this package was discovered under (the NuGet owner searched for).
	/// This is deliberately distinct from <see cref="RepositoryOwner"/>: a vendored or forked
	/// package can be owned by one organisation on NuGet while its repository lives under
	/// another (e.g. discovered under "panoramicdata" but hosted at EPPlusSoftware/EPPlus), so
	/// grouping by repository owner would file it under the wrong organisation.
	/// </summary>
	public required string Organization { get; init; }

	/// <summary>
	/// The GitHub repository URL, canonicalised against GitHub where it could be asked.
	/// </summary>
	public string? RepositoryUrl { get; init; }

	/// <summary>
	/// The repository URL exactly as the package declared it, before canonicalisation. Kept so the
	/// difference between what a package claims and what the repository is called stays visible.
	/// </summary>
	public string? DeclaredRepositoryUrl { get; init; }

	/// <summary>
	/// The GitHub repository owner extracted from the URL (may differ from the configured
	/// organization for vendored/forked packages, e.g. EPPlusSoftware/EPPlus).
	/// </summary>
	public string? RepositoryOwner { get; init; }

	/// <summary>
	/// The repository name extracted from the URL (with any trailing ".git" removed).
	/// </summary>
	public string? RepositoryName { get; init; }

	/// <summary>
	/// What came of resolving <see cref="RepositoryUrl"/>. A package with no repository is only
	/// ungoverned for a stated reason when this says the nuspec was actually read.
	/// </summary>
	public RepositoryResolutionOutcome ResolutionOutcome { get; init; } = RepositoryResolutionOutcome.NotDeclared;

	/// <summary>
	/// Why resolution failed, when <see cref="ResolutionOutcome"/> is
	/// <see cref="RepositoryResolutionOutcome.LookupFailed"/>.
	/// </summary>
	public string? ResolutionError { get; init; }
}
