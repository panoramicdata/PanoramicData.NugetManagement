using System.Globalization;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Services.AiChange;

namespace PanoramicData.NugetManagement.Web.Services;

public sealed partial class WorkExecutors
{
	/// <summary>
	/// Lets the local model repair the uncommitted changes, confined to the files they touch.
	/// </summary>
	/// <returns>Whether the tree now builds and passes, and so is safe to commit.</returns>
	private async Task<bool> RepairUncommittedWithModelAsync(
		WorkItem item,
		RepositoryDashboardRow row,
		IReadOnlyList<string> changed,
		string problem,
		Func<CancellationToken, Task<UnstickCheck>> judge,
		IProgress<string> progress,
		CancellationToken cancellationToken)
	{
		var ollama = runtimeSettings.Ollama;

		if (!ollama.IsConfigured)
		{
			Say("ℹ️ No Ollama server is configured, so nothing can repair them.");
			return false;
		}

		var (files, folders) = UnstickPrompt.PathsIn(changed);
		var succeeded = false;
		AiFixToolbox? toolbox = null;

		try
		{
			Say($"⏳ Waiting for the model ({ollama.Model})...");
			using var hold = await ollamaGate.EnterAsync(cancellationToken).ConfigureAwait(false);

			toolbox = CreateRepairToolbox(row, files, folders);

			var request = new AiFixRequest(
				row.RepositoryFullName,
				"unstick",
				"Uncommitted changes",
				UnstickPrompt.BuildTask(row.RepositoryFullName, changed, problem),
				AiFixPrompt.SystemPrompt);

			succeeded = await RunRepairSessionAsync(item, row, toolbox, request, [.. files, .. folders], judge, progress, cancellationToken)
				.ConfigureAwait(false);

			return succeeded;
		}
		finally
		{
			if (!succeeded && toolbox is not null)
			{
				// Back to the uncommitted state this item found, not to the last commit: the stash that
				// follows takes whatever is there, and a half-repair would only make that harder to read.
				var restored = toolbox.Undo();
				if (restored > 0)
				{
					Say($"↩️ Put {restored} file(s) back as the model found them.");
				}
			}
		}
	}

	private async Task<bool> RunRepairSessionAsync(
		WorkItem item,
		RepositoryDashboardRow row,
		AiFixToolbox toolbox,
		AiFixRequest request,
		IReadOnlyList<string> paths,
		Func<CancellationToken, Task<UnstickCheck>> judge,
		IProgress<string> progress,
		CancellationToken cancellationToken)
	{
		var ollama = runtimeSettings.Ollama;

		using var client = CreateOllamaClient(ollama);

		var fixOptions = new AiFixOptions
		{
			MaxTurnsPerAttempt = ollama.MaxTurnsPerAttempt,
			MaxAttempts = ollama.MaxAttemptsPerRule,
			TimeBudget = _sessionTimeBudget
		};

		using var sessionLog = OpenSessionLog(row.RepositoryFullName, "unstick");

		var session = new AiFixSession(
			new OllamaChatModel(client, ollama.Model!, ollama.ContextWindow, ollama.ToDirect()),
			toolbox,
			fixOptions,
			Say,
			AiTranscriptSink.For(item.Transcript),
			sessionLog,
			onStatus: progress.Report);

		LogSessionStart(sessionLog, request, ollama, fixOptions, paths);

		item.Transcript.Append(WorkLineKind.Prompt, $"System prompt:\n{request.SystemPrompt}");
		item.Transcript.Append(WorkLineKind.Prompt, $"Task:\n{request.Task}");

		Say($"▶ Repairing the uncommitted changes in {row.RepositoryFullName} via {ollama.Model}.");

		var outcome = await session
			.RunAsync(
				request,
				async token =>
				{
					var verdict = await judge(token).ConfigureAwait(false);
					Say(verdict.Passed ? $"   ✓ {verdict.Summary}" : $"   ⚠️ {FirstLine(verdict.Summary)}");
					return new AiRuleCheck(verdict.Passed, verdict.Summary);
				},
				cancellationToken)
			.ConfigureAwait(false);

		Say(outcome.Succeeded
			? "✅ The model got the changes building and passing."
			: "❌ The model could not get the changes building and passing.");

		return outcome.Succeeded;
	}

