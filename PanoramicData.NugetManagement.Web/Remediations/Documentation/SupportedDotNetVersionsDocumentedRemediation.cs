using System.Text.RegularExpressions;
using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Web.Remediations.Documentation;

/// <summary>
/// Writes the supported-versions sentence into README.md and brings stale .NET version mentions up to
/// the one version the repository supports.
/// </summary>
/// <remarks>
/// Works from the data the rule emits and nothing else. The sentence is always safe to add. A mention is
/// rewritten only when exactly one modern .NET version is supported and the mention is a plain modern
/// version ("<c>.NET 10</c>", "<c>net10.0</c>"): with several supported versions there is no single
/// right replacement, and .NET Framework, Standard and Core mentions, target-specific monikers such as
/// <c>net10.0-windows</c> and historical statements need a person or the AI, so those are left and
/// the rule keeps failing for them.
/// </remarks>
public sealed partial class SupportedDotNetVersionsDocumentedRemediation : DataDrivenRemediation
{
	/// <inheritdoc />
	public override void Apply(string localPath, RuleResult result, List<string> applied, Action<string>? onOutput)
	{
		var phrase = Phrase(result);
		if (phrase is null)
		{
			return;
		}

		if (InsertPhrase(localPath, "README.md", phrase))
		{
			applied.Add("README.md");
			RemediationHelpers.Say(onOutput, $"✅ README.md: added \"{phrase}.\"");
		}

		var current = SingleCurrentVersion(Strings(result, "supported_versions"));
		if (current is null)
		{
			RemediationHelpers.Say(onOutput, "ℹ️ Several versions (or a non-.NET family) are supported, so stale mentions are left for a person or the AI.");
			return;
		}

		foreach (var file in Strings(result, "unsupported_mentions").Select(SourceFile).Distinct(StringComparer.OrdinalIgnoreCase))
		{
			RewriteStaleMentions(localPath, file, current, applied, onOutput);
		}
	}

	private static void RewriteStaleMentions(string localPath, string file, string current, List<string> applied, Action<string>? onOutput)
	{
		if (!RewriteMentions(localPath, file, current))
		{
			return;
		}

		if (!applied.Contains(file, StringComparer.OrdinalIgnoreCase))
		{
			applied.Add(file);
		}

		RemediationHelpers.Say(onOutput, $"✅ {file}: updated stale .NET versions to {current}");
	}

	private static string? Phrase(RuleResult result)
		=> Strings(result, "required_phrase") is [{ Length: > 0 } phrase, ..] ? phrase : null;

	private static string[] Strings(RuleResult result, string key)
		=> result.Advisory is { } advisory ? ReadStrings(advisory.Data, key) : [];

	/// <summary>
	/// The version number to write ("11.0") when the repository supports exactly one plain .NET version.
	/// </summary>
	private static string? SingleCurrentVersion(string[] supported)
		=> supported is [var only] && CurrentVersionRegex().Match(only) is { Success: true } match
			? match.Groups["version"].Value
			: null;

	/// <summary>
	/// The file a mention was found in: the text before the first ": ", without a trailing "&lt;Property&gt;".
	/// </summary>
	private static string SourceFile(string mention)
	{
		var separator = mention.IndexOf(": ", StringComparison.Ordinal);
		var source = separator < 0 ? mention : mention[..separator];
		return PropertySuffixRegex().Replace(source, string.Empty).Replace('\\', '/');
	}
}
