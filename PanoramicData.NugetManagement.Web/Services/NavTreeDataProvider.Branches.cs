using PanoramicData.Blazor;
using PanoramicData.Blazor.Models;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

public partial class NavTreeDataProvider
{
	/// <summary>
	/// Adds the Issues branch for one organisation: category → rule, the "dimensional flip" of the
	/// Repositories branch. It deliberately stops at rule level — a rule can affect every repository
	/// in the organisation, so listing repositories here would add thousands of sidebar nodes. The
	/// affected repositories and the bulk actions belong in the centre panel, which has room for
	/// per-repository checkboxes.
	/// </summary>
	/// <returns>
	/// The rolled-up health of the branch: the worst severity across its categories, so that the
	/// colour always has a visible cause beneath it. Grey only while nothing has been assessed at all,
	/// when the branch has no children either.
	/// </returns>
	private static PackageHealthStatus AddIssueHierarchy(
		List<NavItem> items,
		string organization,
		string issuesKey,
		string orgKey,
		List<RepositoryDashboardRow>? visibleRows)
	{
		// One entry per repository, which is what the rules were evaluated against. While a package
		// stood in for its repository, a repository publishing four of them counted as four affected
		// repositories against every rule it failed.
		// Augmented with the open Dependabot pull requests, exactly as DashboardService does when it
		// builds the same view for the centre panel: the tree's counts and the panel's contents have to
		// be the same answer, or one of them is lying.
		var assessed = visibleRows?
			.Where(r => r.Assessment is not null)
			.Select(r => new AssessedPackage(
				r.RepositoryFullName,
				DependabotIssueSynthesizer.Augment(r),
				r.RepositoryFullName))
			.ToList();

		// Once anything has been assessed the branch lists the whole catalogue, not just today's
		// failures: a rule nothing fails is still a rule the estate is held to, and it shows green.
		// Nothing assessed means no catalogue at all — see AddCleanCatalogue.
		var showsCatalogue = assessed is { Count: > 0 };
		var categories = showsCatalogue ? IssueCentricViewBuilder.Build(assessed!).Categories : [];

		var issuesStatus = NavHealthRollup.ForIssues(visibleRows, categories.Select(c => c.Severity));

		items.Add(new NavItem
		{
			Key = issuesKey,
			Text = "Issues",
			ParentKey = orgKey,
			IconCss = NavHealthRollup.Icon("fas fa-layer-group", issuesStatus),
			View = NavView.Issues,
			Organization = organization,
			IsLeaf = categories.Count == 0 && !showsCatalogue,
			SortOrder = 1,
			IssueCount = categories.Sum(c => c.IssueClasses.Sum(i => i.AffectedRepositoryCount)),
			HealthStatus = issuesStatus
		});

		for (var categoryIndex = 0; categoryIndex < categories.Count; categoryIndex++)
		{
			AddFailingCategory(items, organization, issuesKey, categories[categoryIndex], categoryIndex);
		}

		if (showsCatalogue)
		{
			AddCleanCatalogue(items, organization, issuesKey, categories);
		}

		return issuesStatus;
	}

	private static void AddFailingCategory(
		List<NavItem> items,
		string organization,
		string issuesKey,
		IssueCategoryGroup category,
		int categoryIndex)
	{
		var categoryKey = $"icat:{organization}:{category.Category}";

		items.Add(new NavItem
		{
			Key = categoryKey,
			Text = category.Category.ToString(),
			ParentKey = issuesKey,
			IconCss = GetIssueSeverityIcon(category.Severity),
			View = NavView.IssueCategoryDetail,
			Organization = organization,
			Category = category.Category,
			IsLeaf = category.IssueClasses.Count == 0,
			SortOrder = categoryIndex,
			IssueCount = category.IssueClasses.Count,
			AffectedRepoCount = category.AffectedRepositoryCount,
			HasErrors = category.Severity is AssessmentSeverity.Critical or AssessmentSeverity.Error,
			HasWarnings = category.Severity == AssessmentSeverity.Warning
		});

		for (var ruleIndex = 0; ruleIndex < category.IssueClasses.Count; ruleIndex++)
		{
			var issueClass = category.IssueClasses[ruleIndex];

			items.Add(new NavItem
			{
				Key = $"irule:{organization}:{category.Category}:{issueClass.RuleId}",
				Text = $"{issueClass.RuleId} {issueClass.RuleName}",
				ParentKey = categoryKey,
				IconCss = GetRuleIcon(issueClass.Severity),
				View = NavView.IssueRuleDetail,
				Organization = organization,
				Category = category.Category,
				RuleId = issueClass.RuleId,
				IsLeaf = true,
				SortOrder = ruleIndex,
				IssueCount = issueClass.AffectedRepositoryCount,
				AffectedRepoCount = issueClass.AffectedRepositoryCount,
				HasErrors = issueClass.Severity is AssessmentSeverity.Critical or AssessmentSeverity.Error,
				HasWarnings = issueClass.Severity == AssessmentSeverity.Warning
			});
		}
	}

