using System.Globalization;
using Octokit;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Services.AiChange;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The actonverdict members of <see cref="WorkExecutors"/>.</summary>
public partial class WorkExecutors
{
	/// <summary>
	/// Does whatever the gate permits about a verdict, and says what it left for a human.
	/// </summary>
	private async Task ActOnVerdictAsync(
		WorkItem item,
		RepositoryDashboardRow row,
		RepositoryIssue issue,
		GitHubIssueThread thread,
		IssueVerdict verdict,
		IGitHubClient github,
		CancellationToken cancellationToken)
	{
		if (verdict.Action is IssueAction.Fix)
		{
			var decision = IssueAutonomyGate.MayFixAutomatically(
				verdict,
				thread.AuthorAssociation,
				row.LocalPath ?? string.Empty,
				RemediationOwnedPaths(row));

			if (decision.Allowed)
			{
				fanOut.EnqueueIssueFix(
					row.Organization, row.RepositoryFullName, issue.Number, item.ConsoleNodeKey);

				Say($"▶ #{issue.Number}: queued a fix. {decision.Reason}");
				return;
			}

			Say($"⏸️ #{issue.Number}: a fix is proposed but waits for you — {decision.Reason}");
			return;
		}

		if (verdict.Action is IssueAction.Answer)
		{
			var decision = IssueAutonomyGate.MayAnswerAutomatically(verdict);

			if (decision.Allowed)
			{
				var (owner, name) = SplitFullName(row.RepositoryFullName);

				await new OctokitGitHubWriteApi(github)
					.CommentAsync(owner, name, issue.Number, verdict.DraftReply!, cancellationToken)
					.ConfigureAwait(false);

				Say($"💬 #{issue.Number}: replied. {decision.Reason}");
				return;
			}

			Say($"⏸️ #{issue.Number}: a reply is drafted but waits for you — {decision.Reason}");
			return;
		}

		// Reject and Escalate both stop here, and Reject stops here however sure the model was.
		// Closing a real person's issue — or saying in public that it looked like an attack — is not
		// worth automating, and a rejection is also exactly what somebody would aim for who wanted a
		// genuine report closed unread.
		Say(verdict.Action is IssueAction.Reject
			? $"⏸️ #{issue.Number}: a rejection is drafted and waits for you. Rejections are never posted "
				+ "automatically."
			: $"⏸️ #{issue.Number}: left for you. {verdict.Reasoning}");
	}
}
