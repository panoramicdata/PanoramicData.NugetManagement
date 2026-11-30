using System.Net;
using System.Security.Cryptography;
using System.Text;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The observation members of <see cref="AgentApi"/>.</summary>
public static partial class AgentApi
{
	/// <summary>
	/// Lets a request through only from the loopback interface, carrying the configured bearer token.
	/// </summary>
	private static async ValueTask<object?> AuthoriseAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next, byte[] expected)
	{
		var http = context.HttpContext;

		if (http.Connection.RemoteIpAddress is not { } remote || !IPAddress.IsLoopback(remote))
		{
			return Results.Json(new { error = "loopback only" }, statusCode: StatusCodes.Status403Forbidden);
		}

		var header = http.Request.Headers.Authorization.ToString();
		var presented = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
			? Encoding.UTF8.GetBytes(header["Bearer ".Length..].Trim())
			: [];

		return presented.Length == expected.Length && CryptographicOperations.FixedTimeEquals(presented, expected)
			? await next(context).ConfigureAwait(false)
			: Results.Json(new { error = "bad token" }, statusCode: StatusCodes.Status401Unauthorized);
	}

	private static void MapObservation(RouteGroupBuilder group)
	{
		group.MapGet("/state", HandleState);
		group.MapGet("/repos", HandleRepos);
		group.MapGet("/repos/{owner}/{name}", HandleRepository);
		group.MapGet("/rules", HandleRules);
		group.MapGet("/work", HandleWorkList);
		group.MapGet("/work/{id}", HandleWorkItem);
		group.MapGet("/work/{id}/transcript", HandleTranscript);
	}

	private static void MapWork(RouteGroupBuilder group)
	{
		group.MapPost("/work", HandleQueue);
		group.MapPost("/refresh", HandleRefresh);
		group.MapPost("/work/{id}/cancel", HandleCancel);
	}

	private static IResult HandleState(
		DashboardCacheService cache,
		WorkLaneService lanes,
		RuntimeSettingsService settings,
		GitHubTokenProvider gitHub)
	{
		var rows = (cache.GetCachedRows() ?? [])
			.Where(r => ExclusionReason(r, settings.IsRepositoryExcluded(r.RepositoryFullName)) is null)
			.ToList();
		var items = lanes.Lanes.SelectMany(lane => lane.Items).ToList();

		return Results.Json(new
		{
			repositories = rows.Count,
			cloned = rows.Count(r => r.IsClonedLocally),
			lastRefreshUtc = cache.LastRefreshUtc,
			work = new
			{
				pending = items.Count(i => i.State == WorkItemState.Pending),
				running = items.Count(i => i.State == WorkItemState.Running)
			},
			ollama = new { configured = settings.Ollama.IsConfigured, model = settings.Ollama.Model },
			gitHubTokenAvailable = !string.IsNullOrEmpty(gitHub.AccessToken)
		});
	}

	private static IResult HandleRepos(DashboardCacheService cache, RuntimeSettingsService settings, string? q, bool? cloned, string? failing, bool? includeExcluded)
	{
		var rows = (cache.GetCachedRows() ?? [])
			.Where(r => NameContains(r, q))
			.Where(r => cloned is null || r.IsClonedLocally == cloned)
			.Where(r => includeExcluded == true || ExclusionReason(r, settings.IsRepositoryExcluded(r.RepositoryFullName)) is null)
			.Where(r => IsFailingRule(r, failing))
			.Take(200)
			.Select(r => RepositorySummary(r, ExclusionReason(r, settings.IsRepositoryExcluded(r.RepositoryFullName))));

		return Results.Json(rows);
	}

	private static bool NameContains(RepositoryDashboardRow row, string? query)
		=> string.IsNullOrWhiteSpace(query)
			|| row.RepositoryFullName.Contains(query, StringComparison.OrdinalIgnoreCase);

	private static bool IsFailingRule(RepositoryDashboardRow row, string? ruleId)
		=> string.IsNullOrWhiteSpace(ruleId)
			|| row.Assessment?.RuleResults.Any(x => !x.Passed
				&& string.Equals(x.RuleId, ruleId, StringComparison.OrdinalIgnoreCase)) == true;

	private static object RepositorySummary(RepositoryDashboardRow r, string? excluded)
		=> new
		{
			repository = r.RepositoryFullName,
			excluded,
			cloned = r.IsClonedLocally,
			status = r.Status.ToString(),
			failing = FailingRuleIds(r),
			totalFailures = r.TotalFailures,
			staleIssues = r.StaleIssues.Count(),
			green = r.Assessment is not null && r.TotalFailures == 0,
			clean = r.IsWorkingTreeClean,
			unpushed = r.HasUnpushedCommits,
			packages = r.Packages.Select(pk => new { id = pk.PackageId, latest = pk.LatestVersion }),
			latestTag = r.LatestTag
		};
}
