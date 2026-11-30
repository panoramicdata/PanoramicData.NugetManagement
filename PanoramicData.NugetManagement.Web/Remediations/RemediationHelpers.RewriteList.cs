using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.FileSystemGlobbing;
using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Web.Remediations;

/// <summary>The rewritelist members of <see cref="RemediationHelpers"/>.</summary>
internal static partial class RemediationHelpers
{
	private static bool RewriteList(XElement list, string? previous, string latest)
	{
		var entries = list.Value
			.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
			.Select(entry => previous is not null && string.Equals(entry, previous, StringComparison.OrdinalIgnoreCase) ? latest : entry)
			.Distinct(StringComparer.OrdinalIgnoreCase)
			.ToList();
		if (!entries.Contains(latest, StringComparer.OrdinalIgnoreCase))
		{
			entries.Add(latest);
		}

		var joined = string.Join(';', entries);
		if (joined == list.Value)
		{
			return false;
		}

		list.Value = joined;
		return true;
	}

	/// <summary>
	/// Ensures an XML property exists in a .props or .csproj file.
	/// Creates the file if it doesn't exist.
	/// </summary>
	public static void EnsureXmlProperty(
		string localPath,
		string relativePath,
		string propertyName,
		string propertyValue,
		RuleResult result,
		List<string> applied,
		Action<string>? onOutput)
	{
		var fullPath = ResolvePath(localPath, relativePath);
		if (!File.Exists(fullPath))
		{
			CreatePropertyFile(fullPath, relativePath, propertyName, propertyValue, result, applied, onOutput);
			return;
		}

		var xml = File.ReadAllText(fullPath);
		if (!xml.Contains($"<{propertyName}>", StringComparison.OrdinalIgnoreCase))
		{
			AddProperty(fullPath, relativePath, xml, propertyName, propertyValue, result, applied, onOutput);
			return;
		}

		// Property tag exists — check if it already has the correct value
		if (xml.Contains($"<{propertyName}>{propertyValue}</{propertyName}>", StringComparison.OrdinalIgnoreCase))
		{
			Say(onOutput, $"⏭️ [{result.RuleId}] {relativePath} already has <{propertyName}>{propertyValue}</{propertyName}> — skipping.");
			return;
		}

		UpdateProperty(fullPath, relativePath, xml, propertyName, propertyValue, result, applied, onOutput);
	}

	private static void CreatePropertyFile(
		string fullPath,
		string relativePath,
		string propertyName,
		string propertyValue,
		RuleResult result,
		List<string> applied,
		Action<string>? onOutput)
	{
		EnsureDirectory(fullPath);
		var content = $"""
                <Project>
                  <PropertyGroup>
                    <{propertyName}>{propertyValue}</{propertyName}>
                  </PropertyGroup>
                </Project>
                """;
		File.WriteAllText(fullPath, content);
		applied.Add(relativePath);
		Say(onOutput, $"✅ [{result.RuleId}] Created {relativePath} with <{propertyName}>{propertyValue}</{propertyName}>");
	}

	private static void UpdateProperty(
		string fullPath,
		string relativePath,
		string xml,
		string propertyName,
		string propertyValue,
		RuleResult result,
		List<string> applied,
		Action<string>? onOutput)
	{
		// Property exists but with a different value — update it
		try
		{
			var doc = XDocument.Parse(xml);
			var existing = doc.Descendants(propertyName).FirstOrDefault();
			if (existing is not null)
			{
				existing.Value = propertyValue;
				doc.Save(fullPath);
				applied.Add(relativePath);
				Say(onOutput, $"✅ [{result.RuleId}] Updated <{propertyName}> to {propertyValue} in {relativePath}");
			}
		}
		catch (Exception ex)
		{
			Say(onOutput, $"❌ [{result.RuleId}] Failed to update {relativePath}: {ex.Message}");
		}
	}

	private static void AddProperty(
		string fullPath,
		string relativePath,
		string xml,
		string propertyName,
		string propertyValue,
		RuleResult result,
		List<string> applied,
		Action<string>? onOutput)
	{
		try
		{
			var doc = XDocument.Parse(xml);
			var propertyGroup = doc.Root?.Elements("PropertyGroup").FirstOrDefault();
			if (propertyGroup is null)
			{
				propertyGroup = new XElement("PropertyGroup");
				doc.Root?.AddFirst(propertyGroup);
			}

			propertyGroup.Add(new XElement(propertyName, propertyValue));
			doc.Save(fullPath);
			applied.Add(relativePath);
			Say(onOutput, $"✅ [{result.RuleId}] Added <{propertyName}>{propertyValue}</{propertyName}> to {relativePath}");
		}
		catch (Exception ex)
		{
			Say(onOutput, $"❌ [{result.RuleId}] Failed to modify {relativePath}: {ex.Message}");
		}
	}

	/// <summary>
	/// Ensures a PackageReference exists in the specified project.
	/// </summary>
	public static void EnsurePackageReference(
		string localPath,
		string relativePath,
		string packageName,
		string? packageVersion,
		string? privateAssets,
		RuleResult result,
		List<string> applied,
		Action<string>? onOutput)
	{
		if (!TryResolveExisting(localPath, relativePath, result, onOutput, "cannot add PackageReference", out var fullPath))
		{
			return;
		}

		try
		{
			var doc = XDocument.Load(fullPath, LoadOptions.PreserveWhitespace);
			if (HasPackageReference(doc, packageName))
			{
				Say(onOutput, $"⏭️ [{result.RuleId}] {relativePath} already references {packageName} — skipping.");
				return;
			}

			AppendPackageReference(doc, packageName, packageVersion, privateAssets);
			doc.Save(fullPath);
			applied.Add(relativePath);
			Say(onOutput, $"✅ [{result.RuleId}] Added <PackageReference Include=\"{packageName}\" /> to {relativePath}");
		}
		catch (Exception ex)
		{
			Say(onOutput, $"❌ [{result.RuleId}] Failed to modify {relativePath}: {ex.Message}");
		}
	}
}
