using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Rules;

/// <summary>
/// Checks that the default branch is covered by branch protection: the organisation rulesets key on the
/// <c>main_protection</c> custom property, so a repository without it (every new one) is unprotected.
/// </summary>
public class DefaultBranchProtectionRule : RuleBase
{
	private static readonly string[] _protectedValues = ["org_ruleset", "repo_rulesets"];

	/// <inheritdoc />
	public override string RuleId => "REPO-07";

	/// <inheritdoc />
	public override string RuleName => "Default branch protected by rulesets";

	/// <inheritdoc />
	public override AssessmentCategory Category => AssessmentCategory.RepositoryHygiene;

	/// <inheritdoc />
	public override AssessmentSeverity Severity => AssessmentSeverity.Error;

	/// <inheritdoc />
	public override Task<RuleResult> EvaluateAsync(RepositoryContext context, CancellationToken cancellationToken)
	{
		if (context.IsArchivedOrFork == true)
		{
			return Task.FromResult(NotApplicable("Archived repositories and forks are not protected by the organisation rulesets."));
		}

		if (context.MainProtection is not { } value)
		{
			return Task.FromResult(NotApplicable("The main_protection custom property could not be read, so it is neither reported nor assumed unset."));
		}

		return Task.FromResult(_protectedValues.Contains(value, StringComparer.Ordinal)
			? Pass($"main_protection is '{value}', so the default branch takes changes only through pull requests.")
			: Fail(
				string.IsNullOrEmpty(value)
					? "The main_protection custom property is not set, so no ruleset protects the default branch."
					: $"The main_protection custom property is '{value}', which no ruleset targets, so the default branch is unprotected.",
				BuildAdvisory(context.FullName)));
	}

	private static RuleAdvisory BuildAdvisory(string repository) => new()
	{
		Summary = "Put the default branch under the organisation rulesets. The repository then takes changes to main only through pull requests, so anything that pushes straight to main (bots, release scripts) will be refused.",
		Detail = "Set the organisation custom property, which needs an organisation owner (main_protection is editable by organisation actors only, not repository admins):\n\n"
			+ $"```\ngh api -X PATCH repos/{repository}/properties/values -f 'properties[][property_name]={RepositoryContextBuilder.MainProtectionPropertyName}' -f 'properties[][value]=org_ruleset'\n"
			+ $"gh api -X PATCH repos/{repository} -F allow_auto_merge=true -F delete_branch_on_merge=true\n```\n\n"
			+ "This makes the repository PR-only immediately. Check first that nothing pushes directly to main. "
			+ "Set required_check (build, unit, scan or Static guards) only to a check that GitHub Actions already reports on pull requests: "
			+ "a required check that never reports on a pull request blocks every merge. "
			+ "Use repo_rulesets instead only when the repository manages its own rulesets, as Magic Suite does.",
		Data = new()
		{
			["repository"] = repository
		}
	};
}
