using Microsoft.Extensions.Options;
using PanoramicData.Blazor;
using PanoramicData.Blazor.Models;
using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

public partial class NavTreeDataProvider : DataProviderBase<NavItem>
{
	/// <summary>
	/// Adds the repository → { packages, category → rule } branch for one organisation.
	/// </summary>
	/// <remarks>
	/// The categories hang off the repository rather than off a package, because a repository is what
	/// the rules evaluate. While a package stood in for its repository, PanoramicData.ECharts — which
	/// publishes four — appeared four times, and the same findings were reported and remediated once
	/// per package.
	/// </remarks>
	private void AddRepositoryNodes(
		List<NavItem> items,
		string organization,
		string reposKey,
		List<RepositoryDashboardRow>? visibleRows)
	{
		if (visibleRows is null)
		{
			return;
		}

		var guardStates = GuardStatesNeedingAttention();

		foreach (var row in visibleRows.OrderBy(r => r.RepositoryFullName, StringComparer.OrdinalIgnoreCase))
		{
			AddRepositoryNode(items, organization, reposKey, row, guardStates);
		}
	}

	private void AddRepositoryNode(
		List<NavItem> items,
		string organization,
		string reposKey,
		RepositoryDashboardRow row,
		Dictionary<string, GuardState> guardStates)
	{
		var repoKey = RepoKey(row.RepositoryFullName);
		var repoLaneKey = RepositoryLaneKey(row.RepositoryFullName);

		AddRepositoryItem(items, organization, reposKey, row, guardStates);
		AddPackagesNode(items, organization, repoKey, row);

		AddWorkNodes(
			items,
			WorkKey(row.RepositoryFullName),
			repoKey,
			repoLaneKey,
			organization,
			row.RepositoryFullName,
			// Rank 0: first, above Packages (1), Issues (2) and the categories (3). Explicit rather
			// than tie-broken, because PDTree falls back to alphabetical order and "Work" loses that
			// race against every other name under a repository.
			sortOrder: 0);

		AddPackageNodes(items, organization, row);
		AddOpenIssueNodes(items, organization, repoKey, row);
		AddAssessmentNodes(items, organization, repoKey, row);
	}

	private void AddRepositoryItem(
		List<NavItem> items,
		string organization,
		string reposKey,
		RepositoryDashboardRow row,
		Dictionary<string, GuardState> guardStates)
	{
		var repoKey = RepoKey(row.RepositoryFullName);
		var repoLaneKey = RepositoryLaneKey(row.RepositoryFullName);
		var assessmentFailed = row.Assessment is null && row.Status == PackageStatus.Error;
		var repoIssues = row.TotalFailures;
		var repoHasErrors = row.TotalCriticals > 0 || row.TotalErrors > 0 || assessmentFailed;
		var repoHasWarnings = row.TotalWarnings > 0;

		items.Add(new NavItem
		{
			Key = repoKey,
			// The owner is already the organisation node above, and repeating it in every child
			// would spend the width the repository names need.
			Text = row.RepositoryName,
			ParentKey = reposKey,
			IconCss = BuildRepositoryIconCss(row),
			View = NavView.RepositoryDetail,
			Organization = organization,
			IsLeaf = false,
			IssueCount = repoIssues,
			HasErrors = repoHasErrors,
			HasWarnings = repoHasWarnings,
			IsWorkingTreeDirty = row.IsWorkingTreeClean == false,
			IsClonedLocally = row.IsClonedLocally,
			IsSyncedWithOrigin = row.IsSyncedWithOrigin,
			// Carried, never folded into the icon or the roll-up above: a repository that does not
			// build is not a repository that fails a rule.
			BuildState = row.LastBuildState,
			RepositoryFullName = row.RepositoryFullName,
			IsExcluded = _runtimeSettings.IsRepositoryExcluded(row.RepositoryFullName),
			// The spec asserts repository nodes already reflect their lane. They never did — in the
			// single-queue design IsBusy was rendered on the organisation node alone — and with no
			// estate-wide roll-up node this spinner is the only place activity on a repository is
			// visible without expanding its Work node. Running, not merely queued: a lane full of
			// pending items is waiting, not working, and spinning for it would make the whole tree
			// spin for the duration of a bulk action.
			IsBusy = IsRepositoryLaneRunning(repoLaneKey),
			GuardStateNeedingAttention = guardStates.TryGetValue(row.RepositoryFullName, out var guardState)
				? guardState
				: null
		});
	}

