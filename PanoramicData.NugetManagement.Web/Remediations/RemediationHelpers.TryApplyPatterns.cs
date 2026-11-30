using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.FileSystemGlobbing;
using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Web.Remediations;

/// <summary>The tryapplypatterns members of <see cref="RemediationHelpers"/>.</summary>
internal static partial class RemediationHelpers
{
	private static bool TryApplyPatterns(
		string original,
		string[] patterns,
		string[] replacements,
		string relativePath,
		RuleResult result,
		Action<string>? onOutput,
		out string content)
	{
		content = original;

		for (var i = 0; i < patterns.Length; i++)
		{
			try
			{
				content = Regex.Replace(content, patterns[i], replacements[i], RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2));
			}
			catch (RegexParseException ex)
			{
				Say(onOutput, $"❌ [{result.RuleId}] Invalid pattern '{patterns[i]}': {ex.Message}");
				return false;
			}
			catch (RegexMatchTimeoutException)
			{
				Say(onOutput, $"❌ [{result.RuleId}] Pattern '{patterns[i]}' timed out against {relativePath}.");
				return false;
			}
		}

		return true;
	}
}
