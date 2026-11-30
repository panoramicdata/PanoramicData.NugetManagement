using System.Globalization;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

public sealed partial class WorkExecutors
{
	/// <summary>
	/// The line coverage a TST-10 session aims for locally, a little above Codacy's 60% so that a small
	/// difference in what each side counts does not leave a "finished" session short of the real bar.
	/// </summary>
	private const double _coverageTarget = 62;

	/// <summary>Turns a coverage session gets per attempt: reading, writing and measuring is many steps.</summary>
	private const int _coverageTurnsPerAttempt = 30;

	/// <summary>How many points of coverage a failed session must have added for its tests to be kept.</summary>
	private const double _coverageProgressWorthKeeping = 2;

	/// <summary>
	/// How long any other AI session may run in all, checks included. The one that prompted this ran thirty-four
	/// minutes on a change the model made in two, nearly all of it waiting for tests that call a live service.
	/// </summary>
	private static readonly TimeSpan _sessionTimeBudget = TimeSpan.FromMinutes(20);

	/// <summary>How long a coverage session may run in all, whatever its turns and attempts allow.</summary>
	private static readonly TimeSpan _coverageTimeBudget = TimeSpan.FromMinutes(25);

	/// <summary>
	/// Builds the test project a just-written file belongs to, and says whether it compiled.
	/// </summary>
	/// <returns>Null for anything that is not C# or belongs to no test project.</returns>
	private static async Task<string?> BuildFeedbackAsync(
		string cloneRoot,
		IReadOnlyList<string> testProjects,
		string writtenPath,
		CancellationToken cancellationToken)
	{
		if (!writtenPath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}

		var project = testProjects.FirstOrDefault(candidate =>
			writtenPath.StartsWith((Path.GetDirectoryName(candidate) ?? string.Empty).Replace('\\', '/') + "/", StringComparison.OrdinalIgnoreCase));

		if (project is null)
		{
			return null;
		}

		var (ok, text) = await LocalRepoService
			.RunCommandWithStreamingAsync(cloneRoot, "dotnet", ["build", project, "--nologo", "--verbosity", "quiet"], null, cancellationToken, null)
			.ConfigureAwait(false);

		if (ok)
		{
			return "It compiles.";
		}

		var errors = text.Split('\n')
			.Where(line => line.Contains(": error ", StringComparison.OrdinalIgnoreCase))
			.Select(line => line.Trim())
			.Distinct()
			.Take(12);

		return "IT DOES NOT COMPILE. Fix this before writing anything else:\n" + string.Join("\n", errors);
	}

	/// <summary>A coverage run as one phrase for the status line, for example "coverage 54.5% of 62%".</summary>
	private static string CoverageStatus(CoverageRun run)
		=> run.Report is null
			? "coverage not measurable"
			: $"coverage {run.Report.LinePercent.ToString("0.0", CultureInfo.InvariantCulture)}% of "
				+ $"{_coverageTarget.ToString("0", CultureInfo.InvariantCulture)}%";

	/// <summary>
	/// A coverage run as the model reads it: whether the tests passed, the figure, and where to look next.
	/// </summary>
	private static string DescribeCoverage(CoverageRun run, IReadOnlySet<string> knownFailures)
	{
		if (run.Report is null)
		{
			return $"Coverage could not be measured. {run.Problem}\n{run.OutputTail}".TrimEnd();
		}

		string tests;

		if (run.TestsPassed)
		{
			tests = "All tests passed.";
		}
		else if (OnlyKnownFailures(run, knownFailures))
		{
			// Said plainly, because a model shown a red test run will try to turn it green. These failed
			// before it wrote anything, for want of a credential or a service CI provides and this
			// sandbox deliberately does not — they are not its to fix, and not its to edit.
			tests = $"{run.FailedTests!.Count} test(s) fail, and every one of them failed before you started "
				+ "(they need a credential or a live service). Ignore them. Do not edit them.";
		}
		else
		{
			var added = (run.FailedTests ?? new HashSet<string>()).Where(name => !knownFailures.Contains(name)).Order().ToList();

			tests = (added.Count > 0
				? $"Tests that passed before now FAIL or are new and failing: {string.Join(", ", added)}. Fix those first.\n"
				: "The test run failed. Fix that first.\n")
				+ run.OutputTail;
		}

		return $"{tests}\n{run.Report.Describe(_coverageTarget)}";
	}

