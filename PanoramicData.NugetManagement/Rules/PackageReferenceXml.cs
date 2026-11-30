using System.Xml;
using System.Xml.Linq;

namespace PanoramicData.NugetManagement.Rules;

/// <summary>
/// Reads the packages an MSBuild file declares, ignoring XML comments and text that merely mentions a
/// package name.
/// </summary>
internal static class PackageReferenceXml
{
	/// <summary>
	/// The MSBuild elements that declare a NuGet package dependency.
	/// </summary>
	public static readonly string[] AnyDeclaration =
		["PackageReference", "PackageVersion", "GlobalPackageReference"];

	/// <summary>
	/// The MSBuild elements that declare a project's own choice to use a package. Excludes
	/// PackageVersion, which only pins a version and may exist purely to control a transitive
	/// dependency the repository never asked for.
	/// </summary>
	public static readonly string[] DirectReference =
		["PackageReference", "GlobalPackageReference"];

	/// <summary>
	/// The MSBuild element that centrally pins a package version.
	/// </summary>
	public static readonly string[] VersionPin = ["PackageVersion"];

	/// <summary>
	/// Checks whether the XML declares the package in one of the given elements.
	/// </summary>
	/// <param name="xml">The .csproj or .props file content.</param>
	/// <param name="packageId">The package identifier to look for.</param>
	/// <param name="includeVariants">Whether to also match sub-packages of the same family.</param>
	/// <param name="elementNames">The elements that count as a declaration.</param>
	/// <returns>True if the package is declared.</returns>
	public static bool Declares(string? xml, string packageId, bool includeVariants, string[] elementNames)
	{
		if (string.IsNullOrWhiteSpace(xml) || string.IsNullOrWhiteSpace(packageId))
		{
			return false;
		}

		var referencedIds = TryGetReferencedPackageIds(xml, elementNames);
		if (referencedIds is null)
		{
			// Not parseable as XML — fall back to a substring match so behaviour never degrades
			// below the previous best-effort check.
			return xml.Contains(packageId, StringComparison.OrdinalIgnoreCase);
		}

		return referencedIds.Any(id =>
			string.Equals(id, packageId, StringComparison.OrdinalIgnoreCase)
			|| (includeVariants && id.StartsWith($"{packageId}.", StringComparison.OrdinalIgnoreCase)));
	}

	/// <summary>
	/// Returns the package identifiers declared in the given MSBuild XML, or null if the content
	/// could not be parsed as XML.
	/// </summary>
	private static List<string>? TryGetReferencedPackageIds(string xml, string[] elementNames)
	{
		try
		{
			return [.. XDocument.Parse(xml)
				.Descendants()
				.Where(element => elementNames.Contains(element.Name.LocalName, StringComparer.OrdinalIgnoreCase))
				.Select(element => element.Attribute("Include")?.Value ?? element.Attribute("Update")?.Value)
				.Where(id => !string.IsNullOrWhiteSpace(id))
				.Select(id => id!.Trim())];
		}
		catch (XmlException)
		{
			return null;
		}
	}
}
