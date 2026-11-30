using System.Globalization;
using Microsoft.Extensions.Options;
using Octokit;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Remediations;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The applycategoryremediations members of <see cref="DashboardService"/>.</summary>
public partial class DashboardService
{
	/// <summary>
	/// Applies automatic remediations for a specific category.
	/// </summary>
	public async Task<List<string>> ApplyCategoryRemediationsAsync(
		RepositoryDashboardRow row,
		AssessmentCategory category,
		Action<string>? onOutput,
		CancellationToken cancellationToken)
	{
		var applied = new List<string>();

		if (!await IsReadyForRemediationAsync(row, onOutput, cancellationToken).ConfigureAwait(false))
		{
			return applied;
		}

		var failures = row.Assessment!.RuleResults
			.Where(r => !r.Passed && r.Category == category && r.Advisory is not null)
			.ToList();

		foreach (var failure in failures)
		{
			cancellationToken.ThrowIfCancellationRequested();
			ApplySingleRemediation(row, failure, applied, onOutput);
		}

		if (applied.Count == 0)
		{
			onOutput?.Invoke($"ℹ️ No auto-remediable issues found in {category}.");
		}

		return applied;
	}

	/// <summary>
	/// Applies one rule's remediation to a repository, and returns what it changed.
	/// </summary>
	/// <param name="row">The repository to write to.</param>
	/// <param name="failure">The failing rule whose remediation to apply.</param>
	/// <param name="onOutput">Where to say what happened.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <remarks>
	/// Through <see cref="VerifyWritableCloneAsync"/>, as every write to a clone must be. This
	/// replaced a public entry point that took a path and applied straight to it: a bulk rule fix fans
	/// out one item per repository, and for a repository that was never cloned that path wrote into a
	/// directory the remediation itself created — leaving files belonging to no repository, and a
	/// target <c>git clone</c> refuses for ever afterwards because it exists and is not empty.
	/// </remarks>
	public async Task<List<string>> ApplyRuleRemediationAsync(
		RepositoryDashboardRow row,
		RuleResult failure,
		Action<string>? onOutput,
		CancellationToken cancellationToken)
	{
		var applied = new List<string>();

		if (row.LocalPath is null)
		{
			onOutput?.Invoke($"⚠️ {row.RepositoryFullName} has no local path — cannot apply {failure.RuleId}.");
			return applied;
		}

		if (!await VerifyWritableCloneAsync(row, onOutput, cancellationToken).ConfigureAwait(false))
		{
			return applied;
		}

		ApplySingleRemediation(row, failure, applied, onOutput);
		return applied;
	}

	/// <summary>
	/// Applies a single remediation via the registry.
	/// </summary>
	private void ApplySingleRemediation(
		RepositoryDashboardRow row,
		RuleResult failure,
		List<string> applied,
		Action<string>? onOutput)
	{
		var remediation = RemediationRegistry.Get(failure.RuleId);
		if (remediation is null || !remediation.CanRemediate(failure) || IsStaleLicenseAdvisory(row, failure, onOutput))
		{
			return;
		}

		try
		{
			var appliedBefore = applied.Count;
			remediation.Apply(row.LocalPath!, failure, applied, onOutput);
			if (applied.Count > appliedBefore)
			{
				row.RemediatedRuleIds.Add(failure.RuleId);
			}
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Failed remediation for rule {RuleId}", failure.RuleId);
			onOutput?.Invoke($"❌ [{failure.RuleId}] Failed: {ex.Message}");
		}
	}
}
