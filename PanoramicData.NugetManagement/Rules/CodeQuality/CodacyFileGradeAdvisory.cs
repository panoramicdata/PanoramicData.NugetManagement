using System.Text;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Rules;

/// <summary>
/// Reads Codacy file grades and issues into the failure message, the machine-readable data and the
/// Fix with AI targets of CQ-06.
/// </summary>
internal static class CodacyFileGradeAdvisory
{

	/// <summary>
	/// The number of files offered to Fix with AI as targets.
	/// </summary>
	/// <remarks>
	/// Every target becomes a queued item and a session on the shared GPU, so a repository with forty
	/// poor files must not queue forty. The worst-graded are taken, and the advisory says how many were
	/// left — a silent truncation would read as "that was all of them".
	/// </remarks>
	internal const int TargetLimit = 10;

	/// <summary>
	/// The issues found in one file, or none when Codacy attributed none to it.
	/// </summary>
	internal static IReadOnlyList<CodacyIssue> IssuesFor(
		Dictionary<string, List<CodacyIssue>> issuesByFile,
		string path)
		=> issuesByFile.TryGetValue(Normalise(path), out var issues) ? issues : [];

	/// <summary>
	/// One path, one spelling. Codacy returns file paths from two endpoints and they need not agree on
	/// separators or on a leading "./", and a path that fails to match silently drops a file's issues.
	/// </summary>
	internal static string Normalise(string path)
		=> path.Replace('\\', '/').TrimStart('.', '/');

	/// <summary>
	/// One file's measurements and issues, as the machine-readable half of the advisory.
	/// </summary>
	internal static Dictionary<string, object?> BuildFileData(
		CodacyFileGrade file,
		CodacyLevel level,
		IReadOnlyList<CodacyIssue> issues)
		=> new()
		{
			["path"] = file.Path,
			["grade_letter"] = level.ToString(),
			["grade"] = file.Grade,
			["total_issues"] = file.TotalIssues,
			["duplication_percent"] = file.Duplication,
			["number_of_clones"] = file.NumberOfClones,
			["complexity"] = file.Complexity,
			["lines_of_code"] = file.LinesOfCode,
			["issues"] = issues
				.Select(issue => new Dictionary<string, object?>
				{
					["line"] = issue.Line,
					["pattern"] = issue.PatternId,
					["message"] = issue.Message
				})
				.ToList()
		};

	/// <summary>
	/// One file as a self-contained piece of work: what is wrong with it, and what to do about it,
	/// mentioning no other file.
	/// </summary>
	/// <remarks>
	/// Written for a session that will see this and nothing else. Which measurement drove the grade
	/// decides what the instruction is, because the three causes need three different fixes and a
	/// small model will not pick between them from a table: issues are fixed one at a time, duplication
	/// by factoring out the repeated block, complexity by splitting the method.
	/// </remarks>
	internal static AdvisoryTarget BuildTarget(
		CodacyFileGrade file,
		CodacyLevel level,
		IReadOnlyList<CodacyIssue> issues)
	{
		var detail = new StringBuilder();

		if (issues.Count > 0)
		{
			detail.AppendLine($"Codacy reports these issues in {file.Path}. Fix them:");
			detail.AppendLine();

			foreach (var issue in issues)
			{
				var location = issue.Line > 0 ? $"line {issue.Line}" : "the file";
				var pattern = string.IsNullOrWhiteSpace(issue.PatternId) ? "(unknown pattern)" : issue.PatternId;

				detail.AppendLine($"- {location} — {pattern} — {issue.Message}");
			}

			detail.AppendLine();
		}

		if (file.Duplication is > 0)
		{
			detail.AppendLine(
				$"{file.Duplication}% of {file.Path} is duplicated, across "
				+ $"{file.NumberOfClones?.ToString() ?? "several"} clone(s). Find the blocks that repeat and "
				+ "factor them into one helper, called from each place the block used to be. Repeated test "
				+ "setup is the usual cause.");
			detail.AppendLine();
		}

		if (file.Complexity is > 15)
		{
			detail.AppendLine(
				$"{file.Path} has a complexity of {file.Complexity}. Find the longest method and split its "
				+ "branches into separate private methods, changing what it does in no way.");
			detail.AppendLine();
		}

		if (detail.Length == 0)
		{
			// Grade below the bar with nothing measured to explain it. Saying so is better than an
			// empty instruction, which a model fills in with whatever it feels like changing.
			detail.AppendLine(
				$"Codacy grades {file.Path} {level} but attributes no issues, duplication or complexity to "
				+ "it. There may be nothing to do here; if you cannot see a concrete problem, change nothing.");
		}

		return new AdvisoryTarget(
			file.Path,
			$"{file.Path} is graded {level} by Codacy, below the required minimum. {Describe(file, level)}.",
			detail.ToString().TrimEnd());
	}