	/// <summary>
	/// Applies the package-name regex and locally-cloned filters.
	/// </summary>
	private List<RepositoryDashboardRow>? ApplyFilters(List<RepositoryDashboardRow>? rows)
	{
		if (rows is null)
		{
			return null;
		}

		var filtered = rows.AsEnumerable();

		if (FilterRegex is not null)
		{
			// The repository matches on its own name or on any package it publishes, so filtering for a
			// package still finds the repository that holds it.
			filtered = filtered.Where(r =>
				FilterRegex.IsMatch(r.RepositoryFullName)
				|| r.Packages.Any(p => FilterRegex.IsMatch(p.PackageId)));
		}

		if (LocalOnly)
		{
			filtered = filtered.Where(r => r.IsClonedLocally);
		}

		return [.. filtered];
	}

	/// <summary>
	/// Decides whether a cached row belongs to the given organisation. Rows cached before
	/// multi-organisation support carry no organisation and are attributed to the fallback.
	/// </summary>
	private static bool BelongsToOrganization(RepositoryDashboardRow row, string organization, string fallbackOrganization)
		=> string.IsNullOrEmpty(row.Organization)
			? string.Equals(organization, fallbackOrganization, StringComparison.OrdinalIgnoreCase)
			: string.Equals(row.Organization, organization, StringComparison.OrdinalIgnoreCase);

	/// <summary>
	/// Drops any node whose key repeats one already present. PDTree builds an internal dictionary
	/// keyed on the key field and throws on a duplicate, and it swallows that exception — the visible
	/// symptom is an entirely empty tree with a clean console, which is near-impossible to diagnose
	/// from the UI. Losing a node is far preferable, and the loss is logged.
	/// </summary>
	private List<NavItem> DeduplicateKeys(List<NavItem> items)
	{
		var seen = new HashSet<string>(StringComparer.Ordinal);
		var result = new List<NavItem>(items.Count);

		foreach (var item in items)
		{
			if (seen.Add(item.Key))
			{
				result.Add(item);
				continue;
			}

			_logger?.LogWarning(
				"Dropped navigation node with duplicate key '{Key}' (text '{Text}'). The tree would " +
				"otherwise render empty. This indicates a key-namespacing bug.",
				item.Key,
				item.Text);
		}

		return result;
	}

	/// <summary>
	/// Compares two sibling nodes for PDTree's Sort parameter: explicit rank first, then text.
	/// Without this PDTree orders children alphabetically, which would list Critical below Info.
	/// </summary>
	public static int CompareNavItems(NavItem left, NavItem right)
	{
		var byOrder = left.SortOrder.CompareTo(right.SortOrder);
		return byOrder != 0
			? byOrder
			: string.Compare(left.Text, right.Text, StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>
	/// Builds the full icon class for a package node: its RAG health glyph plus the local-clone,
	/// sync-state and dirty-working-tree modifiers.
	/// </summary>
	/// <remarks>
	/// Public and static because the navigation tree's node template also calls it, to resolve a
	/// package's icon from live row state during an assessment. That lets a repository's spinner be
	/// replaced by its result as soon as that result lands, without rebuilding the tree — rebuilding
	/// nodes mid-run is what previously made the tree flicker and the scrollbar jump.
	/// </remarks>
	/// <remarks>
	/// Assessment health and nothing else. Clone state, a dirty tree and drift from origin used to be
	/// folded in here as extra classes, which made one glyph answer three questions at once and left
	/// git state colouring what reads as a health indicator. They are badges on the right of the node
	/// now — see <c>NavItem.IsClonedLocally</c>, <c>IsWorkingTreeDirty</c>, <c>IsSyncedWithOrigin</c>
	/// and <c>BuildState</c> — so this answers only "how does this repository score against the
	/// rules".
	/// </remarks>
	public static string BuildRepositoryIconCss(RepositoryDashboardRow row)
		=> GetPackageHealthIcon(row.HealthStatus);
}
