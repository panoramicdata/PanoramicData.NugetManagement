namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>
/// Runs a repository's tests with coverage and reads the report.
/// </summary>
public static partial class CoverageMeasurement
{
	private static readonly TimeSpan _testTimeout = TimeSpan.FromMinutes(10);

	private static readonly string[] _testFrameworkMarkers =
	[
		"Microsoft.NET.Test.Sdk", "xunit", "MSTest", "NUnit", "TUnit"
	];

	/// <summary>
	/// The repository's test projects, as paths relative to its root.
	/// </summary>
	/// <param name="cloneRoot">The repository root.</param>
	public static IReadOnlyList<string> FindTestProjects(string cloneRoot)
		=> [.. Directory
			.EnumerateFiles(cloneRoot, "*.csproj", SearchOption.AllDirectories)
			.Select(path => Path.GetRelativePath(cloneRoot, path).Replace('\\', '/'))
			.Where(path => !path.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
				&& !path.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
				&& !path.Contains("/.claude/", StringComparison.OrdinalIgnoreCase))
			.Where(path => IsTestProject(Path.Combine(cloneRoot, path)))
			.Order(StringComparer.OrdinalIgnoreCase)];

	private sealed record ProjectRun(
		string CloneRoot,
		string Project,
		string PackagesText,
		IReadOnlyList<string> TestFolders,
		Action<string>? OnOutput);

	private sealed class Measurement
	{
		public List<CoberturaReport> Reports { get; } = [];

		public HashSet<string> FailedTests { get; } = new(StringComparer.Ordinal);

		public bool Passed { get; set; } = true;

		public List<string> Tail { get; } = [];

		public string? Problem { get; private set; }

		public void Report(string problem) => Problem = problem;

		public CoverageRun ToRun()
		{
			var tail = string.Join('\n', Tail.TakeLast(30));

			return Reports.Count == 0
				? new CoverageRun(Passed, null, Problem ?? "No coverage report was written.", tail, FailedTests)
				: new CoverageRun(Passed, Reports.Count == 1 ? Reports[0] : Merge(Reports), Problem, tail, FailedTests);
		}
	}
}
