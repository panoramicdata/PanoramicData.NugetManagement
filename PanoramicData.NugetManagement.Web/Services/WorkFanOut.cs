using System.Globalization;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>
/// Decomposes work that spans repositories into one item per repository, each in its own lane.
/// </summary>
/// <remarks>
/// A bulk action is no longer a single queued item. It cannot be: a single item runs on a single
/// lane, and the whole point of lanes is that twelve repositories are twelve independent pieces of
/// work. What the user loses is one thing to stop; what they gain is twelve running at once, and one
/// repository's failure no longer ending the run for the other eleven. Stopping the lot is the
/// organisation node's "stop all", which is <see cref="WorkLaneService.CancelUnder"/>.
/// </remarks>
public sealed class WorkFanOut(WorkLaneService lanes)
{
	/// <summary>Queues a re-assessment of every given repository. Returns how many were queued.</summary>
	/// <param name="organization">The organisation they belong to.</param>
	/// <param name="rows">The repositories to re-assess.</param>
	/// <param name="consoleNodeKey">The console the output belongs to.</param>
	public int EnqueueReassess(
		string? organization,
		IReadOnlyList<RepositoryDashboardRow> rows,
		string? consoleNodeKey)
	{
		var queued = 0;

		foreach (var row in rows)
		{
			var item = lanes.Enqueue(
				$"Re-assess {row.RepositoryName}",
				WorkDescriptor.ForRepository(WorkKind.Reassess, organization, row.RepositoryFullName),
				$"reassess:{row.RepositoryFullName}",
				WorkflowStep.Reassess,
				consoleNodeKey);

			if (item is not null)
			{
				queued++;
			}
		}

		return queued;
	}

	/// <summary>
	/// Queues Dependabot triage for every given repository. Returns how many were queued.
	/// </summary>
	/// <param name="organization">The organisation they belong to.</param>
	/// <param name="rows">The repositories to triage.</param>
	/// <param name="consoleNodeKey">The console the output belongs to.</param>
	/// <remarks>
	/// Queued separately from, and after, the re-assessment. Lanes run in order and a repository has
	/// one lane, so a triage queued after that repository's re-assessment is guaranteed to see the
	/// assessment it depends on — without any explicit dependency mechanism.
	/// </remarks>
	public int EnqueueTriageDependabot(
		string? organization,
		IReadOnlyList<RepositoryDashboardRow> rows,
		string? consoleNodeKey)
	{
		var queued = 0;

		foreach (var row in rows)
		{
			var item = lanes.Enqueue(
				$"Triage Dependabot for {row.RepositoryName}",
				WorkDescriptor.ForRepository(WorkKind.TriageDependabot, organization, row.RepositoryFullName),
				$"triagedependabot:{row.RepositoryFullName}",
				null,
				consoleNodeKey);

			if (item is not null)
			{
				queued++;
			}
		}

		return queued;
	}

	/// <summary>
	/// Queues one AI fix per target for one repository. Returns how many were queued.
	/// </summary>
	/// <param name="organization">The organisation it belongs to.</param>
	/// <param name="repositoryFullName">The repository, as "owner/name".</param>
	/// <param name="targets">The rules to fix, one item each — or one item per file, where a rule split.</param>
	/// <param name="consoleNodeKey">The console the output belongs to.</param>
	/// <remarks>
	/// One item per target rather than one per repository: the prompt stays small, which is most of what
	/// makes a small model succeed, and a rule it cannot manage does not take the others with it. They
	/// share the repository's lane, so they run one at a time against that working tree regardless of how
	/// many are queued.
	/// <para>
	/// The file, where there is one, is part of the deduplication key as well as the descriptor. Without
	/// it, queueing three files of one rule would collapse to one item and two of the three would never
	/// be attempted.
	/// </para>
	/// </remarks>
	public int EnqueueAiFix(
		string? organization,
		string repositoryFullName,
		IReadOnlyList<AiFixTarget> targets,
		string? consoleNodeKey)
	{
		var queued = 0;

		foreach (var target in targets)
		{
			var ruleId = target.RuleId;

			var parameters = target.Path is { Length: > 0 } path
				? new[] { ("ruleId", ruleId), ("path", path) }
				: [("ruleId", ruleId)];

			var item = lanes.Enqueue(
				target.Path is { Length: > 0 } named
					? $"Fix {ruleId} with AI in {ShortName(repositoryFullName)}: {FileName(named)}"
					: $"Fix {ruleId} with AI in {ShortName(repositoryFullName)}",
				WorkDescriptor.ForRepository(
					WorkKind.FixWithAiRule,
					organization,
					repositoryFullName,
					parameters),
				$"aifix:{repositoryFullName}:{ruleId}:{target.Path ?? string.Empty}",
				null,
				consoleNodeKey);

			if (item is not null)
			{
				queued++;
			}
		}

		return queued;
	}

