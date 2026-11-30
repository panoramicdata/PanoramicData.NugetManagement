using System.Globalization;
using Microsoft.Extensions.Options;
using Octokit;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Remediations;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The generatepromptfromfailures members of <see cref="DashboardService"/>.</summary>
public partial class DashboardService
{
	private static string GeneratePromptFromFailures(RepositoryDashboardRow row, List<RuleResult> failures)
	{
		if (failures.Count == 0)
		{
			return string.Empty;
		}

		var groups = failures
			.GroupBy(f => f.Category)
			.Select(g => new { Category = g.Key, Failures = g.OrderBy(f => SeverityRank(f.Severity)).ThenBy(f => f.RuleId).ToList() })
			.OrderBy(g => CategoryRank(g.Failures))
			.ThenBy(g => g.Category.ToString(), StringComparer.Ordinal)
			.ToList();

		// A single category needs no section headings — keep the flat form the per-category and
		// per-rule prompts have always produced. Multiple categories get sections so the AI sees
		// the whole picture, grouped and ordered the same way the UI presents it.
		var grouped = groups.Count > 1;

		var lines = new List<string>
		{
			$"# Remediation Instructions for {row.RepositoryFullName}",
			$"Repository: {row.RepositoryFullName}",
			$"Local path: {row.LocalPath}",
			""
		};

		if (grouped)
		{
			lines.Add("Please fix the following governance issues, grouped by category and ordered by severity — start with the most serious.");
		}
		else
		{
			lines.Add("Please fix the following governance issues:");
		}

		lines.Add("");

		var ruleHeadingPrefix = grouped ? "###" : "##";

		foreach (var group in groups)
		{
			if (grouped)
			{
				var count = group.Failures.Count;
				lines.Add($"## {group.Category} ({count} {(count == 1 ? "issue" : "issues")})");
				lines.Add("");
			}

			foreach (var failure in group.Failures)
			{
				AppendFailureSection(lines, failure, ruleHeadingPrefix);
			}
		}

		return string.Join('\n', lines);
	}

	private static void AppendFailureSection(List<string> lines, RuleResult failure, string ruleHeadingPrefix)
	{
		lines.Add($"{ruleHeadingPrefix} [{failure.RuleId}] {failure.RuleName}");
		lines.Add($"- **Issue**: {failure.Message}");
		if (failure.Advisory is not null)
		{
			lines.Add($"- **Fix**: {failure.Advisory.Detail}");
			foreach (var (key, value) in failure.Advisory.Data)
			{
				// Nested facts — CQ-06's per-file grades, and every rule that reports a
				// list of dictionaries — are expanded rather than joined, so the model
				// gets the figures instead of a row of type names.
				lines.AddRange(AiFixPrompt
					.RenderFact(key, value, "  ", markdown: true)
					.Split('\n', StringSplitOptions.RemoveEmptyEntries)
					.Select(line => line.TrimEnd('\r')));
			}
		}

		lines.Add("");
	}

	/// <summary>
	/// Builds the issue-centric view (Category → Rule → Repository) from the assessed rows,
	/// marking each occurrence's auto-remediability via the remediation registry.
	/// </summary>
	public IssueCentricView BuildIssueCentricView(IEnumerable<RepositoryDashboardRow> rows)
	{
		// Pass the package id through: a repository hosting several packages appears once per package
		// under a rule, and this is what tells those occurrences apart in the issue tree.
		//
		// Augmented so that open Dependabot pull requests appear here too, one node per dependency —
		// otherwise a backlog spread across the estate can only be cleared a repository at a time.
		var entries = rows
			.Where(r => r.RepositoryFullName is not null && r.Assessment is not null)
			.Select(r => new AssessedPackage(
				r.RepositoryFullName,
				DependabotIssueSynthesizer.Augment(r),
				r.RepositoryFullName));
		return IssueCentricViewBuilder.Build(entries, IsAutoRemediable);
	}

	/// <summary>
	/// Generates a single consolidated AI prompt for one issue class across every affected repository.
	/// </summary>
	public string GenerateCombinedRulePrompt(IEnumerable<RepositoryDashboardRow> rows, string ruleId)
	{
		var issueClass = BuildIssueCentricView(rows).AllIssueClasses
			.FirstOrDefault(i => string.Equals(i.RuleId, ruleId, StringComparison.OrdinalIgnoreCase));
		return issueClass is null ? string.Empty : CombinedRemediationPromptBuilder.ForRule(issueClass);
	}

	/// <summary>
	/// Generates a single consolidated AI prompt for a category across every affected repository.
	/// </summary>
	public string GenerateCombinedCategoryPrompt(IEnumerable<RepositoryDashboardRow> rows, AssessmentCategory category, bool onlyNonRemediable)
	{
		var group = BuildIssueCentricView(rows).Categories.FirstOrDefault(c => c.Category == category);
		return group is null ? string.Empty : CombinedRemediationPromptBuilder.ForCategory(group, onlyNonRemediable);
	}
}
