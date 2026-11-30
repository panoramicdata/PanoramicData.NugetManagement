using System.Xml;
using System.Xml.Linq;

namespace PanoramicData.NugetManagement.Models;

public partial class RepositoryContext
{
	/// <summary>
	/// Whether a project is a Roslyn compiler extension: an analyzer or source generator loaded
	/// in-process by the compiler.
	/// </summary>
	/// <remarks>
	/// These projects must target netstandard2.0, because the compiler host is .NET Framework under
	/// Visual Studio and MSBuild.exe, and an assembly built for a newer target framework cannot load
	/// into it — which is what RS1041 enforces. Rules that would otherwise push a project onto the
	/// latest target framework have to leave them alone: doing so to Meraki.Api's source generator
	/// broke the build outright, and in Visual Studio the generator simply stops loading, with no
	/// diagnostic pointing at the cause.
	/// </remarks>
	/// <param name="projectPath">The relative project path.</param>
	public bool IsCompilerExtensionProject(string projectPath)
	{
		var content = GetFileContent(projectPath);

		// The conventional marker, and the cheapest signal.
		if (MsBuildProperties.HasValue(content, "EnforceExtendedAnalyzerRules", "true"))
		{
			return true;
		}

		// A Roslyn dependency on its own is not enough — a tool or a test project may reference
		// Microsoft.CodeAnalysis and still belong on the latest framework. Paired with netstandard2.0
		// it is a project that has already made the compiler-extension choice deliberately.
		if (MsBuildProperties.HasValue(content, "TargetFramework", "netstandard2.0")
			&& ReferencesRoslyn(content))
		{
			return true;
		}

		return IsConsumedAsAnalyzer(projectPath);
	}

	private static bool ReferencesRoslyn(string? content)
	{
		if (string.IsNullOrWhiteSpace(content))
		{
			return false;
		}

		try
		{
			return XDocument.Parse(content)
				.Descendants()
				.Where(element => string.Equals(element.Name.LocalName, "PackageReference", StringComparison.OrdinalIgnoreCase))
				.Select(element => element.Attribute("Include")?.Value ?? element.Attribute("Update")?.Value)
				.Any(id => id is not null
					&& (id.Trim().StartsWith("Microsoft.CodeAnalysis.", StringComparison.OrdinalIgnoreCase)
						|| string.Equals(id.Trim(), "Microsoft.CodeAnalysis", StringComparison.OrdinalIgnoreCase)));
		}
		catch (XmlException)
		{
			return false;
		}
	}

	/// <summary>
	/// Whether any other project in the repository consumes this one as an analyzer, i.e. with
	/// OutputItemType="Analyzer" on its ProjectReference. That is how a generator is wired in, and it
	/// is stated by the consumer rather than by the generator itself.
	/// </summary>
	private bool IsConsumedAsAnalyzer(string projectPath)
	{
		var normalisedTarget = NormalisePath(projectPath);

		foreach (var candidate in FilePaths.Where(path => path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)))
		{
			var content = GetFileContent(candidate);
			if (string.IsNullOrWhiteSpace(content))
			{
				continue;
			}

			var analyzerReferences = ReadAnalyzerReferences(content);
			if (analyzerReferences is null)
			{
				continue;
			}

			var candidateDirectory = Path.GetDirectoryName(NormalisePath(candidate)) ?? string.Empty;

			foreach (var include in analyzerReferences)
			{
				if (string.IsNullOrWhiteSpace(include))
				{
					continue;
				}

				var resolved = ResolveRelativeTo(candidateDirectory, NormalisePath(include.Trim()));
				if (string.Equals(resolved, normalisedTarget, StringComparison.OrdinalIgnoreCase))
				{
					return true;
				}
			}
		}

		return false;
	}

	private static List<string?>? ReadAnalyzerReferences(string content)
	{
		try
		{
			return [.. XDocument.Parse(content)
				.Descendants()
				.Where(element => string.Equals(element.Name.LocalName, "ProjectReference", StringComparison.OrdinalIgnoreCase))
				.Where(element => string.Equals(
					element.Attribute("OutputItemType")?.Value?.Trim(),
					"Analyzer",
					StringComparison.OrdinalIgnoreCase))
				.Select(element => element.Attribute("Include")?.Value)];
		}
		catch (XmlException)
		{
			return null;
		}
	}

	private static string NormalisePath(string path) => path.Replace('\\', '/').TrimStart('/');

	/// <summary>
	/// Resolves a project-relative path (which may contain "..") against the directory of the project
	/// that declared it, producing a repository-relative path.
	/// </summary>
	private static string ResolveRelativeTo(string directory, string relativePath)
	{
		var segments = new List<string>();

		foreach (var segment in $"{directory}/{relativePath}".Split('/', StringSplitOptions.RemoveEmptyEntries))
		{
			if (segment == ".")
			{
				continue;
			}

			if (segment == "..")
			{
				if (segments.Count > 0)
				{
					segments.RemoveAt(segments.Count - 1);
				}

				continue;
			}

			segments.Add(segment);
		}

		return string.Join('/', segments);
	}
}
