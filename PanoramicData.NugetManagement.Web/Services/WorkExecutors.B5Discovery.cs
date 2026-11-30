using Octokit;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

public sealed partial class WorkExecutors
{
	/// <summary>
	/// Re-reads one organisation's package list from NuGet, keeps whatever assessments already existed
	/// for repositories that are unchanged, and fans out re-assessment across the rest.
	/// </summary>
	/// <param name="item">The item naming the organisation to rediscover.</param>
	/// <param name="cancellationToken">Signalled when the user stops the item.</param>
	private async Task RediscoverOrganizationAsync(WorkItem item, CancellationToken cancellationToken)
	{
		var organization = item.Organization;
		if (organization is null)
		{
			logger.LogWarning("Skipping {Title}: no organisation was given.", item.Title);
			return;
		}

		Say($"▶ Discovering {organization} packages...");

		try
		{
			var existingForOrg = (cache.GetCachedRows() ?? [])
				.Where(r => string.Equals(r.Organization, organization, StringComparison.OrdinalIgnoreCase))
				.ToList();

			var freshRows = await dashboard.DiscoverPackagesAsync(
				organization,
				cancellationToken,
				await CreateGitHubClientAsync().ConfigureAwait(false)).ConfigureAwait(false);
			SayUnreadNuspecs();

			// Carry over assessments already held, so rediscovery does not throw away results for
			// packages that have not changed.
			KeepExistingAssessments(freshRows, existingForOrg);

			// Swap in this organisation's rows only; every other organisation's are left exactly as
			// they were.
			List<RepositoryDashboardRow> allRows =
			[
				.. (cache.GetCachedRows() ?? [])
					.Where(r => !string.Equals(r.Organization, organization, StringComparison.OrdinalIgnoreCase)),
				.. freshRows
			];
			cache.SetRows(allRows);

			var assessable = freshRows.Where(r => r.IsGoverned).ToList();
			var queued = fanOut.EnqueueReassess(organization, assessable, item.ConsoleNodeKey);
			Say($"✅ Rediscovered {organization}: queued {queued} of {assessable.Count} repositories to re-assess.");
		}
		catch (Exception ex)
		{
			logger.LogError(ex, "Failed to rediscover {Organization}", organization);
			Say($"❌ Rediscover failed: {ex.Message}");
		}
	}

	/// <summary>
	/// Works out which repositories a re-assessment run covers — every governed, non-excluded
	/// repository, optionally narrowed to one organisation — and fans re-assessment out across them.
	/// </summary>
	/// <remarks>
	/// Grouped by each repository's own organisation rather than enqueued under the item's: a
	/// "re-assess everything" run spans organisations the item itself does not belong to, and
	/// <see cref="WorkFanOut.EnqueueReassess"/> needs the organisation each repository actually is in.
	/// </remarks>
	/// <param name="item">The item naming the organisation to scope to, or none for every organisation.</param>
	private Task DiscoverReassessTargetsAsync(WorkItem item)
	{
		var organization = item.Organization;
		var rows = cache.GetCachedRows() ?? [];

		var assessable = rows
			.Where(r => r.IsGoverned)
			.Where(r => !runtimeSettings.IsRepositoryExcluded(r.RepositoryFullName))
			.Where(r => organization is null
				|| string.Equals(r.Organization, organization, StringComparison.OrdinalIgnoreCase))
			.ToList();

		if (assessable.Count == 0)
		{
			Say("Nothing to re-assess.");
			return Task.CompletedTask;
		}

		var queued = 0;
		foreach (var group in assessable.GroupBy(r => r.Organization))
		{
			queued += fanOut.EnqueueReassess(group.Key, [.. group], item.ConsoleNodeKey);
		}

		Say($"▶ Queued {queued} of {assessable.Count} repositories to re-assess.");
		return Task.CompletedTask;
	}

