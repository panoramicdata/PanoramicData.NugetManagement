using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NuGet.Common;
using NuGet.Protocol;
using NuGet.Protocol.Core.Types;
using NuGet.Versioning;

namespace PanoramicData.NugetManagement.Services;

/// <summary>
/// The semantic update level between a current and latest NuGet package version.
/// </summary>
public enum PackageUpdateLevel
{
	/// <summary>
	/// No update is available.
	/// </summary>
	None,

	/// <summary>
	/// Only the build/patch portion changes.
	/// </summary>
	Build,

	/// <summary>
	/// The minor version changes.
	/// </summary>
	Minor,

	/// <summary>
	/// The major version changes.
	/// </summary>
	Major
}

/// <summary>
/// Describes the latest available version for a package relative to its current version.
/// </summary>
/// <param name="PackageId">The package identifier.</param>
/// <param name="CurrentVersion">The current declared version.</param>
/// <param name="LatestVersion">The latest stable version available from NuGet.</param>
/// <param name="UpdateLevel">The semantic update level.</param>
public sealed record PackageVersionStatus(
	string PackageId,
	string CurrentVersion,
	string LatestVersion,
	PackageUpdateLevel UpdateLevel);

/// <summary>
/// Queries the NuGet API to determine the latest stable version of a package.
/// </summary>
public class NuGetVersionChecker
{
	private readonly ILogger<NuGetVersionChecker> _logger;
	private readonly SourceRepository _sourceRepository;