	/// <summary>
	/// Delivers changes that built and passed through the AI change pipeline: a branch, a pull request, CI and a merge.
	/// </summary>
	/// <param name="item">The work item, which keeps a copy of the change for the Changes tab.</param>
	/// <param name="row">The repository.</param>
	/// <param name="changed">The <c>git status --porcelain</c> lines of what is uncommitted.</param>
	/// <param name="knownFailures">Tests that already failed on the last commit, which do not count against the changes.</param>
	/// <param name="cancellationToken">Signalled when the user stops the item.</param>
	/// <returns>Whether the pull request was merged.</returns>
	/// <remarks>
	/// The same route every other AI-touched change takes, rather than a straight push to the default branch:
	/// these changes were made by tools nobody reviewed and, often, repaired by a model, which is exactly the
	/// case the pipeline's gates exist for. The pipeline puts the clone back to main whatever happens, and
	/// that discards an undelivered edit, so the changes are first recorded in the stash list — the tree
	/// untouched — and the entry is only dropped once they are safely merged.
	/// </remarks>
	private async Task<bool> DeliverUnstuckChangesAsync(
		WorkItem item,
		RepositoryDashboardRow row,
		IReadOnlyList<string> changed,
		IReadOnlySet<string> knownFailures,
		CancellationToken cancellationToken)
	{
		var snapshotName = $"unstick snapshot {DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} UTC";

		var snapshotted = await localRepo
			.SnapshotLocalChangesAsync(row.RepositoryFullName, snapshotName, CancellationToken.None)
			.ConfigureAwait(false);

		if (!snapshotted)
		{
			// Not delivered without a way back: a refusal here costs a retry, and losing the repair costs the repair.
			Say("⚠️ Could not make a safety copy of the changes, so they were not delivered.");
			return false;
		}

		var (files, folders) = UnstickPrompt.PathsIn(changed);

		// A folder git reported whole holds files the pipeline must be told about one by one.
		var owned = files
			.Concat(folders.SelectMany(folder =>
				Directory.EnumerateFiles(Path.Combine(row.LocalPath!, folder), "*", SearchOption.AllDirectories)
					.Select(file => Path.GetRelativePath(row.LocalPath!, file).Replace('\\', '/'))))
			.ToHashSet(StringComparer.OrdinalIgnoreCase);

		var outcome = await DeliverAiChangeAsync(
			item,
			row,
			AiChangeKind.RuleFix,
			"unstick",
			$"Commit reviewed remediation edits for {row.RepositoryFullName}",
			owned,
			knownFailures,
			cancellationToken).ConfigureAwait(false);

		if (outcome.Kind == AiChangeOutcomeKind.Merged)
		{
			await localRepo.DropSnapshotAsync(row.RepositoryFullName, snapshotName, CancellationToken.None).ConfigureAwait(false);
			Say($"✅ {outcome.Message}");
			return true;
		}

		Say($"⚠️ Not merged ({outcome.Kind}): {outcome.Message} The changes are kept in `git stash list` as \"{snapshotName}\".");
		return false;
	}

	/// <summary>
	/// Sets everything uncommitted aside in a git stash so the clone can sync, and says exactly where it went.
	/// </summary>
	private async Task SetChangesAsideAsync(RepositoryDashboardRow row)
	{
		var stamp = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

		var (stashed, output) = await localRepo
			.StashLocalChangesAsync(
				row.RepositoryFullName,
				$"unstick {stamp} UTC: uncommitted changes that could not be made to build and pass",
				CancellationToken.None)
			.ConfigureAwait(false);

		Say(stashed
			? "📦 Set the changes aside in a git stash — nothing was thrown away. To look at them: "
				+ $"`git stash list` and `git stash show -p` in {row.LocalPath}; to bring them back: `git stash pop`."
			: output.Contains("No local changes", StringComparison.OrdinalIgnoreCase)
				// Delivery puts the clone back to main when it fails, which empties the tree — but not before the
				// changes were copied into the stash list, so there is still nothing lost.
				? $"ℹ️ The working tree is already clean. Any changes it held are in `git stash list` in {row.LocalPath}."
				: $"⚠️ Could not set the changes aside: {FirstLine(output)}");

		await dashboard.RefreshGitStatusAsync(row, CancellationToken.None).ConfigureAwait(false);
	}

	/// <summary>Syncs the clone with its remote once it is clean, and reports where it stands.</summary>
	private async Task<bool> SyncAfterUnstickAsync(RepositoryDashboardRow row, CancellationToken cancellationToken)
	{
		var synced = await dashboard.GitSyncAsync(row, Say, cancellationToken).ConfigureAwait(false);

		Say(synced ? "✅ Git sync complete." : "❌ Git sync failed.");
		cache.UpsertRow(row);

		if (row.CurrentBranch is not null)
		{
			Say($"ℹ️ Branch: {row.CurrentBranch} | Clean: {row.IsWorkingTreeClean} | Synced: {row.IsSyncedWithOrigin}");
		}

		return synced;
	}
}