	/// <summary>
	/// Carries over the assessment each repository already had, so a refresh does not blank the table.
	/// </summary>
	private void KeepExistingAssessments(IReadOnlyList<RepositoryDashboardRow> freshRows)
		=> KeepExistingAssessments(freshRows, cache.GetCachedRows() ?? []);

	private static void KeepExistingAssessments(
		IReadOnlyList<RepositoryDashboardRow> freshRows,
		IEnumerable<RepositoryDashboardRow> existingRows)
	{
		var existingByRepository = existingRows
			.Where(r => r.Assessment is not null)
			.ToDictionary(r => r.RepositoryFullName, StringComparer.OrdinalIgnoreCase);

		foreach (var row in freshRows)
		{
			if (existingByRepository.TryGetValue(row.RepositoryFullName, out var existing))
			{
				row.Assessment = existing.Assessment;
				row.CategorySummaries = existing.CategorySummaries;
			}
		}
	}

	/// <summary>
	/// Rediscovers every organisation's package list from NuGet, keeps whatever assessments already
	/// existed for repositories that are unchanged, and fans out re-assessment across the rest.
	/// </summary>
	/// <param name="item">The item this run was queued as; carries no organisation, since it spans all of them.</param>
	/// <param name="cancellationToken">Signalled when the user stops the item.</param>
	private async Task RefreshAllAsync(WorkItem item, CancellationToken cancellationToken)
	{
		Say("▶ Discovering packages...");

		try
		{
			var github = await CreateGitHubClientAsync().ConfigureAwait(false);
			var freshRows = await dashboard.DiscoverPackagesAsync(
				null,
				cancellationToken,
				github).ConfigureAwait(false);
			SayUnreadNuspecs();

			KeepExistingAssessments(freshRows);

			cache.Update(freshRows);

			var rateLimit = github.GetLastApiInfo()?.RateLimit;
			var pause = GitHubQuotaFloor.PauseMessage(rateLimit?.Remaining, rateLimit?.Reset);
			if (pause is not null)
			{
				Say($"⚠️ Refreshed {freshRows.Count} packages but did not queue re-assessments. {pause}");
				return;
			}

			var assessable = freshRows
				.Where(r => r.IsGoverned)
				.Where(r => !runtimeSettings.IsRepositoryExcluded(r.RepositoryFullName))
				.ToList();

			var queued = 0;
			var triaged = 0;
			foreach (var group in assessable.GroupBy(r => r.Organization))
			{
				var rows = group.ToList();
				queued += fanOut.EnqueueReassess(group.Key, rows, item.ConsoleNodeKey);

				// Queued after the re-assessment, on the same lanes, so each triage sees the assessment
				// it needs. Only the whole-estate refresh does this: a plain re-assess stays read-only,
				// because "assess everything" should not silently close anybody's pull requests.
				triaged += fanOut.EnqueueTriageDependabot(group.Key, rows, item.ConsoleNodeKey);
			}

			Say($"✅ Refreshed {freshRows.Count} packages, queued {queued} of {assessable.Count} "
				+ $"repositories to re-assess and {triaged} to triage for Dependabot.");
		}
		catch (Exception ex)
		{
			logger.LogError(ex, "Failed to refresh dashboard");
			Say($"❌ Refresh failed: {ex.Message}");
		}
	}

	/// <summary>
	/// Notes in the console when a package's nuspec could not be read during the discovery that just
	/// ran, so a transient GitHub or network failure is visible rather than silently leaving a package
	/// looking ungoverned.
	/// </summary>
	private void SayUnreadNuspecs()
	{
		var unread = cache.GetUngovernedPackages()
			.Where(package => package.Reason.StartsWith(UngovernedPackage.LookupFailedReasonPrefix, StringComparison.Ordinal))
			.Select(package => package.PackageId)
			.ToList();

		if (unread.Count == 0)
		{
			return;
		}

		Say($"⚠️ Could not read the nuspec for {string.Join(", ", unread)}. "
			+ "Their repositories are unchanged from the last successful discovery; rediscover to try again.");
	}

