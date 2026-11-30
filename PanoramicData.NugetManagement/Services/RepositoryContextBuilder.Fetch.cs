using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Octokit;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;

namespace PanoramicData.NugetManagement.Services;

/// <summary>
/// Builds a <see cref="RepositoryContext"/> by fetching file metadata and content from GitHub.
/// </summary>
public partial class RepositoryContextBuilder
{
	/// <summary>
	/// Files that are always fetched because rules need their content.
	/// Paths are relative to the repo root.
	/// </summary>
	private static readonly string[] _declarationSiteSuffixes =
	[
		".csproj", ".fsproj", ".vbproj", ".props", ".targets", "packages.config", "dotnet-tools.json"
	];

	private static readonly string[] _alwaysFetchFiles =
	[
		NugetManagementRepositoryConfig.FileName,
		".editorconfig",
		".gitignore",
		".codacy.yml",
		".codacy.yaml",
		".github/dependabot.yml",
		".github/dependabot.yaml",
		".github/workflows/ci.yml",
		"AGENTS.md",
		"CLAUDE.md",
		"copilot-instructions.md",
		".github/copilot-instructions.md",
		"CONTRIBUTING.md",
		"Directory.Build.props",
		"Directory.Build.targets",
		"Directory.Packages.props",
		"global.json",
		"LICENSE",
		"Publish.ps1",
		"README.md",
		"renovate.json",
		"SECURITY.md",
		"version.json"
	];

	private static HttpClient CreateDefaultRawClient(IGitHubClient github)
	{
		var client = new HttpClient
		{
			BaseAddress = new Uri("https://raw.githubusercontent.com/")
		};

		client.DefaultRequestHeaders.UserAgent.Add(
			new ProductInfoHeaderValue("PanoramicData.NugetManagement", "1.0"));

		// Propagate authentication for private repo access
		var credentials = github.Connection.Credentials;
		if (credentials?.AuthenticationType == AuthenticationType.Oauth)
		{
			client.DefaultRequestHeaders.Authorization =
				new AuthenticationHeaderValue("token", credentials.GetToken());
		}
		else if (credentials?.AuthenticationType == AuthenticationType.Bearer)
		{
			client.DefaultRequestHeaders.Authorization =
				new AuthenticationHeaderValue("Bearer", credentials.GetToken());
		}

		return client;
	}

	private async Task<List<string>> GetFilePathsAsync(string owner, string repoName, string branch)
	{
		try
		{
			var tree = await _github.Git.Tree.GetRecursive(owner, repoName, branch).ConfigureAwait(false);
			return [.. tree.Tree
				.Where(t => t.Type.Value == TreeType.Blob)
				.Select(t => t.Path)];
		}
		catch (NotFoundException)
		{
			_logger.LogWarning("Repository tree not found for {Owner}/{Repo}@{Branch}. Empty repo?", owner, repoName, branch);
			return [];
		}
	}

	private static List<string> DetermineFilesToFetch(List<string> filePaths)
	{
		// Always fetch the standard files if they exist
		var toFetch = new HashSet<string>(
			_alwaysFetchFiles.Where(file => filePaths.Contains(file, StringComparer.OrdinalIgnoreCase)),
			StringComparer.OrdinalIgnoreCase);

		toFetch.UnionWith(filePaths.Where(path => IsDeclarationSite(path) || IsWorkflowFile(path) || IsOtherFileRulesRead(path)));

		return [.. toFetch];
	}

	/// <summary>
	/// Every project file, and every other file a dependency can be declared in. A declaration site
	/// left unread reads as a dependency the repository does not have, which DependencyMentionScanner
	/// has to guard against by assuming the worst — so the cheapest fix is to leave as few of them
	/// unread as possible. These are raw CDN reads and cost no API calls.
	/// </summary>
	private static bool IsDeclarationSite(string path)
		=> _declarationSiteSuffixes.Any(suffix => path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));

	/// <summary>
	/// Every workflow file, and the composite actions they call — both carry <c>uses:</c> lines, so
	/// both are places a GitHub Action is declared.
	/// </summary>
	private static bool IsWorkflowFile(string path)
		=> (path.StartsWith(".github/workflows/", StringComparison.OrdinalIgnoreCase)
			|| path.EndsWith("/action.yml", StringComparison.OrdinalIgnoreCase)
			|| path.EndsWith("/action.yaml", StringComparison.OrdinalIgnoreCase))
			&& (path.EndsWith(".yml", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase));

	/// <summary>
	/// The .slnx solution files, the xunit.runner.json files (needed by the failSkips rule, which reads
	/// their content), and the one C# file the rules read: the client options, for HTTP-02.
	/// </summary>
	private static bool IsOtherFileRulesRead(string path)
		=> path.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase)
			|| path.EndsWith("xunit.runner.json", StringComparison.OrdinalIgnoreCase)
			|| path.EndsWith(ClientOptionsIsReadOnlyRule.OptionsFileSuffix, StringComparison.OrdinalIgnoreCase);

	private async Task<Dictionary<string, string>> FetchFileContentsAsync(
		string owner,
		string repoName,
		string branch,
		List<string> filePaths,
		CancellationToken cancellationToken)
	{
		var contents = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		var semaphore = new SemaphoreSlim(10);

		var tasks = filePaths.Select(async path =>
		{
			await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
			try
			{
				var fileContent = await GetRawFileContentAsync(owner, repoName, path, branch, cancellationToken).ConfigureAwait(false);
				if (fileContent is not null)
				{
					lock (contents)
					{
						contents[path] = fileContent;
					}
				}
			}
			finally
			{
				semaphore.Release();
			}
		});

		await Task.WhenAll(tasks).ConfigureAwait(false);
		return contents;
	}

	private async Task<string?> GetRawFileContentAsync(
		string owner,
		string repoName,
		string path,
		string branch,
		CancellationToken cancellationToken)
	{
		// URL: https://raw.githubusercontent.com/{owner}/{repo}/{branch}/{path}
		var url = $"{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repoName)}/{Uri.EscapeDataString(branch)}/{path}";

		try
		{
			var response = await _rawClient.GetAsync(url, cancellationToken).ConfigureAwait(false);

			if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
			{
				_logger.LogDebug("File not found (raw): {Owner}/{Repo}/{Path}@{Branch}", owner, repoName, path, branch);
				return null;
			}

			response.EnsureSuccessStatusCode();
			return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
		}
		catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
		{
			_logger.LogDebug("File not found (raw): {Owner}/{Repo}/{Path}@{Branch}", owner, repoName, path, branch);
			return null;
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Failed to fetch raw file: {Owner}/{Repo}/{Path}@{Branch}", owner, repoName, path, branch);
			return null;
		}
	}
}
