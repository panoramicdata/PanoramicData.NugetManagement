namespace PanoramicData.NugetManagement.Rules;

/// <summary>
/// Checks that TreatWarningsAsErrors is enabled.
/// </summary>
public class TreatWarningsAsErrorsRule : DirectoryBuildPropsPropertyRuleBase
{
	/// <inheritdoc />
	public override string RuleId => "BLD-01";

	/// <inheritdoc />
	public override string RuleName => "TreatWarningsAsErrors enabled";

	/// <inheritdoc />
	protected override string PropertyName => "TreatWarningsAsErrors";

	/// <inheritdoc />
	protected override string PropertyValue => "true";

	/// <inheritdoc />
	protected override string DetailExplanation => "This ensures all compiler warnings are treated as errors, preventing warning accumulation.";

	/// <inheritdoc />
	protected override string PassMessage => "TreatWarningsAsErrors is enabled in Directory.Build.props.";

	/// <inheritdoc />
	protected override string FailMessage => "TreatWarningsAsErrors is not enabled in Directory.Build.props.";
}
