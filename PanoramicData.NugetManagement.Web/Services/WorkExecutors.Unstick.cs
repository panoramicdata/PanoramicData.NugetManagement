using System.Globalization;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

public sealed partial class WorkExecutors
{
	/// <summary>What a build and test of the uncommitted changes concluded.</summary>
	/// <param name="Passed">Whether the changes are safe to commit.</param>
	/// <param name="Summary">What to tell the model, or the user, about it.</param>
	private sealed record UnstickCheck(bool Passed, string Summary);

	/// <summary>
	/// Gets one clone out from behind uncommitted changes that stop it syncing.
	/// </summary>
	/// <remarks>
	/// Order matters, and each step is the cheapest thing that could end the problem. The changes are built
	/// and tested as they stand, because most are fine and only needed committing. Only if they are not does
	/// the local model get involved, confined to the changed files, with a way to put a file back. And only
	/// if the model cannot manage either is the work stashed — set aside, never discarded — which is what
	/// lets the clone sync at all. Nothing here can lose work: the worst outcome is a line in
	/// <c>git stash list</c>.
	/// <para>
	/// A test that fails on the changed tree only counts against the changes if it passed on the committed
	/// one, and that baseline is measured lazily: it costs a second test run, which is minutes in a library
	/// whose tests call a live service, so it is paid only when something fails.
	/// </para>
	/// </remarks>
	/// <param name="item">The item naming the repository to unstick.</param>
	/// <param name="progress">Reports the model's progress while it works.</param>
	/// <param name="cancellationToken">Signalled when the user stops the item.</param>
	private async Task UnstickWithAiAsync(WorkItem item, IProgress<string> progress, CancellationToken cancellationToken)
	{
		var row = RowFor(item);
		if (row is null)
		{
			SayRepositoryGone(item);
			return;
		}

		if (row.LocalPath is null || !row.IsClonedLocally)
		{
			Say($"⏭️ {row.RepositoryFullName} is not cloned locally, so there is nothing to unstick.");
			return;
		}

		try
		{
			await dashboard.RefreshGitStatusAsync(row, cancellationToken).ConfigureAwait(false);

			if (row.IsWorkingTreeClean != false)
			{
				Say("✅ The working tree is already clean.");
				item.Succeeded = await SyncAfterUnstickAsync(row, cancellationToken).ConfigureAwait(false);
				return;
			}

			var changed = await dashboard
				.GetWorkingTreeStatusPreviewAsync(row, int.MaxValue, cancellationToken)
				.ConfigureAwait(false);

			Say($"▶ {changed.Count} uncommitted change(s) in {row.RepositoryFullName} are stopping it syncing:");
			foreach (var line in changed.Take(12))
			{
				Say($"  {line}");
			}

			if (changed.Count > 12)
			{
				Say($"  ...and {changed.Count - 12} more.");
			}

			item.Succeeded = await JudgeAndDeliverUnstickAsync(item, row, changed, progress, cancellationToken).ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{
			Say("⏹️ Stopped. Any changes still in the working tree are left as they are.");
			throw;
		}
		catch (Exception ex)
		{
			Say($"❌ Error: {ex.Message}");
			item.Succeeded = false;
		}
	}

	private sealed class TestBaseline
	{
		public IReadOnlySet<string>? Value { get; set; }
	}

	private async Task<bool> JudgeAndDeliverUnstickAsync(
		WorkItem item,
		RepositoryDashboardRow row,
		IReadOnlyList<string> changed,
		IProgress<string> progress,
		CancellationToken cancellationToken)
	{
		var baseline = new TestBaseline();

		Say("🔨 Building and testing the changes as they stand...");
		var check = await JudgeUnstickAsync(row, baseline, cancellationToken).ConfigureAwait(false);

		var resolved = check.Passed;

		if (resolved)
		{
			Say($"✅ {check.Summary} Committing them as they are.");
		}
		else
		{
			Say($"⚠️ These changes are not safe to commit as they are: {FirstLine(check.Summary)}");

			resolved = await RepairUncommittedWithModelAsync(
					item,
					row,
					changed,
					check.Summary,
					token => JudgeUnstickAsync(row, baseline, token),
					progress,
					cancellationToken)
				.ConfigureAwait(false);
		}

		var pushed = resolved
			&& await DeliverUnstuckChangesAsync(item, row, changed, baseline.Value ?? new HashSet<string>(), cancellationToken)
				.ConfigureAwait(false);

		if (!pushed)
		{
			await SetChangesAsideAsync(row).ConfigureAwait(false);
		}

		return await SyncAfterUnstickAsync(row, cancellationToken).ConfigureAwait(false);
	}

	private async Task<UnstickCheck> JudgeUnstickAsync(RepositoryDashboardRow row, TestBaseline baseline, CancellationToken token)
	{
		var buildOutput = new List<string>();
		await dashboard.BuildAsync(row, buildOutput.Add, token, restore: true).ConfigureAwait(false);

		var built = row.Status == PackageStatus.BuildSucceeded;
		RememberBuildResult(row, built ? RepositoryBuildState.Succeeded : RepositoryBuildState.Failed);

		if (!built)
		{
			return new UnstickCheck(false, SummariseRun("Build", false, buildOutput));
		}

		var testOutput = new List<string>();
		await dashboard.RunTestsAsync(row, testOutput.Add, token, sandbox: true, null).ConfigureAwait(false);

		if (row.Status == PackageStatus.TestsPassed)
		{
			return new UnstickCheck(true, "The build succeeds and the tests pass.");
		}

		var failed = CoverageMeasurement.ParseFailedTests(string.Join('\n', testOutput));

		if (failed.Count == 0)
		{
			return new UnstickCheck(false, SummariseRun("Tests", false, testOutput));
		}

		baseline.Value ??= await MeasureTestBaselineAsync(row, token).ConfigureAwait(false);

		var added = failed
			.Where(name => !baseline.Value.Contains(name))
			.Order(StringComparer.Ordinal)
			.ToList();

		return added.Count == 0
			? new UnstickCheck(
				true,
				$"{failed.Count.ToString(CultureInfo.InvariantCulture)} test(s) fail, and every one failed before "
				+ "these changes too.")
			: new UnstickCheck(
				false,
				"These tests passed before the changes and fail now: "
				+ $"{string.Join(", ", added.Take(10))}.\n{SummariseRun("Tests", false, testOutput)}");
	}

	private static string FirstLine(string text)
		=> text.Split('\n', 2)[0].Trim();

	/// <summary>
	/// Which tests fail on the last commit, found by setting the uncommitted changes aside for the duration.
	/// </summary>
	/// <remarks>
	/// The changes are stashed and brought straight back in a <c>finally</c>, so a failure or a stop in the
	/// middle cannot leave them in the stash unannounced. If the stash itself fails the baseline is empty,
	/// which is the cautious answer: every failing test then counts against the changes.
	/// </remarks>
	private async Task<IReadOnlySet<string>> MeasureTestBaselineAsync(RepositoryDashboardRow row, CancellationToken cancellationToken)
	{
		Say("🧪 Some tests fail. Finding out which of them already failed before these changes...");

		var (stashed, stashOutput) = await localRepo
			.StashLocalChangesAsync(row.RepositoryFullName, "unstick: measuring which tests already fail", cancellationToken)
			.ConfigureAwait(false);

		if (!stashed)
		{
			Say($"⚠️ Could not set the changes aside to measure that ({FirstLine(stashOutput)}). Counting every failure against them.");
			return new HashSet<string>();
		}

		try
		{
			var buildOutput = new List<string>();
			await dashboard.BuildAsync(row, buildOutput.Add, cancellationToken, restore: true).ConfigureAwait(false);

			if (row.Status != PackageStatus.BuildSucceeded)
			{
				Say("ℹ️ The last commit does not build here either, so no test can be said to have passed on it.");
				return new HashSet<string>();
			}

			var testOutput = new List<string>();
			await dashboard.RunTestsAsync(row, testOutput.Add, cancellationToken, sandbox: true, null).ConfigureAwait(false);

			var failed = CoverageMeasurement.ParseFailedTests(string.Join('\n', testOutput));
			Say($"ℹ️ {failed.Count.ToString(CultureInfo.InvariantCulture)} test(s) already fail on the last commit.");
			return failed;
		}
		finally
		{
			var (restored, popOutput) = await localRepo
				.PopStashAsync(row.RepositoryFullName, CancellationToken.None)
				.ConfigureAwait(false);

			Say(restored
				? "↩️ The changes are back in the working tree."
				: $"⚠️ Could not bring the changes back automatically ({FirstLine(popOutput)}). They are in the newest entry of "
					+ $"`git stash list` in {row.LocalPath}.");
		}
	}

	private AiFixToolbox CreateRepairToolbox(RepositoryDashboardRow row, IReadOnlyList<string> files, IReadOnlyList<string> folders)
		=> new(
			row.LocalPath!,
			build: BuildTool(row),
			writablePaths: files.Count + folders.Count == 0 ? null : files,
			writableFolders: folders.Count == 0 ? null : folders,

			// The oracle runs the tests, with the baseline; a bare run_tests would show the model failures it
			// did not cause, which is how a session once came to edit a library's integration tests.
			offerRunTests: false,
			restoreFile: (path, token) => localRepo.RestoreFileAsync(row.RepositoryFullName, path, token));
}
