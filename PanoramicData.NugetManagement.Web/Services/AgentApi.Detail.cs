using System.Net;
using System.Security.Cryptography;
using System.Text;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The detail members of <see cref="AgentApi"/>.</summary>
public static partial class AgentApi
{
	private static IResult HandleRepository(
		DashboardCacheService cache,
		Remediations.RemediationRegistry remediations,
		string owner,
		string name)
	{
		if (cache.GetRow($"{owner}/{name}") is not { } row)
		{
			return Results.Json(new { error = "no such repository" }, statusCode: StatusCodes.Status404NotFound);
		}

		return Results.Json(RepositoryDetail(row, remediations));
	}

	private static object RepositoryDetail(RepositoryDashboardRow row, Remediations.RemediationRegistry remediations)
		=> new
		{
			repository = row.RepositoryFullName,
			cloned = row.IsClonedLocally,
			localPath = row.LocalPath,
			branch = row.CurrentBranch,
			workingTreeClean = row.IsWorkingTreeClean,
			unpushedCommits = row.HasUnpushedCommits,
			syncedWithOrigin = row.IsSyncedWithOrigin,
			status = row.Status.ToString(),
			statusMessage = row.StatusMessage,
			lastBuild = row.LastBuildState?.ToString(),
			lastTest = row.LastTestState?.ToString(),
			totalFailures = row.TotalFailures,
			staleIssues = row.StaleIssues.Select(i => new { i.Number, i.Title }),
			packages = row.Packages.Select(pk => new { id = pk.PackageId, latest = pk.LatestVersion }),
			latestTag = row.LatestTag,
			nextVersion = row.NextVersion,
			failingRules = row.Assessment?.RuleResults
				.Where(r => !r.Passed && r.IsApplicable)
				.Select(r => FailingRuleDetail(r, remediations))
		};

	private static object FailingRuleDetail(PanoramicData.NugetManagement.Models.RuleResult r, Remediations.RemediationRegistry remediations)
		=> new
		{
			rule = r.RuleId,
			name = r.RuleName,
			severity = r.Severity.ToString(),
			message = r.Message,
			fix = FixRoute(r.RuleId, remediations),
			targets = r.Advisory?.Targets?.Select(t => t.Path),

			// What the rule itself says about the failure, which is more than its one-line
			// message — for the Codacy rules it is the individual issues. Cut, because an
			// advisory can run to many pages.
			detail = Truncate(r.Advisory?.Detail, 3000),
			data = r.Advisory?.Data
		};

	private static IResult HandleRules(Remediations.RemediationRegistry remediations, AiPlaybookRegistry playbooks)
		=> Results.Json(PanoramicData.NugetManagement.Services.RuleRegistry.Rules.Select(rule => new
		{
			rule = rule.RuleId,
			name = rule.RuleName,
			category = rule.Category.ToString(),
			severity = rule.Severity.ToString(),
			fix = FixRoute(rule.RuleId, remediations),
			playbook = playbooks.For(rule.RuleId) is not null
		}));

	private static IResult HandleWorkList(AgentWorkObserver observer, string? kind, string? state, string? repo, int? take)
		=> Results.Json(observer.Items
			.Where(i => BlankOrEquals(kind, i.Descriptor.Kind.ToString()))
			.Where(i => BlankOrEquals(state, i.State.ToString()))
			.Where(i => BlankOrEquals(repo, i.RepositoryFullName))
			.Reverse()
			.Take(Math.Clamp(take ?? 100, 1, 1000))
			.Select(Describe));

	/// <summary>True when there is no filter, or the value matches it without regard to case.</summary>
	private static bool BlankOrEquals(string? filter, string? value)
		=> string.IsNullOrWhiteSpace(filter) || string.Equals(value, filter, StringComparison.OrdinalIgnoreCase);

	private static IResult HandleWorkItem(AgentWorkObserver observer, string id)
	{
		if (observer.Find(id) is not { } item)
		{
			return Results.Json(new { error = "no such work item" }, statusCode: StatusCodes.Status404NotFound);
		}

		return Results.Json(Describe(item));
	}

	private static IResult HandleTranscript(AgentWorkObserver observer, string id, int? since)
	{
		if (observer.Find(id) is not { } item)
		{
			return Results.Json(new { error = "no such work item" }, statusCode: StatusCodes.Status404NotFound);
		}

		var lines = item.Transcript.Snapshot();
		var from = Math.Clamp(since ?? 0, 0, lines.Count);

		return Results.Json(new
		{
			total = lines.Count,
			state = item.State.ToString(),
			lines = lines.Skip(from).Select((line, i) => new
			{
				index = from + i,
				kind = line.Kind.ToString(),
				at = line.AtUtc,
				text = line.Text
			})
		});
	}
}