	/// <summary>
	/// Queues the work that gets one clone out from behind its uncommitted changes.
	/// </summary>
	/// <param name="organization">The owning organisation, or null.</param>
	/// <param name="repositoryFullName">The repository, as "owner/name".</param>
	/// <param name="consoleNodeKey">The console the output belongs to.</param>
	/// <returns>Whether an item was queued; false when one is already waiting for this repository.</returns>
	public bool EnqueueUnstick(string? organization, string repositoryFullName, string? consoleNodeKey)
		=> lanes.Enqueue(
			$"Unstick {ShortName(repositoryFullName)} with AI",
			WorkDescriptor.ForRepository(WorkKind.UnstickWithAi, organization, repositoryFullName),
			$"unstick:{repositoryFullName}",
			null,
			consoleNodeKey) is not null;

	/// <summary>
	/// Queues one analysis per human-raised issue.
	/// </summary>
	/// <param name="organization">The owning organisation, or null.</param>
	/// <param name="repositoryFullName">The repository, as "owner/name".</param>
	/// <param name="issueNumbers">The issues to analyse.</param>
	/// <param name="consoleNodeKey">Which console the work narrates itself to.</param>
	/// <returns>How many items were queued.</returns>
	/// <remarks>
	/// One item per issue, not one per repository. A slow local model chewing through a long thread
	/// should be separately stoppable, and an issue it cannot make sense of should not hold up the
	/// others behind it.
	/// </remarks>
	public int EnqueueIssueAnalysis(
		string? organization,
		string repositoryFullName,
		IReadOnlyList<int> issueNumbers,
		string? consoleNodeKey)
	{
		var queued = 0;

		foreach (var number in issueNumbers)
		{
			var item = lanes.Enqueue(
				$"Analyse #{number} in {ShortName(repositoryFullName)}",
				WorkDescriptor.ForRepository(
					WorkKind.AnalyseIssue,
					organization,
					repositoryFullName,
					[("issueNumber", number.ToString(CultureInfo.InvariantCulture))]),
				$"analyseissue:{repositoryFullName}:{number}",
				null,
				consoleNodeKey);

			if (item is not null)
			{
				queued++;
			}
		}

		return queued;
	}

	/// <summary>
	/// Queues the fix an analysis asked for.
	/// </summary>
	/// <param name="organization">The owning organisation, or null.</param>
	/// <param name="repositoryFullName">The repository, as "owner/name".</param>
	/// <param name="issueNumber">The issue whose brief is to be acted on.</param>
	/// <param name="consoleNodeKey">Which console the work narrates itself to.</param>
	/// <returns>Whether an item was queued.</returns>
	public bool EnqueueIssueFix(
		string? organization,
		string repositoryFullName,
		int issueNumber,
		string? consoleNodeKey)
		=> lanes.Enqueue(
			$"Fix #{issueNumber} with AI in {ShortName(repositoryFullName)}",
			WorkDescriptor.ForRepository(
				WorkKind.FixWithAiIssue,
				organization,
				repositoryFullName,
				[("issueNumber", issueNumber.ToString(CultureInfo.InvariantCulture))]),
			$"fixissue:{repositoryFullName}:{issueNumber}",
			null,
			consoleNodeKey) is not null;

	/// <summary>
	/// The file's own name, without its folders. A queued item's title has room for one of the two, and
	/// which file it is matters more than where it sits.
	/// </summary>
	private static string FileName(string path)
	{
		var normalised = path.Replace('\\', '/');

		return normalised.Contains('/', StringComparison.Ordinal)
			? normalised.Split('/')[^1]
			: normalised;
	}