	/// <summary>
	/// Whether a failing test run failed only in tests that were already failing before the session.
	/// </summary>
	private static bool OnlyKnownFailures(CoverageRun run, IReadOnlySet<string> knownFailures)
		=> !run.TestsPassed
			&& run.Report is not null
			&& run.FailedTests is { Count: > 0 } failed
			&& failed.All(knownFailures.Contains);

	/// <summary>
	/// The success criterion for a TST-10 session: the tests pass, and the figure they produce is at the
	/// target.
	/// </summary>
	/// <remarks>
	/// A real measurement, so it can be failed with real information: how far short, and in which files,
	/// which is what the next attempt needs and what a rule that only says "no figure" never could.
	/// </remarks>
	private async Task<AiRuleCheck> CheckCoverageAsync(
		RepositoryDashboardRow row,
		AiFixToolbox toolbox,
		IReadOnlySet<string> knownFailures,
		Action<string> noteCoverage,
		CancellationToken cancellationToken)
	{
		if (toolbox.FilesWritten.Count == 0)
		{
			return new AiRuleCheck(false, "You have not written any test yet, so coverage has not changed.");
		}

		var run = await CoverageMeasurement.MeasureAsync(row.LocalPath!, null, cancellationToken).ConfigureAwait(false);
		noteCoverage(CoverageStatus(run));
		var testsFine = run.TestsPassed || OnlyKnownFailures(run, knownFailures);
		var passed = run.Report is not null && testsFine && run.Report.LinePercent >= _coverageTarget;

		Say(DescribeMeasurement(run, testsFine));

		return new AiRuleCheck(
			passed,
			passed
				? $"Local line coverage is {run.Report!.LinePercent.ToString("0.0", CultureInfo.InvariantCulture)}% and no test you could have affected fails."
				: DescribeCoverage(run, knownFailures));
	}

	internal static string DescribeMeasurement(CoverageRun run, bool testsFine)
	{
		if (run.Report is null)
		{
			return $"   ⚠️ Coverage could not be measured: {run.Problem}";
		}

		var tests = run.TestsPassed ? "tests pass." : testsFine ? "only already-failing tests fail." : "tests FAIL.";
		return $"   📏 {run.Report.LinePercent.ToString("0.0", CultureInfo.InvariantCulture)}% line coverage, {tests}";
	}

	/// <summary>
	/// How many diagnostic lines of a build or test run the model is shown.
	/// </summary>
	/// <remarks>
	/// Enough to fix what it broke, few enough to leave room for the task. A model that has caused
	/// forty errors has caused one error forty times.
	/// </remarks>
	private const int _diagnosticLineLimit = 30;

