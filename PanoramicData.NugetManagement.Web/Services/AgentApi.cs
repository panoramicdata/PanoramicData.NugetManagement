using System.Net;
using System.Security.Cryptography;
using System.Text;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>
/// The <c>/agent</c> endpoints: a small, loopback-only, token-protected window onto the tree for a coding
/// agent working alongside the person.
/// </summary>
/// <remarks>
/// Exists so an agent can see what the tree shows and start the same work the buttons start, without a
/// person relaying either. It is deliberately narrower than the UI. It reads state and transcripts, and
/// queues the kinds listed in its queueable table, among them git sync and commit-and-push, which opens a
/// pull request into main rather than pushing to it. Publish and every other outward-facing action are
/// not reachable from here, and adding one should be a decision made in this file rather than a side
/// effect of a new <see cref="WorkKind"/>.
/// <para>
/// Three independent gates, all of which must hold: the API is only mapped when a token is configured,
/// the caller must be on loopback, and the token must match in constant time.
/// </para>
/// </remarks>
public static partial class AgentApi
{
	/// <summary>The kinds of work the API will queue, by the name a caller uses.</summary>
	private static readonly Dictionary<string, WorkKind> _queueable = new(StringComparer.OrdinalIgnoreCase)
	{
		["reassess"] = WorkKind.Reassess,
		["build"] = WorkKind.Build,
		["test"] = WorkKind.Test,
		["clone"] = WorkKind.Clone,
		["git-sync"] = WorkKind.GitSync,
		["fix-all"] = WorkKind.FixAll,
		["fix-rule"] = WorkKind.FixRule,
		["commit-and-push"] = WorkKind.CommitAndPush,
		["publish"] = WorkKind.Publish
	};

	/// <summary>The rule that fails on committed, unreleased work, which publishing clears.</summary>
	private const string UnreleasedWorkRuleId = "VER-05";

	/// <summary>Rules that report release state: unreleased work, an unpublished tag, a failed release run. A new release clears each.</summary>
	private static readonly string[] _releaseStateRuleIds = [UnreleasedWorkRuleId, "CI-11", "CI-13"];

	/// <summary>
	/// Kinds that leave the machine, and so are refused unless the repository is in the state that makes
	/// them reasonable.
	/// </summary>
	/// <remarks>
	/// Both guards sit here, ahead of the executors' own, so that an agent's loop cannot reach them with
	/// a repository the person would never have chosen. Publishing to nuget.org cannot be undone — a
	/// version, once published, can only be unlisted — so it additionally needs <c>confirm: true</c>.
	/// </remarks>
	internal static string? Refusal(WorkKind kind, RepositoryDashboardRow row, bool confirm)
		=> kind switch
		{
			WorkKind.CommitAndPush => row.IsClonedLocally ? null : "the repository is not cloned locally",
			WorkKind.Publish => PublishRefusal(row, confirm),
			_ => null
		};

	/// <summary>
	/// Queues the same refresh the dashboard's Refresh button does: discover every organisation's repositories,
	/// then re-assess them. This is how a repository created after the app started becomes visible.
	/// </summary>
	/// <param name="lanes">The work lanes.</param>
	/// <returns>The queued item, or null when a refresh is already waiting and folds this request into itself.</returns>
	/// <remarks>
	/// A refresh that is already running does not fold the request, because it may have listed the organisation before
	/// the repository existed; asking again earns a fresh pass behind it. It spends the same GitHub API budget as the button.
	/// </remarks>
	internal static WorkItem? EnqueueRefresh(WorkLaneService lanes)
		=> lanes.Enqueue(
			"Refresh every organisation",
			WorkDescriptor.ForOrganization(WorkKind.RefreshAll, null),
			"refresh:*",
			step: null,
			consoleNodeKey: null);

	/// <summary>
	/// Why a repository is outside governance, or null when it is governed. Archived and fork repositories are
	/// excluded automatically, and anyone can exclude one by hand.
	/// </summary>
	/// <param name="row">The repository.</param>
	/// <param name="userExcluded">Whether someone excluded it by hand.</param>
	internal static string? ExclusionReason(RepositoryDashboardRow row, bool userExcluded)
		=> row.AutoExclusionReason ?? (userExcluded ? "excluded by a person" : null);

	/// <summary>
	/// The parameters an agent-queued item carries. A test run is sandboxed: the developer's credentials would
	/// make live vendor calls and print keys, and CI's environment is the one the tests must pass in.
	/// </summary>
	/// <param name="kind">The kind of work.</param>
	/// <param name="ruleId">The rule, for a rule fix.</param>
	internal static (string, string)[] QueueParameters(WorkKind kind, string? ruleId)
		=> kind switch
		{
			WorkKind.FixRule => [("ruleId", ruleId!.ToUpperInvariant())],
			WorkKind.Test => [("sandbox", "true")],
			_ => []
		};

	private static string? PublishRefusal(RepositoryDashboardRow row, bool confirm)
	{
		if (!confirm)
		{
			return "publishing is irreversible and needs confirm: true";
		}

		var blocking = BlockingFailures(row);
		if (row.Assessment is null || blocking != 0)
		{
			return $"the repository is not green ({blocking} failing besides {string.Join(", ", _releaseStateRuleIds)})";
		}

		return IsCleanAndInStep(row) ? null : "the working tree is not clean and in step with origin";
	}

	// VER-05 fails on any unreleased commit, so only publishing can clear it.
	private static int BlockingFailures(RepositoryDashboardRow row)
		=> row.TotalFailures - row.StaleIssues.Count() - (row.Assessment?.RuleResults.Count(r => !r.Passed && _releaseStateRuleIds.Contains(r.RuleId)) ?? 0);

	private static bool IsCleanAndInStep(RepositoryDashboardRow row)
		=> row.IsWorkingTreeClean == true && row.HasUnpushedCommits != true && row.IsSyncedWithOrigin == true;

	/// <summary>Maps the endpoints, or maps nothing when no token is configured.</summary>
	/// <param name="app">The application.</param>
	/// <param name="token">The configured bearer token, or null/empty to leave the API unmapped.</param>
	public static void MapAgentApi(this WebApplication app, string? token)
	{
		if (string.IsNullOrWhiteSpace(token))
		{
			return;
		}

		var expected = Encoding.UTF8.GetBytes(token);

		var group = app.MapGroup("/agent")
			.DisableAntiforgery()
			.AddEndpointFilter((context, next) => AuthoriseAsync(context, next, expected));

		MapObservation(group);
		MapWork(group);
		MapGovernance(group);
	}
}