	/// <summary>
	/// Builds the markdown an AI session reads, so it need not re-fetch anything from Codacy.
	/// </summary>
	internal static string BuildDetail(
		RepositoryContext context,
		CodacyLevel minimumLevel,
		List<(CodacyFileGrade File, CodacyLevel Level)> belowMinimum,
		Dictionary<string, List<CodacyIssue>> issuesByFile,
		CodacyAnalysisState? analysisState)
	{
		var detail = new StringBuilder();

		// Ahead of the table, because a model reads the table as ground truth and will not revise that
		// on the strength of a footnote.
		var caveat = CodacyFreshness.Describe(analysisState, context.HeadSha);
		if (caveat is not null)
		{
			detail.AppendLine($"**{caveat}**");
			detail.AppendLine();
		}

		detail.AppendLine($"Codacy grades these files in `{context.FullName}` below `{minimumLevel}` on `{context.DefaultBranch}`:");
		detail.AppendLine();
		AppendGradeTable(detail, belowMinimum);
		detail.AppendLine();

		// The issues themselves, per file. A grade says a file is poor; this says what Codacy objected
		// to and where, which is the difference between a fix and a guess.
		foreach (var (file, _) in belowMinimum)
		{
			AppendFileIssues(detail, file.Path, IssuesFor(issuesByFile, file.Path));
		}

		if (belowMinimum.Count > TargetLimit)
		{
			detail.AppendLine(
				$"Fix with AI will offer the worst {TargetLimit} of these {belowMinimum.Count} files, one "
				+ "session each. The rest are listed above and are not queued.");
			detail.AppendLine();
		}

		detail.AppendLine(
			"A file's grade is not its issue count: Codacy also folds duplication and complexity into it, "
			+ "so a file listing zero issues can still grade F. Where duplication is the figure driving the "
			+ "grade, the fix is to factor out the repeated blocks — repeated test setup and copy-pasted "
			+ "fixtures are the usual cause.");
		detail.AppendLine();
		detail.AppendLine("This is reported for information and does not affect compliance.");

		return detail.ToString();
	}

	internal static void AppendGradeTable(StringBuilder detail, List<(CodacyFileGrade File, CodacyLevel Level)> belowMinimum)
	{
		detail.AppendLine("| File | Grade | Score | Issues | Duplication | Clones | Complexity | Lines |");
		detail.AppendLine("| --- | --- | --- | --- | --- | --- | --- | --- |");

		foreach (var (file, level) in belowMinimum)
		{
			detail.AppendLine(
				$"| `{file.Path}` | {level} | {file.Grade}/100 | {file.TotalIssues} | "
				+ $"{(file.Duplication is null ? "—" : $"{file.Duplication}%")} | "
				+ $"{file.NumberOfClones?.ToString() ?? "—"} | "
				+ $"{file.Complexity?.ToString() ?? "—"} | {file.LinesOfCode?.ToString() ?? "—"} |");
		}
	}

	internal static void AppendFileIssues(StringBuilder detail, string path, IReadOnlyList<CodacyIssue> issues)
	{
		if (issues.Count == 0)
		{
			return;
		}

		detail.AppendLine($"### `{path}` — {issues.Count} open issue(s)");
		detail.AppendLine();

		foreach (var issue in issues)
		{
			var location = issue.Line > 0 ? $"line {issue.Line}" : "file";
			var pattern = string.IsNullOrWhiteSpace(issue.PatternId) ? "(unknown pattern)" : issue.PatternId;

			detail.AppendLine($"- {location} — `{pattern}` — {issue.Message}");
		}

		detail.AppendLine();
	}

	/// <summary>
	/// Describes a file's grade and, where Codacy measured one, the thing driving it. A grade with no
	/// cause attached is what made "minimum file grade F, total issues 0" unanswerable.
	/// </summary>
	internal static string Describe(CodacyFileGrade file, CodacyLevel level)
	{
		// Duplication is reported ahead of issues because it is the component a reader cannot infer:
		// the issue count is already on Codacy's issues page, and its being zero is exactly what makes
		// a poor grade look like a mistake.
		if (file.Duplication is > 0)
		{
			return $"{level}, {file.Duplication}% duplication";
		}

		return file.TotalIssues > 0
			? $"{level}, {file.TotalIssues} issue(s)"
			: level.ToString();
	}

	/// <summary>
	/// Reads Codacy's grade letter. A letter we cannot parse is a grade we do not understand rather
	/// than a good one, so it stays conservative.
	/// </summary>
	internal static CodacyLevel ParseLevel(string? gradeLetter)
		=> Enum.TryParse<CodacyLevel>(gradeLetter?.Trim(), ignoreCase: true, out var level)
			? level
			: CodacyLevel.F;

	internal static int GetLevelRank(CodacyLevel level)
		=> level switch
		{
			CodacyLevel.A => 6,
			CodacyLevel.B => 5,
			CodacyLevel.C => 4,
			CodacyLevel.D => 3,
			CodacyLevel.E => 2,
			_ => 1
		};
}
