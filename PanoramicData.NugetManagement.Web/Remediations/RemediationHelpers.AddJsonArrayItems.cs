using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.FileSystemGlobbing;
using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Web.Remediations;

/// <summary>The addjsonarrayitems members of <see cref="RemediationHelpers"/>.</summary>
internal static partial class RemediationHelpers
{
	/// <summary>
	/// Adds missing items to a JSON array property in a file.
	/// </summary>
	public static void AddJsonArrayItems(
		string localPath,
		string relativePath,
		string arrayProperty,
		string[] items,
		RuleResult result,
		List<string> applied,
		Action<string>? onOutput)
	{
		if (!TryResolveExisting(localPath, relativePath, result, onOutput, "cannot add items", out var fullPath))
		{
			return;
		}

		try
		{
			var json = File.ReadAllText(fullPath);
			var node = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
			if (node is not JsonObject root)
			{
				Say(onOutput, $"⏭️ [{result.RuleId}] {relativePath} root is not a JSON object.");
				return;
			}

			var added = AppendMissingItems(GetOrCreateArray(root, arrayProperty), items);

			if (added > 0)
			{
				var options = new JsonSerializerOptions { WriteIndented = true };
				var updated = root.ToJsonString(options);
				File.WriteAllText(fullPath, updated);
				applied.Add(relativePath);
				Say(onOutput, $"✅ [{result.RuleId}] Added {added} item(s) to {arrayProperty} in {relativePath}");
			}
			else
			{
				Say(onOutput, $"⏭️ [{result.RuleId}] All items already present in {arrayProperty} — skipping.");
			}
		}
		catch (JsonException ex)
		{
			Say(onOutput, $"❌ [{result.RuleId}] Failed to parse {relativePath}: {ex.Message}");
		}
	}

	/// <summary>
	/// Removes all PackageReference elements with the given name from the specified project files.
	/// </summary>
	public static void RemovePackageReference(
		string localPath,
		string packageName,
		string[] projectPaths,
		RuleResult result,
		List<string> applied,
		Action<string>? onOutput)
	{
		foreach (var projectPath in projectPaths)
		{
			RemovePackageReferenceFromProject(localPath, packageName, projectPath, result, applied, onOutput);
		}
	}

	private static JsonArray GetOrCreateArray(JsonObject root, string arrayProperty)
	{
		if (root.TryGetPropertyValue(arrayProperty, out var existing) && existing is JsonArray existingArray)
		{
			return existingArray;
		}

		JsonArray array = [];
		root[arrayProperty] = array;
		return array;
	}

	private static int AppendMissingItems(JsonArray array, string[] items)
	{
		var currentValues = array
			.Select(n => n?.GetValue<string>())
			.Where(v => v is not null)
			.ToHashSet(StringComparer.Ordinal);

		var added = 0;
		foreach (var item in items.Where(item => !currentValues.Contains(item)))
		{
			array.Add(JsonValue.Create(item));
			added++;
		}

		return added;
	}

	private static void RemovePackageReferenceFromProject(
		string localPath,
		string packageName,
		string projectPath,
		RuleResult result,
		List<string> applied,
		Action<string>? onOutput)
	{
		var fullPath = ResolvePath(localPath, projectPath);
		if (!File.Exists(fullPath))
		{
			Say(onOutput, $"⏭️ [{result.RuleId}] {projectPath} does not exist — skipping.");
			return;
		}

		try
		{
			var doc = XDocument.Load(fullPath, LoadOptions.PreserveWhitespace);
			var toRemove = ReferencesTo(doc, packageName);

			if (toRemove.Count == 0)
			{
				Say(onOutput, $"⏭️ [{result.RuleId}] {projectPath} does not reference {packageName} — skipping.");
				return;
			}

			RemoveAndPrune(doc, toRemove);

			doc.Save(fullPath);
			applied.Add(projectPath);
			Say(onOutput, $"✅ [{result.RuleId}] Removed {packageName} PackageReference from {projectPath}");
		}
		catch (Exception ex)
		{
			Say(onOutput, $"❌ [{result.RuleId}] Failed to modify {projectPath}: {ex.Message}");
		}
	}

	private static List<XElement> ReferencesTo(XDocument doc, string packageName)
		=> FindByInclude(doc, "PackageReference", packageName);

	private static List<XElement> FindByInclude(XDocument doc, string elementName, string include)
		=> [.. doc.Descendants(elementName)
			.Where(e => string.Equals(e.Attribute("Include")?.Value, include, StringComparison.OrdinalIgnoreCase))];

	private static void RemoveAndPrune(XDocument doc, List<XElement> toRemove)
	{
		// Remove the preceding whitespace/newline node too for clean diffs
		toRemove.ForEach(RemoveWithLeadingWhitespace);

		// Remove any now-empty ItemGroups
		doc.Descendants("ItemGroup")
			.Where(g => !g.HasElements)
			.ToList()
			.ForEach(RemoveWithLeadingWhitespace);
	}

	private static void RemoveWithLeadingWhitespace(XElement element)
	{
		if (element.PreviousNode is XText { Value: var ws } && ws.Trim().Length == 0)
		{
			element.PreviousNode.Remove();
		}

		element.Remove();
	}
}
