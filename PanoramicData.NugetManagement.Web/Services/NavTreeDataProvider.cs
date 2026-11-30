using Microsoft.Extensions.Options;
using PanoramicData.Blazor.Models;
using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>
/// Provides <see cref="NavItem"/> data for the PDTree sidebar navigation.
/// Builds the tree from the dashboard cache down to individual rule issues.
/// </summary>
public partial class NavTreeDataProvider : DataProviderBase<NavItem>
{
	private readonly DashboardCacheService _cache;
	private readonly RegressionGuardService? _regressionGuard;
	private readonly WorkLaneService? _workLanes;
	private readonly RuntimeSettingsService _runtimeSettings;
	private readonly string _configuredOrganizationName;
	private readonly ILogger<NavTreeDataProvider>? _logger;

	/// <summary>
	/// Initialises a new instance of the <see cref="NavTreeDataProvider"/> class.
	/// </summary>
	public NavTreeDataProvider(
		DashboardCacheService cache,
		RuntimeSettingsService runtimeSettings,
		IOptions<AppSettings> settings,
		RegressionGuardService? regressionGuard)
		: this(cache, runtimeSettings, settings, regressionGuard, null, null)
	{
	}

	/// <summary>
	/// Initialises a new instance of the <see cref="NavTreeDataProvider"/> class.
	/// </summary>
	public NavTreeDataProvider(
		DashboardCacheService cache,
		RuntimeSettingsService runtimeSettings,
		IOptions<AppSettings> settings,
		RegressionGuardService? regressionGuard,
		WorkLaneService? workLanes)
		: this(cache, runtimeSettings, settings, regressionGuard, workLanes, null)
	{
	}

	/// <summary>
	/// Initialises a new instance of the <see cref="NavTreeDataProvider"/> class.
	/// </summary>
	public NavTreeDataProvider(
		DashboardCacheService cache,
		RuntimeSettingsService runtimeSettings,
		IOptions<AppSettings> settings,
		RegressionGuardService? regressionGuard,
		WorkLaneService? workLanes,
		ILogger<NavTreeDataProvider>? logger)
	{
		_cache = cache;
		_regressionGuard = regressionGuard;
		_workLanes = workLanes;
		_runtimeSettings = runtimeSettings;
		_configuredOrganizationName = settings.Value.NuGetOrganization;
		_logger = logger;
	}

	/// <inheritdoc />
	public override Task<DataResponse<NavItem>> GetDataAsync(DataRequest<NavItem> request, CancellationToken cancellationToken)
	{
		var items = BuildNavItems();
		return Task.FromResult(new DataResponse<NavItem>(items, items.Count));
	}

	/// <summary>
	/// Builds the full list of navigation items from the current cache state.
	/// Tree structure: Organisations → organisation → { Repositories → repository →
	/// { Packages → package, category → rule }, Issues → category → rule, Not governed → package }.
	/// </summary>
	public List<NavItem> BuildNavItems()
	{
		var rows = _cache.GetCachedRows();
		var organizations = _runtimeSettings.Organizations;

		// Rows cached before multi-organisation support carry no organisation, so attribute them to
		// the first configured organisation rather than letting them vanish from the tree until the
		// next refresh.
		var fallbackOrganization = organizations.Count > 0 ? organizations[0] : _configuredOrganizationName;

		// The organisations are built first because the Organisations node is coloured by the worst of
		// them, and NavItem is immutable once created.
		var orgItems = new List<NavItem>();
		var orgStatuses = new List<PackageHealthStatus>();

		for (var orgIndex = 0; orgIndex < organizations.Count; orgIndex++)
		{
			var orgStatus = AddOrganizationNodes(orgItems, organizations[orgIndex], orgIndex, rows, fallbackOrganization);

			if (orgStatus is not null)
			{
				orgStatuses.Add(orgStatus.Value);
			}
		}

		var estateStatus = NavHealthRollup.Worst(orgStatuses);

		var items = new List<NavItem>
		{
			// Selecting Organisations shows the estate overview: it is the one node whose scope is every
			// organisation, so the aggregate figures belong to it rather than to a separate node.
			new()
			{
				Key = OrganisationsKey,
				Text = "Organisations",
				IconCss = NavHealthRollup.Icon("fas fa-sitemap", estateStatus),
				View = NavView.Dashboard,
				IsLeaf = false,
				HealthStatus = estateStatus
			}
		};

		items.AddRange(orgItems);

		return DeduplicateKeys(items);
	}

