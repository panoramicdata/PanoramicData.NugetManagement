using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

public sealed partial class WorkExecutors
{
	/// <summary>
	/// Runs one remediation write phase followed by the read-only refresh and re-assessment,
	/// undoing a part-applied fix when the user stops it before the write phase finishes.
	/// </summary>
	/// <remarks>
	/// Shared by the rule, category and all-remediations fixes so the three cannot diverge in
	/// behaviour that is this easy to get wrong.
	/// </remarks>
	/// <param name="item">The item being executed.</param>
	/// <param name="row">The repository being fixed.</param>
	/// <param name="ruleId">The rule recorded against the remediation, or null when not a single rule.</param>
	/// <param name="apply">Applies the remediation and returns what was applied.</param>
	/// <param name="describeApplied">Builds the console line from the number of remediations applied.</param>
	/// <param name="afterReassess">Optional read-only step run after the re-assessment.</param>
	/// <param name="cancellationToken">Signalled when the user stops the item.</param>
	private async Task RunStoppableFixAsync(
		WorkItem item,
		RepositoryDashboardRow row,
		string? ruleId,
		Func<Task<List<string>>> apply,
		Func<int, string> describeApplied,
		Action? afterReassess,
		CancellationToken cancellationToken)
	{
		// Whether the write phase finished. Everything after it only reads the clone, so a Stop from
		// that point on has nothing to undo — see the catch below.
		var remediationCompleted = false;

		try
		{
			var applied = await apply().ConfigureAwait(false);
			remediationCompleted = true;
			governance?.RecordRemediation(item, row.RepositoryFullName, ruleId, applied);

			await dashboard.RefreshGitStatusAsync(row, cancellationToken).ConfigureAwait(false);
			cache.UpsertRow(row);
			Say(describeApplied(applied.Count));

			await ReassessAfterFixAsync(row, cancellationToken).ConfigureAwait(false);

			afterReassess?.Invoke();
		}
		catch (OperationCanceledException)
		{
			// Atomic over the WRITE phase only. A remediation stopped part-way is undone, so the clone
			// is left as it was found rather than carrying half a fix into the next commit — but once
			// the remediation has landed, the re-assessment that follows only reads the clone, and
			// throwing away a fix the user asked for because a subsequent read was interrupted would
			// destroy work they never asked to undo.
			await RevertIfRemediationIncompleteAsync(row, remediationCompleted).ConfigureAwait(false);
			throw;
		}
		catch (Exception ex)
		{
			Say($"❌ Error: {ex.Message}");
		}
	}
}