	/// <summary>
	/// Adds the rest of the rule catalogue to the Issues branch: every category that owns a rule, and
	/// every rule, that no failure already put there. These are the green ones — nothing fails them.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Only called once something has been assessed. Painting the catalogue green over an organisation
	/// nobody has assessed would claim a clean bill of health that was never checked — the same
	/// distinction the repository's own Issues node makes between an empty inbox and an unread one.
	/// </para>
	/// <para>
	/// Failing entries keep the positions they were given above, and these sort after them, so what
	/// needs attention stays at the top of each list. A rule is matched by id alone: a synthesised
	/// Dependabot result carries a rule id the registry never had, and belongs in the branch on its
	/// own terms rather than being paired with a catalogue entry.
	/// </para>
	/// </remarks>
	private static void AddCleanCatalogue(
		List<NavItem> items,
		string organization,
		string issuesKey,
		IReadOnlyList<IssueCategoryGroup> failing)
	{
		var failingRuleIds = failing
			.SelectMany(category => category.IssueClasses.Select(issueClass => issueClass.RuleId))
			.ToHashSet(StringComparer.OrdinalIgnoreCase);

		var categoryOrder = failing.Count;

		var catalogue = RuleRegistry.Rules
			.GroupBy(rule => rule.Category)
			.OrderBy(group => group.Key.ToString(), StringComparer.OrdinalIgnoreCase);

		foreach (var group in catalogue)
		{
			var categoryKey = $"icat:{organization}:{group.Key}";
			var alreadyListed = failing.FirstOrDefault(category => category.Category == group.Key);

			if (alreadyListed is null)
			{
				items.Add(CleanCategoryNode(organization, issuesKey, categoryKey, group.Key, categoryOrder++));
			}

			// Clean rules follow whatever failing ones the category already contributed.
			var ruleOrder = alreadyListed?.IssueClasses.Count ?? 0;

			foreach (var rule in group.OrderBy(rule => rule.RuleId, StringComparer.OrdinalIgnoreCase).Where(rule => !failingRuleIds.Contains(rule.RuleId)))
			{
				items.Add(CleanRuleNode(organization, categoryKey, group.Key, rule, ruleOrder++));
			}
		}
	}

	private static NavItem CleanCategoryNode(string organization, string issuesKey, string categoryKey, AssessmentCategory category, int sortOrder)
		=> new()
		{
			Key = categoryKey,
			Text = category.ToString(),
			ParentKey = issuesKey,
			IconCss = "fas fa-layer-group text-success",
			View = NavView.IssueCategoryDetail,
			Organization = organization,
			Category = category,
			IsLeaf = false,
			SortOrder = sortOrder,
			IssueCount = 0,
			AffectedRepoCount = 0
		};

	private static NavItem CleanRuleNode(string organization, string categoryKey, AssessmentCategory category, IRule rule, int sortOrder)
		=> new()
		{
			Key = $"irule:{organization}:{category}:{rule.RuleId}",
			Text = $"{rule.RuleId} {rule.RuleName}",
			ParentKey = categoryKey,
			IconCss = "fas fa-check-circle text-success",
			View = NavView.IssueRuleDetail,
			Organization = organization,
			Category = category,
			RuleId = rule.RuleId,
			IsLeaf = true,
			SortOrder = sortOrder,
			IssueCount = 0,
			AffectedRepoCount = 0
		};

