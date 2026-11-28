using System.Text;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Web.Remediations.CiWorkflow;

/// <summary>
/// Appends the <c>codacy-gate</c> job to a repository's CI workflow.
/// </summary>
/// <remarks>
/// The rule only names a workflow when appending is safe, and this re-checks against the file as it
/// is now: the workflow editor returns null for anything it cannot append to with certainty, in
/// which case nothing is written. Existing text, line endings and a byte order mark are kept, and no
/// secret is involved. Requiring the check in branch protection is a repository setting, not a file.
/// </remarks>
public sealed class CodacyGateRemediation : IRemediation
{
	private static readonly byte[] _byteOrderMark = [0xEF, 0xBB, 0xBF];

	/// <inheritdoc />
	public string RuleId => "CI-19";

	/// <inheritdoc />
	public bool CanRemediate(RuleResult result)
		=> !result.Passed && result.Advisory is not null && TryRead(result, out _);

	/// <inheritdoc />
	public void Apply(string localPath, RuleResult result, List<string> applied, Action<string>? onOutput)
	{
		if (!TryRead(result, out var workflowFile))
		{
			onOutput?.Invoke("⏭️ [CI-19] No safe edit was identified for this repository — nothing to do.");
			return;
		}

		var fullPath = ResolveInside(localPath, workflowFile);
		if (fullPath is null)
		{
			onOutput?.Invoke($"⏭️ [CI-19] {workflowFile} is not a file in this repository — skipping.");
			return;
		}

		if (!TryEdit(fullPath, out var edited, out var hasBom))
		{
			onOutput?.Invoke($"⚠️ [CI-19] {workflowFile} can no longer be edited safely and was left unchanged — it needs a person or Fix with AI.");
			return;
		}

		File.WriteAllText(fullPath, edited, new UTF8Encoding(hasBom));
		applied.Add(workflowFile);
		onOutput?.Invoke($"✅ [CI-19] {workflowFile} now has the {CodacyGateWorkflow.JobName} job (require it in branch protection)");
	}

	/// <summary>
	/// Reads the file and appends the job, or reports that it cannot be done safely. Also reports whether the
	/// file starts with a byte order mark, so the write can keep it.
	/// </summary>
	private static bool TryEdit(string fullPath, out string edited, out bool hasBom)
	{
		var bytes = File.ReadAllBytes(fullPath);
		hasBom = bytes.AsSpan().StartsWith(_byteOrderMark);
		edited = string.Empty;
		if (!TryDecode(bytes, hasBom, out var text) || CodacyGateWorkflow.AddGate(text) is not { } result)
		{
			return false;
		}

		edited = result;
		return true;
	}

	/// <summary>
	/// The file's full path when it is an existing file inside the clone. The path comes from advisory
	/// data, so it must never leave the clone.
	/// </summary>
	private static string? ResolveInside(string localPath, string relativePath)
	{
		var root = Path.GetFullPath(localPath);
		var fullPath = Path.GetFullPath(Path.Combine(root, relativePath));
		return fullPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && File.Exists(fullPath)
			? fullPath
			: null;
	}

	private static bool TryDecode(byte[] bytes, bool hasBom, out string text)
	{
		var skip = hasBom ? _byteOrderMark.Length : 0;
		try
		{
			text = new UTF8Encoding(false, true).GetString(bytes, skip, bytes.Length - skip);
			return true;
		}
		catch (DecoderFallbackException)
		{
			text = string.Empty;
			return false;
		}
	}

	private static bool TryRead(RuleResult result, out string workflowFile)
	{
		workflowFile = string.Empty;
		if (result.Advisory?.Data is { } data && data.TryGetValue("workflow_file", out var file) && file is string path)
		{
			workflowFile = path;
			return true;
		}

		return false;
	}
}
