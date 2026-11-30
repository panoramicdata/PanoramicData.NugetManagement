using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Rules;

/// <summary>
/// Base for rules that require Directory.Build.props to carry the expected copyright holder in an
/// MSBuild property such as Copyright, Authors or Company.
/// </summary>
public abstract class DirectoryBuildPropsHolderRuleBase : RuleBase
{
	/// <summary>The MSBuild property the remediation ensures.</summary>
	protected abstract string PropertyName { get; }

	/// <summary>The value the remediation gives the property.</summary>
	/// <param name="expected">The expected copyright holder.</param>
	protected abstract string PropertyValueFor(string expected);

	/// <summary>The result when Directory.Build.props does not exist.</summary>
	/// <param name="expected">The expected copyright holder.</param>
	protected abstract RuleResult WhenFileMissing(string expected);

	/// <summary>The result for an existing Directory.Build.props.</summary>
	/// <param name="content">The file content.</param>
	/// <param name="expected">The expected copyright holder.</param>
	protected abstract RuleResult WhenFilePresent(string content, string expected);

	/// <inheritdoc />
	public override Task<RuleResult> EvaluateAsync(RepositoryContext context, CancellationToken cancellationToken)
	{
		var expected = context.Options.ExpectedCopyrightHolder;
		var content = context.GetFileContent("Directory.Build.props");
		return Task.FromResult(content is null
			? WhenFileMissing(expected)
			: WhenFilePresent(content, expected));
	}

	/// <summary>
	/// A failure whose remediation ensures the rule's property in Directory.Build.props.
	/// </summary>
	/// <param name="message">The failure message.</param>
	/// <param name="summary">The advisory summary.</param>
	/// <param name="detail">The advisory detail.</param>
	/// <param name="expected">The expected copyright holder.</param>
	protected RuleResult HolderFailure(string message, string summary, string detail, string expected)
		=> Fail(
			message,
			new RuleAdvisory
			{
				Summary = summary,
				Detail = detail,
				Data = new()
				{
					["file"] = "Directory.Build.props",
					["expected_holder"] = expected,
					["remediation_type"] = "ensure_xml_property",
					["property_name"] = PropertyName,
					["property_value"] = PropertyValueFor(expected)
				}
			});
}