	/// <summary>
	/// Adds the branch accounting for packages whose declared repository is not ours to govern.
	/// </summary>
	/// <remarks>
	/// Absent when there is nothing to report, so the tree gains a node only where there is something
	/// to do about it. The children are leaves and carry no view: there is nothing to act on, and the
	/// reason on each names the repository declared, which is the nuspec that needs correcting.
	/// </remarks>
	private static void AddNotGovernedNodes(
		List<NavItem> items,
		string organization,
		string orgKey,
		IReadOnlyList<UngovernedPackage> packages)
	{
		if (packages.Count == 0)
		{
			return;
		}

		var notGovernedKey = NotGovernedKey(organization);

		items.Add(new NavItem
		{
			Key = notGovernedKey,
			Text = $"Not governed ({packages.Count})",
			ParentKey = orgKey,
			IconCss = "fas fa-circle-question",
			View = NavView.None,
			Organization = organization,
			IsLeaf = false,
			// Rank 3, after Repositories (0), Issues (1) and the org-level Work node (2).
			SortOrder = 3
		});

		foreach (var package in packages.OrderBy(p => p.PackageId, StringComparer.OrdinalIgnoreCase))
		{
			items.Add(new NavItem
			{
				Key = $"notgoverned:{organization}:{package.PackageId}",
				Text = $"{package.PackageId} — {package.Reason}",
				ParentKey = notGovernedKey,
				IconCss = "fas fa-circle-question",
				View = NavView.None,
				Organization = organization,
				PackageId = package.PackageId,
				IsLeaf = true
			});
		}
	}

	/// <summary>
	/// The packages of one organisation that belong to no repository we govern, honouring the name
	/// filter. They have no repository, so they are held beside the rows rather than among them.
	/// </summary>
	private List<UngovernedPackage> UngovernedPackagesFor(string organization, string fallbackOrganization)
	{
		var packages = _cache.GetUngovernedPackages()
			.Where(package => string.IsNullOrEmpty(package.Organization)
				? string.Equals(organization, fallbackOrganization, StringComparison.OrdinalIgnoreCase)
				: string.Equals(package.Organization, organization, StringComparison.OrdinalIgnoreCase));

		if (FilterRegex is not null)
		{
			packages = packages.Where(package => FilterRegex.IsMatch(package.PackageId));
		}

		return [.. packages];
	}

	/// <summary>
	/// The health a package's version-versus-tag comparison deserves.
	/// </summary>
	/// <remarks>
	/// Three states, because <see cref="PublishedPackage.MatchesTag"/> has three: in step is green,
	/// disagreeing is amber, and a missing version or tag is genuinely unknown and stays grey. Folding
	/// the first and the last together — which is what a plain "is it out of step?" boolean does — is
	/// what made a package sitting exactly at the tag look unassessed.
	/// </remarks>
	private static PackageHealthStatus PackageTagStatus(bool? matchesTag) => matchesTag switch
	{
		true => PackageHealthStatus.Success,
		false => PackageHealthStatus.Warning,
		_ => PackageHealthStatus.Unknown
	};

	private static void AddPackagesNode(List<NavItem> items, string organization, string repoKey, RepositoryDashboardRow row)
	{
		var packagesKey = PackagesKey(row.RepositoryFullName);

		// The branch takes the worst of its packages rather than a fixed grey. It was hardcoded to
		// text-muted, so it read as "something here is unknown" on every repository, including ones
		// where every package was known to be exactly at the tag.
		var packagesStatus = NavHealthRollup.Worst(
			row.Packages.Select(package => PackageTagStatus(package.MatchesTag(row.LatestTag))));

		items.Add(new NavItem
		{
			Key = packagesKey,
			Text = $"Packages ({row.Packages.Count})",
			ParentKey = repoKey,
			IconCss = NavHealthRollup.Icon("fas fa-box", packagesStatus),
			HealthStatus = packagesStatus,
			View = NavView.None,
			Organization = organization,
			RepositoryFullName = row.RepositoryFullName,
			IsLeaf = row.Packages.Count == 0,
			// Ahead of the categories, so the shape reads the same on every repository.
			SortOrder = 1
		});
	}

	private static void AddPackageNodes(List<NavItem> items, string organization, RepositoryDashboardRow row)
	{
		var packagesKey = PackagesKey(row.RepositoryFullName);

		foreach (var package in row.Packages.OrderBy(p => p.PackageId, StringComparer.OrdinalIgnoreCase))
		{
			var packageStatus = PackageTagStatus(package.MatchesTag(row.LatestTag));

			items.Add(new NavItem
			{
				Key = PackageKey(row.RepositoryFullName, package.PackageId),
				Text = package.LatestVersion is null
					? package.PackageId
					: $"{package.PackageId}  {package.LatestVersion}",
				ParentKey = packagesKey,
				IconCss = NavHealthRollup.Icon("fas fa-cube", packageStatus),
				HealthStatus = packageStatus,
				View = NavView.PackageDetail,
				Organization = organization,
				RepositoryFullName = row.RepositoryFullName,
				PackageId = package.PackageId,
				IsLeaf = true
			});
		}
	}

