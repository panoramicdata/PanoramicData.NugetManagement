using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Web.Remediations.Testing;

/// <summary>
/// Sets up Microsoft.Testing.Extensions.CodeCoverage and removes the coverlet packages it replaces.
/// </summary>
public sealed class CodeCoverageCollectorRemediation : DataDrivenRemediation
{
	/// <inheritdoc />
	public override string RuleId => "TST-04";

	/// <inheritdoc />
	protected override void ApplyCore(
		string localPath,
		RuleResult result,
		Dictionary<string, object> data,
		string remediationType,
		List<string> applied,
		Action<string>? onOutput)
	{
		if (remediationType != "ensure_code_coverage_setup")
		{
			base.ApplyCore(localPath, result, data, remediationType, applied, onOutput);
			return;
		}

		var usesCpm = Flag(data, "uses_cpm");
		var packageName = Text(data, "package_name", Standards.CodeCoveragePackage);
		var packageVersion = Text(data, "package_version", Standards.CodeCoverageVersion);

		if (usesCpm && !Flag(data, "pinned_in_props"))
		{
			RemediationHelpers.AddPackageVersion(localPath, packageName, packageVersion, result, applied, onOutput);
		}

		if (!Flag(data, "referenced_in_test_project"))
		{
			AddReference(localPath, result, Text(data, "target_project", string.Empty), packageName, usesCpm ? null : packageVersion, applied, onOutput);
		}

		// The coverlet packages are inert under Microsoft.Testing.Platform, so leaving them behind
		// leaves coverage configuration that looks alive and collects nothing.
		var projects = ReadStrings(data, "projects");
		foreach (var deadPackage in ReadStrings(data, "dead_packages"))
		{
			if (projects.Length > 0)
			{
				RemediationHelpers.RemovePackageReference(localPath, deadPackage, projects, result, applied, onOutput);
			}

			RemediationHelpers.RemovePackageVersion(localPath, deadPackage, result, applied, onOutput);
		}
	}

	private static void AddReference(
		string localPath,
		RuleResult result,
		string targetProject,
		string packageName,
		string? version,
		List<string> applied,
		Action<string>? onOutput)
	{
		if (string.IsNullOrWhiteSpace(targetProject))
		{
			RemediationHelpers.Say(onOutput, $"⏭️ [{result.RuleId}] No test project was identified — cannot add {packageName} reference automatically.");
			return;
		}

		RemediationHelpers.EnsurePackageReference(localPath, targetProject, packageName, version, "all", result, applied, onOutput);
	}

	private static bool Flag(Dictionary<string, object> data, string key)
		=> data.TryGetValue(key, out var value) && value is true;

	private static string Text(Dictionary<string, object> data, string key, string fallback)
		=> data.TryGetValue(key, out var value) && value is string text ? text : fallback;

	private static string[] ReadStrings(Dictionary<string, object> data, string key)
		=> data.TryGetValue(key, out var value)
			? value switch
			{
				string[] strings => strings,
				object[] objects => [.. objects.OfType<string>()],
				_ => []
			}
			: [];
}
