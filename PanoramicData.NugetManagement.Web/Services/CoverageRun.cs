namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>
/// The outcome of running a repository's tests under coverage.
/// </summary>
/// <param name="TestsPassed">Whether the test run exited cleanly.</param>
/// <param name="Report">The coverage report, or null when none was written.</param>
/// <param name="Problem">Why there is no usable report, or what went wrong with the run.</param>
/// <param name="OutputTail">The last lines of the test output, for diagnosing a failure.</param>
/// <param name="FailedTests">The names of the tests that failed, so failures can be compared with a baseline.</param>
public sealed record CoverageRun(
	bool TestsPassed,
	CoberturaReport? Report,
	string? Problem,
	string OutputTail,
	IReadOnlySet<string>? FailedTests = null);
