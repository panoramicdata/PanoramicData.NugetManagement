using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Octokit;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;

namespace PanoramicData.NugetManagement.Services;

/// <summary>
/// Builds a <see cref="RepositoryContext"/> by fetching file metadata and content from GitHub.
/// <para>
/// File content is fetched via <c>raw.githubusercontent.com</c> instead of the GitHub REST API.
/// Raw content requests are served by GitHub's CDN and <strong>do not count</strong> against
/// the REST API rate limit (5,000 requests/hour for authenticated users). Only the recursive
/// tree call uses the REST API (1 call per repository).
/// </para>
/// </summary>
public partial class RepositoryContextBuilder : IDisposable
{
	private readonly IGitHubClient _github;
	private readonly HttpClient _rawClient;
	private readonly bool _ownsHttpClient;
	private readonly ILogger<RepositoryContextBuilder> _logger;
	private readonly ICodacyCoverageService _coverage = new CodacyCoverageService();

	/// <summary>
	/// Initializes a new instance of the <see cref="RepositoryContextBuilder"/> class.
	/// An internal <see cref="HttpClient"/> is created and configured with the token from
	/// <paramref name="github"/> for raw content fetching. Use the overload that accepts
	/// an <see cref="HttpClient"/> if you need to control the client lifetime yourself.
	/// </summary>
	/// <param name="github">The GitHub client.</param>
	/// <param name="logger">The logger.</param>
	public RepositoryContextBuilder(IGitHubClient github, ILogger<RepositoryContextBuilder> logger)
		: this(github, CreateDefaultRawClient(github), logger, ownsHttpClient: true)
	{
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="RepositoryContextBuilder"/> class
	/// with an externally-managed <see cref="HttpClient"/> for raw content requests.
	/// </summary>
	/// <param name="github">The GitHub client (used only for the recursive tree API call).</param>
	/// <param name="rawHttpClient">
	/// An <see cref="HttpClient"/> used to fetch raw file content from
	/// <c>raw.githubusercontent.com</c>. For private repositories the client should
	/// include an <c>Authorization</c> header with a valid token.
	/// </param>
	/// <param name="logger">The logger.</param>
	public RepositoryContextBuilder(IGitHubClient github, HttpClient rawHttpClient, ILogger<RepositoryContextBuilder> logger)
		: this(github, rawHttpClient, logger, ownsHttpClient: false)
	{
	}

	private RepositoryContextBuilder(IGitHubClient github, HttpClient rawHttpClient, ILogger<RepositoryContextBuilder> logger, bool ownsHttpClient)
	{
		_github = github;
		_rawClient = rawHttpClient;
		_logger = logger;
		_ownsHttpClient = ownsHttpClient;
	}

	/// <summary>
	/// Builds a repository context for assessment.
	/// </summary>
	/// <param name="repository">The GitHub repository.</param>
	/// <param name="options">The per-repo options.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>A fully populated RepositoryContext.</returns>
	public async Task<RepositoryContext> BuildAsync(
		Repository repository,
		RepoOptions options,
		CancellationToken cancellationToken)
	{
		var owner = repository.Owner.Login;
		var repoName = repository.Name;
		var defaultBranch = repository.DefaultBranch ?? "main";

		_logger.LogInformation("Fetching repository tree for {FullName} (1 API call)...", repository.FullName);

		// Get the full repository tree (1 REST API call)
		var filePaths = await GetFilePathsAsync(owner, repoName, defaultBranch).ConfigureAwait(false);

		// Determine which files to fetch content for
		var filesToFetch = DetermineFilesToFetch(filePaths);

		_logger.LogInformation(
			"Fetching {Count} file contents for {FullName} via raw.githubusercontent.com (0 API calls)...",
			filesToFetch.Count, repository.FullName);

		// Fetch file contents via raw CDN (does NOT consume API rate limit)
		var fileContents = await FetchFileContentsAsync(owner, repoName, defaultBranch, filesToFetch, cancellationToken).ConfigureAwait(false);
		fileContents.TryGetValue(NugetManagementRepositoryConfig.FileName, out var repoConfigRaw);
		var repositoryConfig = NugetManagementRepositoryConfigParser.Parse(repoConfigRaw);

		var actionsSecrets = await ResolveActionsSecretsAsync(owner, repoName)
			.ConfigureAwait(false);

		var lineCoveragePercent = await ResolveCoverageAsync(
			_coverage,
			options.Codacy?.ApiToken,
			owner,
			repoName,
			defaultBranch,
			cancellationToken).ConfigureAwait(false);

		return new RepositoryContext
		{
			FullName = repository.FullName,
			Name = repoName,
			DefaultBranch = defaultBranch,
			CurrentBranch = defaultBranch,
			Options = options,
			FilePaths = filePaths,
			FileContents = fileContents,
			RepositoryConfig = repositoryConfig,
			ActionsSecretNames = actionsSecrets is null ? null : [.. actionsSecrets.Select(secret => secret.Name)],
			ActionsSecretUpdatedAt = actionsSecrets?
				.GroupBy(secret => secret.Name, StringComparer.OrdinalIgnoreCase)
				.ToDictionary(group => group.Key, group => group.Max(secret => secret.UpdatedAt ?? secret.CreatedAt), StringComparer.OrdinalIgnoreCase),
			LineCoveragePercent = lineCoveragePercent,
			PrivateVulnerabilityReportingEnabled = await ResolvePrivateVulnerabilityReportingAsync(_github, owner, repoName).ConfigureAwait(false),
			SponsorshipsEnabled = await ResolveSponsorshipsEnabledAsync(_github, owner, repoName).ConfigureAwait(false),
			IsPrivateRepository = repository.Private,
			MainProtection = await ResolveMainProtectionAsync(_github, owner, repoName).ConfigureAwait(false),
			IsArchivedOrFork = repository.Archived || repository.Fork
		};
	}

	/// <inheritdoc />
	public void Dispose()
	{
		if (_ownsHttpClient)
		{
			_rawClient.Dispose();
		}

		GC.SuppressFinalize(this);
	}
}
