using System.Text.Json;

namespace PanoramicData.NugetManagement.Web.Services.Governance;

public sealed partial class GovernanceRecorder
{
	/// <summary>
	/// Records a Commit &amp; push, which delivers through a pull request, successful or refused.
	/// </summary>
	/// <param name="item">The work item.</param>
	/// <param name="repositoryFullName">The repository.</param>
	/// <param name="succeeded">Whether it was delivered, or there was nothing to deliver.</param>
	/// <param name="refusalReason">Why a guard refused it, if one did.</param>
	/// <param name="cloneRoot">The clone, from which the commit is described.</param>
	/// <param name="pullRequest">The pull request it went to, or null when none was opened.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <remarks>
	/// The commit is read by its sha, not from HEAD: once the branch is on origin the clone is back on
	/// main, which does not hold it.
	/// </remarks>
	public async Task RecordPushAsync(
		Models.WorkItem item,
		string repositoryFullName,
		bool succeeded,
		string? refusalReason,
		string? cloneRoot,
		Models.PullRequestDelivery? pullRequest,
		CancellationToken cancellationToken)
	{
		try
		{
			var sha = pullRequest?.HeadSha;
			List<string> files = [];
			PacketReference? packet = null;
			string? packetProblem = null;

			if (succeeded && cloneRoot is not null && sha is not null)
			{
				(files, packet, packetProblem) = await WritePushPacketAsync(repositoryFullName, cloneRoot, sha, pullRequest!, cancellationToken).ConfigureAwait(false);
			}

			ledger.Append(
				ActorFor(item),
				"push",
				repositoryFullName,
				null,
				PushEntry(item, succeeded, refusalReason, pullRequest, files, packet, packetProblem));
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
		{
			logger.LogWarning(ex, "Could not record a push to {Repository} in the ledger", repositoryFullName);
		}
	}

	private async Task<(List<string> Files, PacketReference? Packet, string? Problem)> WritePushPacketAsync(
		string repositoryFullName,
		string cloneRoot,
		string sha,
		Models.PullRequestDelivery pullRequest,
		CancellationToken cancellationToken)
	{
		var names = await GitAsync(cloneRoot, ["show", "--name-only", "--format=", sha], cancellationToken).ConfigureAwait(false);
		var files = (names ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

		var patch = await GitAsync(cloneRoot, ["show", "--no-color", "--format=%H%n%s", sha], cancellationToken).ConfigureAwait(false);

		try
		{
			var packet = packets.Write(new { kind = "push", repository = repositoryFullName, sha, branch = pullRequest.Branch, pullRequestNumber = pullRequest.Number, files, diff = Truncate(patch ?? string.Empty, MaxDiffCharacters) });
			return (files, packet, null);
		}
		catch (PacketRefusedException ex)
		{
			return (files, null, ex.Message);
		}
	}

	private static object PushEntry(
		Models.WorkItem item,
		bool succeeded,
		string? refusalReason,
		Models.PullRequestDelivery? pullRequest,
		List<string> files,
		PacketReference? packet,
		string? packetProblem)
		=> new
		{
			workItemId = item.Id,
			succeeded,
			refusalReason,
			sha = pullRequest?.HeadSha,
			branch = pullRequest?.Branch,
			pullRequestNumber = pullRequest?.Number,
			pullRequestUrl = pullRequest?.Url,
			landing = pullRequest?.Landing.ToString(),
			files,
			packet,
			packetProblem
		};
}
