using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The deletequietly members of <see cref="CoverageMeasurement"/>.</summary>
public static partial class CoverageMeasurement
{
	private static void DeleteQuietly(string folder)
	{
		try
		{
			Directory.Delete(folder, recursive: true);
		}
		catch (IOException)
		{
			// A temp folder that cannot be removed is the operating system's to clean.
		}
	}

	private static async Task MeasureProjectAsync(ProjectRun run, string output, Measurement measurement, CancellationToken cancellationToken)
	{
		var projectText = await File.ReadAllTextAsync(Path.Combine(run.CloneRoot, run.Project), cancellationToken).ConfigureAwait(false); // nosemgrep
		if (!await BuildProjectAsync(run, measurement, cancellationToken).ConfigureAwait(false))
		{
			return;
		}

		var outcome = await RunTestsAsync(run, TestArguments(run.Project, UsesTestingPlatform(projectText, run.PackagesText), output), cancellationToken).ConfigureAwait(false);

		if (outcome is null)
		{
			measurement.Passed = false;
			measurement.Problem = $"{run.Project}'s tests were still running after {_testTimeout.TotalMinutes:0} minutes and were stopped. "
				+ "A test that waits on a network service or a prompt is the usual cause.";
			return;
		}

		var (ok, text) = outcome.Value;
		measurement.Passed &= ok;
		measurement.Tail.AddRange(text.Split('\n').Where(line => !string.IsNullOrWhiteSpace(line)).TakeLast(30));
		measurement.FailedTests.UnionWith(ParseFailedTests(text));

		await ReadReportAsync(run, measurement, output, ok, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// Builds first, in the normal environment: restoring packages may need this machine's NuGet
	/// configuration, which the test run deliberately does not get.
	/// </summary>
	private static async Task<bool> BuildProjectAsync(ProjectRun run, Measurement measurement, CancellationToken cancellationToken)
	{
		var (built, buildText) = await LocalRepoService
			.RunCommandWithStreamingAsync(run.CloneRoot, "dotnet", ["build", run.Project, "--nologo", "--verbosity", "quiet"], run.OnOutput, cancellationToken, null)
			.ConfigureAwait(false);

		if (built)
		{
			return true;
		}

		measurement.Passed = false;
		measurement.Problem = $"{run.Project} does not build. The errors are below; fix them before anything else.";
		measurement.Tail.AddRange(buildText.Split('\n').Where(line => line.Contains(": error ", StringComparison.OrdinalIgnoreCase)).Distinct().Take(15));
		return false;
	}

	private static List<string> TestArguments(string project, bool testingPlatform, string output)
	{
		if (testingPlatform)
		{
			return
			[
				"test", "--project", project, "--no-build", "--coverage", "--coverage-output-format", "cobertura",
				"--coverage-output", "coverage.cobertura.xml", "--results-directory", output
			];
		}

		return ["test", project, "--no-build", "--collect:XPlat Code Coverage", "--results-directory", output];
	}

	/// <summary>
	/// Runs as CI runs: no user secrets and no credentials in the environment, and not for ever. A test
	/// that calls a live service with a real key took five minutes and printed the key. Null when the
	/// run had to be stopped for taking too long.
	/// </summary>
	private static async Task<(bool Ok, string Text)?> RunTestsAsync(ProjectRun run, List<string> arguments, CancellationToken cancellationToken)
	{
		using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		timeout.CancelAfter(_testTimeout);

		try
		{
			return await LocalRepoService
				.RunCommandWithStreamingAsync(run.CloneRoot, "dotnet", arguments, run.OnOutput, timeout.Token, TestSandbox.Overrides(null))
				.ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
		{
			return null;
		}
	}
}
