using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Rules;

/// <summary>
/// Base for CI rules that inspect the repository's CI workflow file: it resolves the workflow, reports
/// a missing file in the rule's own words, and otherwise hands the content to the rule.
/// </summary>
public abstract class CiWorkflowRuleBase : RuleBase
{
	/// <inheritdoc />
	public override AssessmentCategory Category => AssessmentCategory.CiCd;

	/// <summary>The result when the CI workflow file does not exist.</summary>
	/// <param name="ciWorkflowPath">The path the workflow was expected at.</param>
	protected abstract RuleResult WorkflowNotFound(string ciWorkflowPath);

	/// <summary>Evaluates the rule against an existing CI workflow.</summary>
	/// <param name="context">The repository being assessed.</param>
	/// <param name="ciWorkflowPath">The path of the CI workflow.</param>
	/// <param name="content">The workflow content.</param>
	protected abstract RuleResult EvaluateWorkflow(RepositoryContext context, string ciWorkflowPath, string content);

	/// <inheritdoc />
	public override Task<RuleResult> EvaluateAsync(RepositoryContext context, CancellationToken cancellationToken)
	{
		var ciWorkflowPath = CiWorkflowPathResolver.Resolve(context);
		var content = context.GetFileContent(ciWorkflowPath);
		return Task.FromResult(content is null
			? WorkflowNotFound(ciWorkflowPath)
			: EvaluateWorkflow(context, ciWorkflowPath, content));
	}

	/// <summary>
	/// A failure for a missing workflow whose only structured data is the path to create.
	/// </summary>
	/// <param name="ciWorkflowPath">The path the workflow was expected at.</param>
	/// <param name="message">The failure message.</param>
	/// <param name="summary">The advisory summary.</param>
	/// <param name="detail">The advisory detail.</param>
	protected RuleResult MissingWorkflowFailure(string ciWorkflowPath, string message, string summary, string detail)
		=> Fail(
			message,
			new RuleAdvisory
			{
				Summary = summary,
				Detail = detail,
				Data = new() { ["expected_path"] = ciWorkflowPath }
			});
}
