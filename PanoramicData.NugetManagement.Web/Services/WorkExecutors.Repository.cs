using Octokit;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

public sealed partial class WorkExecutors
{
	/// <summary>
	/// Builds one repository, and on failure leaves behind the AI prompt for the failure.
	/// </summary>
	/// <remarks>
	/// The prompt used to be copied to the clipboard and an IDE opened alongside it. Twenty lanes
	/// finishing together would race twenty of each, so it is stored on the item and claimed from the
	/// UI instead. The console lines it quotes are the ones this build itself produced, rather than
	/// whatever happened to be in a shared console buffer.
	/// </remarks>
	/// <param name="item">The item naming the repository to build.</param>
	/// <param name="cancellationToken">Signalled when the user stops the item.</param>
	private async Task BuildAsync(WorkItem item, CancellationToken cancellationToken)
	{
		var row = RowFor(item);
		if (row is null)
		{
			SayRepositoryGone(item);
			return;
		}

		var output = new List<string>();
		Say("▶ Building...");

		try
		{
			await dashboard.BuildAsync(
				row,
				line =>
				{
					output.Add(line);
					Say(line);
				},
				cancellationToken, false).ConfigureAwait(false);

			var succeeded = row.Status == PackageStatus.BuildSucceeded;

			if (succeeded)
			{
				Say("✅ Build succeeded");
				item.Succeeded = true;
			}
			else
			{
				Say("❌ Build failed");
				item.GeneratedPrompt = DashboardService.GenerateConciseWorkflowFailurePrompt(row, "build", output);
				item.Succeeded = false;
			}

			RememberBuildResult(row, succeeded ? RepositoryBuildState.Succeeded : RepositoryBuildState.Failed);
		}
		// Stopping is not failing: cancellation propagates so the item is marked Cancelled.
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			Say($"❌ Error: {ex.Message}");
			item.Succeeded = false;

			// A build that could not be run is a repository that does not build here, which is what
			// the badge is asked. Leaving it as not-known would hide it among the never-built.
			RememberBuildResult(row, RepositoryBuildState.Failed);
		}
	}

	/// <summary>
	/// Records what a build did, so the estate can be read at a glance rather than one repository at
	/// a time.
	/// </summary>
	/// <param name="row">The repository that was built.</param>
	/// <param name="state">What the build did.</param>
	private void RememberBuildResult(RepositoryDashboardRow row, RepositoryBuildState state)
	{
		row.LastBuildState = state;
		row.LastBuiltAtUtc = DateTimeOffset.UtcNow;
		cache.UpsertRow(row);
	}

	/// <summary>
	/// Records what a test run did, so the estate can be read at a glance rather than one repository at
	/// a time.
	/// </summary>
	/// <param name="row">The repository that was tested.</param>
	/// <param name="state">What the run did.</param>
	private void RememberTestResult(RepositoryDashboardRow row, RepositoryTestState state)
	{
		row.RememberTestResult(state, DateTimeOffset.UtcNow);
		cache.UpsertRow(row);
	}

	/// <summary>
	/// Clones one repository into the local checkout root and marks any cached rows it backs as
	/// locally available.
	/// </summary>
	/// <remarks>
	/// The clone URL is not read from the descriptor — every GitHub repository's is derivable from its
	/// full name — which is what lets <see cref="WorkFanOut.EnqueueClone"/> queue one of these per
	/// repository from nothing more than the name.
	/// </remarks>
	/// <param name="item">The item naming the repository to clone.</param>
	/// <param name="cancellationToken">Signalled when the user stops the item.</param>
	private async Task CloneAsync(WorkItem item, CancellationToken cancellationToken)
	{
		var repositoryFullName = item.RepositoryFullName;
		if (repositoryFullName is null)
		{
			logger.LogWarning("Skipping {Title}: no repository was given to clone.", item.Title);
			return;
		}

		var cloneUrl = $"https://github.com/{repositoryFullName}.git";
		Say($"⬇️ Cloning {repositoryFullName}...");

		try
		{
			var (success, output) = await localRepo.CloneAsync(cloneUrl, repositoryFullName, Say, cancellationToken).ConfigureAwait(false);

			if (success)
			{
				Say($"✅ Cloned {repositoryFullName}");
				await AdoptClonedRepositoryAsync(repositoryFullName, cancellationToken).ConfigureAwait(false);
			}
			else
			{
				Say($"❌ {repositoryFullName}: {output}");
			}
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			Say($"❌ {repositoryFullName}: {ex.Message}");
		}
	}

	/// <summary>
	/// Updates every cached row backed by a freshly cloned repository so the tree shows it as local
	/// immediately. A repository can host several packages, hence every matching row.
	/// </summary>
	/// <param name="repositoryFullName">The repository that was just cloned.</param>
	/// <param name="cancellationToken">Signalled when the user stops the item.</param>
	private async Task AdoptClonedRepositoryAsync(string repositoryFullName, CancellationToken cancellationToken)
	{
		var rows = (cache.GetCachedRows() ?? [])
			.Where(r => string.Equals(r.RepositoryFullName, repositoryFullName, StringComparison.OrdinalIgnoreCase))
			.ToList();

		if (rows.Count == 0)
		{
			return;
		}

		var localPath = localRepo.GetLocalPath(repositoryFullName);
		var branch = await localRepo.GetCurrentBranchAsync(repositoryFullName, cancellationToken).ConfigureAwait(false);
		var isClean = await localRepo.IsWorkingTreeCleanAsync(repositoryFullName, cancellationToken).ConfigureAwait(false);

		foreach (var row in rows)
		{
			row.IsClonedLocally = true;
			row.LocalPath = localPath;
			row.CurrentBranch = branch;
			row.IsWorkingTreeClean = isClean;
			cache.UpsertRow(row);
		}
	}

	/// <summary>
	/// Turns the clone dialog's selection into one queued clone per repository.
	/// </summary>
	/// <remarks>
	/// The "discovery" here is nominal: the dialog already asked GitHub which repositories exist and
	/// the user already chose which of them to take, so this step exists only so the fan-out — and the
	/// git calls it leads to — happens off the circuit that opened the dialog, exactly like every other
	/// discovery kind. The selection travels as a comma-separated <c>fullNames</c> parameter on the
	/// descriptor, since <see cref="WorkDescriptor"/> carries only strings and cannot hold the dialog's
	/// richer candidate objects.
	/// </remarks>
	/// <param name="item">The item naming the organisation and, via <c>fullNames</c>, which repositories to clone.</param>
	private Task DiscoverCloneTargetsAsync(WorkItem item)
	{
		var organization = item.Organization;
		var fullNames = item.Descriptor.Parameter("fullNames")?
			.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? [];

		if (organization is null || fullNames.Length == 0)
		{
			logger.LogWarning("Skipping {Title}: no organisation or repositories to clone were given.", item.Title);
			return Task.CompletedTask;
		}

		var targets = fullNames
			.Select(fullName => new RepositoryCloneCandidate
			{
				Name = fullName.Split('/')[^1],
				FullName = fullName,
				CloneUrl = $"https://github.com/{fullName}.git"
			})
			.ToList();

		var queued = fanOut.EnqueueClone(organization, targets, item.ConsoleNodeKey);
		Say($"▶ Queued {queued} of {targets.Count} repositories to clone.");
		return Task.CompletedTask;
	}


	/// <summary>
	/// Applies every available auto-remediation to one repository, re-assesses it, and leaves behind
	/// an AI prompt for whatever it could not fix.
	/// </summary>
	/// <remarks>
	/// The prompt used to be copied to the clipboard and an IDE opened alongside it. Twenty lanes
	/// finishing together would race twenty of each, so it is stored on the item and claimed from the
	/// UI instead.
	/// </remarks>
	/// <param name="item">The item naming the repository to fix.</param>
	/// <param name="cancellationToken">Signalled when the user stops the item.</param>
	private async Task FixAllAsync(WorkItem item, CancellationToken cancellationToken)
	{
		var row = RowFor(item);
		if (row is null)
		{
			SayRepositoryGone(item);
			return;
		}

		Say("▶ Applying all auto-remediations...");

		await RunStoppableFixAsync(
			item,
			row,
			null,
			() => dashboard.ApplyRemediationsAsync(row, Say, cancellationToken),
			count => $"✅ Applied {count} remediation(s)",
			() => ReportIssuesWithoutAutoFix(item, row),
			cancellationToken).ConfigureAwait(false);
	}

	/// <summary>Reports the issues that have no auto-fix and leaves an AI prompt for them on the item.</summary>
	private void ReportIssuesWithoutAutoFix(WorkItem item, RepositoryDashboardRow row)
	{
		var remaining = row.Assessment?.RuleResults
			.Where(r => !r.Passed && !dashboard.IsAutoRemediable(r))
			.ToList() ?? [];
		if (remaining.Count > 0)
		{
			foreach (var r in remaining)
			{
				Say($"⚠️ [{r.RuleId}] {r.RuleName} — no auto-fix available");
			}

			Say($"ℹ️ {remaining.Count} issue(s) require manual fix. Generating AI prompt...");
			item.GeneratedPrompt = DashboardService.GenerateRemediationPromptForFailures(row, remaining, includeInfo: false);
		}
		else if (row.TotalFailures == 0)
		{
			Say("🎉 No remaining issues — all rules pass.");
		}
	}

	private async Task ReassessAfterFixAsync(RepositoryDashboardRow row, CancellationToken cancellationToken)
	{
		Say("▶ Re-assessing...");

		// The client is what lets the local assessment read the repository's inbox, so a
		// re-assessment after a fix reports the same issue state a fresh one would.
		await dashboard.AssessLocalRepositoryAsync(
			row,
			cancellationToken,
			await CreateGitHubClientAsync().ConfigureAwait(false)).ConfigureAwait(false);
		cache.UpsertRow(row);
	}

	/// <summary>
	/// Applies the auto-remediations of one assessment category to a repository, then re-assesses it.
	/// </summary>
	/// <param name="item">The item naming the repository and, via <c>category</c>, which category to fix.</param>
	/// <param name="cancellationToken">Signalled when the user stops the item.</param>
	private async Task FixCategoryAsync(WorkItem item, CancellationToken cancellationToken)
	{
		var row = RowFor(item);
		if (row is null)
		{
			SayRepositoryGone(item);
			return;
		}

		var category = Enum.Parse<AssessmentCategory>(item.Descriptor.Parameter("category")!);
		Say($"▶ Fixing {category}...");

		await RunStoppableFixAsync(
			item,
			row,
			null,
			() => dashboard.ApplyCategoryRemediationsAsync(row, category, Say, cancellationToken),
			count => $"✅ Applied {count} remediation(s) for {category}",
			null,
			cancellationToken).ConfigureAwait(false);
	}
}