	private static void AddOpenIssueNodes(List<NavItem> items, string organization, string repoKey, RepositoryDashboardRow row)
	{
		// Open issues and pull requests. One branch for both kinds, because GitHub's own model
		// treats a pull request as an issue and because the reader wants the thing that has gone
		// unanswered longest, whichever kind it happens to be. The leaf glyph says which.
		var repoIssuesKey = RepoIssuesKey(row.RepositoryFullName);
		var nowUtc = DateTimeOffset.UtcNow;

		// An empty inbox means one of two things: genuinely nothing open, or nothing read. Only
		// OpenIssuesKnown tells them apart. Having asked the assessment instead was wrong twice
		// over — a locally-assessed repository never fetches an inbox at all unless a client was
		// to hand, and a fetch that failed and was swallowed also leaves an assessed row with an
		// empty list. Both drew a green "Issues (0)" over an inbox nobody had read.
		var issueStatus = row.OpenIssues.Count > 0
			? NavHealthRollup.Worst(row.OpenIssues.Select(issue => NavHealthRollup.FromSeverity(issue.SeverityAt(nowUtc))))
			: row.OpenIssuesKnown
				? PackageHealthStatus.Success
				: PackageHealthStatus.Unknown;

		items.Add(new NavItem
		{
			Key = repoIssuesKey,
			// The count is every open item, healthy ones included: it answers "what is in this
			// inbox". The repository's IssueCount, which counts only the unanswered, is a
			// different question and deliberately a different number.
			Text = $"Issues ({row.OpenIssues.Count})",
			ParentKey = repoKey,
			IconCss = NavHealthRollup.Icon("fas fa-comments", issueStatus),
			HealthStatus = issueStatus,
			// Its own view, not None: this is where a Dependabot backlog is read, so it has to be
			// where triage is started from. With None the node selected cleanly and rendered the
			// getting-started placeholder, so the action had nowhere to live.
			View = NavView.RepositoryIssuesDetail,
			Organization = organization,
			RepositoryFullName = row.RepositoryFullName,
			IsLeaf = row.OpenIssues.Count == 0,
			// Rank 2, between Packages (1) and the categories (3).
			SortOrder = 2
		});

		foreach (var issue in row.OpenIssues)
		{
			var severity = issue.SeverityAt(nowUtc);
			var severityRank = severity switch
			{
				AssessmentSeverity.Critical => 0,
				AssessmentSeverity.Error => 1,
				_ => 2
			};

			items.Add(new NavItem
			{
				Key = RepoIssueKey(row.RepositoryFullName, issue.Number),
				Text = $"#{issue.Number} {issue.Title}",
				ParentKey = repoIssuesKey,
				IconCss = NavHealthRollup.Icon(
					issue.IsPullRequest ? "fas fa-code-pull-request" : "fas fa-circle-dot",
					NavHealthRollup.FromSeverity(severity)),
				HealthStatus = NavHealthRollup.FromSeverity(severity),
				View = NavView.RepositoryIssueDetail,
				Organization = organization,
				RepositoryFullName = row.RepositoryFullName,
				IssueNumber = issue.Number,
				IsLeaf = true,
				// Worst first, then oldest first within a band. PDTree breaks SortOrder ties on
				// Text, and alphabetical order on "#1000" against "#99" is meaningless, so the
				// rank has to carry the number rather than leave it to the tie-break.
				SortOrder = (severityRank * 1_000_000) + Math.Min(issue.Number, 999_999)
			});
		}
	}

	private static void AddAssessmentNodes(List<NavItem> items, string organization, string repoKey, RepositoryDashboardRow row)
	{
		// Category sub-nodes (only if assessed). An assessment that threw before producing a result
		// leaves Assessment null with the reason recorded on StatusMessage — silently skipping past
		// it here is exactly how a repository could look unassessed forever instead of broken.
		if (row.Assessment is null)
		{
			AddAssessmentFailedNode(items, organization, repoKey, row);
			return;
		}

		foreach (var category in row.CategorySummaries.Keys.OrderBy(c => c.ToString()))
		{
			AddCategoryNodes(items, organization, repoKey, row, row.Assessment, category);
		}
	}

	private static void AddAssessmentFailedNode(List<NavItem> items, string organization, string repoKey, RepositoryDashboardRow row)
	{
		if (row.Status != PackageStatus.Error)
		{
			return;
		}

		items.Add(new NavItem
		{
			Key = AssessmentErrorKey(row.RepositoryFullName),
			Text = string.IsNullOrWhiteSpace(row.StatusMessage)
				? "Assessment failed"
				: $"Assessment failed: {row.StatusMessage}",
			ParentKey = repoKey,
			IconCss = "fas fa-triangle-exclamation text-danger",
			HealthStatus = PackageHealthStatus.Error,
			View = NavView.None,
			Organization = organization,
			RepositoryFullName = row.RepositoryFullName,
			IsLeaf = true,
			SortOrder = 3
		});
	}

