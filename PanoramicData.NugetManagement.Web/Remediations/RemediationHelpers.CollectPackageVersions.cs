using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.FileSystemGlobbing;
using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Web.Remediations;

/// <summary>The collectpackageversions members of <see cref="RemediationHelpers"/>.</summary>
internal static partial class RemediationHelpers
{
	private static void CollectPackageVersions(
		string localPath,
		string projectPath,
		Dictionary<string, string> packageVersions,
		RuleResult result,
		Action<string>? onOutput)
	{
		var fullPath = ResolvePath(localPath, projectPath);
		if (!File.Exists(fullPath))
		{
			return;
		}

		try
		{
			var doc = XDocument.Load(fullPath);
			foreach (var pkgRef in doc.Descendants("PackageReference"))
			{
				RecordVersion(pkgRef, packageVersions);
			}
		}
		catch (Exception ex)
		{
			Say(onOutput, $"❌ [{result.RuleId}] Failed to read {projectPath}: {ex.Message}");
		}
	}

	private static void RecordVersion(XElement pkgRef, Dictionary<string, string> packageVersions)
	{
		var name = pkgRef.Attribute("Include")?.Value;
		if (string.IsNullOrEmpty(name))
		{
			return;
		}

		// Version from attribute, then from child element
		var version = pkgRef.Attribute("Version")?.Value ?? pkgRef.Element("Version")?.Value;

		if (!string.IsNullOrEmpty(version))
		{
			packageVersions.TryAdd(name, version);
		}
	}

	private static void StripVersions(
		string localPath,
		string projectPath,
		RuleResult result,
		List<string> applied,
		Action<string>? onOutput)
	{
		var fullPath = ResolvePath(localPath, projectPath);
		if (!File.Exists(fullPath))
		{
			return;
		}

		try
		{
			var doc = XDocument.Load(fullPath);
			var changed = false;
			foreach (var pkgRef in doc.Descendants("PackageReference"))
			{
				changed |= RemoveIfPresent(pkgRef.Attribute("Version"));

				// Also remove <Version> child element
				changed |= RemoveIfPresent(pkgRef.Element("Version"));
			}

			if (changed)
			{
				doc.Save(fullPath);
				applied.Add(projectPath);
				Say(onOutput, $"✅ [{result.RuleId}] Removed Version attributes from PackageReference in {projectPath}");
			}
		}
		catch (Exception ex)
		{
			Say(onOutput, $"❌ [{result.RuleId}] Failed to modify {projectPath}: {ex.Message}");
		}
	}

	private static bool RemoveIfPresent(XAttribute? attribute)
	{
		attribute?.Remove();
		return attribute is not null;
	}

	private static bool RemoveIfPresent(XElement? element)
	{
		element?.Remove();
		return element is not null;
	}

	/// <summary>
	/// Adds PackageVersion entries to Directory.Packages.props for the given package name/version pairs.
	/// Skips packages that already have a PackageVersion entry.
	/// </summary>
	private static void MigrateVersionsToDirectoryPackagesProps(
		string localPath,
		Dictionary<string, string> packageVersions,
		RuleResult result,
		List<string> applied,
		Action<string>? onOutput)
	{
		const string relativePath = "Directory.Packages.props";
		if (!TryResolveExisting(localPath, relativePath, result, onOutput, "cannot migrate package versions", out var fullPath))
		{
			return;
		}

		try
		{
			var doc = XDocument.Load(fullPath);

			var added = AddMissingPackageVersions(ItemGroupHolding(doc, "PackageVersion"), packageVersions);

			if (added > 0)
			{
				doc.Save(fullPath);
				applied.Add(relativePath);
				Say(onOutput, $"✅ [{result.RuleId}] Added {added} PackageVersion entries to {relativePath}");
			}
		}
		catch (Exception ex)
		{
			Say(onOutput, $"❌ [{result.RuleId}] Failed to modify {relativePath}: {ex.Message}");
		}
	}
}
