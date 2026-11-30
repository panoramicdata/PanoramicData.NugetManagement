using System.Globalization;
using Microsoft.Extensions.Options;
using Octokit;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Remediations;

namespace PanoramicData.NugetManagement.Web.Services;

public partial class DashboardService
{
	/// <summary>
	/// Applies automatic file-based remediations for all failed rules that have
	/// a registered remediation.
	/// Returns the list of files created/modified.
	/// </summary>
	public async Task<List<string>> ApplyRemediationsAsync(
		RepositoryDashboardRow row,
		Action<string>? onOutput,
		CancellationToken cancellationToken)
	{
		var applied = new List<string>();

		if (!await IsReadyForRemediationAsync(row, onOutput, cancellationToken).ConfigureAwait(false))
		{
			return applied;
		}

		ApplyFailures(row, applied, onOutput, cancellationToken);

		await ApplyFollowOnPassesAsync(row, applied, onOutput, cancellationToken).ConfigureAwait(false);

		if (applied.Count == 0)
		{
			onOutput?.Invoke("ℹ️ No auto-remediable issues found.");
		}
		else
		{
			onOutput?.Invoke($"✅ Applied {applied.Count} remediation(s).");
		}

		return applied;
	}

	private const int MaxFollowOnPasses = 3;

	private async Task<bool> IsReadyForRemediationAsync(RepositoryDashboardRow row, Action<string>? onOutput, CancellationToken cancellationToken)
	{
		if (row.Assessment is null || row.LocalPath is null)
		{
			onOutput?.Invoke("⚠️ No assessment data or local path — cannot apply remediations.");
			return false;
		}

		return await VerifyWritableCloneAsync(row, onOutput, cancellationToken).ConfigureAwait(false);
	}

	private async Task ApplyFollowOnPassesAsync(
		RepositoryDashboardRow row,
		List<string> applied,
		Action<string>? onOutput,
		CancellationToken cancellationToken)
	{
		// A fix can change what else fails: moving a project to net11.0 makes the packages that framework
		// supplies fail PKG-15. Those could only be applied by a second run, which the clean-tree gate
		// refuses because the first run's edits are uncommitted. Follow on inside this one gate instead.
		for (var pass = 1; pass <= MaxFollowOnPasses && applied.Count > 0; pass++)
		{
			var before = applied.Count;
			onOutput?.Invoke("▶ Re-assessing the working tree for fixes the last change unlocked...");
			await AssessLocalRepositoryAsync(row, cancellationToken, null).ConfigureAwait(false);
			ApplyFailures(row, applied, onOutput, cancellationToken);

			if (applied.Count == before)
			{
				break;
			}
		}
	}

	private void ApplyFailures(
		RepositoryDashboardRow row,
		List<string> applied,
		Action<string>? onOutput,
		CancellationToken cancellationToken)
	{
		var failures = row.Assessment?.RuleResults.Where(r => !r.Passed && r.Advisory is not null).ToList() ?? [];

		// Ensure REPO-06 (default branch) runs first and REPO-05 (Solution Items) runs last.
		var ordered = failures
			.OrderBy(f => f.RuleId switch
			{
				"REPO-06" => 0,
				"REPO-05" => 2,
				_ => 1
			})
			.ToList();

		foreach (var failure in ordered)
		{
			cancellationToken.ThrowIfCancellationRequested();
			ApplySingleRemediation(row, failure, applied, onOutput);
		}
	}
}
