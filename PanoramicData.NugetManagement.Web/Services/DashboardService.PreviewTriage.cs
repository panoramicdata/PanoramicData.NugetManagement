using System.Globalization;
using Microsoft.Extensions.Options;
using Octokit;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Remediations;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The previewtriage members of <see cref="DashboardService"/>.</summary>
public partial class DashboardService
{
	/// <summary>
	/// Works out what a triage pass would conclude about each open pull request, and records it on the
	/// row, without touching GitHub.
	/// </summary>
	/// <param name="row">The row whose open items have just been refreshed.</param>
	/// <param name="context">The repository, as the assessment just built it.</param>
	/// <param name="results">The assessment those verdicts are judged against.</param>
	/// <remarks>
	/// A verdict used to exist only after Fix had run, because
	/// <see cref="DependabotTriageRunner.RunAsync(IGitHubIssueApi, IGitHubWriteApi, string, IReadOnlyList{DependabotTriage}, Action{string}, CancellationToken, IBumpAdopter?)"/> was the one place that wrote it — and that method
	/// comments on and closes pull requests as it goes. So the only way to find out whether a pull
	/// request was already covered by a failing rule was to authorise the writes, and until then the
	/// tree said "Not triaged" about everything. <see cref="DependabotTriageService"/> is pure, so
	/// there was never a reason for the answer to cost a mutation.
	/// <para>
	/// Read-only, deliberately and in every sense: no write API, no adopter, and nothing closed. It
	/// predicts the pass rather than performing part of it — an adoption written here would leave the
	/// clone changed by something the user only asked to re-assess.
	/// </para>
	/// <para>
	/// A failure here must not fail the assessment. The rules have already been evaluated by the time
	/// this runs, and losing them because a scanner threw on a malformed project file would be the same
	/// poor trade <see cref="RefreshOpenIssuesAsync"/> declines to make.
	/// </para>
	/// </remarks>
	private void PreviewTriage(
		RepositoryDashboardRow row,
		RepositoryContext context,
		IReadOnlyList<RuleResult> results)
	{
		if (!row.OpenIssuesKnown)
		{
			return;
		}

		var pullRequests = row.OpenIssues.Where(issue => issue.IsPullRequest).ToList();

		if (pullRequests.Count == 0)
		{
			return;
		}

		try
		{
			DependabotTriageRunner.Preview(
				pullRequests,
				new DependabotTriageService().Triage(
					pullRequests,
					context,
					results,
					ruleId => RemediationRegistry.Get(ruleId) is not null));
		}
		catch (Exception ex)
		{
			_logger.LogWarning(
				ex,
				"Could not predict triage verdicts for {Repo}; its pull requests will show as untriaged.",
				row.RepositoryFullName);
		}
	}

	/// <summary>
	/// Reads the CI run for the row's newest tag, so CI-11 can tell a release in flight from one that
	/// failed and CI-13 can report the failure.
	/// </summary>
	/// <remarks>
	/// Only the local assess path needs this: the remote path builds its context from the GitHub tree
	/// and supplies no tag at all, so both rules are not applicable there. With no client the run is
	/// cleared rather than left as it was — an unrefreshed run is stale evidence about a release that
	/// may since have finished, and clearing it returns both rules to the behaviour they had before
	/// runs were read at all.
	/// </remarks>
	private async Task RefreshReleaseRunAsync(
		RepositoryDashboardRow row,
		IGitHubClient? github,
		CancellationToken cancellationToken)
	{
		if (github is null)
		{
			row.ReleaseRun = null;
			return;
		}

		using var loggerFactory = LoggerFactory.Create(b => b.AddConsole());

		await new ReleaseRunRefresher(
				new ReleaseRunService(github, loggerFactory.CreateLogger<ReleaseRunService>()))
			.RefreshAsync(row, cancellationToken)
			.ConfigureAwait(false);
	}