	/// <summary>
	/// Initializes a new instance of the <see cref="NuGetVersionChecker"/> class.
	/// </summary>
	public NuGetVersionChecker()
		: this(Microsoft.Extensions.Logging.Abstractions.NullLogger<NuGetVersionChecker>.Instance)
	{
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="NuGetVersionChecker"/> class.
	/// </summary>
	/// <param name="logger">The logger.</param>
	public NuGetVersionChecker(ILogger<NuGetVersionChecker> logger)
	{
		_logger = logger;
		_sourceRepository = NuGet.Protocol.Core.Types.Repository.Factory.GetCoreV3("https://api.nuget.org/v3/index.json");
	}

	/// <summary>
	/// Gets the latest stable version of a NuGet package.
	/// </summary>
	/// <param name="packageId">The NuGet package ID.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>The latest stable version string, or null if not found.</returns>
	[Obsolete("Use GetLatestStableWithPublishedAsync instead. Governance measures freshness from a "
		+ "release's publication date, so a version without one cannot be judged; this overload "
		+ "drops it. Nothing in this repository calls it any more.")]
	public async Task<string?> GetLatestStableVersionAsync(string packageId, CancellationToken cancellationToken)
	{
		try
		{
			// Nullable as of NuGet.Protocol 7.9.0: the source may not offer the resource at all.
			var metadataResource = await _sourceRepository.GetResourceAsync<PackageMetadataResource>(cancellationToken).ConfigureAwait(false);
			if (metadataResource is null)
			{
				_logger.LogWarning("NuGet source does not provide package metadata; cannot check {PackageId}", packageId);
				return null;
			}

			var metadata = await metadataResource.GetMetadataAsync(
				packageId,
				includePrerelease: false,
				includeUnlisted: false,
				new SourceCacheContext(),
				NuGet.Common.NullLogger.Instance,
				cancellationToken).ConfigureAwait(false);

			var latest = metadata
				.OrderByDescending(m => m.Identity.Version)
				.FirstOrDefault();

			return latest?.Identity.Version.ToNormalizedString();
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Failed to query NuGet for package {PackageId}", packageId);
			return null;
		}
	}

	/// <summary>
	/// Gets the latest stable version of a package together with the date it was published.
	/// </summary>
	/// <remarks>
	/// The published date is what the freshness grace period is measured from, so that "you are 89
	/// days behind a release" is a fact about the release rather than about when this tool first
	/// happened to look. That keeps the verdict identical on every machine, and unaffected by a
	/// wiped or freshly cloned cache.
	/// </remarks>
	/// <param name="packageId">The NuGet package ID.</param>
	/// <returns>The version and its publication date, or null when neither can be read.</returns>
	public Task<(string Version, DateTimeOffset Published)?> GetLatestStableWithPublishedAsync(string packageId)
		=> GetLatestStableWithPublishedAsync(packageId, CancellationToken.None);

	/// <summary>
	/// Gets the latest stable version of a package together with the date it was published.
	/// </summary>
	/// <param name="packageId">The NuGet package ID.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>The version and its publication date, or null when neither can be read.</returns>
	public async Task<(string Version, DateTimeOffset Published)?> GetLatestStableWithPublishedAsync(
		string packageId,
		CancellationToken cancellationToken)
	{
		try
		{
			var metadataResource = await _sourceRepository
				.GetResourceAsync<PackageMetadataResource>(cancellationToken)
				.ConfigureAwait(false);

			if (metadataResource is null)
			{
				_logger.LogWarning("NuGet source does not provide package metadata; cannot check {PackageId}", packageId);
				return null;
			}

			var metadata = await metadataResource.GetMetadataAsync(
				packageId,
				includePrerelease: false,
				includeUnlisted: false,
				new SourceCacheContext(),
				NuGet.Common.NullLogger.Instance,
				cancellationToken).ConfigureAwait(false);

			var latest = metadata
				.OrderByDescending(m => m.Identity.Version)
				.FirstOrDefault();

			// A package with no published date cannot be graced, so it is treated as unknown rather
			// than defaulted to "published today" (which would grant a fresh grace period forever) or
			// to the epoch (which would fail every repository immediately).
			return latest?.Published is { } published
				? (latest.Identity.Version.ToNormalizedString(), published)
				: null;
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Failed to query NuGet for package {PackageId}", packageId);
			return null;
		}
	}

	/// <summary>
	/// Checks whether the specified version string matches the latest stable version.
	/// </summary>
	/// <param name="packageId">The NuGet package ID.</param>
	/// <param name="currentVersion">The current version string.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>A tuple of (IsLatest, LatestVersion).</returns>
	[Obsolete("Use GetLatestStableWithPublishedAsync instead. This method returns IsLatest = true "
		+ "when it cannot reach nuget.org — it guesses a pass out of a lookup failure, which is "
		+ "exactly what the version-floor design forbids: an unknown upstream must be reported as "
		+ "unknown, never assumed compliant. Nothing in this repository calls it any more.")]
	public async Task<(bool IsLatest, string? LatestVersion)> IsLatestVersionAsync(
		string packageId,
		string currentVersion,
		CancellationToken cancellationToken)
	{
		var latestVersion = await GetLatestStableVersionAsync(packageId, cancellationToken).ConfigureAwait(false);
		if (latestVersion is null)
		{
			return (true, null); // Assume latest if we can't check
		}

		return (string.Equals(currentVersion, latestVersion, StringComparison.OrdinalIgnoreCase), latestVersion);
	}

	/// <summary>
	/// Gets the latest stable version and semantic update level for a package.
	/// </summary>
	/// <param name="packageId">The NuGet package ID.</param>
	/// <param name="currentVersion">The current declared version.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>The version status, or null if the package cannot be evaluated.</returns>
	[Obsolete("Use GetLatestStableWithPublishedAsync instead, with NuGetVersionCache and "
		+ "NuGetFloorCatalog for the verdict. This resolves \"latest\" live per package, which is "
		+ "the per-reference round trip the version-floor design removed. Nothing in this repository "
		+ "calls it any more.")]
	public async Task<PackageVersionStatus?> GetVersionStatusAsync(
		string packageId,
		string currentVersion,
		CancellationToken cancellationToken)
	{
		if (!NuGetVersion.TryParse(currentVersion, out var current))
		{
			_logger.LogDebug("Skipping package {PackageId} because version '{Version}' could not be parsed.", packageId, currentVersion);
			return null;
		}

		var latestVersion = await GetLatestStableVersionAsync(packageId, cancellationToken).ConfigureAwait(false);
		if (latestVersion is null || !NuGetVersion.TryParse(latestVersion, out var latest) || latest <= current)
		{
			return null;
		}

		return new PackageVersionStatus(
			packageId,
			currentVersion,
			latestVersion,
			ClassifyUpdateLevel(current, latest));
	}

	internal static PackageUpdateLevel ClassifyUpdateLevel(NuGetVersion current, NuGetVersion latest)
	{
		if (latest <= current)
		{
			return PackageUpdateLevel.None;
		}

		if (latest.Major != current.Major)
		{
			return PackageUpdateLevel.Major;
		}

		if (latest.Minor != current.Minor)
		{
			return PackageUpdateLevel.Minor;
		}

		return PackageUpdateLevel.Build;
	}
}
