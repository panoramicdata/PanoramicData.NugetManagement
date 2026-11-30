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
	/// Adds a PackageVersion entry to Directory.Packages.props.
	/// </summary>
	public static void AddPackageVersion(
		string localPath,
		string packageName,
		string packageVersion,
		RuleResult result,
		List<string> applied,
		Action<string>? onOutput)
	{
		const string relativePath = "Directory.Packages.props";
		if (!TryResolveExisting(localPath, relativePath, result, onOutput, "cannot add package version", out var fullPath))
		{
			return;
		}

		var xml = File.ReadAllText(fullPath);
		if (xml.Contains(packageName, StringComparison.OrdinalIgnoreCase))
		{
			Say(onOutput, $"⏭️ [{result.RuleId}] {relativePath} already references {packageName} — skipping.");
			return;
		}

		try
		{
			var doc = XDocument.Parse(xml);
			var itemGroup = ItemGroupHolding(doc, "PackageVersion");

			itemGroup.Add(new XElement("PackageVersion",
				new XAttribute("Include", packageName),
				new XAttribute("Version", packageVersion)));

			doc.Save(fullPath);
			applied.Add(relativePath);
			Say(onOutput, $"✅ [{result.RuleId}] Added <PackageVersion Include=\"{packageName}\" Version=\"{packageVersion}\" /> to {relativePath}");
		}
		catch (Exception ex)
		{
			Say(onOutput, $"❌ [{result.RuleId}] Failed to modify {relativePath}: {ex.Message}");
		}
	}

	/// <summary>
	/// Updates explicit package version declarations in repository files.
	/// </summary>
	public static void UpdatePackageVersions(
		string localPath,
		string[] updates,
		RuleResult result,
		List<string> applied,
		Action<string>? onOutput)
	{
		var groupedUpdates = updates
			.Select(ParsePackageVersionUpdate)
			.Where(update => update is not null)
			.Select(update => update!)
			.GroupBy(update => update.RelativePath, StringComparer.OrdinalIgnoreCase);

		foreach (var fileUpdates in groupedUpdates)
		{
			ApplyUpdatesToFile(localPath, fileUpdates.Key, [.. fileUpdates], result, applied, onOutput);
		}
	}

	private static XElement ItemGroupHolding(XDocument doc, string childName)
	{
		var itemGroup = doc.Root?.Elements("ItemGroup")
			.FirstOrDefault(group => group.Elements(childName).Any());

		if (itemGroup is null)
		{
			itemGroup = new XElement("ItemGroup");
			doc.Root?.Add(itemGroup);
		}

		return itemGroup;
	}

	private static void ApplyUpdatesToFile(
		string localPath,
		string relativePath,
		List<PackageVersionUpdate> fileUpdates,
		RuleResult result,
		List<string> applied,
		Action<string>? onOutput)
	{
		if (!TryResolveExisting(localPath, relativePath, result, onOutput, "cannot update package versions", out var fullPath))
		{
			return;
		}

		try
		{
			var doc = XDocument.Load(fullPath, LoadOptions.PreserveWhitespace);
			var changed = UpdateAll(doc, fileUpdates);

			if (!changed)
			{
				Say(onOutput, $"⏭️ [{result.RuleId}] No matching package version entries found in {relativePath} — skipping.");
				return;
			}

			doc.Save(fullPath);
			AddOnce(applied, relativePath);

			Say(onOutput, $"✅ [{result.RuleId}] Updated package versions in {relativePath}");
		}
		catch (Exception ex)
		{
			Say(onOutput, $"❌ [{result.RuleId}] Failed to modify {relativePath}: {ex.Message}");
		}
	}

	/// <summary>
	/// Removes Version attributes from PackageReference elements in .csproj files,
	/// first migrating the versions to Directory.Packages.props as PackageVersion entries.
	/// </summary>
	public static void RemovePackageReferenceVersions(
		string localPath,
		string[] projectPaths,
		RuleResult result,
		List<string> applied,
		Action<string>? onOutput)
	{
		// Phase 1: collect all package name + version pairs from all projects
		var packageVersions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

		foreach (var projectPath in projectPaths)
		{
			CollectPackageVersions(localPath, projectPath, packageVersions, result, onOutput);
		}

		// Phase 2: add PackageVersion entries to Directory.Packages.props
		if (packageVersions.Count > 0)
		{
			MigrateVersionsToDirectoryPackagesProps(localPath, packageVersions, result, applied, onOutput);
		}

		// Phase 3: remove Version attributes/elements from csproj files
		foreach (var projectPath in projectPaths)
		{
			StripVersions(localPath, projectPath, result, applied, onOutput);
		}
	}

	private static bool UpdateAll(XDocument doc, List<PackageVersionUpdate> fileUpdates)
	{
		var changed = false;
		foreach (var update in fileUpdates)
		{
			changed |= UpdatePackageVersion(doc, update);
		}

		return changed;
	}

	private static void AddOnce(List<string> applied, string relativePath)
	{
		if (!applied.Contains(relativePath, StringComparer.OrdinalIgnoreCase))
		{
			applied.Add(relativePath);
		}
	}
}
