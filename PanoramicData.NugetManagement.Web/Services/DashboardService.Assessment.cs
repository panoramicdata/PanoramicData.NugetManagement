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
	/// The per-repository assessment options, as configured for this installation.
	/// </summary>
	/// <remarks>
	/// One place, because three callers now need the same answer — the two assessment paths and
	/// Dependabot triage — and an option added to one of them but not the others would assess the
	/// same repository differently depending on which path reached it.
	/// </remarks>
	/// <param name="repositoryFullName">
	/// The repository the options are for, as "owner/name". Its waivers are read from the estate's
	/// committed catalogue and its licence from the overrides in runtime settings. Required rather than
	/// defaulted, so a new caller has to decide which repository it is asking about instead of
	/// silently getting one that is held to every rule.
	/// </param>
	private RepoOptions BuildRepoOptions(string? repositoryFullName)
	{
		var license = _runtimeSettings.ResolveLicense(repositoryFullName);
		var repoOptions = new RepoOptions
		{
			ExpectedLicense = license.License,
			ExpectedLicenseFileText = license.LicenseFileText,
			ExpectedCopyrightHolder = _settings.CopyrightHolder,
			ExpertiseBannerTemplate = string.IsNullOrWhiteSpace(_settings.ExpertiseBannerTemplate)
				? Standards.ExpertiseBannerTemplate
				: _settings.ExpertiseBannerTemplate,
			NuGetUser = _settings.NuGetUser,
			Waivers = [.. _waivers.For(repositoryFullName)],
		};

		if (!string.IsNullOrEmpty(_settings.CodacyApiToken))
		{
			repoOptions.Codacy = new CodacyOptions
			{
				ApiToken = _settings.CodacyApiToken
			};
		}

		return repoOptions;
	}

	/// <summary>What the repository resource says about a repository that the rules need, read once.</summary>
	private sealed record RepositoryFlags(bool IsPrivate, bool IsArchivedOrFork);

	private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, RepositoryFlags> _repositoryFlags = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>Whether a repository is private, or null when GitHub cannot say; asked once per repository per run.</summary>
	private static async Task<bool?> ResolveIsPrivateAsync(IGitHubClient? github, string repositoryFullName)
		=> (await ResolveRepositoryFlagsAsync(github, repositoryFullName).ConfigureAwait(false))?.IsPrivate;

	/// <summary>Whether a repository is archived or a fork, or null when GitHub cannot say; shares the read with <see cref="ResolveIsPrivateAsync"/>.</summary>
	private static async Task<bool?> ResolveIsArchivedOrForkAsync(IGitHubClient? github, string repositoryFullName)
		=> (await ResolveRepositoryFlagsAsync(github, repositoryFullName).ConfigureAwait(false))?.IsArchivedOrFork;

	private static async Task<RepositoryFlags?> ResolveRepositoryFlagsAsync(IGitHubClient? github, string repositoryFullName)
	{
		if (_repositoryFlags.TryGetValue(repositoryFullName, out var known))
		{
			return known;
		}

		var parts = repositoryFullName.Split('/');
		if (github is null || parts.Length != 2)
		{
			return null;
		}

		try
		{
			var repository = await github.Repository.Get(parts[0], parts[1]).ConfigureAwait(false);
			var flags = new RepositoryFlags(repository.Private, repository.Archived || repository.Fork);
			_repositoryFlags[repositoryFullName] = flags;
			return flags;
		}
		catch (Exception ex) when (ex is ApiException or HttpRequestException)
		{
			return null;
		}
	}

	/// <summary>The repository's main_protection custom property value: empty when unset, null when unknown.</summary>
	private static async Task<string?> ResolveMainProtectionAsync(IGitHubClient? github, string repositoryFullName)
	{
		var parts = repositoryFullName.Split('/');
		return github is null || parts.Length != 2
			? null
			: await RepositoryContextBuilder.ResolveMainProtectionAsync(github, parts[0], parts[1]).ConfigureAwait(false);
	}

	/// <summary>Whether private vulnerability reporting is on for a repository, or null when unknown.</summary>
	private static async Task<bool?> ResolvePrivateVulnerabilityReportingAsync(IGitHubClient? github, string repositoryFullName)
	{
		var parts = repositoryFullName.Split('/');
		return github is null || parts.Length != 2
			? null
			: await RepositoryContextBuilder.ResolvePrivateVulnerabilityReportingAsync(github, parts[0], parts[1]).ConfigureAwait(false);
	}

	/// <summary>Whether a repository's Sponsorships setting is on, or null when unknown.</summary>
	private static async Task<bool?> ResolveSponsorshipsEnabledAsync(IGitHubClient? github, string repositoryFullName)
	{
		var parts = repositoryFullName.Split('/');
		return github is null || parts.Length != 2
			? null
			: await RepositoryContextBuilder.ResolveSponsorshipsEnabledAsync(github, parts[0], parts[1]).ConfigureAwait(false);
	}

	/// <summary>The line coverage Codacy holds for a repository, or null when it cannot be read.</summary>
	/// <remarks>The local clone cannot know this, so without it every locally assessed repository grades RED on TST-10.</remarks>
	private static async Task<double?> ResolveLineCoverageAsync(
		string repositoryFullName,
		RepoOptions repoOptions,
		string branch,
		CancellationToken cancellationToken)
	{
		var parts = repositoryFullName.Split('/');
		return parts.Length != 2
			? null
			: await RepositoryContextBuilder.ResolveCoverageAsync(
				new CodacyCoverageService(),
				repoOptions.Codacy?.ApiToken,
				parts[0],
				parts[1],
				branch,
				cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// Builds the repository context Dependabot triage reads declared versions from, preferring the
	/// local clone when there is one.
	/// </summary>
	/// <param name="row">The repository to read.</param>
	/// <param name="github">A client for the remote path.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <remarks>
	/// The same choice the two assessment paths make, and for the same reason: a cloned repository can
	/// be read from disk for nothing, and only a repository with no clone needs the network.
	/// </remarks>
	public async Task<RepositoryContext> BuildContextAsync(
		RepositoryDashboardRow row,
		IGitHubClient github,
		CancellationToken cancellationToken)
	{
		var repoOptions = BuildRepoOptions(row.RepositoryFullName);

		using var loggerFactory = LoggerFactory.Create(b => b.AddConsole());

		if (row is { IsClonedLocally: true, LocalPath: not null })
		{
			return new LocalRepositoryContextBuilder(
					loggerFactory.CreateLogger<LocalRepositoryContextBuilder>())
				.Build(
					row.LocalPath,
					row.RepositoryFullName,
					repoOptions,
					new LocalContextFacts
					{
						DefaultBranch = "main",
						CurrentBranch = row.CurrentBranch,
						LatestTag = row.LatestTag,
						LatestPublishedVersion = row.PrimaryPackage?.LatestVersion,
						ReleaseRun = row.ReleaseRun,
						HeadSha = await _localRepo.GetHeadShaAsync(row.RepositoryFullName, cancellationToken).ConfigureAwait(false),
						NextVersion = row.NextVersion,
						IsConfirmedInSyncWithOrigin = RepositoryGitState.IsRecentlyConfirmedInSync(row, DateTimeOffset.UtcNow),
						LineCoveragePercent = await ResolveLineCoverageAsync(row.RepositoryFullName, repoOptions, "main", cancellationToken).ConfigureAwait(false),
						PrivateVulnerabilityReportingEnabled = await ResolvePrivateVulnerabilityReportingAsync(github, row.RepositoryFullName).ConfigureAwait(false),
						SponsorshipsEnabled = await ResolveSponsorshipsEnabledAsync(github, row.RepositoryFullName).ConfigureAwait(false),
						IsPrivateRepository = await ResolveIsPrivateAsync(github, row.RepositoryFullName).ConfigureAwait(false),
						MainProtection = await ResolveMainProtectionAsync(github, row.RepositoryFullName).ConfigureAwait(false),
						IsArchivedOrFork = await ResolveIsArchivedOrForkAsync(github, row.RepositoryFullName).ConfigureAwait(false)
					});
		}

		var parts = row.RepositoryFullName.Split('/');

		if (parts.Length != 2)
		{
			throw new InvalidOperationException(
				$"'{row.RepositoryFullName}' is not an owner/name repository.");
		}

		var repository = await github.Repository.Get(parts[0], parts[1]).ConfigureAwait(false);

		using var contextBuilder = new RepositoryContextBuilder(
			github,
			loggerFactory.CreateLogger<RepositoryContextBuilder>());

		return await contextBuilder
			.BuildAsync(repository, repoOptions, cancellationToken)
			.ConfigureAwait(false);
	}
}
