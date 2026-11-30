using System.Globalization;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

public sealed partial class WorkExecutors
{
	/// <summary>
	/// TST-10 is the one remotely graded rule that can be measured locally: the same tests, run
	/// under coverage, give a figure close to the one Codacy will later report. Measured before the
	/// model starts, so it is told where it stands and a repository that cannot be measured is
	/// declined now rather than after twelve turns of writing tests nothing can score.
	/// </summary>
	/// <returns>False when the session must not start.</returns>
	private async Task<bool> PrepareCoverageAsync(RuleFixContext fix, CancellationToken cancellationToken)
	{
		var row = fix.Row;
		fix.CoverageMode = string.Equals(fix.RuleId, "TST-10", StringComparison.OrdinalIgnoreCase);
		fix.KnownFailures = new HashSet<string>();

		if (!fix.CoverageMode)
		{
			return true;
		}

		fix.TestProjects = CoverageMeasurement.FindTestProjects(row.LocalPath!);

		fix.TestFolders =
		[
			.. fix.TestProjects
				.Select(project => (Path.GetDirectoryName(project) ?? string.Empty).Replace('\\', '/'))
				.Where(folder => folder.Length > 0)
				.Distinct(StringComparer.OrdinalIgnoreCase)
		];

		if (fix.TestFolders.Count == 0)
		{
			Say($"⏭️ {row.RepositoryFullName} has no test project to add tests to, so coverage cannot be raised here.");
			return false;
		}

		Say("📏 Measuring coverage before the model starts...");
		fix.Baseline = await CoverageMeasurement.MeasureAsync(row.LocalPath!, null, cancellationToken).ConfigureAwait(false);

		if (fix.Baseline.Report is null)
		{
			Say($"⏭️ Coverage cannot be measured locally: {fix.Baseline.Problem}");
			return false;
		}

		fix.CoverageNow = CoverageStatus(fix.Baseline);

		Say($"📏 {fix.Baseline.Report.LinePercent.ToString("0.0", CultureInfo.InvariantCulture)}% to start, aiming for "
			+ $"{_coverageTarget.ToString("0", CultureInfo.InvariantCulture)}%.");

		// What already fails here, before the model has touched anything. CI gives these tests the
		// credentials this sandbox withholds, so they fail in both worlds for a reason that has nothing
		// to do with coverage — and are told to the model as known, not left for it to discover.
		fix.KnownFailures = fix.Baseline.FailedTests ?? new HashSet<string>();
		return true;
	}

	/// <summary>
	/// A file graded down for duplication is repeated across files, so editing it alone cannot fix it, and
	/// the only local check — does it build — passes for a change that joins two lines. Measured here
	/// instead, so the session is told where the repeats are, may touch the files that share them, and is
	/// judged on whether the file really became less repetitive. Aruba.Api's interfaces were "fixed" three
	/// and four times each by reformatting, and graded F every time.
	/// </summary>
	private async Task PrepareDuplicationAsync(RuleFixContext fix, CancellationToken cancellationToken)
	{
		var targetPath = fix.TargetPath;

		if (!string.Equals(fix.RuleId, "CQ-06", StringComparison.OrdinalIgnoreCase) || targetPath is not { Length: > 0 })
		{
			return;
		}

		var localPath = fix.Row.LocalPath!;
		var measured = await Task.Run(() => DuplicationMeasurement.Measure(localPath, targetPath, DuplicationMeasurement.DefaultMinTokens), cancellationToken)
			.ConfigureAwait(false);

		// Below this the grade is about something else — complexity, an issue — and a duplication check
		// would reject a change that was right.
		if (measured is { Percent: >= 15 })
		{
			fix.DuplicationBefore = measured;
			Say($"📏 {targetPath} is {measured.Percent.ToString("0", CultureInfo.InvariantCulture)}% repeated by a local "
				+ $"measure, across {measured.PeerFiles.Count.ToString(CultureInfo.InvariantCulture)} other file(s).");
		}
	}

	private AiFixToolbox CreateRuleToolbox(RuleFixContext fix)
	{
		var row = fix.Row;
		var coverageMode = fix.CoverageMode;

		return new AiFixToolbox(
			row.LocalPath!,
			build: BuildTool(row),
			test: TestTool(row),
			// Confined to the test project, so "raising coverage" cannot be done by deleting the code
			// that is uncovered or by editing it until it is easy to cover.
			writableFolders: WritableFolders(fix),

			// The file and the files that share its repeats, and nothing else: moving a repeat into one place
			// means changing every copy.
			writablePaths: fix.DuplicationBefore is { } duplication ? [fix.TargetPath!, .. duplication.PeerFiles] : null,
			coverage: coverageMode ? token => MeasureCoverageAsync(fix, token) : null,

			// Only new files: "add tests" is not a licence to change the ones that exist.
			newFilesOnly: coverageMode || fix.DuplicationBefore is not null,

			// Whether the test project still compiles, said in the result of the write that broke it.
			afterWrite: coverageMode
				? (path, token) => BuildFeedbackAsync(row.LocalPath!, fix.TestProjects, path, token)
				: null,

			// Not offered where the check already runs the tests for the model: in a repository whose tests call
			// a live service each run is minutes, and one session spent twenty-four of them on six calls that
			// could not change anything it was able to do.
			offerRunTests: !(IsRemotelyGraded(fix.RuleId) && !coverageMode));
	}

