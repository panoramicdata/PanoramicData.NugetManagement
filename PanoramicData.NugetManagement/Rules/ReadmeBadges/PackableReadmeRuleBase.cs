using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Rules;

/// <summary>
/// Base for README rules that only apply to packable repositories and report at warning severity.
/// </summary>
public abstract class PackableReadmeRuleBase : RuleBase
{
	/// <inheritdoc />
	public override AssessmentCategory Category => AssessmentCategory.ReadmeBadges;

	/// <inheritdoc />
	public override AssessmentSeverity Severity => AssessmentSeverity.Warning;

	/// <summary>Evaluates the rule for a packable repository.</summary>
	/// <param name="context">The repository being assessed.</param>
	protected abstract RuleResult EvaluatePackable(RepositoryContext context);

	/// <inheritdoc />
	public override Task<RuleResult> EvaluateAsync(RepositoryContext context, CancellationToken cancellationToken)
		=> Task.FromResult(context.Options.IsPackable
			? EvaluatePackable(context)
			: Pass("Repository is not packable — skipping."));
}
