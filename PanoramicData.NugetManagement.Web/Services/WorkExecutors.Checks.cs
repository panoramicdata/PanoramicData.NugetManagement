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
	/// How many diagnostic lines of a build or test run the model is shown.
	/// </summary>
	/// <remarks>
	/// Enough to fix what it broke, few enough to leave room for the task. A model that has caused
	/// forty errors has caused one error forty times.
	/// </remarks>
	private const int _diagnosticLineLimit = 30;
}
