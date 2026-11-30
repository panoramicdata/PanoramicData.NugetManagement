using System.Globalization;
using Microsoft.Extensions.Options;
using Octokit;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Remediations;

namespace PanoramicData.NugetManagement.Web.Services;

public partial class DashboardService
{
	/// <summary>
	/// Discovers all packages and builds initial dashboard rows.
	/// </summary>
	/// <param name="organization">
	/// When supplied, only this organisation is discovered, so rediscovering one organisation does not
	/// pay the cost of every other. When null, every configured organisation is discovered.
	/// </param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <param name="github">
	/// A client for asking GitHub what each declared repository is really called. When null the names
	/// packages declare are taken at their word, which is what discovery did before.
	/// </param>
	public async Task<List<RepositoryDashboardRow>> DiscoverPackagesAsync(
		string? organization,
		CancellationToken cancellationToken,
		IGitHubClient? github)
	{
		var organizations = organization is null
			? _runtimeSettings.Organizations
			: [organization];

		var packages = await DiscoverOrganizationsAsync(organizations, github, cancellationToken).ConfigureAwait(false);

		// What we publish ourselves is decided here, by NuGet's own owner: search, and read back by
		// PKG-05/06/07: a release of ours gets no grace period against nuget.org. Recorded before the
		// rows are built, because a package belonging to no repository we govern is still ours.
		RecordOwnedPackages(_owned, packages);

		// Whether a repository is ours at all is decided before anything is read from disk on the
		// strength of it: NuGet's owner: search says who owns the package, never who owns the
		// repository behind it. Every organisation under management is consulted, not merely the one
		// being discovered: refreshing one must not decide that another's repositories belong to
		// somebody else.
		// A package repository that has not published yet never appears in nuget.org's results.
		// GitHub's list completes the tree with those, and only those: a repository is added when its
		// project files declare a PackageId, so applications, scripts and demos stay out.
		var published = PublishedRepositories(packages);

		var gitHubRepositories = await ListGitHubRepositoriesAsync(
			organizations,
			github is null ? null : (owner, ct) => ListOrganizationRepositoriesAsync(github, owner, published, _packageIdCache, _logger, ct),
			_logger,
			cancellationToken).ConfigureAwait(false);

		var (rows, ungoverned) = BuildRows(
			packages,
			_cache.GetCachedRows() ?? [],
			_runtimeSettings.Organizations,
			gitHubRepositories);

		_cache.SetUngovernedPackages(ungoverned);

		foreach (var row in rows)
		{
			await ApplyLocalStateAsync(row, cancellationToken).ConfigureAwait(false);
		}

		return rows;
	}

	private async Task<List<NuGetPackageInfo>> DiscoverOrganizationsAsync(
		IEnumerable<string> organizations,
		IGitHubClient? github,
		CancellationToken cancellationToken)
	{
		var packages = new List<NuGetPackageInfo>();

		using var canonicalLoggerFactory = LoggerFactory.Create(b => b.AddConsole());
		var canonicalNames = github is null
			? null
			: new CanonicalRepositoryLookup(
				github,
				canonicalLoggerFactory.CreateLogger<CanonicalRepositoryLookup>());

		// Discover each organisation in turn and concatenate. Sequential rather than parallel: this
		// runs once at start-up, and NuGet's search API is the shared resource being paged through.
		foreach (var owner in organizations)
		{
			var discovered = await _nuget
				.DiscoverOrganizationPackagesAsync(owner, cancellationToken, canonicalNames)
				.ConfigureAwait(false);

			packages.AddRange(discovered);
		}

		return packages;
	}

	private static HashSet<string> PublishedRepositories(List<NuGetPackageInfo> packages)
		=> new(
			packages
				.Where(package => package.RepositoryOwner is not null && package.RepositoryName is not null)
				.Select(package => $"{package.RepositoryOwner}/{package.RepositoryName}"),
			StringComparer.OrdinalIgnoreCase);

	private async Task ApplyLocalStateAsync(RepositoryDashboardRow row, CancellationToken cancellationToken)
	{
		_runtimeSettings.SetAutoExcluded(row.RepositoryFullName, row.AutoExclusionReason);

		// Local paths are keyed on the full owner/name identity, not the bare repository name.
		var isCloned = _localRepo.IsClonedLocally(row.RepositoryFullName);

		row.IsClonedLocally = isCloned;
		row.LocalPath = _localRepo.GetLocalPath(row.RepositoryFullName);
		row.SlnxPath = isCloned ? _localRepo.FindSlnxFile(row.RepositoryFullName) : null;
		row.Status = isCloned ? PackageStatus.NotAssessed : PackageStatus.NotCloned;

		if (!isCloned)
		{
			return;
		}

		row.CurrentBranch = await _localRepo
			.GetCurrentBranchAsync(row.RepositoryFullName, cancellationToken)
			.ConfigureAwait(false);

		row.IsWorkingTreeClean = await _localRepo
			.IsWorkingTreeCleanAsync(row.RepositoryFullName, cancellationToken)
			.ConfigureAwait(false);

		row.HasUnpushedCommits = await _localRepo
			.HasUnpushedCommitsAsync(row.RepositoryFullName, cancellationToken)
			.ConfigureAwait(false);
	}

