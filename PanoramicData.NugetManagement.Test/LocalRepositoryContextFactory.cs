using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// Helper that builds a <see cref="RepositoryContext"/> from the local filesystem.
/// Used for self-assessment integration tests and the FailArmy fixture.
/// </summary>
internal static class LocalRepositoryContextFactory
{
	private static readonly string[] _ignoredPrefixes = [".git/", "bin/", "obj/"];

	private static readonly string[] _ignoredFolders = ["/bin/", "/obj/"];

	// The common assessment-relevant files.
	private static readonly string[] _readableSuffixes =
	[
		".csproj", ".props", ".yml", ".yaml", ".json", ".md", ".slnx", ".editorconfig", ".gitignore", ".ps1"
	];

	/// <summary>
	/// Builds a RepositoryContext by scanning a local directory tree.
	/// </summary>
	/// <param name="rootPath">The absolute path to the repository root.</param>
	/// <param name="repoFullName">The GitHub-style full name (e.g. "panoramicdata/MyRepo").</param>
	/// <param name="options">Optional per-repo options.</param>
	/// <param name="excludedPathPrefixes">Optional relative path prefixes to exclude from the scan.</param>
	/// <param name="defaultBranch">
	/// The repository's default branch. Defaults to "main"; fixtures that must violate the
	/// default-branch rule can pass something else.
	/// </param>
	/// <returns>A RepositoryContext populated from the local filesystem.</returns>
	public static RepositoryContext Build(
		string rootPath,
		string repoFullName,
		RepoOptions? options = null,
		IEnumerable<string>? excludedPathPrefixes = null,
		string defaultBranch = "main")
	{
		var repoOptions = options ?? new RepoOptions();
		var normalizedExcludedPrefixes = excludedPathPrefixes?
			.Select(prefix => prefix.Replace('\\', '/').TrimStart('/'))
			.ToList() ?? [];

		var allFiles = Directory
			.EnumerateFiles(rootPath, "*", SearchOption.AllDirectories)
			.Select(f => Path.GetRelativePath(rootPath, f).Replace('\\', '/'))
			.Where(f => !IsIgnored(f, normalizedExcludedPrefixes))
			.ToList();

		var repoName = repoFullName.Contains('/') ? repoFullName.Split('/')[1] : repoFullName;
		return new RepositoryContext
		{
			FullName = repoFullName,
			Name = repoName,
			DefaultBranch = defaultBranch,
			Options = repoOptions,
			FilePaths = allFiles,

			// Determine which files to read content for
			FileContents = ReadContents(rootPath, allFiles.Where(ShouldReadContent))
		};
	}

	private static bool IsIgnored(string path, List<string> excludedPrefixes)
		=> _ignoredPrefixes.Any(prefix => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
			|| _ignoredFolders.Any(folder => path.Contains(folder, StringComparison.OrdinalIgnoreCase))
			|| excludedPrefixes.Any(prefix => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

	private static Dictionary<string, string> ReadContents(string rootPath, IEnumerable<string> relativePaths)
	{
		var fileContents = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (var relativePath in relativePaths)
		{
			var fullPath = Path.Combine(rootPath, relativePath.Replace('/', Path.DirectorySeparatorChar));
			if (File.Exists(fullPath))
			{
				fileContents[relativePath] = File.ReadAllText(fullPath); // nosemgrep
			}
		}

		return fileContents;
	}

	private static bool ShouldReadContent(string path)
		=> _readableSuffixes.Any(suffix => path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
			|| Path.GetFileName(path).Equals("LICENSE", StringComparison.OrdinalIgnoreCase);
}
