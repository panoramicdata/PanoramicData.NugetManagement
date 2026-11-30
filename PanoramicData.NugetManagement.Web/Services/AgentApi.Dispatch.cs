using System.Net;
using System.Security.Cryptography;
using System.Text;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The dispatch members of <see cref="AgentApi"/>.</summary>
public static partial class AgentApi
{
	private static IResult QueueKind(QueueRequest request, RepositoryDashboardRow row, WorkLaneService lanes)
	{
		if (request.Kind is null || !_queueable.TryGetValue(request.Kind, out var kind))
		{
			return Results.Json(
				new { error = $"kind must be one of: ai-fix, unstick, {string.Join(", ", _queueable.Keys)}" },
				statusCode: StatusCodes.Status400BadRequest);
		}

		if (QueueRefusal(request, row, kind) is { } refusal)
		{
			return refusal;
		}

		var parameters = QueueParameters(kind, request.RuleId);

		var item = lanes.Enqueue(
			$"{kind} {row.RepositoryFullName}",
			WorkDescriptor.ForRepository(kind, row.Organization, row.RepositoryFullName, parameters),
			$"{kind}:{row.RepositoryFullName}:{string.Join(',', parameters.Select(p => p.Item2))}",
			step: null,
			consoleNodeKey: null);

		return Results.Json(new { queued = item is null ? 0 : 1, id = item?.Id });
	}

	private static IResult? QueueRefusal(QueueRequest request, RepositoryDashboardRow row, WorkKind kind)
	{
		if (Refusal(kind, row, request.Confirm == true) is { } refusal)
		{
			return Results.Json(new { error = $"refused: {refusal}" }, statusCode: StatusCodes.Status409Conflict);
		}

		return kind == WorkKind.FixRule && string.IsNullOrWhiteSpace(request.RuleId)
			? Results.Json(new { error = "fix-rule needs ruleId" }, statusCode: StatusCodes.Status400BadRequest)
			: null;
	}

	private static IResult HandleRefresh(WorkLaneService lanes)
	{
		using var origin = Governance.QueueOrigin.Use("agent-api");

		var item = EnqueueRefresh(lanes);

		return Results.Json(new
		{
			queued = item is null ? 0 : 1,
			id = item?.Id,
			note = item is null ? "A refresh is already waiting its turn and will pick up what exists now." : null
		});
	}

	private static IResult HandleCancel(WorkLaneService lanes, string id)
	{
		lanes.Cancel(id);

		return Results.Json(new { cancelled = id });
	}

	/// <summary>
	/// The governance record: the ledger, the policy, and the packets the ledger points at.
	/// </summary>
	private static void MapGovernance(RouteGroupBuilder group)
	{
		group.MapGet("/ledger", HandleLedger);
		group.MapGet("/ledger/verify", (Governance.GovernanceLedger ledger) => Results.Json(ledger.Verify()));
		group.MapPost("/ledger/note", HandleLedgerNote);
		group.MapGet("/policy", (Governance.AutopilotPolicyStore store) => Results.Json(new { hash = store.PolicyHash, policy = store.Current }));
		group.MapPut("/policy", HandlePolicyUpdate);
		group.MapGet("/packet", HandlePacket);
	}

	private static IResult HandleLedger(Governance.GovernanceLedger ledger, string? kind, string? repo, int? take, long? before)
		=> Results.Json(ledger.Query(kind, repo, take ?? 100, before));

	private static IResult HandleLedgerNote(NoteRequest request, Governance.GovernanceLedger ledger)
	{
		if (string.IsNullOrWhiteSpace(request.Summary))
		{
			return Results.Json(new { error = "a note needs a summary" }, statusCode: StatusCodes.Status400BadRequest);
		}

		// Always attributed to the session, never to Autopilot: a note is a person or reviewer saying
		// something about the record, and must not be mistaken for the system's own action.
		var entry = ledger.Append(
			"claude-session",
			"note",
			request.Repository,
			request.RuleId,
			new { request.Summary, request.Data });

		return Results.Json(entry);
	}
}