	/// <summary>
	/// Assesses a single repository against all governance rules using the local filesystem.
	/// This reads files directly from disk so that changes made by remediations are
	/// immediately visible without pushing to GitHub first.
	/// </summary>
	/// <param name="row">The row to assess.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <param name="github">
	/// A GitHub client, when the caller has one. Supplied, the repository's open issues and pull
	/// requests are read as well, exactly as the remote path reads them. Omitted, both
	/// <see cref="RepositoryDashboardRow.OpenIssues"/> and
	/// <see cref="RepositoryDashboardRow.OpenIssuesKnown"/> are left as they were.
	/// </param>
	public async Task AssessLocalRepositoryAsync(
		RepositoryDashboardRow row,
		CancellationToken cancellationToken,
		IGitHubClient? github)
	{
		if (row.RepositoryFullName is null || row.LocalPath is null)
		{
			row.Status = PackageStatus.Error;
			row.StatusMessage = "No repository or local path identified.";
			return;
		}

		// Captured so that a stopped assessment can put them back. A Stop is not a result, and the row
		// must not be left asserting one — neither the "Assessing" it is about to claim, which would
		// spin for ever, nor an error the user caused by pressing the button.
		var statusBeforeAssessing = row.Status;
		var statusMessageBeforeAssessing = row.StatusMessage;

		row.Status = PackageStatus.Assessing;
		row.StatusMessage = "Assessing (local)...";

		try
		{
			// See the note in AssessRepositoryAsync: the published version has to be re-read here too,
			// or Re-assess can never change CI-11's mind about a release that has landed.
			await _publishedVersions.RefreshAsync(row, cancellationToken).ConfigureAwait(false);

			var repoIdentity = RepoIdentity(row);
			await RefreshLocalGitFactsAsync(row, repoIdentity, cancellationToken).ConfigureAwait(false);

			// After the tag is known, because the run is looked up by it.
			await RefreshReleaseRunAsync(row, github, cancellationToken).ConfigureAwait(false);

			var defaultBranch = await ResolveDefaultBranchAsync(row, repoIdentity, cancellationToken).ConfigureAwait(false);

			var repoOptions = BuildRepoOptions(row.RepositoryFullName);

			var context = await BuildLocalContextAsync(row, repoIdentity, repoOptions, defaultBranch, github, cancellationToken).ConfigureAwait(false);

			var results = await EvaluateRulesAsync(context, repoOptions, cancellationToken).ConfigureAwait(false);

			StoreAssessment(row, context, results);

			var inboxWarning = await RefreshInboxIfPossibleAsync(row, github, cancellationToken).ConfigureAwait(false);

			PreviewTriage(row, context, results);

			row.Status = PackageStatus.Assessed;
			row.StatusMessage = $"{row.TotalFailures} issue(s) found (local)." + (inboxWarning is null ? string.Empty : $" {inboxWarning}");
		}
		catch (OperationCanceledException)
		{
			// Stopping is not failing. Swallowed by the general catch below, a Stop became a cached RED
			// repository that outlived the click and hid the real state until the next successful
			// assessment — and, because nothing was ever thrown, the caller's own cancellation handling
			// never ran either, so a part-applied fix was left unreverted. The row goes back to what it
			// was before this pass started: the previous assessment, if there was one, is exactly as
			// true as it was a moment ago.
			row.Status = statusBeforeAssessing;
			row.StatusMessage = statusMessageBeforeAssessing;
			throw;
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Failed to locally assess {Repo}", row.RepositoryFullName);
			row.Status = PackageStatus.Error;
			row.StatusMessage = $"Local assessment failed: {ex.Message}";
		}
	}

	private async Task RefreshLocalGitFactsAsync(RepositoryDashboardRow row, string? repoIdentity, CancellationToken cancellationToken)
	{
		if (string.IsNullOrWhiteSpace(repoIdentity))
		{
			return;
		}

		row.CurrentBranch = await _localRepo.GetCurrentBranchAsync(repoIdentity, cancellationToken).ConfigureAwait(false);

		// Read here rather than relying on a git-status refresh having happened: CI-11 compares
		// this with what is on nuget.org, and without it the rule has nothing to say. A local
		// `git describe` on a clone we already have is cheap.
		row.LatestTag = await _localRepo.GetLatestTagAsync(repoIdentity, cancellationToken).ConfigureAwait(false);

		// What a release from this clone would publish, for VER-05 to compare with the tag.
		row.NextVersion = await _localRepo.GetNextVersionAsync(repoIdentity, cancellationToken).ConfigureAwait(false);
	}

