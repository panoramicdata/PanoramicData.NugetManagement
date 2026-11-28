using System.Text.RegularExpressions;
using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Services;

/// <summary>
/// The <c>codacy-gate</c> job: a pull request cannot go green until Codacy has analysed its head
/// commit and reported success, so branch protection can require one check instead of three.
/// </summary>
/// <remarks>
/// Codacy reports through its own GitHub App, so its check runs are not part of the workflow and a
/// failing one does not fail CI. This job polls for the <c>Codacy Static Code Analysis</c> check run
/// of the pull request's head commit and fails unless it completes with <c>success</c>.
/// <para>
/// Only Static Code Analysis is gated. It exists for every repository Codacy analyses, whereas
/// <c>Codacy Diff Coverage</c> and <c>Codacy Coverage Variation</c> exist only where coverage is
/// uploaded, are posted by a different step after the tests finish, and fail on a rounding change
/// in a one-line pull request. Coverage is held by TST-10 and CQ-07.
/// </para>
/// <para>
/// The job needs no secret: the built-in GITHUB_TOKEN with <c>checks: read</c> can list check runs,
/// including those of fork pull requests.
/// </para>
/// </remarks>
public static partial class CodacyGateWorkflow
{
	/// <summary>
	/// The job id, which is also the check run name branch protection matches.
	/// </summary>
	public static string JobName { get; } = "codacy-gate";

	/// <summary>
	/// The Codacy check run the job waits for.
	/// </summary>
	public static string CheckName { get; } = "Codacy Static Code Analysis";

	private const string _runsOnToken = "{{RUNS_ON}}";

	private const string _jobTemplate = """
		  codacy-gate:
		    # Fails the pull request unless Codacy Static Code Analysis finishes with success for its head commit.
		    # Require this one check in branch protection: its name is the job id, codacy-gate.
		    if: github.event_name == 'pull_request'
		    runs-on: {{RUNS_ON}}
		    timeout-minutes: 30
		    permissions:
		      contents: read
		      checks: read
		    steps:
		    - name: Wait for Codacy Static Code Analysis
		      env:
		        GH_TOKEN: ${{ secrets.GITHUB_TOKEN }}
		        HEAD_SHA: ${{ github.event.pull_request.head.sha }}
		      run: |
		        deadline=$((SECONDS + 1500))
		        url="https://api.github.com/repos/$GITHUB_REPOSITORY/commits/$HEAD_SHA/check-runs?check_name=Codacy%20Static%20Code%20Analysis&per_page=100"
		        while true; do
		          body=$(curl -sS --fail -H "Authorization: Bearer $GH_TOKEN" -H "Accept: application/vnd.github+json" "$url") || {
		            echo "::warning::The GitHub API call failed, retrying."
		            body=""
		          }
		          status=$(printf '%s' "$body" | grep -o '"status": *"[a-z_]*"' | head -n 1 | cut -d '"' -f 4)
		          conclusion=$(printf '%s' "$body" | grep -o '"conclusion": *"[a-z_]*"' | head -n 1 | cut -d '"' -f 4)
		          if [ "$status" = "completed" ]; then
		            if [ "$conclusion" = "success" ]; then
		              echo "Codacy Static Code Analysis succeeded for $HEAD_SHA."
		              exit 0
		            fi
		            echo "::error::Codacy Static Code Analysis finished with '$conclusion' for $HEAD_SHA. Open the Codacy check on this pull request for the new issues."
		            exit 1
		          fi
		          echo "Codacy Static Code Analysis: ${status:-not reported yet}"
		          if [ "$SECONDS" -ge "$deadline" ]; then
		            echo "::error::Codacy did not report Static Code Analysis for $HEAD_SHA within 25 minutes. Check that the repository is enabled in Codacy."
		            exit 1
		          fi
		          sleep 30
		        done
		""";

	/// <summary>
	/// The job as workflow lines at the workflow norm of 2 spaces for the job key.
	/// </summary>
	/// <param name="runsOn">The <c>runs-on</c> value.</param>
	public static string[] JobLines(string runsOn) => JobLines(runsOn, 2);

	/// <summary>
	/// The job as workflow lines, indented as a job whose key sits <paramref name="jobIndent"/> spaces in.
	/// </summary>
	/// <param name="runsOn">The <c>runs-on</c> value, such as <c>[pdl-public]</c> or <c>ubuntu-latest</c>.</param>
	/// <param name="jobIndent">The indent of the job key.</param>
	public static string[] JobLines(string runsOn, int jobIndent)
	{
		var padding = new string(' ', Math.Max(0, jobIndent - 2));
		return _jobTemplate
			.Replace("\r\n", "\n", StringComparison.Ordinal)
			.Replace(_runsOnToken, runsOn, StringComparison.Ordinal)
			.Split('\n')
			.Select(line => padding + line)
			.ToArray();
	}

	/// <summary>
	/// Whether the workflow already defines the job.
	/// </summary>
	public static bool HasGate(string workflow) => GateKeyPattern().IsMatch(workflow);

	/// <summary>
	/// Whether the repository uses Codacy, judged from its own files: a workflow that names the
	/// project token, or Codacy's configuration. The rule asks Codacy nothing, so it works offline.
	/// </summary>
	public static bool RepositoryUsesCodacy(RepositoryContext context)
		=> context.FilePaths.Any(IsCodacyConfiguration)
			|| WorkflowPaths(context).Any(path => context.GetFileContent(path) is { } text
				&& (text.Contains("CODACY_PROJECT_TOKEN", StringComparison.Ordinal) || HasGate(text)));

