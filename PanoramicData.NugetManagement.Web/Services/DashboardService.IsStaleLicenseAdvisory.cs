using System.Globalization;
using Microsoft.Extensions.Options;
using Octokit;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Remediations;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The isstalelicenseadvisory members of <see cref="DashboardService"/>.</summary>
public partial class DashboardService
{
	/// <summary>
	/// Whether a licence rule's advisory was written for a licence other than the one the repository is
	/// now held to, so applying it would write the old licence back.
	/// </summary>
	private bool IsStaleLicenseAdvisory(RepositoryDashboardRow row, RuleResult failure, Action<string>? onOutput)
	{
		if (failure.Advisory is null || row.RepositoryFullName is null)
		{
			return false;
		}

		var current = _runtimeSettings.ResolveLicense(row.RepositoryFullName).License;
		if (StaleLicenseAdvisoryLicense(failure, current) is not { } stated)
		{
			return false;
		}

		onOutput?.Invoke($"⚠️ [{failure.RuleId}] Skipped: assessed against licence {stated}, but {row.RepositoryFullName} is now held to {current}. Re-assess first.");
		return true;
	}

	/// <summary>
	/// The licence a stale licence advisory was assessed against, or null when it is current or names none.
	/// </summary>
	internal static string? StaleLicenseAdvisoryLicense(RuleResult failure, string currentLicense)
	{
		var stated = failure.Advisory is null
			? []
			: DataDrivenRemediation.ReadStrings(failure.Advisory.Data, "expected_license", "expected_license_type");

		// COM-02 advisories cached before it named a licence would replace a kept licence note.
		if (stated.Length == 0)
		{
			return string.Equals(failure.RuleId, "COM-02", StringComparison.OrdinalIgnoreCase) ? "unknown" : null;
		}

		return string.Equals(stated[0], currentLicense, StringComparison.OrdinalIgnoreCase) ? null : stated[0];
	}
}
