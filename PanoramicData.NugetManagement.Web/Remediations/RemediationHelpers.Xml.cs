using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.FileSystemGlobbing;
using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Web.Remediations;

internal static partial class RemediationHelpers
{
	/// <summary>
	/// Moves a project to the target framework. A project that lists TargetFrameworks has that list rewritten,
	/// because MSBuild ignores a singular TargetFramework beside it; any other project gets the singular property.
	/// </summary>
	public static void EnsureTargetFramework(
		string localPath,
		string relativePath,
		string latest,
		RuleResult result,
		List<string> applied,
		Action<string>? onOutput)
	{
		var fullPath = ResolvePath(localPath, relativePath);
		XDocument? doc = null;
		if (File.Exists(fullPath) && !TryLoadForEdit(fullPath, relativePath, result, onOutput, out doc))
		{
			return;
		}

		var lists = FrameworkLists(doc);
		if (doc is null || lists.Count == 0)
		{
			EnsureXmlProperty(localPath, relativePath, "TargetFramework", latest, result, applied, onOutput);
			return;
		}

		if (!RewriteTargetFrameworks(doc, lists, latest))
		{
			Say(onOutput, $"⏭️ [{result.RuleId}] {relativePath} already targets {latest} — skipping.");
			return;
		}

		doc.Save(fullPath);
		applied.Add(relativePath);
		Say(onOutput, $"✅ [{result.RuleId}] Updated <TargetFrameworks> to include {latest} in {relativePath}");
	}

	private static List<XElement> FrameworkLists(XDocument? doc)
		=> doc is null ? [] : [.. doc.Descendants("TargetFrameworks")];

	private static bool TryLoadForEdit(string fullPath, string relativePath, RuleResult result, Action<string>? onOutput, out XDocument? doc)
	{
		try
		{
			doc = XDocument.Load(fullPath, LoadOptions.PreserveWhitespace);
			return true;
		}
		catch (Exception ex)
		{
			doc = null;
			Say(onOutput, $"❌ [{result.RuleId}] Failed to read {relativePath}: {ex.Message}");
			return false;
		}
	}

	private static bool RewriteTargetFrameworks(XDocument doc, List<XElement> lists, string latest)
	{
		var previous = PreviousMoniker(latest);
		var changed = false;

		foreach (var list in lists)
		{
			changed |= RewriteList(list, previous, latest);
		}

		foreach (var single in doc.Descendants("TargetFramework").Where(e => previous is not null && string.Equals(e.Value.Trim(), previous, StringComparison.OrdinalIgnoreCase)))
		{
			single.Value = latest;
			changed = true;
		}

		return changed;
	}

	private static string? PreviousMoniker(string latest)
	{
		var latestMajor = 0;
		var isMajorMoniker = latest.StartsWith("net", StringComparison.Ordinal) && latest.EndsWith(".0", StringComparison.Ordinal)
			&& int.TryParse(latest[3..^2], System.Globalization.CultureInfo.InvariantCulture, out latestMajor);
		return isMajorMoniker ? $"net{latestMajor - 1}.0" : null;
	}
}
