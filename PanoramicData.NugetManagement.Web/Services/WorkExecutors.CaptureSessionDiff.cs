using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Services.AiChange;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The capturesessiondiff members of <see cref="WorkExecutors"/>.</summary>
public partial class WorkExecutors
{
	private async Task<string> CaptureSessionDiffAsync(RepositoryDashboardRow row, List<string> writtenFiles)
		=> governance is not null && row.LocalPath is not null && writtenFiles.Count > 0
			? await governance.CaptureDiffAsync(row.LocalPath, writtenFiles, CancellationToken.None).ConfigureAwait(false)
			: string.Empty;

	private void RecordSession(RuleFixContext fix, string? keptProgress, List<string> writtenFiles, string sessionDiff, bool cancelled)
	{
		if (governance is null || fix.RecordedRequest is null)
		{
			return;
		}

		governance.RecordAiSession(
			fix.Item,
			fix.RecordedRequest,
			runtimeSettings.Ollama.Model,
			fix.RecordedOutcome,
			SessionVerdict(fix.Succeeded, keptProgress, cancelled),
			writtenFiles,
			sessionDiff,
			fix.RecordedLogPath);
	}

	internal static string SessionVerdict(bool succeeded, string? keptProgress, bool cancelled)
	{
		if (succeeded)
		{
			return "applied";
		}

		if (cancelled)
		{
			return "cancelled";
		}

		return keptProgress is not null ? "kept" : "reverted";
	}

	/// <returns>What progress was kept, or null when the session's writes were put back.</returns>
	private async Task<string?> RevertOrKeepAsync(RuleFixContext fix, CancellationToken cancellationToken)
	{
		// Not on a stop the user asked for: that is a request to put things back as they were.
		var keptProgress = fix.ProgressWorthKeeping is not null && !cancellationToken.IsCancellationRequested
			? await fix.ProgressWorthKeeping().ConfigureAwait(false)
			: null;

		if (keptProgress is not null)
		{
			Say($"📈 Coverage went from {keptProgress} — short of the target, but the tests compile and pass, "
				+ "so they are kept. Run it again to carry on from here.");
		}
		else
		{
			// Only what this session wrote, not everything the clone has changed. Discarding the lot
			// also destroys an earlier fix still waiting to be reviewed, which is how a failed run on
			// one rule came to threaten the successful run on another.
			var undone = fix.UndoWrites?.Invoke() ?? 0;

			Say(undone == 0
				? "↩️ Nothing this session wrote needed putting back."
				: $"↩️ Put back {undone} file(s) this session had written; other changes in the clone were left alone.");
		}

		await dashboard.RefreshGitStatusAsync(fix.Row, CancellationToken.None).ConfigureAwait(false);
		return keptProgress;
	}
}
