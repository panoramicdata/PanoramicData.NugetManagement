using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// In-memory repository contexts for rule tests that only need a handful of files.
/// </summary>
internal static class B2RuleContexts
{
	public static RepositoryContext Ctx(params (string Path, string Content)[] files)
		=> Ctx("Example", files);

	public static RepositoryContext Ctx(string name, params (string Path, string Content)[] files)
		=> new()
		{
			FullName = $"panoramicdata/{name}",
			Name = name,
			DefaultBranch = "main",
			CurrentBranch = "main",
			Options = new RepoOptions(),
			FilePaths = [.. files.Select(f => f.Path)],
			FileContents = files.ToDictionary(f => f.Path, f => f.Content, StringComparer.OrdinalIgnoreCase)
		};

	public static (string, string) Packages(params (string Id, string Version)[] entries)
		=> ("Directory.Packages.props", PackagesXml(entries));

	private static string PackagesXml((string Id, string Version)[] entries)
		=> "<Project><ItemGroup>"
			+ string.Concat(entries.Select(p => $"""<PackageVersion Include="{p.Id}" Version="{p.Version}" />"""))
			+ "</ItemGroup></Project>";
}
