using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Services;

/// <summary>
/// Builds the issue-centric ("dimensional flip") view — Category → Rule → Repository — from a set
/// of per-repository assessments. This is the inverse of the repo-centric dashboard tree.
/// </summary>
public static class IssueCentricViewBuilder
{
	/// <summary>
	/// Builds the issue-centric view.
	/// </summary>
	/// <param name="assessments">Per-repository assessments (repository full name + result).</param>
	public static IssueCentricView Build(
		IEnumerable<(string RepositoryFullName, RepoAssessment Assessment)> assessments)
		=> Build(assessments, null);

	/// <summary>
	/// Builds the issue-centric view.
	/// </summary>
	/// <param name="assessments">Per-repository assessments (repository full name + result).</param>
	/// <param name="canRemediate">
	/// Optional predicate indicating whether a given rule result can be auto-remediated. When null,
	/// every occurrence is treated as non-remediable (manual/AI only). The Web layer supplies the
	/// remediation registry here.
	/// </param>
	public static IssueCentricView Build(
		IEnumerable<(string RepositoryFullName, RepoAssessment Assessment)> assessments,
		Func<RuleResult, bool>? canRemediate)
		=> Build(
			assessments.Select(a => new AssessedPackage(a.RepositoryFullName, a.Assessment)),
			canRemediate);

	/// <summary>
	/// Builds the issue-centric view from assessments that also identify the package each one is for,
	/// so a repository hosting several packages can be told apart where it appears more than once
	/// under the same rule.
	/// </summary>
	/// <param name="assessments">Per-package assessments.</param>
	public static IssueCentricView Build(IEnumerable<AssessedPackage> assessments)
		=> Build(assessments, null);

	/// <summary>
	/// Builds the issue-centric view from assessments that also identify the package each one is for,
	/// so a repository hosting several packages can be told apart where it appears more than once
	/// under the same rule.
	/// </summary>
	/// <param name="assessments">Per-package assessments.</param>
	/// <param name="canRemediate">
	/// Optional predicate indicating whether a given rule result can be auto-remediated. When null,
	/// every occurrence is treated as non-remediable (manual/AI only). The Web layer supplies the
	/// remediation registry here.
	/// </param>
	public static IssueCentricView Build(
		IEnumerable<AssessedPackage> assessments,
		Func<RuleResult, bool>? canRemediate)
	{
		var failures = assessments
			.SelectMany(a => a.Assessment.RuleResults
				.Where(r => !r.Passed)
				.Select(r => (a.RepositoryFullName, a.PackageId, Result: r)));

		var issueClasses = failures
			.GroupBy(f => f.Result.RuleId, StringComparer.OrdinalIgnoreCase)
			.Select(ruleGroup =>
			{
				var first = ruleGroup.First().Result;
				var instances = ruleGroup
					.Select(f => new IssueInstance
					{
						RepositoryFullName = f.RepositoryFullName,
						PackageId = f.PackageId,
						Result = f.Result,
						IsAutoRemediable = canRemediate?.Invoke(f.Result) == true
					})
					.OrderBy(i => i.RepositoryFullName, StringComparer.OrdinalIgnoreCase)
					.ThenBy(i => i.PackageId, StringComparer.OrdinalIgnoreCase)
					.ToList();

				return new IssueClassGroup
				{
					RuleId = first.RuleId,
					RuleName = first.RuleName,
					Category = first.Category,
					Severity = instances.Max(i => i.Result.Severity),
					Instances = instances
				};
			})
			.ToList();

		var categories = issueClasses
			.GroupBy(i => i.Category)
			.Select(categoryGroup => new IssueCategoryGroup
			{
				Category = categoryGroup.Key,
				IssueClasses = [.. categoryGroup
					.OrderByDescending(i => i.Severity)
					.ThenByDescending(i => i.AffectedRepositoryCount)
					.ThenBy(i => i.RuleId, StringComparer.OrdinalIgnoreCase)]
			})
			.OrderByDescending(c => c.Severity)
			.ThenBy(c => c.Category.ToString(), StringComparer.OrdinalIgnoreCase)
			.ToList();

		return new IssueCentricView { Categories = categories };
	}
}