	private static IReadOnlyList<string>? WritableFolders(RuleFixContext fix)
	{
		if (fix.CoverageMode)
		{
			return fix.TestFolders;
		}

		var targetFolder = fix.DuplicationBefore is not null ? Path.GetDirectoryName(fix.TargetPath)?.Replace('\\', '/') : null;
		return targetFolder is { Length: > 0 } ? [targetFolder] : null;
	}

	private static async Task<string> MeasureCoverageAsync(RuleFixContext fix, CancellationToken token)
	{
		var run = await CoverageMeasurement.MeasureAsync(fix.Row.LocalPath!, null, token).ConfigureAwait(false);
		fix.CoverageNow = CoverageStatus(run);

		return DescribeCoverage(run, fix.KnownFailures);
	}

	/// <summary>
	/// A coverage session that falls short has usually still done most of the work, and throwing it
	/// all away makes the next attempt start from nothing. If what is left compiles, passes, and has
	/// moved the figure, it is progress, and keeping it is what lets the estate climb in steps.
	/// </summary>
	private Func<Task<string?>>? CreateProgressCheck(RuleFixContext fix)
	{
		if (!fix.CoverageMode || fix.Baseline?.Report is not { } startingPoint)
		{
			return null;
		}

		return () => MeasureKeptProgressAsync(fix, startingPoint);
	}

	private static async Task<string?> MeasureKeptProgressAsync(RuleFixContext fix, CoberturaReport startingPoint)
	{
		if (fix.Toolbox!.FilesWritten.Count == 0)
		{
			return null;
		}

		var final = await CoverageMeasurement.MeasureAsync(fix.Row.LocalPath!, null, CancellationToken.None).ConfigureAwait(false);
		return DescribeKeptProgress(startingPoint, final, fix.KnownFailures);
	}

	internal static string? DescribeKeptProgress(CoberturaReport startingPoint, CoverageRun final, IReadOnlySet<string> knownFailures)
	{
		if (final.Report is not { } reached
			|| !(final.TestsPassed || OnlyKnownFailures(final, knownFailures))
			|| reached.LinePercent < startingPoint.LinePercent + _coverageProgressWorthKeeping)
		{
			return null;
		}

		return $"{startingPoint.LinePercent.ToString("0.0", CultureInfo.InvariantCulture)}% to {reached.LinePercent.ToString("0.0", CultureInfo.InvariantCulture)}%";
	}

	/// <summary>
	/// Notes which tests already fail, before the model changes anything, so a later failure can be told
	/// apart from one it caused. Only worth the time where the check will use it: a remote rule that is
	/// not the coverage one, in a repository that builds.
	/// </summary>
	private async Task PrepareTestBaselineAsync(RuleFixContext fix, CancellationToken cancellationToken)
	{
		var row = fix.Row;

		// Noted before the model touches anything. A repository that already fails to build cannot be
		// held to a build it never had, and would trap the session in a correction it cannot satisfy.
		fix.BuildWasBroken = row.LastBuildState == RepositoryBuildState.Failed;
		fix.Playbook = playbooks.For(fix.RuleId);

		// A rule graded on the published branch cannot answer whether this clone improved, so the
		// loop is told to stop asking it. Retrying is pointless for the same reason: the correction
		// fed back would be the same sentence every time.
		fix.RecordRemotelyGraded(IsRemotelyGraded(fix.RuleId));
		fix.VerifyTests = fix.RemotelyGraded && !fix.CoverageMode && !fix.BuildWasBroken;

		if (!fix.VerifyTests)
		{
			return;
		}

		Say("🧪 Noting which tests already fail here, before the model starts...");

		var buildOutput = new List<string>();
		await dashboard.BuildAsync(row, buildOutput.Add, cancellationToken, restore: true).ConfigureAwait(false);

		if (row.Status != PackageStatus.BuildSucceeded)
		{
			fix.VerifyTests = false;
			return;
		}

		var testOutput = new List<string>();
		await dashboard.RunTestsAsync(row, testOutput.Add, cancellationToken, sandbox: true, null).ConfigureAwait(false);
		fix.TestBaseline = CoverageMeasurement.ParseFailedTests(string.Join('\n', testOutput));
	}
}
