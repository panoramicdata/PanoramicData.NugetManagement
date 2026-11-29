using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Web.Remediations.CiWorkflow;

/// <summary>
/// Makes a repository's CI workflow collect coverage and upload it to Codacy.
/// </summary>
/// <remarks>
/// The rule only names a workflow and runner when the edit is safe, and this re-checks against the
/// file as it is now: the workflow editor returns null for anything it cannot edit with certainty, in
/// which case nothing is written. It adds no secret — CODACY_PROJECT_TOKEN is CQ-07's concern and
/// cannot be created by editing files.
/// </remarks>
public sealed class CodacyCoverageUploadRemediation : IRemediation
{
	/// <inheritdoc />
	public string RuleId => "CI-15";

	/// <inheritdoc />
	public bool CanRemediate(RuleResult result)
		=> !result.Passed && result.Advisory is not null && TryRead(result, out _, out _);

	/// <inheritdoc />
	public void Apply(string localPath, RuleResult result, List<string> applied, Action<string>? onOutput)
	{
		if (!TryRead(result, out var workflowFile, out var runner))
		{
			Say(onOutput, "⏭️ [CI-15] No safe edit was identified for this repository — nothing to do.");
			return;
		}

		// The path comes from advisory data; never let it leave the clone.
		var fullPath = PathInsideClone(localPath, workflowFile);
		if (fullPath is null || !File.Exists(fullPath))
		{
			Say(onOutput, $"⏭️ [CI-15] {workflowFile} is not a file in this repository — skipping.");
			return;
		}

		var edited = Edit(File.ReadAllText(fullPath), result, runner);
		if (edited is null)
		{
			Say(onOutput, $"⚠️ [CI-15] {workflowFile} can no longer be edited safely and was left unchanged — it needs a person or Fix with AI.");
			return;
		}

		AddCollector(localPath, result, applied, onOutput);
		File.WriteAllText(fullPath, edited);
		applied.Add(workflowFile);
		Say(onOutput, $"✅ [CI-15] {workflowFile} now collects coverage and uploads it to Codacy (needs the CODACY_PROJECT_TOKEN secret — see CQ-07)");
	}

	private static void Say(Action<string>? onOutput, string message) => onOutput?.Invoke(message);

	/// <summary>
	/// The full path of a repository-relative file, or null when it would leave the clone.
	/// </summary>
	private static string? PathInsideClone(string localPath, string relativePath)
	{
		var root = Path.GetFullPath(localPath);
		var fullPath = Path.GetFullPath(Path.Combine(root, relativePath));

		return fullPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? fullPath : null;
	}

	private static string? Edit(string text, RuleResult result, CoverageRunner runner)
		=> GetData(result) is { } data && data.TryGetValue("test_project", out var project) && project is string testProject
			? CodacyCoverageWorkflowEditor.AddCoverageJob(text, runner, testProject)
			: CodacyCoverageWorkflowEditor.AddUpload(text, runner);

	private static Dictionary<string, object>? GetData(RuleResult result)
		=> result.Advisory?.Data;

	private static bool TryGetString(Dictionary<string, object> data, string key, out string value)
	{
		value = string.Empty;

		if (!data.TryGetValue(key, out var found) || found is not string text)
		{
			return false;
		}

		value = text;
		return true;
	}

	/// <summary>
	/// Adds the coverage collector the workflow edit depends on, when the rule found none referenced.
	/// </summary>
	private static void AddCollector(string localPath, RuleResult result, List<string> applied, Action<string>? onOutput)
	{
		if (GetData(result) is not { } data
			|| !TryGetString(data, "add_collector", out var packageName)
			|| !TryGetString(data, "collector_version", out var packageVersion)
			|| !TryGetString(data, "collector_target_project", out var targetProject))
		{
			return;
		}

		var usesCpm = data.TryGetValue("uses_cpm", out var cpm) && cpm is true;
		if (usesCpm)
		{
			RemediationHelpers.AddPackageVersion(localPath, packageName, packageVersion, result, applied, onOutput);
		}

		RemediationHelpers.EnsurePackageReference(
			localPath,
			targetProject,
			packageName,
			usesCpm ? null : packageVersion,
			"all",
			result,
			applied,
			onOutput);
	}

	private static bool TryRead(RuleResult result, out string workflowFile, out CoverageRunner runner)
	{
		workflowFile = string.Empty;
		runner = default;

		if (GetData(result) is not { } data
			|| !TryGetString(data, "workflow_file", out var path)
			|| !TryGetString(data, "coverage_runner", out var runnerName))
		{
			return false;
		}

		switch (runnerName)
		{
			case "mtp":
				runner = CoverageRunner.MicrosoftTestingPlatform;
				break;
			case "vstest":
				runner = CoverageRunner.VsTest;
				break;
			default:
				return false;
		}

		workflowFile = path;
		return true;
	}
}
