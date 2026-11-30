using System.Globalization;
using Octokit;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Services.AiChange;

namespace PanoramicData.NugetManagement.Web.Services;

public sealed partial class WorkExecutors
{
	private static IssueAnalysisInput BuildAnalysisInput(RepositoryDashboardRow row, RepositoryIssue issue, GitHubIssueThread thread)
		=> new(
			row.RepositoryFullName,
			thread.Number,
			thread.Title,
			thread.Body,
			thread.AuthorLogin,
			thread.AuthorAssociation,
			thread.CreatedAtUtc,
			issue.LastMaintainerReplyUtc,
			[.. thread.Comments.Select(comment => new IssueAnalysisComment(
				comment.AuthorLogin, comment.AuthorAssociation, comment.CreatedAtUtc, comment.Body))],
			RepositoryFileList(row),
			[.. row.Assessment?.RuleResults.Where(result => !result.Passed).Select(result => result.RuleId)
				?? []]);

	/// <summary>
	/// Reads one human-raised issue and records what should happen about it.
	/// </summary>
	/// <remarks>
	/// The whole of this application's exposure to text a stranger wrote lives in this method, and the
	/// containment is that the session it starts holds no tools. Nothing read here can cause a file to
	/// be opened, a comment to be posted or a request to leave the machine — the only thing that comes
	/// back is a verdict, which is parsed into closed types and then gated in C#.
	/// <para>
	/// What follows the verdict is deliberately asymmetric. A fix that clears the gate is queued, an
	/// answer that clears it is posted, and a rejection is never carried out here at any confidence:
	/// closing somebody's issue is published under the organisation's name and waits for a person.
	/// </para>
	/// </remarks>
	private async Task AnalyseIssueAsync(
		WorkItem item,
		CancellationToken cancellationToken)
	{
		if (ResolveOllamaIssueTarget(item) is not { } target)
		{
			return;
		}

		var (row, issueNumber, ollama) = target;

		var issue = FindAnalysableIssue(row, issueNumber);

		if (issue is null)
		{
			return;
		}

		var github = await CreateGitHubClientAsync().ConfigureAwait(false);
		var issueApi = new OctokitGitHubIssueApi(github);
		var (owner, name) = SplitFullName(row.RepositoryFullName);

		var thread = await issueApi
			.GetThreadAsync(owner, name, issueNumber, cancellationToken)
			.ConfigureAwait(false);

		var input = BuildAnalysisInput(row, issue, thread);

		var verdict = await AnalyseWithModelAsync(item, ollama, input, cancellationToken).ConfigureAwait(false);

		issue.Analysis = verdict;
		issue.AnalysedAtIssueUpdatedUtc = thread.Comments.Count > 0
			? thread.Comments[^1].CreatedAtUtc
			: thread.CreatedAtUtc;

		cache.UpsertRow(row);

		await ActOnVerdictAsync(item, row, issue, thread, verdict, github, cancellationToken)
			.ConfigureAwait(false);
	}

	/// <summary>The open, human-raised issue to analyse, or null after saying why there is none.</summary>
	private RepositoryIssue? FindAnalysableIssue(RepositoryDashboardRow row, int issueNumber)
	{
		var issue = row.OpenIssues.FirstOrDefault(candidate => candidate.Number == issueNumber);

		if (issue is null)
		{
			Say($"⏭️ Issue #{issueNumber} is no longer open on {row.RepositoryFullName}.");
			return null;
		}

		// Re-checked rather than trusted from the queue: an item can sit in a lane while the world
		// changes, and analysing a bot's issue would have two passes judging the same item in public.
		if (HumanIssueFilter.IsHumanRaised(issue))
		{
			return issue;
		}

		Say($"⏭️ #{issueNumber} is not a human-raised issue.");
		return null;
	}

	private async Task<IssueVerdict> AnalyseWithModelAsync(WorkItem item, OllamaOptions ollama, IssueAnalysisInput input, CancellationToken cancellationToken)
	{
		Say($"⏳ Waiting for the model ({ollama.Model})...");
		using var hold = await ollamaGate.EnterAsync(cancellationToken).ConfigureAwait(false);

		using var client = CreateOllamaClient(ollama);

		var session = new IssueAnalysisSession(
			new OllamaChatModel(client, ollama.Model!, ollama.ContextWindow),
			Say,
			AiTranscriptSink.For(item.Transcript));

		item.Transcript.Append(WorkLineKind.Prompt, $"System prompt:\n{IssueAnalysisSession.SystemPrompt}");
		item.Transcript.Append(
			WorkLineKind.Prompt,
			$"Task:\n{IssueAnalysisSession.BuildTask(input, DateTimeOffset.UtcNow)}");

		return await session
			.AnalyseAsync(input, DateTimeOffset.UtcNow, cancellationToken)
			.ConfigureAwait(false);
	}

	private sealed record IssueFixPlan(IssueFixBrief Brief, IReadOnlyList<string> TestProjects, List<string> TestFolders);
}
