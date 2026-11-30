using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The readreport members of <see cref="CoverageMeasurement"/>.</summary>
public static partial class CoverageMeasurement
{
	private static async Task ReadReportAsync(ProjectRun run, Measurement measurement, string output, bool ok, CancellationToken cancellationToken)
	{
		var file = Directory.EnumerateFiles(output, "coverage.cobertura.xml", SearchOption.AllDirectories)
			.OrderByDescending(File.GetLastWriteTimeUtc)
			.FirstOrDefault();

		if (file is null)
		{
			// Two different faults look the same from here. A run that failed never got as far as
			// writing a report — a test file that does not compile is the usual cause, and blaming the
			// collector for it sends a model off to edit project files instead of fixing its own test.
			measurement.Problem = ok
				? $"{run.Project} ran but wrote no coverage report. Its tests need a coverage collector "
					+ "(Microsoft.Testing.Extensions.CodeCoverage for xunit.v3, coverlet.collector otherwise)."
				: $"{run.Project} failed before it wrote a coverage report — most likely a test that does "
					+ "not compile, or one that crashed. The end of its output is below.";
			return;
		}

		measurement.Reports.Add(CoberturaReport.Parse(
			await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false),
			run.CloneRoot,
			name => run.TestFolders.Any(folder => folder.Length > 0 && name.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase))));
	}

	/// <summary>
	/// The arguments that restrict a test run to some classes, in the form the project's runner takes.
	/// </summary>
	/// <param name="testingPlatform">Whether the project runs under Microsoft.Testing.Platform rather than VSTest.</param>
	/// <param name="classNames">The simple class names to run.</param>
	/// <remarks>
	/// A name matches as a suffix, so it may take in an unrelated class that ends the same way. That is the
	/// safe direction: running a few tests too many costs seconds, running too few misses a breakage.
	/// </remarks>
	public static IReadOnlyList<string> ClassFilterArguments(bool testingPlatform, IReadOnlyList<string> classNames)
		=> testingPlatform
			? [.. classNames.SelectMany(name => new[] { "--filter-class", $"*{name}" })]
			: ["--filter", string.Join('|', classNames.Select(name => $"FullyQualifiedName~{name}"))];

	/// <summary>
	/// The classes declared in a C# source file.
	/// </summary>
	/// <param name="source">The file's text.</param>
	public static IReadOnlyList<string> ClassesDeclaredIn(string source)
		=> [.. DeclaredClass().Matches(source)
			.Select(match => match.Groups["name"].Value)
			.Distinct(StringComparer.Ordinal)];

	[GeneratedRegex(@"\b(?:class|record)\s+(?<name>[A-Za-z_]\w*)")]
	private static partial Regex DeclaredClass();

	/// <summary>
	/// The names of the tests a run reports as failed.
	/// </summary>
	/// <param name="output">The test runner's output.</param>
	/// <remarks>
	/// Both runners' wording: Microsoft.Testing.Platform prints <c>failed Namespace.Class.Method (12ms)</c>
	/// and VSTest prints <c>Failed Namespace.Class.Method [12 ms]</c>. Needed because a failure is only a
	/// problem if the session caused it — a test that needs a credential fails the same way before the
	/// model has written a line, and asking the model to repair it just gets it editing integration tests.
	/// </remarks>
	public static IReadOnlySet<string> ParseFailedTests(string output)
		=> FailedTestLine().Matches(output)
			.Select(match => match.Groups["name"].Value)
			.ToHashSet(StringComparer.Ordinal);

	[GeneratedRegex(@"^\s*(?:failed|Failed)\s+(?<name>[\w.`+<>,\[\]-]+(?:\([^)]*\))?)", RegexOptions.Multiline)]
	private static partial Regex FailedTestLine();

	private static CoberturaReport Merge(List<CoberturaReport> reports)
	{
		// Reports from separate test projects cover the same production files, and a line counts as run if
		// any of them ran it.
		var merged = reports
			.SelectMany(report => report.Files)
			.GroupBy(file => file.Path, StringComparer.OrdinalIgnoreCase)
			.Select(group => new FileCoverage(
				group.Key,
				group.SelectMany(file => file.Lines)
					.GroupBy(line => line.Key)
					.ToDictionary(line => line.Key, line => line.Any(hit => hit.Value))));

		return CoberturaReport.FromFiles([.. merged]);
	}
}
