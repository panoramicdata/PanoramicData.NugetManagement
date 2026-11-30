using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Rules;

/// <summary>
/// Base for CI rules that govern the version of a single GitHub Action.
/// </summary>
public abstract class CiActionVersionRuleBase : CiWorkflowRuleBase, IGovernsDependency
{
	/// <inheritdoc />
	public override AssessmentSeverity Severity => AssessmentSeverity.Warning;

	/// <summary>The governed action, for example <c>actions/checkout</c>.</summary>
	protected abstract string ActionName { get; }

	/// <inheritdoc />
	public bool Governs(DependencyRef dependency)
		=> dependency == new DependencyRef(DependencyEcosystem.GitHubActions, ActionName);

	/// <inheritdoc />
	/// <remarks>
	/// One action, and a failure of this rule is always a failure about that action, so there is
	/// nothing to narrow: whatever it governs, it moves.
	/// </remarks>
	public bool WillMove(RuleResult failure, DependencyRef dependency) => Governs(dependency);
}
