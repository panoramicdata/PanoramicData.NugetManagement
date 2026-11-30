using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.FileSystemGlobbing;
using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Web.Remediations;

/// <summary>The addslnxfileentries members of <see cref="RemediationHelpers"/>.</summary>
internal static partial class RemediationHelpers
{
	/// <summary>
	/// Adds file entries to the Solution Items folder in a .slnx file.
	/// </summary>
	public static void AddSlnxFileEntries(
		string localPath,
		string relativePath,
		string[] missingFiles,
		RuleResult result,
		List<string> applied,
		Action<string>? onOutput)
	{
		if (!TryResolveExisting(localPath, relativePath, result, onOutput, "cannot add entries", out var fullPath))
		{
			return;
		}

		try
		{
			var doc = XDocument.Load(fullPath);
			var addedCount = AddMissingFileEntries(SolutionItemsFolder(doc), missingFiles);

			if (addedCount > 0)
			{
				doc.Save(fullPath);
				applied.Add(relativePath);
				Say(onOutput, $"✅ [{result.RuleId}] Added {addedCount} file entries to Solution Items in {relativePath}");
			}
			else
			{
				Say(onOutput, $"⏭️ [{result.RuleId}] All files already in Solution Items — skipping.");
			}
		}
		catch (Exception ex)
		{
			Say(onOutput, $"❌ [{result.RuleId}] Failed to modify {relativePath}: {ex.Message}");
		}
	}

	private static int AddMissingPackageVersions(XElement itemGroup, Dictionary<string, string> packageVersions)
	{
		var added = 0;
		foreach (var (name, version) in packageVersions.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
		{
			// Skip if already present
			var existing = itemGroup.Elements("PackageVersion")
				.Any(pv => string.Equals(pv.Attribute("Include")?.Value, name, StringComparison.OrdinalIgnoreCase));

			if (existing)
			{
				continue;
			}

			itemGroup.Add(new XElement("PackageVersion",
				new XAttribute("Include", name),
				new XAttribute("Version", version)));
			added++;
		}

		return added;
	}

	private static XElement SolutionItemsFolder(XDocument doc)
	{
		var solutionItemsFolder = doc.Root?
			.Elements("Folder")
			.FirstOrDefault(f => f.Attribute("Name")?.Value is { } name
				&& name.Contains("Solution Items", StringComparison.OrdinalIgnoreCase));

		if (solutionItemsFolder is null)
		{
			solutionItemsFolder = new XElement("Folder", new XAttribute("Name", "/Solution Items/"));
			doc.Root?.Add(solutionItemsFolder);
		}

		return solutionItemsFolder;
	}

	private static int AddMissingFileEntries(XElement solutionItemsFolder, string[] missingFiles)
	{
		var addedCount = 0;
		foreach (var missingFile in missingFiles)
		{
			var alreadyExists = solutionItemsFolder.Elements("File")
				.Any(el => string.Equals(el.Attribute("Path")?.Value, missingFile, StringComparison.OrdinalIgnoreCase));
			if (alreadyExists)
			{
				continue;
			}

			solutionItemsFolder.Add(new XElement("File", new XAttribute("Path", missingFile)));
			addedCount++;
		}

		return addedCount;
	}
}