	/// <summary>
	/// Records every discovered package as one the estate publishes itself.
	/// </summary>
	/// <param name="owned">The catalogue the freshness rules read.</param>
	/// <param name="packages">The packages discovered from NuGet.</param>
	/// <remarks>
	/// Static and free of the network so the one decision it encodes — that a package with no
	/// repository behind it is still ours — can be tested without a dashboard.
	/// </remarks>
	internal static void RecordOwnedPackages(
		NuGetOwnedPackageCatalog owned,
		IReadOnlyList<NuGetPackageInfo> packages)
		=> owned.Record(packages.Select(p => p.PackageId));

	/// <summary>
	/// Turns discovered packages into one row per repository, plus the packages that belong to no
	/// repository we govern.
	/// </summary>
	/// <remarks>
	/// Static and free of the network so the grouping — the part with the interesting edge cases — can
	/// be tested without one.
	/// </remarks>
	/// <param name="packages">The packages discovered from NuGet.</param>
	/// <param name="previousRows">The rows from the last successful discovery, for carry-forward.</param>
	/// <param name="organizations">The organisations under management.</param>
	/// <param name="gitHubRepositories">
	/// What GitHub lists for each organisation that was asked, keyed by organisation. An organisation
	/// present with a null list was asked and could not be read: the unpackaged rows it had before are
	/// carried forward rather than lost. Null, or an organisation absent, means GitHub was not consulted
	/// and today's package-only behaviour applies.
	/// </param>
	internal static (List<RepositoryDashboardRow> Rows, List<UngovernedPackage> Ungoverned) BuildRows(
		IReadOnlyList<NuGetPackageInfo> packages,
		IReadOnlyList<RepositoryDashboardRow> previousRows,
		IReadOnlyList<string> organizations,
		IReadOnlyDictionary<string, IReadOnlyList<GitHubRepositoryInfo>?>? gitHubRepositories)
	{
		// A package whose nuspec we could not read keeps the repository we knew it by. Without this a
		// request going astray removes a repository from governance, which is how eight of them came to
		// be reported as declaring no repository at all.
		var previousByPackageId = IndexPreviousPackages(previousRows);

		var rows = new Dictionary<string, RepositoryDashboardRow>(StringComparer.OrdinalIgnoreCase);
		var ungoverned = new List<UngovernedPackage>();

		foreach (var package in packages)
		{
			AddPackage(rows, ungoverned, package, previousByPackageId, organizations);
		}

		foreach (var row in rows.Values)
		{
			row.Packages.Sort((left, right) =>
				string.Compare(left.PackageId, right.PackageId, StringComparison.OrdinalIgnoreCase));
		}

		AddGitHubRepositories(rows, previousRows, organizations, gitHubRepositories);

		return (
			[.. rows.Values.OrderBy(row => row.RepositoryFullName, StringComparer.OrdinalIgnoreCase)],
			ungoverned);
	}

	private static Dictionary<string, string> IndexPreviousPackages(IReadOnlyList<RepositoryDashboardRow> previousRows)
		=> previousRows
			.SelectMany(row => row.Packages.Select(package => (package.PackageId, row.RepositoryFullName)))
			.GroupBy(pair => pair.PackageId, StringComparer.OrdinalIgnoreCase)
			.ToDictionary(
				group => group.Key,
				group => group.First().RepositoryFullName,
				StringComparer.OrdinalIgnoreCase);

	private static void AddPackage(
		Dictionary<string, RepositoryDashboardRow> rows,
		List<UngovernedPackage> ungoverned,
		NuGetPackageInfo package,
		Dictionary<string, string> previousByPackageId,
		IReadOnlyList<string> organizations)
	{
		var identity = IdentifyRepository(package, previousByPackageId);

		var reason = identity is null
			? ReasonForNoRepository(package)
			: GovernanceScope.ReasonNotGoverned(identity, organizations);

		if (reason is not null)
		{
			ungoverned.Add(new UngovernedPackage
			{
				PackageId = package.PackageId,
				Organization = package.Organization,
				DeclaredRepository = identity,
				Reason = reason
			});

			return;
		}

		if (!rows.TryGetValue(identity!, out var row))
		{
			row = new RepositoryDashboardRow
			{
				RepositoryFullName = identity!,
				Organization = package.Organization,
				RepositoryUrl = package.RepositoryUrl ?? $"https://github.com/{identity}"
			};

			rows[identity!] = row;
		}

		row.Packages.Add(new PublishedPackage
		{
			PackageId = package.PackageId,
			LatestVersion = package.LatestVersion
		});
	}
}