	private static void AddCategoryNodes(
		List<NavItem> items,
		string organization,
		string repoKey,
		RepositoryDashboardRow row,
		RepoAssessment assessment,
		AssessmentCategory category)
	{
		var catKey = CategoryKey(row.RepositoryFullName, category);
		var catFailures = assessment.RuleResults
			.Where(r => !r.Passed && r.Category == category)
			.ToList();
		var catHasErrors = catFailures.Any(r => r.Severity is AssessmentSeverity.Critical or AssessmentSeverity.Error);
		var catHasWarnings = catFailures.Any(r => r.Severity == AssessmentSeverity.Warning);

		items.Add(new NavItem
		{
			Key = catKey,
			Text = category.ToString(),
			ParentKey = repoKey,
			IconCss = GetHealthIcon(true, catFailures.Count, catHasErrors, catHasWarnings),
			View = NavView.CategoryDetail,
			Organization = organization,
			RepositoryFullName = row.RepositoryFullName,
			Category = category,
			IsLeaf = catFailures.Count == 0,
			// Rank 3, after the repo-level Work node (0), Packages (1) and Issues (2) — see the
			// comment beside the Work node for why this must be explicit rather than tie-broken.
			SortOrder = 3,
			IssueCount = catFailures.Count,
			HasErrors = catHasErrors,
			HasWarnings = catHasWarnings
		});

		// Individual failing rule nodes under each category
		foreach (var rule in catFailures.OrderBy(r => r.RuleId))
		{
			items.Add(new NavItem
			{
				Key = RuleKey(row.RepositoryFullName, rule.RuleId),
				Text = $"{rule.RuleId} {rule.RuleName}",
				ParentKey = catKey,
				IconCss = GetRuleIcon(rule.Severity),
				View = NavView.RuleDetail,
				Organization = organization,
				RepositoryFullName = row.RepositoryFullName,
				Category = category,
				RuleId = rule.RuleId,
				IsLeaf = true,
				IssueCount = 1,
				HasErrors = rule.Severity is AssessmentSeverity.Critical or AssessmentSeverity.Error,
				HasWarnings = rule.Severity == AssessmentSeverity.Warning
			});
		}
	}

	/// <summary>
	/// Returns a Font Awesome icon class for a rule based on its severity.
	/// </summary>
	private static string GetRuleIcon(AssessmentSeverity severity) => severity switch
	{
		AssessmentSeverity.Critical => "fas fa-skull-crossbones text-danger",
		AssessmentSeverity.Error => "fas fa-times-circle text-danger",
		AssessmentSeverity.Warning => "fas fa-exclamation-triangle text-warning",
		_ => "fas fa-info-circle text-info"
	};

	/// <summary>
	/// Returns the icon for an issue-hierarchy category, coloured by its highest severity.
	/// </summary>
	private static string GetIssueSeverityIcon(AssessmentSeverity severity) => severity switch
	{
		AssessmentSeverity.Critical => "fas fa-layer-group text-danger",
		AssessmentSeverity.Error => "fas fa-layer-group text-danger",
		AssessmentSeverity.Warning => "fas fa-layer-group text-warning",
		_ => "fas fa-layer-group text-info"
	};

	/// <summary>
	/// Returns a Font Awesome icon class with a RAG health indicator colour class.
	/// Error → red, Warning → orange, Info-only → blue, Clean → green.
	/// </summary>
	private static string GetHealthIcon(bool isAssessed, int issueCount, bool hasErrors, bool hasWarnings)
	{
		if (!isAssessed)
		{
			return "fas fa-spinner fa-spin text-muted";
		}

		if (issueCount == 0)
		{
			return "fas fa-cube text-success";
		}

		if (hasErrors)
		{
			return "fas fa-cube text-danger";
		}

		return hasWarnings
			? "fas fa-cube text-warning"
			: "fas fa-cube text-info";
	}

	private static string GetPackageHealthIcon(PackageHealthStatus healthStatus) => healthStatus switch
	{
		PackageHealthStatus.Pending => "fas fa-spinner fa-spin text-muted",
		PackageHealthStatus.Success => "fas fa-cube text-success",
		PackageHealthStatus.Error => "fas fa-cube text-danger",
		PackageHealthStatus.Warning => "fas fa-cube text-warning",
		PackageHealthStatus.Unknown => "fas fa-cube text-muted",
		_ => "fas fa-cube text-info"
	};
}
