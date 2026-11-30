using System.Text.RegularExpressions;

namespace PanoramicData.NugetManagement.Services;

/// <summary>
/// The helpers that locate a workflow step and decide whether its runner is supported.
/// </summary>
public static partial class CodacyCoverageWorkflowEditor
{
	/// <summary>
	/// The line the step containing <paramref name="run"/> starts on: its list dash.
	/// </summary>
	private static int FindStepStart(List<string> lines, int run)
	{
		// "- run: dotnet test" puts the dash on the run line itself.
		if (DashPattern().IsMatch(lines[run]))
		{
			return run;
		}

		var runIndent = IndentOf(lines[run]);
		for (var i = run - 1; i >= 0; i--)
		{
			if (string.IsNullOrWhiteSpace(lines[i]))
			{
				continue;
			}

			if (DashPattern().IsMatch(lines[i]) && IndentOf(lines[i]) < runIndent)
			{
				return i;
			}

			// A line indented less than the step's keys that is not a dash means the step was never found.
			if (IndentOf(lines[i]) < runIndent)
			{
				return -1;
			}
		}

		return -1;
	}

	/// <summary>
	/// The index to insert after the step: just past its last non-blank line, so a blank separator
	/// between steps stays where it was.
	/// </summary>
	private static int FindStepEnd(List<string> lines, int run, int dashIndent)
	{
		var last = run;
		for (var i = run + 1; i < lines.Count; i++)
		{
			if (string.IsNullOrWhiteSpace(lines[i]))
			{
				continue;
			}

			if (IndentOf(lines[i]) <= dashIndent)
			{
				break;
			}

			last = i;
		}

		return last + 1;
	}

	/// <summary>
	/// Whether the job holding the step runs somewhere the Codacy action is documented to work.
	/// </summary>
	/// <remarks>
	/// The action's README shows ubuntu and nothing else, so a Windows or macOS runner is declined
	/// rather than assumed to work.
	/// </remarks>
	private static bool RunsOnSupportedRunner(List<string> lines, int stepStart)
	{
		for (var i = stepStart - 1; i >= 0; i--)
		{
			var match = RunsOnPattern().Match(lines[i]);
			if (match.Success)
			{
				var value = match.Groups["value"].Value;
				return !value.Contains("windows", StringComparison.OrdinalIgnoreCase)
					&& !value.Contains("macos", StringComparison.OrdinalIgnoreCase);
			}
		}

		return false;
	}

	private static int IndentOf(string line) => line.Length - line.TrimStart(' ').Length;

	[GeneratedRegex(@"^\s*-\s")]
	private static partial Regex DashPattern();

	[GeneratedRegex(@"^\s*runs-on:\s*(?<value>.+?)\s*$")]
	private static partial Regex RunsOnPattern();
}
