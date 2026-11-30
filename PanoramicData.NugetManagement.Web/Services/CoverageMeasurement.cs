using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>
/// One source file's line coverage.
/// </summary>
/// <param name="Path">The file, relative to the repository root where that could be worked out.</param>
/// <param name="Lines">Every line the instrumentation tracks, with whether it was hit.</param>
public sealed record FileCoverage(string Path, IReadOnlyDictionary<int, bool> Lines)
{
	/// <summary>How many tracked lines were never run.</summary>
	public int Uncovered => Lines.Count(line => !line.Value);

	/// <summary>The never-run lines as ranges, for example <c>12-18, 40, 52-55</c>.</summary>
	public string UncoveredRanges()
	{
		var missed = Lines.Where(line => !line.Value).Select(line => line.Key).Order().ToList();
		var parts = new List<string>();

		var i = 0;
		while (i < missed.Count)
		{
			var start = missed[i++];
			var end = start;

			while (i < missed.Count && missed[i] == end + 1)
			{
				end = missed[i++];
			}

			parts.Add(start == end
				? start.ToString(CultureInfo.InvariantCulture)
				: $"{start.ToString(CultureInfo.InvariantCulture)}-{end.ToString(CultureInfo.InvariantCulture)}");
		}

		return string.Join(", ", parts);
	}
}

/// <summary>
/// A Cobertura coverage report, reduced to what deciding where to write tests next needs.
/// </summary>
/// <remarks>
/// Codacy grades the same file, so reading it here means a session can be judged on the figure it will
/// be judged on later — without waiting for a push, a CI run and an analysis to find out that a hundred
/// tests moved nothing. It is a local estimate and not the verdict: Codacy has its own exclusions.
/// </remarks>
public sealed class CoberturaReport
{
	private CoberturaReport(IReadOnlyList<FileCoverage> files) => Files = files;

	/// <summary>A report built from files already read, as when several reports are merged.</summary>
	/// <param name="files">The files.</param>
	public static CoberturaReport FromFiles(IReadOnlyList<FileCoverage> files) => new(files);

	/// <summary>Every file the report tracks.</summary>
	public IReadOnlyList<FileCoverage> Files { get; }

	/// <summary>How many tracked lines there are.</summary>
	public int TotalLines => Files.Sum(file => file.Lines.Count);

	/// <summary>How many tracked lines ran.</summary>
	public int CoveredLines => Files.Sum(file => file.Lines.Count(line => line.Value));

	/// <summary>Line coverage as a percentage, or zero when nothing is tracked.</summary>
	public double LinePercent => TotalLines == 0 ? 0 : 100.0 * CoveredLines / TotalLines;

	/// <summary>
	/// Reads a report, keeping only files the caller does not exclude.
	/// </summary>
	/// <param name="xml">The Cobertura XML.</param>
	/// <param name="cloneRoot">The repository root, used to make file names relative.</param>
	/// <param name="exclude">
	/// True for a file that should not count. Test code is the usual one: it is nearly always covered by
	/// definition, and counting it flatters the figure.
	/// </param>
	public static CoberturaReport Parse(string xml, string cloneRoot, Func<string, bool>? exclude)
	{
		var document = XDocument.Parse(xml);
		var sources = document.Descendants("source").Select(source => source.Value.Trim()).ToList();

		var files = new Dictionary<string, Dictionary<int, bool>>(StringComparer.OrdinalIgnoreCase);

		foreach (var type in document.Descendants("class"))
		{
			var name = Relative((string?)type.Attribute("filename") ?? string.Empty, sources, cloneRoot);

			if (name.Length == 0 || exclude?.Invoke(name) == true)
			{
				continue;
			}

			if (!files.TryGetValue(name, out var lines))
			{
				files[name] = lines = [];
			}

			AddLines(lines, type);
		}

		return new CoberturaReport([.. files.Select(entry => new FileCoverage(entry.Key, entry.Value))]);
	}

