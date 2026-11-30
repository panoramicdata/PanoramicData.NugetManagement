using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Rules;

/// <summary>
/// Base for rules that require an MSBuild property to be set to a value in Directory.Build.props.
/// </summary>
public abstract class DirectoryBuildPropsPropertyRuleBase : RuleBase
{
	/// <inheritdoc />
	public override AssessmentCategory Category => AssessmentCategory.BuildQuality;

	/// <inheritdoc />
	public override AssessmentSeverity Severity => AssessmentSeverity.Error;

	/// <summary>The MSBuild property name.</summary>
	protected abstract string PropertyName { get; }

	/// <summary>The value the property must have.</summary>
	protected abstract string PropertyValue { get; }

	/// <summary>The sentence describing what the property enables, used in the failure detail.</summary>
	protected abstract string DetailExplanation { get; }

	/// <summary>The message used when the property is set.</summary>
	protected abstract string PassMessage { get; }

	/// <summary>The message used when the property is not set.</summary>
	protected abstract string FailMessage { get; }

	/// <inheritdoc />
	public override Task<RuleResult> EvaluateAsync(RepositoryContext context, CancellationToken cancellationToken)
	{
		var dirBuild = context.GetFileContent("Directory.Build.props");
		if (HasMsBuildProperty(dirBuild, PropertyName, PropertyValue))
		{
			return Task.FromResult(Pass(PassMessage));
		}

		var element = $"<{PropertyName}>{PropertyValue}</{PropertyName}>";
		return Task.FromResult(Fail(
			FailMessage,
			new RuleAdvisory
			{
				Summary = $"Enable `{element}` in Directory.Build.props",
				Detail = $"Add `{element}` to a `<PropertyGroup>` in `Directory.Build.props`. {DetailExplanation}",
				Data = new()
				{
					["file"] = "Directory.Build.props",
					["remediation_type"] = "ensure_xml_property",
					["property_name"] = PropertyName,
					["property_value"] = PropertyValue
				}
			}));
	}
}
