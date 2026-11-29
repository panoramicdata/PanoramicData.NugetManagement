namespace PanoramicData.NugetManagement.Web.Services;

public static partial class AgentApi
{
	/// <summary>The request body for adding a note to the ledger.</summary>
	/// <param name="Summary">What is being recorded.</param>
	/// <param name="Repository">The repository it concerns, if any.</param>
	/// <param name="RuleId">The rule it concerns, if any.</param>
	/// <param name="Data">Anything further.</param>
	public sealed record NoteRequest(string? Summary, string? Repository, string? RuleId, System.Text.Json.JsonElement? Data);

	/// <summary>The request body for changing the policy.</summary>
	/// <param name="Policy">The new policy, whole.</param>
	/// <param name="Reason">Why. Required.</param>
	public sealed record PolicyUpdate(Governance.AutopilotPolicy? Policy, string? Reason);

	/// <summary>The request body for queueing work.</summary>
	/// <param name="Kind">One of <c>ai-fix</c>, <c>reassess</c>, <c>build</c>, <c>test</c>, <c>clone</c>.</param>
	/// <param name="Repository">The repository, as "owner/name".</param>
	/// <param name="RuleId">For <c>ai-fix</c>, the failing rule.</param>
	/// <param name="Path">For <c>ai-fix</c>, optionally the one file to fix.</param>
	/// <param name="Confirm">Required, and true, for <c>publish</c>.</param>
	/// <param name="Skip">For <c>ai-fix</c> with <c>ruleId: "*"</c>, rule ids to leave out.</param>
	public sealed record QueueRequest(
		string? Kind,
		string? Repository,
		string? RuleId,
		string? Path,
		bool? Confirm = null,
		string[]? Skip = null);
}