	/// <summary>
	/// The repository's workflow files.
	/// </summary>
	public static List<string> WorkflowPaths(RepositoryContext context)
		=> context.FilePaths
			.Where(path => path.StartsWith(".github/workflows/", StringComparison.OrdinalIgnoreCase)
				&& (path.EndsWith(".yml", StringComparison.OrdinalIgnoreCase)
					|| path.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase)))
			.OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
			.ToList();

	/// <summary>
	/// Appends the job to a workflow, or returns null when that cannot be done with certainty.
	/// </summary>
	/// <param name="workflow">The workflow file's text.</param>
	/// <returns>The workflow with the job added after everything already in it, or null.</returns>
	/// <remarks>
	/// Nothing already in the file is touched: the result is the original text, then the job. The
	/// edit is declined for a workflow that already has the job, mixes line endings (appending would
	/// either normalise hand-written lines or leave the file mixed), indents with tabs, keeps its
	/// trailing blank lines (<c>|+</c>), has anything after <c>jobs:</c> but jobs, does not trigger
	/// on <c>pull_request</c> (the job would never run), or has no plain Linux <c>runs-on</c> to
	/// reuse, which is what keeps a private repository on its self-hosted pool.
	/// </remarks>
	public static string? AddGate(string workflow)
	{
		if (HasGate(workflow) || !IsPlainText(workflow))
		{
			return null;
		}

		var newline = workflow.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
		var lines = workflow.Replace("\r\n", "\n").Split('\n');

		if (FindAppendTarget(lines) is not { } target)
		{
			return null;
		}
		var existing = workflow.TrimEnd('\r', '\n');
		return existing + newline + newline + string.Join(newline, JobLines(target.RunsOn, target.JobIndent)) + newline;
	}

	private static (string RunsOn, int JobIndent)? FindAppendTarget(string[] lines)
	{
		var jobsIndex = Array.FindIndex(lines, line => JobsKeyPattern().IsMatch(line));
		if (jobsIndex < 0 || !JobsIsLastKey(lines, jobsIndex) || !TriggersOnPullRequest(lines, jobsIndex))
		{
			return null;
		}

		var jobIndent = FirstJobIndent(lines, jobsIndex);
		var runsOn = FindRunsOn(lines);
		return jobIndent < 2 || runsOn is null ? null : (runsOn, jobIndent);
	}

	private static bool IsCodacyConfiguration(string path)
		=> path.StartsWith(".codacy/", StringComparison.OrdinalIgnoreCase)
			|| path.Equals(".codacy.yml", StringComparison.OrdinalIgnoreCase)
			|| path.Equals(".codacy.yaml", StringComparison.OrdinalIgnoreCase);

	private static bool IsPlainText(string workflow)
	{
		var mixed = workflow.Contains("\r\n", StringComparison.Ordinal)
			&& workflow.Replace("\r\n", string.Empty, StringComparison.Ordinal).Contains('\n');
		return !mixed
			&& !TabIndentPattern().IsMatch(workflow)
			&& !KeepChompPattern().IsMatch(workflow);
	}

	private static bool JobsIsLastKey(string[] lines, int jobsIndex)
		=> !lines.Skip(jobsIndex + 1).Any(line => line.Length > 0 && !char.IsWhiteSpace(line[0]) && line[0] != '#');

	private static bool TriggersOnPullRequest(string[] lines, int jobsIndex)
		=> lines.Take(jobsIndex).Any(line => !line.TrimStart().StartsWith('#') && PullRequestPattern().IsMatch(line));

	private static int FirstJobIndent(string[] lines, int jobsIndex)
	{
		var first = lines.Skip(jobsIndex + 1).FirstOrDefault(line => !string.IsNullOrWhiteSpace(line) && !line.TrimStart().StartsWith('#'));
		return first is null ? 0 : first.Length - first.TrimStart(' ').Length;
	}

	/// <summary>
	/// The runner to reuse: a self-hosted pool label such as <c>[pdl-public]</c> if any Linux job names
	/// one, otherwise the first GitHub-hosted Linux image. The pool wins because a repository that
	/// mixes the two put its Codacy and test jobs on the pool on purpose, and a private repository
	/// must stay on it.
	/// </summary>
	private static string? FindRunsOn(string[] lines)
	{
		var candidates = lines
			.Select(line => RunsOnPattern().Match(line))
			.Where(match => match.Success)
			.Select(match => match.Groups["value"].Value)
			.Where(value => !value.Contains("windows", StringComparison.OrdinalIgnoreCase)
				&& !value.Contains("macos", StringComparison.OrdinalIgnoreCase))
			.ToList();

		return candidates.FirstOrDefault(value => value.StartsWith('[')) ?? candidates.FirstOrDefault();
	}

	[GeneratedRegex(@"^[ ]+codacy-gate[ ]*:", RegexOptions.Multiline)]
	private static partial Regex GateKeyPattern();

	[GeneratedRegex(@"^jobs:[ ]*(#.*)?$")]
	private static partial Regex JobsKeyPattern();

	[GeneratedRegex(@"\bpull_request\b")]
	private static partial Regex PullRequestPattern();

	[GeneratedRegex(@"^[ ]+runs-on:[ ]*(?<value>\[[A-Za-z0-9_., -]+\]|[A-Za-z0-9_.-]+)[ ]*$")]
	private static partial Regex RunsOnPattern();

	[GeneratedRegex(@"^\t", RegexOptions.Multiline)]
	private static partial Regex TabIndentPattern();

	[GeneratedRegex(@"[|>]\+")]
	private static partial Regex KeepChompPattern();
}