	/// <summary>The repository's name without its owner, for a title that has to stay readable.</summary>
	private static string ShortName(string repositoryFullName)
		=> repositoryFullName.Contains('/', StringComparison.Ordinal)
			? repositoryFullName.Split('/')[^1]
			: repositoryFullName;

	/// <summary>Queues a clone of every given candidate. Returns how many were queued.</summary>
	/// <param name="organization">The organisation they belong to.</param>
	/// <param name="targets">The repositories to clone.</param>
	/// <param name="consoleNodeKey">The console the output belongs to.</param>
	public int EnqueueClone(
		string organization,
		IReadOnlyList<RepositoryCloneCandidate> targets,
		string? consoleNodeKey)
	{
		var queued = 0;

		foreach (var target in targets)
		{
			var item = lanes.Enqueue(
				$"Clone {target.FullName}",
				WorkDescriptor.ForRepository(WorkKind.Clone, organization, target.FullName),
				$"clone:{target.FullName}",
				step: null,
				consoleNodeKey);

			if (item is not null)
			{
				queued++;
			}
		}

		return queued;
	}

	/// <summary>
	/// Queues one rule's auto-fix against every affected repository, optionally following each fix
	/// with a Commit &amp; push (a pull request into main) in the same lane. Returns how many
	/// repositories were queued.
	/// </summary>
	/// <param name="organization">The organisation the repositories belong to.</param>
	/// <param name="ruleId">The rule to apply.</param>
	/// <param name="repositoryFullNames">The repositories it affects.</param>
	/// <param name="push">Whether to commit and push each repository after fixing it.</param>
	/// <param name="consoleNodeKey">The console the output belongs to.</param>
	public int EnqueueRule(
		string organization,
		string ruleId,
		IReadOnlyList<string> repositoryFullNames,
		bool push,
		string? consoleNodeKey)
	{
		var queued = 0;

		foreach (var repositoryFullName in repositoryFullNames)
		{
			var fix = lanes.Enqueue(
				$"Fix {ruleId} — {repositoryFullName}",
				WorkDescriptor.ForRepository(WorkKind.FixRule, organization, repositoryFullName, ("ruleId", ruleId)),
				$"fix-rule:{repositoryFullName}:{ruleId}",
				step: null,
				consoleNodeKey);

			if (fix is null)
			{
				continue;
			}

			queued++;

			// Queued behind the fix in the same lane, which is what makes "apply and push" atomic per
			// repository without any coordination: the lane is the ordering.
			if (push)
			{
				EnqueueTrailingPush(organization, repositoryFullName, consoleNodeKey);
			}
		}

		return queued;
	}

	/// <summary>
	/// Queues one Commit &amp; push at the end of each repository's lane, behind every fix queued so far,
	/// so the action they belong to becomes one pull request. Returns how many were queued.
	/// </summary>
	/// <param name="organization">The organisation the repositories belong to.</param>
	/// <param name="repositoryFullNames">The repositories to deliver.</param>
	/// <param name="consoleNodeKey">The console the output belongs to.</param>
	public int EnqueueTrailingPush(
		string? organization,
		IReadOnlyList<string> repositoryFullNames,
		string? consoleNodeKey)
		=> repositoryFullNames.Count(repositoryFullName => EnqueueTrailingPush(organization, repositoryFullName, consoleNodeKey));

	/// <remarks>
	/// Folded only into a pending push already at the tail: a second one straight after it would find
	/// nothing to deliver. An earlier pending push is never moved behind a later fix, because a fix
	/// refuses a clone with uncommitted changes and would then find the first fix still there.
	/// </remarks>
	private bool EnqueueTrailingPush(string? organization, string repositoryFullName, string? consoleNodeKey)
	{
		var descriptor = WorkDescriptor.ForRepository(WorkKind.CommitAndPush, organization, repositoryFullName);
		var tail = lanes.ItemsFor(descriptor.LaneKey).LastOrDefault();

		if (tail is { State: WorkItemState.Pending, Descriptor.Kind: WorkKind.CommitAndPush })
		{
			return false;
		}

		return lanes.Enqueue(
			$"Commit & push {repositoryFullName}",
			descriptor,
			$"commit-push:{repositoryFullName}",
			WorkflowStep.CommitAndPush,
			consoleNodeKey,
			wasInterrupted: false,
			foldDuplicates: false) is not null;
	}
}
