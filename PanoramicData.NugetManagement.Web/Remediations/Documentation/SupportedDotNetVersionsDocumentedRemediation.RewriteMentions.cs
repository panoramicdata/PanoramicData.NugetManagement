using System.Text.RegularExpressions;
using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Web.Remediations.Documentation;

/// <summary>The rewritementions members of <see cref="SupportedDotNetVersionsDocumentedRemediation"/>.</summary>
public partial class SupportedDotNetVersionsDocumentedRemediation
{
	/// <summary>
	/// Replaces every plain modern version in the file that is not <paramref name="current"/>.
	/// </summary>
	private static bool RewriteMentions(string root, string relative, string current)
	{
		if (RepositoryFileText.Read(root, relative) is not var (text, encoding))
		{
			return false;
		}

		var updated = IsProjectFile(relative)
			? DescriptionElementRegex().Replace(text, match => match.Groups["open"].Value + UpdateLine(match.Groups["body"].Value, current) + match.Groups["close"].Value)
			: UpdateProse(text, current);

		if (updated == text)
		{
			return false;
		}

		RepositoryFileText.Write(root, relative, updated, encoding);
		return true;
	}

	private static bool IsProjectFile(string path)
		=> Path.GetExtension(path).ToLowerInvariant() is ".csproj" or ".props" or ".targets" or ".fsproj" or ".vbproj";

	/// <summary>
	/// Updates line by line, skipping fenced code blocks and lines that describe history.
	/// </summary>
	private static string UpdateProse(string text, string current)
	{
		var inFence = false;
		var lines = text.Split('\n');
		for (var i = 0; i < lines.Length; i++)
		{
			if (lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal))
			{
				inFence = !inFence;
				continue;
			}

			if (!inFence)
			{
				lines[i] = UpdateLine(lines[i], current);
			}
		}

		return string.Join('\n', lines);
	}

	private static string UpdateLine(string line, string current)
		=> HistoricalRegex().IsMatch(line) ? line : Update(line, current);

	private static string Update(string text, string current)
	{
		var updated = ProseRegex().Replace(text, match =>
			match.Groups["kind"].Success || Normalise(match.Groups["version"].Value) == current
				? match.Value
				: ".NET " + current);

		return MonikerRegex().Replace(updated, match =>
			match.Groups["version"].Value == current ? match.Value : "net" + current);
	}

	[GeneratedRegex(@"(?<open><(?:Package)?Description>)(?<body>[^<]*)(?<close></(?:Package)?Description>)")]
	private static partial Regex DescriptionElementRegex();

	[GeneratedRegex(@"\b(previously|formerly|dropped|removed|no longer|deprecated|end of life|was supported|until|since|migrat\w*|upgrad\w*|changelog)\b", RegexOptions.IgnoreCase)]
	private static partial Regex HistoricalRegex();

	private static string Normalise(string version) => version.Contains('.', StringComparison.Ordinal) ? version : version + ".0";

	[GeneratedRegex(@"^\.NET (?<version>\d+\.\d+)$")]
	private static partial Regex CurrentVersionRegex();

	[GeneratedRegex(@"\s<[^>]+>$")]
	private static partial Regex PropertySuffixRegex();

	[GeneratedRegex(@"\.NET\s+(?:(?<kind>Framework|Standard|Core)\s+)?(?<version>\d+(?:\.\d+)?)(?!\d|\.\d)")]
	private static partial Regex ProseRegex();

	[GeneratedRegex(@"(?<![\w.-])net(?<version>\d{1,2}\.\d)(?![\w-]|\.\d)")]
	private static partial Regex MonikerRegex();

	/// <inheritdoc />
	public override string RuleId => "DOC-02";
}
