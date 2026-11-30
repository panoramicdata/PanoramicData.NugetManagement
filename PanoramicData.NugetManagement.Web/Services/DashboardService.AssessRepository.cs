using System.Globalization;
using Microsoft.Extensions.Options;
using Octokit;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Remediations;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The assessrepository members of <see cref="DashboardService"/>.</summary>
public partial class DashboardService
{
	/// <summary>
	/// Assesses a single repository against all governance rules using GitHub API.
	/// </summary>
	public async Task AssessRepositoryAsync(
		RepositoryDashboardRow row,
		IGitHubClient github,
		CancellationToken cancellationToken)
	{
		if (row.RepositoryFullName is null)
		{
			FailAssessment(row, "No repository identified.");
			return;
		}

		row.Status = PackageStatus.Assessing;
		row.StatusMessage = "Assessing...";

		try
		{
			await AssessViaGitHubAsync(row, github, cancellationToken).ConfigureAwait(false);
		}
		catch (NotFoundException)
		{
			_logger.LogWarning("Repository {Repo} not found on GitHub (private, renamed, or wrong owner).", row.RepositoryFullName);
			FailAssessment(row, $"Repository '{row.RepositoryFullName}' not found on GitHub (private, renamed, or wrong owner).");
		}
		catch (RateLimitExceededException)
		{
			_logger.LogWarning("GitHub rate limit hit while assessing {Repo}.", row.RepositoryFullName);
			FailAssessment(row, "GitHub rate limit reached. Configure a Personal Access Token (AppSettings:GitHubPat) or wait a few minutes.");
		}
		catch (ApiException ex) when (IsSecondaryRateLimit(ex))
		{
			_logger.LogWarning("GitHub secondary rate limit hit while assessing {Repo}.", row.RepositoryFullName);
			FailAssessment(row, "GitHub secondary rate limit reached. Configure a Personal Access Token (AppSettings:GitHubPat) or wait a few minutes.");
		}
		catch (AuthorizationException)
		{
			_logger.LogWarning("GitHub authorization failed while assessing {Repo}.", row.RepositoryFullName);
			FailAssessment(row, "GitHub authentication failed. Check the token is valid and has 'repo' + 'read:org' scopes.");
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Failed to assess {Repo}", row.RepositoryFullName);
			FailAssessment(row, $"Assessment failed: {ex.Message}");
		}
	}

	private async Task AssessViaGitHubAsync(RepositoryDashboardRow row, IGitHubClient github, CancellationToken cancellationToken)
	{
		// Read what is actually on nuget.org now. Discovery is the only other thing that writes
		// this, and Re-assess skips discovery, so without this CI-11 compares a fresh tag against
		// an hours-old version and cannot be talked out of it.
		await _publishedVersions.RefreshAsync(row, cancellationToken).ConfigureAwait(false);

		var parts = row.RepositoryFullName!.Split('/');
		if (parts.Length != 2)
		{
			FailAssessment(row, "Invalid repository full name.");
			return;
		}

		var repo = await github.Repository.Get(parts[0], parts[1]).ConfigureAwait(false);
		var repoOptions = BuildRepoOptions(row.RepositoryFullName);

		using var loggerFactory = LoggerFactory.Create(b => b.AddConsole());
		using var contextBuilder = new RepositoryContextBuilder(github, loggerFactory.CreateLogger<RepositoryContextBuilder>());
		var context = await contextBuilder.BuildAsync(repo, repoOptions, cancellationToken).ConfigureAwait(false);

		var results = await EvaluateRulesAsync(context, repoOptions, cancellationToken).ConfigureAwait(false);
		StoreAssessment(row, context, results);

		await RefreshOpenIssuesAsync(row, github, parts[0], parts[1], cancellationToken).ConfigureAwait(false);
		PreviewTriage(row, context, results);

		row.Status = PackageStatus.Assessed;
		row.StatusMessage = $"{row.TotalFailures} issue(s) found.";
	}

	private static void FailAssessment(RepositoryDashboardRow row, string message)
	{
		row.Status = PackageStatus.Error;
		row.StatusMessage = message;
	}

	private static bool IsSecondaryRateLimit(ApiException ex)
		=> ex.Message.Contains("abuse", StringComparison.OrdinalIgnoreCase)
			|| ex.Message.Contains("secondary rate limit", StringComparison.OrdinalIgnoreCase);

	private static void StoreAssessment(RepositoryDashboardRow row, RepositoryContext context, List<RuleResult> results)
	{
		row.Assessment = new RepoAssessment
		{
			RepositoryFullName = row.RepositoryFullName,
			DefaultBranch = context.DefaultBranch,
			AssessedAtUtc = DateTimeOffset.UtcNow,
			RuleResults = results
		};

		row.CategorySummaries = BuildCategorySummaries(results);
	}

	/// <summary>
	/// Reads the repository's open issues and pull requests onto the row, and records whether the
	/// inbox was actually read.
	/// </summary>
	/// <param name="row">The row to populate.</param>
	/// <param name="github">The GitHub client to read through.</param>
	/// <param name="owner">The repository owner.</param>
	/// <param name="name">The repository name.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <remarks>
	/// Fetched as part of an assessment rather than on its own schedule so there is one refresh path,
	/// one cache and one staleness window. A failure to read the inbox must not fail the assessment:
	/// the rules have already been evaluated by the time this runs, and losing them because a comment
	/// endpoint misbehaved would be a poor trade.
	/// <para>
	/// Rate-limit and authorisation failures are deliberately NOT swallowed here. They derive from
	/// <see cref="ApiException"/>, they say nothing about the inbox in particular, and the callers'
	/// handlers turn them into a message telling the user what to do. Reporting them as an empty inbox
	/// would show a healthy-looking repository whose issues had quietly gone missing.
	/// </para>
	/// <para>
	/// Both assessment paths call this one method so that the catch filter cannot drift between them.
	/// A swallowed failure leaves <see cref="RepositoryDashboardRow.OpenIssuesKnown"/> false, so the
	/// tree draws the unknown grey rather than a false green.
	/// </para>
	/// </remarks>
	private async Task RefreshOpenIssuesAsync(
		RepositoryDashboardRow row,
		IGitHubClient github,
		string owner,
		string name,
		CancellationToken cancellationToken)
	{
		try
		{
			var issueService = new RepositoryIssueService(new OctokitGitHubIssueApi(github));
			row.OpenIssues = [.. await issueService
				.GetOpenIssuesAsync(owner, name, cancellationToken)
				.ConfigureAwait(false)];
			row.OpenIssuesKnown = true;
		}
		catch (ApiException ex) when (ex is not RateLimitExceededException
			&& ex is not AuthorizationException
			&& !ex.Message.Contains("abuse", StringComparison.OrdinalIgnoreCase)
			&& !ex.Message.Contains("secondary rate limit", StringComparison.OrdinalIgnoreCase))
		{
			_logger.LogWarning(
				ex,
				"Could not read open issues for {Repo}; its inbox will show as unknown.",
				row.RepositoryFullName);
			row.OpenIssues = [];
			row.OpenIssuesKnown = false;
		}
	}
}
