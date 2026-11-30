using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.FileSystemGlobbing;
using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Web.Remediations;

/// <summary>
/// Shared helper methods used by multiple remediation implementations.
/// </summary>
internal static partial class RemediationHelpers
{
	/// <summary>
	/// Creates a file from a template, creating directories as needed.
	/// </summary>
	public static void CreateFile(
		string localPath,
		string relativePath,
		string content,
		RuleResult result,
		List<string> applied,
		Action<string>? onOutput)
	{
		var fullPath = ResolvePath(localPath, relativePath);
		if (File.Exists(fullPath))
		{
			Say(onOutput, $"⏭️ [{result.RuleId}] {relativePath} already exists — skipping.");
			return;
		}

		EnsureDirectory(fullPath);
		File.WriteAllText(fullPath, content);
		applied.Add(relativePath);
		Say(onOutput, $"✅ [{result.RuleId}] Created {relativePath}");
	}

	/// <summary>
	/// Deletes a file from the repository.
	/// </summary>
	public static void DeleteFile(
		string localPath,
		string relativePath,
		RuleResult result,
		List<string> applied,
		Action<string>? onOutput)
	{
		if (!TryResolveExisting(localPath, relativePath, result, onOutput, "skipping", out var fullPath))
		{
			return;
		}

		File.Delete(fullPath);
		applied.Add(relativePath);
		Say(onOutput, $"✅ [{result.RuleId}] Deleted {relativePath}");
	}

	/// <summary>
	/// Appends a line to a file if it doesn't already contain it.
	/// </summary>
	public static void AppendLine(
		string localPath,
		string relativePath,
		string lineContent,
		RuleResult result,
		List<string> applied,
		Action<string>? onOutput)
	{
		if (!TryResolveExisting(localPath, relativePath, result, onOutput, "cannot append", out var fullPath))
		{
			return;
		}

		var content = File.ReadAllText(fullPath);
		if (content.Contains(lineContent, StringComparison.OrdinalIgnoreCase))
		{
			Say(onOutput, $"⏭️ [{result.RuleId}] {relativePath} already contains '{lineContent}' — skipping.");
			return;
		}

		if (!content.EndsWith('\n'))
		{
			content += Environment.NewLine;
		}

		content += lineContent + Environment.NewLine;
		var hadBom = File.ReadAllBytes(fullPath) is [0xEF, 0xBB, 0xBF, ..];
		File.WriteAllText(fullPath, content, new System.Text.UTF8Encoding(hadBom));
		applied.Add(relativePath);
		Say(onOutput, $"✅ [{result.RuleId}] Appended to {relativePath}");
	}

	/// <summary>
	/// Prepends a line to a file if it doesn't already contain it.
	/// </summary>
	public static void PrependLine(
		string localPath,
		string relativePath,
		string lineContent,
		RuleResult result,
		List<string> applied,
		Action<string>? onOutput)
	{
		if (!TryResolveExisting(localPath, relativePath, result, onOutput, "cannot prepend", out var fullPath))
		{
			return;
		}

		var content = File.ReadAllText(fullPath);
		if (content.Contains(lineContent, StringComparison.OrdinalIgnoreCase))
		{
			Say(onOutput, $"⏭️ [{result.RuleId}] {relativePath} already contains the line — skipping.");
			return;
		}

		content = lineContent + Environment.NewLine + Environment.NewLine + content;
		File.WriteAllText(fullPath, content);
		applied.Add(relativePath);
		Say(onOutput, $"✅ [{result.RuleId}] Prepended badge to {relativePath}");
	}

	/// <summary>
	/// Replaces the entire content of a file.
	/// </summary>
	public static void ReplaceFileContent(
		string localPath,
		string relativePath,
		string newContent,
		RuleResult result,
		List<string> applied,
		Action<string>? onOutput)
	{
		var fullPath = ResolvePath(localPath, relativePath);
		EnsureDirectory(fullPath);
		File.WriteAllText(fullPath, newContent);
		applied.Add(relativePath);
		Say(onOutput, $"✅ [{result.RuleId}] Replaced content of {relativePath}");
	}

	/// <summary>
	/// Replaces a text string in a file.
	/// </summary>
	public static void ReplaceInFile(
		string localPath,
		string relativePath,
		string oldText,
		string newText,
		RuleResult result,
		List<string> applied,
		Action<string>? onOutput)
	{
		if (!TryResolveExisting(localPath, relativePath, result, onOutput, "cannot replace", out var fullPath))
		{
			return;
		}

		var content = File.ReadAllText(fullPath);
		if (!content.Contains(oldText, StringComparison.OrdinalIgnoreCase))
		{
			Say(onOutput, $"⏭️ [{result.RuleId}] {relativePath} does not contain '{oldText}' — skipping.");
			return;
		}

		content = content.Replace(oldText, newText, StringComparison.OrdinalIgnoreCase);
		File.WriteAllText(fullPath, content);
		applied.Add(relativePath);
		Say(onOutput, $"✅ [{result.RuleId}] Replaced '{oldText}' with '{newText}' in {relativePath}");
	}

	/// <summary>Passes a progress line to the callback, when there is one.</summary>
	internal static void Say(Action<string>? onOutput, string message) => onOutput?.Invoke(message);

	/// <summary>
	/// Resolves a repository-relative path and reports whether the file exists, saying why the
	/// remediation cannot proceed when it does not.
	/// </summary>
	private static bool TryResolveExisting(
		string localPath,
		string relativePath,
		RuleResult result,
		Action<string>? onOutput,
		string consequence,
		out string fullPath)
	{
		fullPath = ResolvePath(localPath, relativePath);
		if (File.Exists(fullPath))
		{
			return true;
		}

		Say(onOutput, $"⏭️ [{result.RuleId}] {relativePath} does not exist — {consequence}.");
		return false;
	}

	/// <summary>
	/// Resolves a relative path to a full path under the local repo root.
	/// </summary>
	public static string ResolvePath(string localPath, string relativePath)
		=> Path.Combine(localPath, relativePath.Replace('/', Path.DirectorySeparatorChar));

	/// <summary>
	/// Ensures the directory for a file path exists.
	/// </summary>
	public static void EnsureDirectory(string fullPath)
	{
		var dir = Path.GetDirectoryName(fullPath);
		if (dir is not null && !Directory.Exists(dir))
		{
			Directory.CreateDirectory(dir);
		}
	}
}
