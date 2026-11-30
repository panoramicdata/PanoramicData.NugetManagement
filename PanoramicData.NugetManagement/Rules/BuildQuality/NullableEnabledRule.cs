namespace PanoramicData.NugetManagement.Rules;

/// <summary>
/// Checks that nullable reference types are enabled.
/// </summary>
public class NullableEnabledRule : DirectoryBuildPropsPropertyRuleBase
{
	/// <inheritdoc />
	public override string RuleId => "BLD-02";

	/// <inheritdoc />
	public override string RuleName => "Nullable enabled";

	/// <inheritdoc />
	protected override string PropertyName => "Nullable";

	/// <inheritdoc />
	protected override string PropertyValue => "enable";

	/// <inheritdoc />
	protected override string DetailExplanation => "This enables nullable reference type annotations and warnings across all projects.";

	/// <inheritdoc />
	protected override string PassMessage => "Nullable is enabled in Directory.Build.props.";

	/// <inheritdoc />
	protected override string FailMessage => "Nullable reference types are not enabled in Directory.Build.props.";
}
