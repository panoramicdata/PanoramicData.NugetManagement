using System.Globalization;
using System.Text.RegularExpressions;

namespace PanoramicData.NugetManagement.Web.Services.AiChange;

/// <summary>
/// Reads <c>git diff -U0</c> output into the new-side lines each file gained.
/// </summary>
public static partial class ChangedLineParser
{
	[GeneratedRegex(@"^@@ -\d+(?:,\d+)? \+(?<start>\d+)(?:,(?<count>\d+))? @@")]
	private static partial Regex HunkHeader();

	/// <summary>
	/// Parses a zero-context unified diff.
	/// </summary>
	/// <param name="unifiedZeroDiff">The output of <c>git diff -U0</c>.</param>
	/// <returns>One entry per file that still exists, with the lines it gained or changed.</returns>
	public static IReadOnlyList<ChangedFileLines> Parse(string unifiedZeroDiff)
	{
		var result = new List<ChangedFileLines>();
		HashSet<int>? lines = null;

		foreach (var line in unifiedZeroDiff.Split('\n').Select(l => l.TrimEnd('\r')))
		{
			if (line.StartsWith("+++ ", StringComparison.Ordinal))
			{
				lines = StartFile(line[4..], result);
				continue;
			}

			var match = HunkHeader().Match(line);

			if (match.Success && lines is not null)
			{
				AddHunk(lines, match);
			}
		}

		return result;
	}

	/// <summary>
	/// Starts collecting a file's lines, or returns null for a deleted file, which has none to report.
	/// </summary>
	private static HashSet<int>? StartFile(string target, List<ChangedFileLines> result)
	{
		var path = target == "/dev/null"
			? null
			: target.StartsWith("b/", StringComparison.Ordinal) ? target[2..] : target;

		if (path is null)
		{
			return null;
		}

		HashSet<int> lines = [];
		result.Add(new ChangedFileLines(path, lines));
		return lines;
	}

	private static void AddHunk(HashSet<int> lines, Match match)
	{
		var start = int.Parse(match.Groups["start"].Value, CultureInfo.InvariantCulture);
		var count = match.Groups["count"].Success
			? int.Parse(match.Groups["count"].Value, CultureInfo.InvariantCulture)
			: 1;

		for (var offset = 0; offset < count; offset++)
		{
			lines.Add(start + offset);
		}
	}
}
