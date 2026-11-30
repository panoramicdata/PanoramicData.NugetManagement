using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Rules;

/// <summary>
/// Base for warning-level AI rules that inspect AGENTS.md and defer to PanoramicData.Skills when its
/// managed block is present.
/// </summary>
public abstract class AgentsMdRuleBase : RuleBase
{
	/// <inheritdoc />
	public override AssessmentCategory Category => AssessmentCategory.AI;

	/// <inheritdoc />
	public override AssessmentSeverity Severity => AssessmentSeverity.Warning;

	/// <summary>The result when the repository has no AGENTS.md.</summary>
	protected abstract RuleResult WhenMissing();

	/// <summary>The result when AGENTS.md carries the PanoramicData.Skills managed block.</summary>
	protected abstract RuleResult WhenManagedBySkills();

	/// <summary>The result for a hand-maintained AGENTS.md.</summary>
	/// <param name="content">The AGENTS.md content.</param>
	protected abstract RuleResult WhenUnmanaged(string content);

	/// <inheritdoc />
	public override Task<RuleResult> EvaluateAsync(RepositoryContext context, CancellationToken cancellationToken)
	{
		var content = context.GetFileContent("AGENTS.md");
		if (content is null)
		{
			return Task.FromResult(WhenMissing());
		}

		return Task.FromResult(Standards.HasManagedBlock(content)
			? WhenManagedBySkills()
			: WhenUnmanaged(content));
	}
}