	private async Task<string> ResolveDefaultBranchAsync(RepositoryDashboardRow row, string? repoIdentity, CancellationToken cancellationToken)
	{
		var detectedDefaultBranch = !string.IsNullOrWhiteSpace(repoIdentity)
			? await _localRepo.GetRemoteDefaultBranchAsync(repoIdentity!, cancellationToken).ConfigureAwait(false)
			: null;

		return string.IsNullOrWhiteSpace(detectedDefaultBranch)
			? row.Assessment?.DefaultBranch ?? "main"
			: detectedDefaultBranch;
	}

	private async Task<RepositoryContext> BuildLocalContextAsync(
		RepositoryDashboardRow row,
		string? repoIdentity,
		RepoOptions repoOptions,
		string defaultBranch,
		IGitHubClient? github,
		CancellationToken cancellationToken)
	{
		using var loggerFactory = LoggerFactory.Create(b => b.AddConsole());
		var localBuilder = new LocalRepositoryContextBuilder(loggerFactory.CreateLogger<LocalRepositoryContextBuilder>());
		// The release facts the dashboard already knows, handed to the rules so CI-11 can compare
		// what was tagged with what was actually published.
		// The checked-out commit, so CQ-06 can say whether Codacy's grades describe it or an older
		// one. Null when git cannot be read, which leaves that comparison unmade.
		var headSha = !string.IsNullOrWhiteSpace(repoIdentity)
			? await _localRepo.GetHeadShaAsync(repoIdentity!, cancellationToken).ConfigureAwait(false)
			: null;

		return localBuilder.Build(
			row.LocalPath!,
			row.RepositoryFullName!,
			repoOptions,
			new LocalContextFacts
			{
				DefaultBranch = defaultBranch,
				CurrentBranch = row.CurrentBranch,
				LatestTag = row.LatestTag,
				LatestPublishedVersion = row.PrimaryPackage?.LatestVersion,
				ReleaseRun = row.ReleaseRun,
				HeadSha = headSha,
				NextVersion = row.NextVersion,
				IsConfirmedInSyncWithOrigin = RepositoryGitState.IsRecentlyConfirmedInSync(row, DateTimeOffset.UtcNow),
				LineCoveragePercent = await ResolveLineCoverageAsync(row.RepositoryFullName!, repoOptions, defaultBranch, cancellationToken).ConfigureAwait(false),
				PrivateVulnerabilityReportingEnabled = await ResolvePrivateVulnerabilityReportingAsync(github, row.RepositoryFullName!).ConfigureAwait(false),
				SponsorshipsEnabled = await ResolveSponsorshipsEnabledAsync(github, row.RepositoryFullName!).ConfigureAwait(false),
				IsPrivateRepository = await ResolveIsPrivateAsync(github, row.RepositoryFullName!).ConfigureAwait(false),
				MainProtection = await ResolveMainProtectionAsync(github, row.RepositoryFullName!).ConfigureAwait(false),
				IsArchivedOrFork = await ResolveIsArchivedOrForkAsync(github, row.RepositoryFullName!).ConfigureAwait(false)
			});
	}

	private static async Task<List<RuleResult>> EvaluateRulesAsync(RepositoryContext context, RepoOptions repoOptions, CancellationToken cancellationToken)
	{
		var results = new List<RuleResult>();

		foreach (var rule in RuleRegistry.Rules)
		{
			// Waived rules are evaluated like any other and excused afterwards, so a waiver that has
			// outlived the problem it was agreed for can be reported as stale rather than standing
			// unexamined for ever.
			var result = await rule.EvaluateAsync(context, cancellationToken).ConfigureAwait(false);
			results.Add(RuleWaivers.Apply(result, repoOptions));
		}

		return results;
	}
}
