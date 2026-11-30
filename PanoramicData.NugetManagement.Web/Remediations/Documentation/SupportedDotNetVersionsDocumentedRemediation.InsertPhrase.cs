using System.Text.RegularExpressions;
using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Web.Remediations.Documentation;

/// <summary>The insertphrase members of <see cref="SupportedDotNetVersionsDocumentedRemediation"/>.</summary>
public partial class SupportedDotNetVersionsDocumentedRemediation
{
	/// <summary>
	/// Adds the sentence after the title and any badge lines that follow it. False when it is already
	/// there or there is no README.
	/// </summary>
	private static bool InsertPhrase(string root, string relative, string phrase)
	{
		if (RepositoryFileText.Read(root, relative) is not var (text, encoding)
			|| text.Contains(phrase, StringComparison.Ordinal))
		{
			return false;
		}

		var newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
		var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
		var insertAt = InsertionIndex(lines);

		lines.InsertRange(insertAt, PhraseBlock(lines, insertAt, phrase));
		RepositoryFileText.Write(root, relative, string.Join(newline, lines), encoding);
		return true;
	}

	/// <summary>
	/// The line to insert at: after the title and any badge lines that follow it, or the top when there
	/// is no title.
	/// </summary>
	private static int InsertionIndex(List<string> lines)
	{
		var title = lines.FindIndex(line => line.StartsWith("# ", StringComparison.Ordinal));
		if (title < 0)
		{
			return 0;
		}

		var insertAt = title + 1;
		while (insertAt < lines.Count && IsBlankOrBadge(lines[insertAt]))
		{
			insertAt++;
		}

		return insertAt;
	}

	private static List<string> PhraseBlock(List<string> lines, int insertAt, string phrase)
	{
		var block = new List<string>();
		if (insertAt > 0 && lines[insertAt - 1].Trim().Length > 0)
		{
			block.Add(string.Empty);
		}

		block.Add(phrase + ".");
		if (insertAt < lines.Count)
		{
			block.Add(string.Empty);
		}

		return block;
	}

	private static bool IsBlankOrBadge(string line)
	{
		var trimmed = line.Trim();
		return trimmed.Length == 0
			|| trimmed.StartsWith("[![", StringComparison.Ordinal)
			|| trimmed.StartsWith("![", StringComparison.Ordinal)
			|| trimmed.StartsWith("<img", StringComparison.OrdinalIgnoreCase)
			|| trimmed.StartsWith("<a ", StringComparison.OrdinalIgnoreCase);
	}

	/// <inheritdoc />
	/// <remarks>The rule emits its findings, not a <c>remediation_type</c>, so the data-driven check does not apply.</remarks>
	public override bool CanRemediate(RuleResult result)
		=> !result.Passed && Phrase(result) is not null;
}
