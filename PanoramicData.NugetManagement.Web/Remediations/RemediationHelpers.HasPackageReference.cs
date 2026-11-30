using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.FileSystemGlobbing;
using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Web.Remediations;

/// <summary>The haspackagereference members of <see cref="RemediationHelpers"/>.</summary>
internal static partial class RemediationHelpers
{
	private static bool HasPackageReference(XDocument doc, string packageName)
		=> doc.Descendants("PackageReference")
			.Any(element => string.Equals(
				element.Attribute("Include")?.Value ?? element.Attribute("Update")?.Value,
				packageName,
				StringComparison.OrdinalIgnoreCase));

	private static void AppendPackageReference(XDocument doc, string packageName, string? packageVersion, string? privateAssets)
	{
		var itemGroup = ItemGroupHolding(doc, "PackageReference");

		var packageReference = new XElement("PackageReference", new XAttribute("Include", packageName));
		if (!string.IsNullOrWhiteSpace(packageVersion))
		{
			packageReference.SetAttributeValue("Version", packageVersion);
		}

		if (!string.IsNullOrWhiteSpace(privateAssets))
		{
			packageReference.SetAttributeValue("PrivateAssets", privateAssets);
		}

		itemGroup.Add(packageReference);
	}
}
