using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Rules;

/// <summary>
/// Checks that Authors and Company are set in Directory.Build.props.
/// </summary>
public class AuthorsAndCompanyRule : DirectoryBuildPropsHolderRuleBase
{
	/// <inheritdoc />
	public override string RuleId => "META-03";

	/// <inheritdoc />
	public override string RuleName => "Authors and Company in Directory.Build.props";

	/// <inheritdoc />
	public override AssessmentCategory Category => AssessmentCategory.ProjectMetadata;

	/// <inheritdoc />
	public override AssessmentSeverity Severity => AssessmentSeverity.Warning;

	/// <inheritdoc />
	protected override string PropertyName => "Authors";

	/// <inheritdoc />
	protected override string PropertyValueFor(string expected) => expected;

	/// <inheritdoc />
	protected override RuleResult WhenFileMissing(string expected)
		=> HolderFailure(
			"Directory.Build.props not found.",
			"Create Directory.Build.props with <Authors> and <Company>.",
			$"No `Directory.Build.props` file was found. Create one with `<Authors>{expected}</Authors>` and `<Company>{expected}</Company>`.",
			expected);

	/// <inheritdoc />
	protected override RuleResult WhenFilePresent(string content, string expected)
		=> HasMsBuildProperty(content, "Authors") && HasMsBuildProperty(content, "Company")
			? Pass("Authors and Company are set in Directory.Build.props.")
			: HolderFailure(
				"Directory.Build.props is missing <Authors> and/or <Company>.",
				$"Add <Authors>{expected}</Authors> and <Company>{expected}</Company>.",
				$"`Directory.Build.props` is missing `<Authors>` and/or `<Company>`. Add `<Authors>{expected}</Authors>` and `<Company>{expected}</Company>` to a `<PropertyGroup>`.",
				expected);
}