	/// <summary>
	/// Whether a repository has retired every package it published, and so leaves the estate.
	/// </summary>
	/// <remarks>
	/// A repository that never published anything has retired nothing: GitHub-derived rows have no
	/// packages by design, and treating "none listed" as "all retired" deleted every live unpackaged
	/// repository on its first re-assessment.
	/// </remarks>
	/// <param name="publishedCount">How many packages the row publishes.</param>
	/// <param name="listedCount">How many of those are still listed on NuGet.</param>
	internal static bool HasRetiredEveryPackage(int publishedCount, int listedCount)
		=> publishedCount > 0 && listedCount == 0;

	/// <summary>
	/// Re-checks one repository's packages against the NuGet listing and, if any are still listed or
	/// it publishes none, re-assesses it against every rule.
	/// </summary>
	/// <remarks>
	/// A repository leaves the estate only when every package it publishes has been retired. Dropping
	/// it because one of several was unlisted would take the still-listed ones with it.
	/// </remarks>
	/// <param name="item">The item naming the repository to re-assess.</param>
	/// <param name="cancellationToken">Signalled when the user stops the item.</param>
	private async Task ReassessAsync(WorkItem item, CancellationToken cancellationToken)
	{
		var row = RowFor(item);
		if (row is null)
		{
			SayRepositoryGone(item);
			return;
		}

		Say($"▶ Checking NuGet listing for {row.RepositoryFullName}...");

		try
		{
			cancellationToken.ThrowIfCancellationRequested();

			if (await RemoveIfRetiredAsync(row).ConfigureAwait(false))
			{
				return;
			}

			cancellationToken.ThrowIfCancellationRequested();
			Say($"▶ Assessing {row.RepositoryFullName}...");

			// Hoisted out of the else: the local path wants a client too, to read the repository's
			// inbox. Constructing one is local and free, so both branches can simply have one.
			var github = await CreateGitHubClientAsync().ConfigureAwait(false);

			if (row.IsClonedLocally && row.LocalPath is not null)
			{
				await dashboard.AssessLocalRepositoryAsync(row, cancellationToken, github).ConfigureAwait(false);
				await dashboard.RefreshGitStatusAsync(row, cancellationToken).ConfigureAwait(false);
				await SayDirtyWorkingTreePreviewAsync(row).ConfigureAwait(false);
			}
			else
			{
				await dashboard.AssessRepositoryAsync(row, github, CancellationToken.None).ConfigureAwait(false);
			}

			cache.UpsertRow(row);
			Say($"✅ Assessment complete for {row.RepositoryFullName}");
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			Say($"❌ Assessment failed: {ex.Message}");
		}
	}

	/// <summary>
	/// Checks which of a repository's packages are still listed on NuGet, and drops the repository
	/// from the cache when none are.
	/// </summary>
	/// <param name="row">The repository being re-assessed.</param>
	/// <returns>True when the repository was removed and there is nothing left to assess.</returns>
	private async Task<bool> RemoveIfRetiredAsync(RepositoryDashboardRow row)
	{
		var listed = new List<string>();
		foreach (var package in row.Packages)
		{
			if (await dashboard.IsPackageListedAsync(package.PackageId, CancellationToken.None).ConfigureAwait(false))
			{
				listed.Add(package.PackageId);
			}
		}

		if (HasRetiredEveryPackage(row.Packages.Count, listed.Count))
		{
			Say($"⚠️ {row.RepositoryFullName} publishes nothing still listed on NuGet — removing from cache.");
			cache.RemoveRow(row.RepositoryFullName);
			return true;
		}

		if (listed.Count < row.Packages.Count)
		{
			var retired = row.Packages
				.Select(package => package.PackageId)
				.Except(listed, StringComparer.OrdinalIgnoreCase);

			Say($"ℹ️ {row.RepositoryFullName}: {string.Join(", ", retired)} no longer listed on NuGet.");
		}

		return false;
	}
}
