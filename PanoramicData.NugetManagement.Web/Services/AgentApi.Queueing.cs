using System.Net;
using System.Security.Cryptography;
using System.Text;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The queueing members of <see cref="AgentApi"/>.</summary>
public static partial class AgentApi
{
	private static IResult HandleQueue(
		QueueRequest request,
		DashboardCacheService cache,
		WorkLaneService lanes,
		WorkFanOut fanOut,
		RuntimeSettingsService settings,
		Remediations.RemediationRegistry remediationRegistry)
	{
		// Everything queued here is the agent API's doing, and the ledger says so.
		using var origin = Governance.QueueOrigin.Use("agent-api");

		if (string.IsNullOrWhiteSpace(request.Repository) || cache.GetRow(request.Repository) is not { } row)
		{
			return Results.Json(new { error = "no such repository" }, statusCode: StatusCodes.Status404NotFound);
		}

		if (ExclusionReason(row, settings.IsRepositoryExcluded(row.RepositoryFullName)) is { } excludedBecause)
		{
			return Results.Json(
				new { error = $"refused: {row.RepositoryFullName} is excluded from governance ({excludedBecause})" },
				statusCode: StatusCodes.Status409Conflict);
		}

		if (string.Equals(request.Kind, "ai-fix", StringComparison.OrdinalIgnoreCase))
		{
			return QueueAiFix(request, row, fanOut, remediationRegistry);
		}

		return string.Equals(request.Kind, "unstick", StringComparison.OrdinalIgnoreCase)
			? QueueUnstick(row, fanOut)
			: QueueKind(request, row, lanes);
	}

	private static IResult QueueAiFix(
		QueueRequest request,
		RepositoryDashboardRow row,
		WorkFanOut fanOut,
		Remediations.RemediationRegistry remediationRegistry)
	{
		if (string.IsNullOrWhiteSpace(request.RuleId))
		{
			return Results.Json(new { error = "ai-fix needs ruleId" }, statusCode: StatusCodes.Status400BadRequest);
		}

		// "*" is every rule the app itself would offer Fix with AI for, one session per file where a
		// rule names files, minus anything the caller asks to skip.
		if (request.RuleId == "*")
		{
			return QueueEveryAiFix(request, row, fanOut, remediationRegistry);
		}

		var failing = row.Assessment?.RuleResults.Any(r => !r.Passed
			&& string.Equals(r.RuleId, request.RuleId, StringComparison.OrdinalIgnoreCase)) == true;

		if (!failing)
		{
			return Results.Json(new { error = $"{request.RuleId} is not failing on {row.RepositoryFullName}" }, statusCode: StatusCodes.Status409Conflict);
		}

		var queuedFixes = fanOut.EnqueueAiFix(
			row.Organization,
			row.RepositoryFullName,
			[new AiFixTarget(request.RuleId.ToUpperInvariant(), string.IsNullOrWhiteSpace(request.Path) ? null : request.Path)],
			consoleNodeKey: null);

		return Results.Json(new { queued = queuedFixes });
	}

	private static IResult QueueEveryAiFix(
		QueueRequest request,
		RepositoryDashboardRow row,
		WorkFanOut fanOut,
		Remediations.RemediationRegistry remediationRegistry)
	{
		var skip = new HashSet<string>(request.Skip ?? [], StringComparer.OrdinalIgnoreCase);

		var targets = AiFixCandidates.For(row, remediationRegistry)
			.Where(target => !skip.Contains(target.RuleId))
			.ToList();

		return Results.Json(new
		{
			queued = fanOut.EnqueueAiFix(row.Organization, row.RepositoryFullName, targets, consoleNodeKey: null),
			targets = targets.Select(t => t.ToString())
		});
	}

	private static IResult QueueUnstick(RepositoryDashboardRow row, WorkFanOut fanOut)
	{
		if (!AiFixTargets.IsStuck(row))
		{
			return Results.Json(
				new { error = $"{row.RepositoryFullName} is not stuck: its working tree has no uncommitted changes" },
				statusCode: StatusCodes.Status409Conflict);
		}

		return Results.Json(new { queued = fanOut.EnqueueUnstick(row.Organization, row.RepositoryFullName, consoleNodeKey: null) ? 1 : 0 });
	}
}
