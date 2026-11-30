using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.FileSystemGlobbing;
using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Web.Remediations;

/// <summary>The removepackageversion members of <see cref="RemediationHelpers"/>.</summary>
internal static partial class RemediationHelpers
{
	/// <summary>
	/// Removes a PackageVersion pin from Directory.Packages.props.
	/// </summary>
	public static void RemovePackageVersion(
		string localPath,
		string packageName,
		RuleResult result,
		List<string> applied,
		Action<string>? onOutput)
	{
		const string relativePath = "Directory.Packages.props";
		var fullPath = ResolvePath(localPath, relativePath);
		if (!File.Exists(fullPath))
		{
			return;
		}

		try
		{
			var doc = XDocument.Load(fullPath, LoadOptions.PreserveWhitespace);
			var toRemove = FindByInclude(doc, "PackageVersion", packageName);

			if (toRemove.Count == 0)
			{
				return;
			}

			// Remove the preceding whitespace/newline node too, for clean diffs
			toRemove.ForEach(RemoveWithLeadingWhitespace);

			doc.Save(fullPath);
			applied.Add(relativePath);
			Say(onOutput, $"✅ [{result.RuleId}] Removed <PackageVersion Include=\"{packageName}\" /> from {relativePath}");
		}
		catch (Exception ex)
		{
			Say(onOutput, $"❌ [{result.RuleId}] Failed to modify {relativePath}: {ex.Message}");
		}
	}

	/// <summary>
	/// Applies an ordered list of regular-expression replacements across every file matching the
	/// given globs.
	/// </summary>
	/// <remarks>
	/// The patterns are applied in order, to each file in turn, because order can be load-bearing:
	/// renaming FluentAssertions before FluentAssertions.Analyzers would rename the analyzer package
	/// by accident and leave its version pin pointing at nothing.
	/// </remarks>
	/// <param name="localPath">The repository root.</param>
	/// <param name="globs">Glob patterns, relative to the root, e.g. <c>**/*.cs</c>.</param>
	/// <param name="patterns">Regular expressions, applied in order.</param>
	/// <param name="replacements">Replacements, one per pattern.</param>
	/// <param name="result">The rule result being remediated.</param>
	/// <param name="applied">Collects the files changed.</param>
	/// <param name="onOutput">Progress reporting.</param>
	public static void ReplaceRegexInFiles(
		string localPath,
		string[] globs,
		string[] patterns,
		string[] replacements,
		RuleResult result,
		List<string> applied,
		Action<string>? onOutput)
	{
		if (patterns.Length != replacements.Length)
		{
			Say(onOutput, $"⏭️ [{result.RuleId}] {patterns.Length} pattern(s) but {replacements.Length} replacement(s) — skipping.");
			return;
		}

		var root = ResolvePath(localPath, ".");
		if (!Directory.Exists(root))
		{
			return;
		}

		var matcher = new Matcher();
		matcher.AddIncludePatterns(globs);
		// Never rewrite build output or a clone's own git database.
		matcher.AddExcludePatterns(["**/bin/**", "**/obj/**", "**/.git/**"]);

		var matches = matcher.GetResultsInFullPath(root).ToList();
		var changedCount = 0;

		foreach (var file in matches)
		{
			if (RewriteFile(file, root, patterns, replacements, applied, result, onOutput))
			{
				changedCount++;
			}
		}

		Say(onOutput, changedCount == 0
			? $"⏭️ [{result.RuleId}] Nothing matched the patterns — no files changed."
			: $"✅ [{result.RuleId}] Rewrote {changedCount} file(s).");
	}

	private static bool RewriteFile(
		string file,
		string root,
		string[] patterns,
		string[] replacements,
		List<string> applied,
		RuleResult result,
		Action<string>? onOutput)
	{
		try
		{
			var original = File.ReadAllText(file);
			var updated = original;

			for (var i = 0; i < patterns.Length; i++)
			{
				updated = Regex.Replace(updated, patterns[i], replacements[i]);
			}

			if (updated == original)
			{
				return false;
			}

			File.WriteAllText(file, updated);
			applied.Add(Path.GetRelativePath(root, file).Replace('\\', '/'));
			return true;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or RegexParseException)
		{
			Say(onOutput, $"❌ [{result.RuleId}] Failed to rewrite {file}: {ex.Message}");
			return false;
		}
	}
}
