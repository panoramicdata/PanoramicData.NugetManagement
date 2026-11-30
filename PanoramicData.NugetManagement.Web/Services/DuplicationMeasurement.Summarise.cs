using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The summarise members of <see cref="DuplicationMeasurement"/>.</summary>
public static partial class DuplicationMeasurement
{
	private static DuplicationReport Summarise(FileTokens file, bool[] duplicated, (string File, int Line)?[] peerOfToken)
	{
		var codeLines = file.Lines.Distinct().Count();
		var duplicatedLines = new HashSet<int>();
		var blocks = new List<DuplicatedBlock>();

		var start = -1;

		for (var t = 0; t <= file.Tokens.Length; t++)
		{
			var isDuplicated = t < file.Tokens.Length && duplicated[t];

			if (isDuplicated)
			{
				duplicatedLines.Add(file.Lines[t]);
				start = start < 0 ? t : start;
				continue;
			}

			if (start >= 0)
			{
				var peer = peerOfToken[start]!.Value;
				blocks.Add(new DuplicatedBlock(file.Lines[start], file.Lines[t - 1], peer.File, peer.Line));
				start = -1;
			}
		}

		// Counted in tokens, not lines: joining or splitting lines changes how many lines there are and so
		// moves a line-based figure without a single character of code changing, which is exactly the edit
		// this measure exists to see through.
		var percent = file.Tokens.Length == 0 ? 0 : 100.0 * duplicated.Count(flag => flag) / file.Tokens.Length;

		return new DuplicationReport(percent, duplicatedLines.Count, codeLines, blocks);
	}

	/// <summary>
	/// What to tell a model about a file's repeated runs, in the order it should deal with them.
	/// </summary>
	/// <param name="report">The measurement.</param>
	/// <param name="maxBlocks">How many runs to name before saying how many were left out.</param>
	public static string Describe(DuplicationReport report, int maxBlocks)
	{
		var builder = new StringBuilder();

		builder.AppendLine(
			$"Measured here: {report.Percent.ToString("0", CultureInfo.InvariantCulture)}% of this file's code lines "
			+ "are part of a run that appears somewhere else.");

		foreach (var block in report.Blocks.Take(maxBlocks))
		{
			builder.AppendLine(
				$"- lines {block.StartLine}-{block.EndLine} also appear in {block.PeerFile} from line {block.PeerStartLine}");
		}

		if (report.Blocks.Count > maxBlocks)
		{
			builder.AppendLine($"- ...and {report.Blocks.Count - maxBlocks} more runs.");
		}

		return builder.ToString();
	}

	private static bool IsExcluded(string relativePath)
		=> relativePath.StartsWith("bin/", StringComparison.OrdinalIgnoreCase)
			|| relativePath.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
			|| relativePath.StartsWith("obj/", StringComparison.OrdinalIgnoreCase)
			|| relativePath.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
			|| relativePath.StartsWith(".git/", StringComparison.OrdinalIgnoreCase)
			|| relativePath.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
			|| relativePath.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase);

	/// <summary>
	/// Splits source into code tokens and the line each one is on, leaving out comments, using
	/// directives and namespace declarations.
	/// </summary>
	private static FileTokens Tokenise(string relativePath, string source)
	{
		var tokens = new List<string>();
		var lines = new List<int>();
		var lineStarts = LineStarts(source);
		var directives = new DirectiveFilter();

		foreach (Match match in _token.Matches(source))
		{
			var value = match.Value;

			if (IsComment(value) || directives.Skips(value))
			{
				continue;
			}

			var line = lineStarts.BinarySearch(match.Index);
			line = line >= 0 ? line : ~line - 1;

			// What a literal says is not part of the shape of the code. Four REST interfaces that declare the same
			// methods and differ only in their route strings are one repeated block, and Codacy reads them so.
			tokens.Add(IsLiteral(value) ? "\"\"" : value);
			lines.Add(line + 1);
		}

		return new FileTokens(relativePath, [.. tokens], [.. lines]);
	}
}