	/// <summary>
	/// Reads a report, counting every file.
	/// </summary>
	/// <param name="xml">The Cobertura XML.</param>
	/// <param name="cloneRoot">The repository root, used to make file names relative.</param>
	public static CoberturaReport Parse(string xml, string cloneRoot)
		=> Parse(xml, cloneRoot, null);

	private static void AddLines(Dictionary<int, bool> lines, XElement type)
	{
		foreach (var line in type.Elements("lines").Elements("line"))
		{
			if (!int.TryParse((string?)line.Attribute("number"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
				|| !int.TryParse((string?)line.Attribute("hits"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var hits))
			{
				continue;
			}

			// A line can appear under several classes — a partial class, a lambda's generated class. It
			// ran if any of them ran it.
			lines[number] = (lines.TryGetValue(number, out var already) && already) || hits > 0;
		}
	}

	/// <summary>
	/// What to tell a model: the figure, and where the lines that never ran are.
	/// </summary>
	/// <param name="target">The percentage being aimed at.</param>
	public string Describe(double target)
		=> Describe(target, 10);

	/// <summary>
	/// What to tell a model: the figure, and where the lines that never ran are.
	/// </summary>
	/// <param name="target">The percentage being aimed at.</param>
	/// <param name="topFiles">How many files to list.</param>
	public string Describe(double target, int topFiles)
	{
		var builder = new StringBuilder();

		builder.AppendLine(string.Create(
			CultureInfo.InvariantCulture,
			$"Line coverage is {LinePercent:0.0}% ({CoveredLines} of {TotalLines} lines). The target is {target:0}%."));

		var needed = (int)Math.Ceiling(target / 100.0 * TotalLines) - CoveredLines;

		if (needed > 0)
		{
			builder.AppendLine(string.Create(
				CultureInfo.InvariantCulture,
				$"About {needed} more lines have to run."));
		}

		var worst = Files.Where(file => file.Uncovered > 0).OrderByDescending(file => file.Uncovered).Take(topFiles).ToList();

		if (worst.Count > 0)
		{
			builder.AppendLine("Files with the most lines that never run (file: uncovered of tracked, then the line numbers):");
		}

		foreach (var file in worst)
		{
			var ranges = file.UncoveredRanges();

			builder.AppendLine(string.Create(
				CultureInfo.InvariantCulture,
				$"- {file.Path}: {file.Uncovered} of {file.Lines.Count}, lines {(ranges.Length <= 200 ? ranges : ranges[..200] + "…")}"));
		}

		return builder.ToString().TrimEnd();
	}

	private static string Relative(string filename, List<string> sources, string cloneRoot)
	{
		var normalised = filename.Replace('\\', '/');
		var root = cloneRoot.Replace('\\', '/').TrimEnd('/') + "/";

		if (normalised.StartsWith(root, StringComparison.OrdinalIgnoreCase))
		{
			return normalised[root.Length..];
		}

		// Cobertura names a file relative to one of its <source> folders, so try each of them.
		foreach (var source in sources.Select(source => source.Replace('\\', '/').TrimEnd('/') + "/"))
		{
			if (source.StartsWith(root, StringComparison.OrdinalIgnoreCase) && !Path.IsPathRooted(normalised))
			{
				return (source[root.Length..] + normalised).TrimStart('/');
			}
		}

		// A deterministic build records "/_/" in place of the source root.
		return normalised.StartsWith("/_/", StringComparison.Ordinal) ? normalised[3..] : normalised.TrimStart('/');
	}
}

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

		public string? Problem { get; set; }

		public CoverageRun ToRun()
		{
			var tail = string.Join('\n', Tail.TakeLast(30));

			return Reports.Count == 0
				? new CoverageRun(Passed, null, Problem ?? "No coverage report was written.", tail, FailedTests)
				: new CoverageRun(Passed, Reports.Count == 1 ? Reports[0] : Merge(Reports), Problem, tail, FailedTests);
		}
	}
}
