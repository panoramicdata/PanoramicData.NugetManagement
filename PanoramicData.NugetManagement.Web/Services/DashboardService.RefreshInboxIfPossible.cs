using System.Globalization;
using Microsoft.Extensions.Options;
using Octokit;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Remediations;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The refreshinboxifpossible members of <see cref="DashboardService"/>.</summary>
public partial class DashboardService
{
	/// <summary>
	/// Reads the inbox for a local assessment. A rate limit, secondary limit or authorisation failure
	/// here must not discard rules that have already been evaluated, so it is returned as a warning
	/// and the inbox is left unknown (grey) instead.
	/// </summary>
	internal async Task<string?> RefreshInboxIfPossibleAsync(RepositoryDashboardRow row, IGitHubClient? github, CancellationToken cancellationToken)
	{
		// The local path is the one every actively-worked repository takes, so without this it
		// would be exactly those repositories whose inbox was never read.
		if (github is null)
		{
			return null;
		}

		var identityParts = row.RepositoryFullName!.Split('/');
		if (identityParts.Length != 2)
		{
			return null;
		}

		try
		{
			await RefreshOpenIssuesAsync(row, github, identityParts[0], identityParts[1], cancellationToken)
				.ConfigureAwait(false);
			return null;
		}
		catch (Exception ex) when (ex is RateLimitExceededException or AuthorizationException
			|| (ex is ApiException api && IsSecondaryRateLimit(api)))
		{
			_logger.LogWarning(ex, "Could not refresh the inbox for {Repo}; it will show as unknown.", row.RepositoryFullName);
			row.OpenIssuesKnown = false;
			return ex is AuthorizationException
				? "(Inbox not refreshed: GitHub authentication failed.)"
				: "(Inbox not refreshed: GitHub rate limit reached.)";
		}
	}
}
