using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Rules;

/// <summary>
/// Checks that Copyright is set in Directory.Build.props with the expected holder.
/// </summary>
public class CopyrightMessageRule : DirectoryBuildPropsHolderRuleBase
{
	/// <inheritdoc />
	public override string RuleId => "LIC-03";

	/// <inheritdoc />
	public override string RuleName => "Copyright message in Directory.Build.props";

	/// <inheritdoc />
	public override AssessmentCategory Category => AssessmentCategory.Licensing;

	/// <inheritdoc />
	public override AssessmentSeverity Severity => AssessmentSeverity.Error;

	/// <inheritdoc />
	protected override string PropertyName => "Copyright";

	/// <inheritdoc />
	protected override string PropertyValueFor(string expected) => $"Copyright © {expected}";

	/// <inheritdoc />
	protected override RuleResult WhenFileMissing(string expected)
		=> HolderFailure(
			"Directory.Build.props not found.",
			$"Create Directory.Build.props with <Copyright> containing \"{expected}\".",
			$"No `Directory.Build.props` file was found. Create one with `<Copyright>Copyright © $(Year) {expected}</Copyright>`.",
			expected);

	/// <inheritdoc />
	protected override RuleResult WhenFilePresent(string content, string expected)
		=> MsBuildPropertyValueContains(content, "Copyright", expected)
			? Pass($"Copyright message found with \"{expected}\".")
			: HolderFailure(
				$"Directory.Build.props does not contain Copyright with expected holder \"{expected}\".",
				$"Add <Copyright>Copyright © $(Year) {expected}</Copyright> to Directory.Build.props.",
				$"`Directory.Build.props` exists but does not contain a `<Copyright>` element with `{expected}`. Add `<Copyright>Copyright © $(Year) {expected}</Copyright>`.",
				expected);
}
