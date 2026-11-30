using System.Net;
using System.Security.Cryptography;
using System.Text;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The governance members of <see cref="AgentApi"/>.</summary>
public static partial class AgentApi
{
	private static IResult HandlePolicyUpdate(PolicyUpdate request, Governance.AutopilotPolicyStore store)
	{
		if (request.Policy is null || string.IsNullOrWhiteSpace(request.Reason))
		{
			return Results.Json(new { error = "a policy change needs a policy and a reason" }, statusCode: StatusCodes.Status400BadRequest);
		}

		return Results.Json(new { hash = store.Update(request.Policy, "agent-api", request.Reason) });
	}

	private static IResult HandlePacket(Governance.ReviewPacketStore packets, string path, string sha256)
	{
		try
		{
			return packets.Read(new Governance.PacketReference(path, sha256, 0)) is { } packet
				? Results.Json(packet)
				: Results.Json(new { error = "no such packet" }, statusCode: StatusCodes.Status404NotFound);
		}
		catch (InvalidDataException ex)
		{
			return Results.Json(new { error = ex.Message }, statusCode: StatusCodes.Status409Conflict);
		}
	}

	/// <summary>
	/// How a rule can be fixed: by a deterministic remediation, remotely (graded on the published branch),
	/// outside the working tree, or by the model.
	/// </summary>
	private static string FixRoute(string ruleId, Remediations.RemediationRegistry remediations)
	{
		var rule = PanoramicData.NugetManagement.Services.RuleRegistry.Rules
			.FirstOrDefault(r => string.Equals(r.RuleId, ruleId, StringComparison.OrdinalIgnoreCase));

		if (remediations.Get(ruleId) is not null)
		{
			return rule is PanoramicData.NugetManagement.Rules.IRemotelyGraded ? "remediation+remote" : "remediation";
		}

		return rule switch
		{
			PanoramicData.NugetManagement.Rules.IFixedOutsideTheWorkingTree => "outside-tree",
			PanoramicData.NugetManagement.Rules.IRemotelyGraded => "ai+remote",
			_ => "ai"
		};
	}

	private static string? Truncate(string? text, int length)
		=> text is null || text.Length <= length ? text : text[..length] + "…";

	private static List<string> FailingRuleIds(RepositoryDashboardRow row)
		=> row.Assessment?.RuleResults
			.Where(r => !r.Passed && r.IsApplicable)
			.Select(r => r.RuleId)
			.Order(StringComparer.Ordinal)
			.ToList() ?? [];

	private static object Describe(WorkItem item) => new
	{
		id = item.Id,
		title = item.Title,
		kind = item.Descriptor.Kind.ToString(),
		repository = item.RepositoryFullName,
		state = item.State.ToString(),
		succeeded = item.Succeeded,
		progress = item.Progress,
		transcriptLines = item.Transcript.Count
	};
}
