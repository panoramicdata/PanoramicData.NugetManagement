using System.Text.RegularExpressions;

namespace PanoramicData.NugetManagement.Services;

/// <summary>
/// The helpers that find where a coverage job can be appended and build it.
/// </summary>
public static partial class CodacyCoverageWorkflowEditor
{
	private static string LineEndingOf(string text)
		=> text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

	private static void TrimTrailingBlankLines(List<string> lines)
	{
		while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[^1]))
		{
			lines.RemoveAt(lines.Count - 1);
		}
	}

	/// <summary>
	/// The checkout, setup-dotnet and dotnet-version lines the new job borrows, or null when the
	/// workflow lacks any of them.
	/// </summary>
	private static (Match Checkout, Match Setup, Match Version)? FindAnchors(List<string> lines)
	{
		var checkout = lines.Select(line => CheckoutPattern().Match(line)).FirstOrDefault(m => m.Success);
		var setup = lines.Select(line => SetupDotnetPattern().Match(line)).FirstOrDefault(m => m.Success);
		var version = lines.Select(line => DotnetVersionPattern().Match(line)).FirstOrDefault(m => m.Success);

		return checkout is null || setup is null || version is null
			? null
			: (checkout, setup, version);
	}

	/// <summary>
	/// Whether a project path is safe to put into a shell command line.
	/// </summary>
	private static bool IsSafeProjectPath(string testProjectPath)
		=> !string.IsNullOrWhiteSpace(testProjectPath)
			&& !testProjectPath.Any(IsShellSpecial);

	private static bool IsShellSpecial(char c)
		=> char.IsWhiteSpace(c) || c is '"' or '\'' or '$' or '`' or ';' or '&' or '|';

	/// <summary>
	/// The indent of the jobs under <c>jobs:</c>, or null when a job cannot be appended safely: the key
	/// is not the last top-level one, there is no job to take the indent from, or a coverage job exists.
	/// </summary>
	private static int? FindJobIndent(List<string> lines)
	{
		var jobsIndex = lines.FindIndex(line => JobsKeyPattern().IsMatch(line));
		if (jobsIndex < 0 || HasTopLevelKeyAfter(lines, jobsIndex))
		{
			return null;
		}

		var first = lines.Skip(jobsIndex + 1).FirstOrDefault(IsContentLine);
		if (first is null)
		{
			return null;
		}

		var jobIndent = IndentOf(first);
		return jobIndent == 0 || HasCoverageJob(lines, jobIndent) ? null : jobIndent;
	}

	private static bool HasTopLevelKeyAfter(List<string> lines, int index)
		=> lines.Skip(index + 1).Any(line => line.Length > 0 && !char.IsWhiteSpace(line[0]) && line[0] != '#');

	private static bool IsContentLine(string line)
		=> !string.IsNullOrWhiteSpace(line) && !line.TrimStart().StartsWith('#');

	private static bool HasCoverageJob(List<string> lines, int jobIndent)
		=> lines.Any(line => CoverageJobKeyPattern().IsMatch(line) && IndentOf(line) == jobIndent);

	private static string[] BuildCoverageJob(int jobIndent, string command, (Match Checkout, Match Setup, Match Version) anchors)
	{
		var (checkout, setup, version) = anchors;
		var job = new string(' ', jobIndent);
		var key = new string(' ', jobIndent + 2);
		var step = new string(' ', jobIndent + 4);

		return
		[
			string.Empty,
			$"{job}coverage:",
			$"{key}runs-on: ubuntu-latest",
			$"{key}continue-on-error: true",
			$"{key}steps:",
			$"{key}- name: Checkout",
			$"{step}uses: {checkout.Groups["action"].Value}",
			$"{step}with:",
			$"{step}  fetch-depth: 0",
			string.Empty,
			$"{key}- name: Setup .NET",
			$"{step}uses: {setup.Groups["action"].Value}",
			$"{step}with:",
			$"{step}  dotnet-version: {version.Groups["version"].Value}",
			string.Empty,
			$"{key}- name: Run tests with coverage",
			$"{step}run: {command}",
			string.Empty,
			$"{key}- name: {_uploadStepName}",
			$"{step}continue-on-error: true",
			$"{step}uses: codacy/codacy-coverage-reporter-action@v1",
			$"{step}with:",
			$"{step}  project-token: ${{{{ secrets.CODACY_PROJECT_TOKEN }}}}",
			$"{step}  coverage-reports: '**/coverage.cobertura.xml'"
		];
	}

	[GeneratedRegex(@"^jobs:\s*(#.*)?$")]
	private static partial Regex JobsKeyPattern();

	[GeneratedRegex(@"^\s*coverage:\s*$")]
	private static partial Regex CoverageJobKeyPattern();

	[GeneratedRegex(@"uses:\s*(?<action>actions/checkout@\S+)")]
	private static partial Regex CheckoutPattern();

	[GeneratedRegex(@"uses:\s*(?<action>actions/setup-dotnet@\S+)")]
	private static partial Regex SetupDotnetPattern();

	[GeneratedRegex(@"dotnet-version:\s*(?<version>[^\s|>]\S*)\s*$")]
	private static partial Regex DotnetVersionPattern();
}