	/// <summary>
	/// Adds one organisation's whole subtree: the organisation node, its Repositories branch (with
	/// packages, categories and failing rules) and its Issues branch. Returns the organisation's rolled-up
	/// health so the Organisations node above can take the worst of them, or null when the organisation
	/// was filtered out entirely.
	/// </summary>
	private PackageHealthStatus? AddOrganizationNodes(
		List<NavItem> items,
		string organization,
		int orgIndex,
		List<RepositoryDashboardRow>? rows,
		string fallbackOrganization)
	{
		var orgKey = OrgKey(organization);
		var reposKey = ReposKey(organization);
		var issuesKey = IssuesKey(organization);

		var orgRows = rows?
			.Where(r => BelongsToOrganization(r, organization, fallbackOrganization))
			.ToList();

		// Packages whose repository is not ours are held apart from the estate entirely: they are not
		// assessed, so they have no health to roll up and no rules to answer for. They are accounted
		// for in their own branch rather than dropped, so a package cannot leave the tree unexplained.
		var ungovernedPackages = UngovernedPackagesFor(organization, fallbackOrganization);
		var visibleRows = ApplyFilters(orgRows?.Where(r => r.IsGoverned).ToList());

		// While a filter is active, an organisation with nothing matching is omitted entirely rather
		// than left as an empty branch to open and find nothing in. Only while filtering: an
		// organisation with genuinely no packages must stay visible when unfiltered, or there would be
		// no way to reach its settings — including the button that removes it.
		if (IsEmptyUnderFilter(visibleRows))
		{
			return null;
		}

		// Excluding a repository is a decision that it does not count, so it takes no part in any
		// figure or colour above it. It stays in visibleRows, and so stays in the tree dimmed, because
		// a repository that vanished when excluded could never be brought back. Note that IsGoverned
		// answers a different question — whether the nuspec names one of our organisations — and says
		// nothing about what we chose to exclude.
		var countedRows = visibleRows?
			.Where(r => !_runtimeSettings.IsRepositoryExcluded(r.RepositoryFullName))
			.ToList();

		var reposStatus = NavHealthRollup.ForRepositories(countedRows);

		// The Issues branch is built before the organisation node it hangs off, because that node is
		// coloured by the worst of the two branches and NavItem is immutable once created.
		var issuesItems = new List<NavItem>();
		var issuesStatus = NavTreeIssueBranch.AddIssueHierarchy(issuesItems, organization, issuesKey, orgKey, countedRows);

		var orgStatus = NavHealthRollup.Worst(reposStatus, issuesStatus);

		items.Add(OrganisationNode(organization, orgIndex, orgStatus, countedRows));

		items.Add(RepositoriesNode(organization, reposStatus));

		items.AddRange(issuesItems);

		AddWorkNodes(
			items,
			OrgWorkKey(organization),
			orgKey,
			$"org:{organization.ToLowerInvariant()}",
			organization,
			repositoryFullName: null,
			// Rank 2, after Repositories (0) and Issues (1) and before Not governed (3). Explicit
			// rather than tie-broken: today "Issues" happens to sort before "Work" alphabetically,
			// but that is luck, not a rule, and the same trap that buried the repo-level node.
			sortOrder: 2);

		AddRepositoryNodes(items, organization, reposKey, visibleRows);
		AddNotGovernedNodes(items, organization, orgKey, ungovernedPackages);

		AddLoadingPlaceholder(items, organization, reposKey, visibleRows);

		return orgStatus;
	}

	private bool IsEmptyUnderFilter(List<RepositoryDashboardRow>? visibleRows)
		=> (FilterRegex is not null || LocalOnly) && (visibleRows is null || visibleRows.Count == 0);

	private void AddLoadingPlaceholder(List<NavItem> items, string organization, string reposKey, List<RepositoryDashboardRow>? visibleRows)
	{
		// While loading, show a placeholder under Repositories if no repos are available yet.
		if (IsLoading && (visibleRows is null || visibleRows.Count == 0))
		{
			items.Add(LoadingNode(organization, reposKey));
		}
	}

	private NavItem OrganisationNode(
		string organization,
		int orgIndex,
		PackageHealthStatus orgStatus,
		List<RepositoryDashboardRow>? countedRows)
	{
		var totalIssues = countedRows?.Sum(r => r.TotalFailures) ?? 0;
		var hasAnyErrors = countedRows?.Any(r => r.TotalCriticals > 0 || r.TotalErrors > 0) == true;
		var hasAnyWarnings = countedRows?.Any(r => r.TotalWarnings > 0) == true;

		return new NavItem
		{
			Key = OrgKey(organization),
			Text = organization,
			ParentKey = OrganisationsKey,
			IconCss = NavHealthRollup.Icon("fas fa-people-group", orgStatus),
			View = NavView.Organisation,
			Organization = organization,
			IsLeaf = false,
			SortOrder = orgIndex,
			IssueCount = totalIssues,
			HasErrors = hasAnyErrors,
			HasWarnings = hasAnyWarnings,
			HealthStatus = orgStatus,
			IsBusy = IsLoading
		};
	}

	private static NavItem RepositoriesNode(string organization, PackageHealthStatus reposStatus)
		=> new()
		{
			Key = ReposKey(organization),
			Text = "Repositories",
			ParentKey = OrgKey(organization),
			IconCss = NavHealthRollup.Icon("fas fa-cubes", reposStatus),
			View = NavView.Repositories,
			Organization = organization,
			IsLeaf = false,
			SortOrder = 0,
			HealthStatus = reposStatus
		};

	private static NavItem LoadingNode(string organization, string reposKey)
		=> new()
		{
			Key = $"repos-loading:{organization}",
			Text = "Loading repositories...",
			ParentKey = reposKey,
			IconCss = "fas fa-spinner fa-spin",
			View = NavView.None,
			Organization = organization,
			IsLeaf = true
		};

	/// <summary>
	/// The repositories whose build-guard state the user should look at, keyed by repository full
	/// name. Verified, Queued and Building are absent: they are the states that need nobody.
	/// </summary>
	private Dictionary<string, GuardState> GuardStatesNeedingAttention()
		=> _regressionGuard is null
			? []
			: _regressionGuard.Statuses
				// Only a revert earns a mark on the tree. Everything else the guard does is an event —
				// queued, building, verified, a build that was already failing — and events belong in
				// the console, which narrates them as they happen. A revert is different in kind: it
				// means work the user did has been taken away, and that must still be visible once the
				// console has scrolled.
				.Where(status => status.State is GuardState.RegressionReverted or GuardState.RegressionDetected)
				.GroupBy(status => status.RepositoryFullName, StringComparer.OrdinalIgnoreCase)
				.ToDictionary(
					group => group.Key,
					group => group.OrderByDescending(status => status.UpdatedUtc).First().State,
					StringComparer.OrdinalIgnoreCase);
}