	/// <summary>
	/// Notes which files are already changed in the clone, and what they contain, so the Changes tab can
	/// label them pre-existing. Runs git off the calling thread. A baseline is only a label, so any
	/// failure leaves it empty rather than failing or delaying the fix.
	/// </summary>
	internal static async Task RecordPreExistingChangesAsync(WorkItem item, string clonePath, CancellationToken cancellationToken = default)
	{
		try
		{
			item.PreExistingChanges = await Task
				.Run(() => new CloneChangeReader().Baseline(clonePath), cancellationToken)
				.WaitAsync(cancellationToken)
				.ConfigureAwait(false);
		}
		// A cancelled fix stops now rather than after the baseline.
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			item.PreExistingChanges = new Dictionary<string, string>(StringComparer.Ordinal);
		}
	}

	/// <summary>
	/// What a build or test run says, in a form worth sending to a model and worth keeping in a
	/// transcript.
	/// </summary>
	/// <remarks>
	/// Two problems, one cause. The run's output used to go straight to <see cref="Say"/>, and
	/// <c>dotnet build --verbosity normal</c> prints every compiler command line it issues — thousands
	/// of lines of reference paths. A transcript holds five hundred lines, so one build erased the
	/// whole session from the pane it was meant to be read in.
	/// <para>
	/// Meanwhile the model was handed <c>row.StatusMessage</c>, which is the words "Build failed." and
	/// nothing else — so a model that had just broken the build was told only that it had, and its next
	/// turn was a guess. The errors are the one part of that output it can act on, so the errors are
	/// what it gets.
	/// </para>
	/// </remarks>
	private static string SummariseRun(string what, bool succeeded, List<string> output)
	{
		var verdict = succeeded ? $"{what} succeeded." : $"{what} failed.";

		if (succeeded)
		{
			return verdict;
		}

		var diagnostics = output
			.Where(line => line.Contains(": error ", StringComparison.OrdinalIgnoreCase)
				|| (line.Contains("failed:", StringComparison.OrdinalIgnoreCase)
					// A summary line reading "failed: 0" is the opposite of a diagnostic, and listing it
					// under "Tests failed." told a model the run had failed for no reason it could find.
					&& !line.Contains("failed: 0", StringComparison.OrdinalIgnoreCase))
				|| line.Contains("[FAIL]", StringComparison.OrdinalIgnoreCase))
			.Distinct(StringComparer.Ordinal)
			.Take(_diagnosticLineLimit)
			.ToList();

		if (diagnostics.Count > 0)
		{
			return $"{verdict}\n{string.Join("\n", diagnostics)}";
		}

		// Nothing recognisable as an error: no test failed, so the run stopped for another reason — a build
		// that broke before any test started, a crash, no tests found. The end of the output is where
		// that reason is, and it is better to show it than to say there is nothing to show.
		var tail = output
			.Where(line => !string.IsNullOrWhiteSpace(line))
			.TakeLast(_diagnosticLineLimit / 2)
			.ToList();

		return tail.Count == 0
			? $"{verdict} The run produced no output."
			: $"{verdict} No individual error was recognised. The end of the output was:\n{string.Join("\n", tail)}";
	}

	/// <summary>
	/// Whether the rule's verdict comes from a service reading the published branch.
	/// </summary>
	private static bool IsRemotelyGraded(string ruleId)
		=> PanoramicData.NugetManagement.Services.RuleRegistry.Rules
			.First(r => string.Equals(r.RuleId, ruleId, StringComparison.OrdinalIgnoreCase))
			is IRemotelyGraded;

	/// <summary>
	/// The success criterion for a rule that cannot be asked about the working tree: something was
	/// written, and the repository still builds.
	/// </summary>
	/// <remarks>
	/// A weaker claim than "the rule passes", and honestly so — nothing here can know whether Codacy
	/// will like the change. It is, though, the whole of what is knowable locally, and it separates the
	/// two failures that matter: a model that narrated for twelve turns and changed nothing, and one
	/// that changed something and broke the build. Both are caught; a plausible edit is kept and left
	/// for a person to read.
	/// <para>
	/// Tests are not run. A repository whose tests take ten minutes would spend them on every file of
	/// every Codacy fix, and a change that compiles is the bar this criterion is honest about clearing.
	/// </para>
	/// </remarks>
	/// <summary>
	/// The test classes that can have changed behaviour, when every file written is C# inside a test
	/// project; otherwise null, meaning run everything.
	/// </summary>
	/// <param name="cloneRoot">The repository clone.</param>
	/// <param name="written">The files written, relative to the clone.</param>
	internal static IReadOnlyList<string>? TestClassesAffectedBy(string cloneRoot, IReadOnlyCollection<string> written)
	{
		if (written.Count == 0 || written.Any(file => !file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)))
		{
			return null;
		}

		var folders = CoverageMeasurement.FindTestProjects(cloneRoot)
			.Select(project => (Path.GetDirectoryName(project) ?? string.Empty).Replace('\\', '/'))
			.Where(folder => folder.Length > 0)
			.ToList();

		if (written.Any(file => !folders.Any(folder => file.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase))))
		{
			return null;
		}

		var classes = written
			.Select(file => Path.Combine(cloneRoot, file))
			.Where(File.Exists)
			.SelectMany(path => CoverageMeasurement.ClassesDeclaredIn(File.ReadAllText(path)))
			.Distinct(StringComparer.Ordinal)
			.ToList();

		return classes.Count == 0 ? null : classes;
	}


	internal static string DescribeFix(string ruleId, int appliedCount)
		=> appliedCount > 0 ? $"✅ Fixed {ruleId}" : $"⚠️ Could not fix {ruleId}";

	/// <summary>
	/// Applies the auto-remediation of one rule to a repository, then re-assesses it.
	/// </summary>
	/// <remarks>
	/// The rule is looked up on the row's current assessment rather than trusted from when it was
	/// queued: the queue can take minutes to reach an item, by which time the rule may already have
	/// been fixed by something else, in which case the item is skipped rather than re-applied.
	/// </remarks>
	/// <param name="item">The item naming the repository and, via <c>ruleId</c>, which rule to fix.</param>
	/// <param name="cancellationToken">Signalled when the user stops the item.</param>
	private async Task FixRuleAsync(WorkItem item, CancellationToken cancellationToken)
	{
		var row = RowFor(item);
		if (row is null)
		{
			SayRepositoryGone(item);
			return;
		}

		var ruleId = item.Descriptor.Parameter("ruleId")!;
		var result = FindRule(row, ruleId);

		if (result is null || result.Passed)
		{
			logger.LogWarning(
				"Skipping {RuleId} on {Repository}: it is no longer failing.",
				ruleId,
				row.RepositoryFullName);
			return;
		}

		if (row.LocalPath is null)
		{
			Say($"⏭️ {row.RepositoryFullName} is no longer cloned locally — skipping {result.RuleId}.");
			return;
		}

		Say($"▶ Fixing {result.RuleId}...");

		await RunStoppableFixAsync(
			item,
			row,
			result.RuleId,
			() => dashboard.ApplyRuleRemediationAsync(row, result, Say, cancellationToken),
			count => DescribeFix(result.RuleId, count),
			null,
			cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// Undoes a stopped fix, but only when the remediation itself did not finish.
	/// </summary>
	/// <remarks>
	/// The atomicity a stopped fix owes the user is over the write phase, not over the whole executor.
	/// Remediation writes to the clone; the git-status refresh and the re-assessment that follow it
	/// only read. Reverting after the remediation has landed would discard a fix the user explicitly
	/// asked for because a subsequent read was interrupted — destroying work they never asked to undo,
	/// on a path they reached by pressing Stop to save time.
	/// <para>
	/// The stop is still reported either way, so the console never goes quiet on a Stop; only the
	/// discard is conditional.
	/// </para>
	/// </remarks>
	/// <param name="row">The repository that was being fixed.</param>
	/// <param name="remediationCompleted">
	/// Whether the write phase ran to completion. False means the clone may hold a partly-written fix.
	/// </param>
	private async Task RevertIfRemediationIncompleteAsync(RepositoryDashboardRow row, bool remediationCompleted)
	{
		if (remediationCompleted)
		{
			Say("⏹️ Stopped after the remediation had been applied — the applied changes are kept.");
			return;
		}

		await RevertPartAppliedFixAsync(row).ConfigureAwait(false);
	}
}
