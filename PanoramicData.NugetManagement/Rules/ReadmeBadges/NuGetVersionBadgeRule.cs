using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Rules;

/// <summary>
/// Checks that README.md contains a NuGet version badge.
/// </summary>
public class NuGetVersionBadgeRule : PackableReadmeRuleBase
{
	/// <inheritdoc />
	public override string RuleId => "README-03";

	/// <inheritdoc />
	public override string RuleName => "NuGet version badge in README";

	/// <inheritdoc />
	protected override RuleResult EvaluatePackable(RepositoryContext context)
		=> Contains(context.GetFileContent("README.md"), "nuget.org/packages")
			? Pass("NuGet version badge found in README.md.")
			: Fail(
				"README.md does not contain a NuGet version badge.",
				new RuleAdvisory
				{
					Summary = "Add a NuGet version badge linking to nuget.org/packages/<PackageId>.",
					Detail = "The `README.md` does not contain a NuGet version badge. Add a badge linking to `nuget.org/packages/<PackageId>`.",
					Data = new()
					{
						["file"] = "README.md",
						["remediation_type"] = "prepend_line",
						["line_content"] = $"[![NuGet version](https://img.shields.io/nuget/v/{context.Name}.svg)](https://www.nuget.org/packages/{context.Name}/)"
					}
				});
}
