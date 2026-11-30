using System.Globalization;
using Octokit;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Services.AiChange;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The fixwithaiissue members of <see cref="WorkExecutors"/>.</summary>
public partial class WorkExecutors
{
	/// <summary>
	/// Acts on the brief one analysis produced, seeing the brief and never the issue.
	/// </summary>
	/// <remarks>
	/// Two things make this different from a rule-driven fix. The session may write only the files the
	/// brief named, because there is no rule to notice it wandering; and a failed attempt is undone,
	/// because a rule-driven mess announces itself at the next assessment while this one would not.
	/// </remarks>
	private async Task FixWithAiIssueAsync(
		WorkItem item,
		IProgress<string> progress,
		CancellationToken cancellationToken)
	{
		if (ResolveOllamaIssueTarget(item) is not { } target)
		{
			return;
		}

		var (row, issueNumber, _) = target;

		if (row.LocalPath is null || !row.IsClonedLocally)
		{
			Say($"⏭️ {row.RepositoryFullName} is not cloned locally, and the model edits files on disk.");
			return;
		}

		if (PlanIssueFix(row, issueNumber) is not { } plan)
		{
			return;
		}

		try
		{
			await RunIssueFixAsync(item, progress, row, plan, issueNumber, cancellationToken).ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{
			Say($"⏹️ Stopped the fix for #{issueNumber}.");
			throw;
		}
	}

	private async Task RunIssueFixAsync(
		WorkItem item,
		IProgress<string> progress,
		RepositoryDashboardRow row,
		IssueFixPlan plan,
		int issueNumber,
		CancellationToken cancellationToken)
	{
		var ollama = runtimeSettings.Ollama;
		var brief = plan.Brief;

		using var client = CreateOllamaClient(ollama);

		await RecordPreExistingChangesAsync(item, row.LocalPath!, cancellationToken).ConfigureAwait(false);

		var fixOptions = new AiFixOptions
		{
			MaxTurnsPerAttempt = ollama.MaxTurnsPerAttempt,
			MaxAttempts = ollama.MaxAttemptsPerRule
		};

		using var redLog = OpenSessionLog(row.RepositoryFullName, $"issue-{issueNumber}-red");
		using var fixLog = OpenSessionLog(row.RepositoryFullName, $"issue-{issueNumber}-fix");

		var fixPrompt = IssueFixPrompt.BuildTask(brief, row.RepositoryFullName, issueNumber);

		LogSessionStart(
			fixLog,
			new AiFixRequest(row.RepositoryFullName, $"issue-{issueNumber}", $"Issue #{issueNumber}", fixPrompt, AiFixPrompt.SystemPrompt),
			ollama,
			fixOptions,
			brief.Paths);

		item.Transcript.Append(WorkLineKind.Prompt, $"System prompt:\n{AiFixPrompt.SystemPrompt}");
		item.Transcript.Append(WorkLineKind.Prompt, $"Task:\n{fixPrompt}");

		Say($"▶ #{issueNumber} on {row.RepositoryFullName} via {ollama.Model}: a failing test first in "
			+ $"{string.Join(", ", plan.TestFolders)}, then a fix writing only {string.Join(", ", brief.Paths)}.");

		// The model's server is held by the decorator around each call into the model, and not by this
		// method: delivery waits for CI, which can take half an hour, and that must not idle the GPU.
		var work = new GatedAiChangeWork(
			new AiSessionChangeWork(
				NewIssueSession(item, progress, client, ollama, fixOptions, CreateRedToolbox(row, plan), redLog),
				NewIssueSession(item, progress, client, ollama, fixOptions, CreateFixToolbox(row, plan), fixLog),

				// The report as the model sees it: the brief's paraphrase, never the reporter's own words.
				$"Goal: {brief.Goal}\nDone looks like: {brief.ExpectedEndState}",
				fixPrompt,
				AiFixPrompt.SystemPrompt,
				CreateIssueOracle(row).CheckAsync,
				token => CheckIssueTestCompilesAsync(row, token)),
			ollamaGate);

		await DeliverIssueFixAsync(item, row, plan, work, issueNumber, cancellationToken).ConfigureAwait(false);
	}

	private AiFixSession NewIssueSession(
		WorkItem item,
		IProgress<string> progress,
		Ollama.Api.OllamaClient client,
		OllamaOptions ollama,
		AiFixOptions fixOptions,
		AiFixToolbox toolbox,
		AiSessionLog log)
		=> new(
			new OllamaChatModel(client, ollama.Model!, ollama.ContextWindow, ollama.ToDirect()),
			toolbox,
			fixOptions,
			Say,
			AiTranscriptSink.For(item.Transcript),
			log,
			onStatus: progress.Report);

	private async Task DeliverIssueFixAsync(
		WorkItem item,
		RepositoryDashboardRow row,
		IssueFixPlan plan,
		IAiChangeWork work,
		int issueNumber,
		CancellationToken cancellationToken)
	{
		var brief = plan.Brief;
		var (owner, name) = SplitFullName(row.RepositoryFullName);

		var change = new AiChangeRequest(
			owner,
			name,
			AiChangeKind.IssueFix,
			AiChangePipelineFactory.Slug($"issue {issueNumber}", Guid.NewGuid().ToString("N")[..6]),
			$"Fix #{issueNumber}: {AiChangePipelineFactory.Shorten(brief.Goal, 60)}",
			issueNumber,
			RequiresRedTest: IssueAutonomyGate.RequiresRedTest);

		var pipeline = AiChangePipelineFactory.Create(
			new LocalRepoAiChangeGit(row.LocalPath!, row.RepositoryFullName),
			new DashboardAiChangeTests(dashboard, localRepo, row, row.RepositoryFullName),
			work,
			new OctokitGitHubWriteApi(await CreateGitHubClientAsync().ConfigureAwait(false)),
			AiChangePipelineFactory.IssueFixLimits(brief.Paths, plan.TestFolders),
			KeepDeliveredChange(item, row.LocalPath!));

		var delivery = await pipeline.RunAsync(change, Say, cancellationToken).ConfigureAwait(false);
		NoteDeliveryOutcome(item, row, delivery);

		await dashboard.RefreshGitStatusAsync(row, CancellationToken.None).ConfigureAwait(false);
		cache.UpsertRow(row);
	}

	/// <summary>Works out what an issue fix may touch, saying why and returning null when it cannot go ahead.</summary>
	private IssueFixPlan? PlanIssueFix(RepositoryDashboardRow row, int issueNumber)
	{
		var brief = row.OpenIssues.FirstOrDefault(candidate => candidate.Number == issueNumber)?.Analysis?.Brief;

		if (brief is null)
		{
			Say($"⏭️ #{issueNumber} has no fix brief any more.");
			return null;
		}

		// Screened again here, and not only at the gate. The clone moves — another session commits, a
		// remediation rewrites a file, a branch changes underneath — and the allowlist this session is
		// about to be handed must describe the repository as it is now, not as it was when a model
		// looked at it.
		var screen = IssuePathScreen.Screen(row.LocalPath!, brief.Paths, RemediationOwnedPaths(row));

		if (!screen.Accepted)
		{
			Say($"⏭️ #{issueNumber}: {screen.Refusal}");
			return null;
		}

		// The reproducing test goes in the test project, and only there: the red-test step may add new test
		// files and nothing else, so a bug cannot be "reproduced" by editing the code it is meant to
		// exercise. A repository with no test project has nowhere to put one; it gets a project from the
		// TST-01 rule fix first, which is told how this estate builds one.
		var testProjects = CoverageMeasurement.FindTestProjects(row.LocalPath!);

		if (testProjects.Count == 0)
		{
			Say($"⏭️ #{issueNumber}: {row.RepositoryFullName} has no test project, so there is nowhere to write a "
				+ "failing test. Fix TST-01 first.");
			return null;
		}

		var testFolders = testProjects
			.Select(project => (Path.GetDirectoryName(project) ?? string.Empty).Replace('\\', '/'))
			.Where(folder => folder.Length > 0)
			.Distinct(StringComparer.OrdinalIgnoreCase)
			.ToList();

		return new IssueFixPlan(brief, testProjects, testFolders);
	}

	/// <summary>
	/// Resolves the repository, issue number and Ollama configuration an issue item runs against,
	/// saying why and returning null when it cannot run.
	/// </summary>
	private (RepositoryDashboardRow Row, int IssueNumber, OllamaOptions Ollama)? ResolveOllamaIssueTarget(WorkItem item)
	{
		var row = RowFor(item);

		if (row is null)
		{
			SayRepositoryGone(item);
			return null;
		}

		var issueNumber = int.Parse(item.Descriptor.Parameter("issueNumber")!, CultureInfo.InvariantCulture);
		var ollama = runtimeSettings.Ollama;

		if (!ollama.IsConfigured)
		{
			Say("⚠️ No Ollama server is configured — set one under Settings, Ollama Config.");
			return null;
		}

		return (row, issueNumber, ollama);
	}

	private static Ollama.Api.OllamaClient CreateOllamaClient(OllamaOptions ollama)
		=> new(new Ollama.Api.OllamaClientOptions
		{
			Uri = new Uri(ollama.BaseUrl!),
			ApiKey = ollama.ApiKey,
			Timeout = TimeSpan.FromMilliseconds(ollama.RequestTimeoutMs)
		});

	private Func<CancellationToken, Task<string>> BuildTool(RepositoryDashboardRow row)
		=> async token =>
		{
			var captured = new List<string>();
			await dashboard.BuildAsync(row, captured.Add, token, restore: true).ConfigureAwait(false);
			return SummariseRun("Build", row.Status == PackageStatus.BuildSucceeded, captured);
		};

	private Func<CancellationToken, Task<string>> TestTool(RepositoryDashboardRow row)
		=> async token =>
		{
			var captured = new List<string>();
			await dashboard.RunTestsAsync(row, captured.Add, token, sandbox: true, null).ConfigureAwait(false);
			return SummariseRun("Tests", row.Status == PackageStatus.TestsPassed, captured);
		};

	// Two toolboxes because the two steps may write different things: the first only new files in
	// the test folders, the second only the files the brief named.

	private AiFixToolbox CreateRedToolbox(RepositoryDashboardRow row, IssueFixPlan plan)
		=> new(
			row.LocalPath!,
			build: BuildTool(row),
			test: TestTool(row),
			writableFolders: plan.TestFolders,
			newFilesOnly: true,
			afterWrite: (path, token) => BuildFeedbackAsync(row.LocalPath!, plan.TestProjects, path, token));

	private AiFixToolbox CreateFixToolbox(RepositoryDashboardRow row, IssueFixPlan plan)
		=> new(
			row.LocalPath!,
			build: BuildTool(row),
			test: TestTool(row),
			writablePaths: plan.Brief.Paths);

	private IssueFixOracle CreateIssueOracle(RepositoryDashboardRow row)
		=> new(
			async token =>
			{
				var captured = new List<string>();
				await dashboard.BuildAsync(row, captured.Add, token, restore: true).ConfigureAwait(false);
				return new IssueFixCheckStep(
					row.Status == PackageStatus.BuildSucceeded, string.Join("\n", captured));
			},
			async token =>
			{
				var captured = new List<string>();
				await dashboard.RunTestsAsync(row, captured.Add, token, sandbox: true, null).ConfigureAwait(false);
				return new IssueFixCheckStep(
					row.Status == PackageStatus.TestsPassed, string.Join("\n", captured));
			});

	private async Task<AiRuleCheck> CheckIssueTestCompilesAsync(RepositoryDashboardRow row, CancellationToken token)
	{
		var captured = new List<string>();
		await dashboard.BuildAsync(row, captured.Add, token, restore: true).ConfigureAwait(false);
		var built = row.Status == PackageStatus.BuildSucceeded;

		return new AiRuleCheck(built, built ? "The test project builds." : string.Join('\n', captured.TakeLast(30)));
	}
}
