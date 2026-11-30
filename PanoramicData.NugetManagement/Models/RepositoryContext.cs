namespace PanoramicData.NugetManagement.Models;

/// <summary>
/// Context provided to rules for evaluating a repository.
/// Contains pre-fetched file contents from the repository.
/// </summary>
public partial class RepositoryContext
{
	/// <summary>
	/// The GitHub repository full name (e.g. "panoramicdata/Highlight.Api").
	/// </summary>
	public required string FullName { get; init; }

	/// <summary>
	/// The repository name (e.g. "Highlight.Api").
	/// </summary>
	public required string Name { get; init; }

	/// <summary>
	/// The default branch name.
	/// </summary>
	public required string DefaultBranch { get; init; }

	/// <summary>
	/// The currently checked out local branch when available.
	/// Null when context is built from remote-only repository metadata.
	/// </summary>
	public string? CurrentBranch { get; init; }

	/// <summary>
	/// The commit HEAD points at in the local clone, or null when it is unknown — the repository is
	/// not cloned locally, or git could not be read.
	/// </summary>
	/// <remarks>
	/// Lets CQ-06 tell grades measured on the checked-out commit from grades measured on an older one.
	/// Null keeps that comparison unmade rather than guessed: a staleness we cannot see is not a
	/// staleness we should report.
	/// </remarks>
	public string? HeadSha { get; init; }

	/// <summary>
	/// The per-repo options (may be default).
	/// </summary>
	public required RepoOptions Options { get; init; }

	/// <summary>
	/// All file paths in the repository (relative).
	/// </summary>
	public required List<string> FilePaths { get; init; }

	/// <summary>
	/// Pre-fetched file contents keyed by relative path.
	/// Not all files will be fetched — only those relevant to assessment.
	/// </summary>
	public required Dictionary<string, string> FileContents { get; init; }

	/// <summary>
	/// Optional repository-level project treatment configuration.
	/// </summary>
	public NugetManagementRepositoryConfig? RepositoryConfig { get; init; }

	/// <summary>
	/// The newest version tag on the repository, or null when it is unknown — the repository is not
	/// cloned locally, or has never been tagged.
	/// </summary>
	public string? LatestTag { get; init; }

	/// <summary>
	/// The newest version of this repository's package on nuget.org, or null when nothing has been
	/// published or the feed could not be reached.
	/// </summary>
	public string? LatestPublishedVersion { get; init; }

	/// <summary>
	/// The version Nerdbank.GitVersioning computes for the clone as it stands — what the next release
	/// from it would carry — or null when that could not be established.
	/// </summary>
	/// <remarks>
	/// Read by running nbgv against the clone rather than derived here, because its height rules
	/// (versionHeightOffset, which refs count as public releases, when the height resets) are subtle
	/// enough that a number computed independently would eventually disagree with what a release
	/// actually publishes. Null where nbgv is absent or failed: no number beats a wrong one.
	/// </remarks>
	public string? NextVersion { get; init; }

	/// <summary>
	/// Whether this clone was confirmed to match origin recently enough to still act on the answer.
	/// </summary>
	/// <remarks>
	/// Decided by <c>RepositoryGitState.IsRecentlyConfirmedInSync</c> at assessment time and passed in
	/// already aged, so a rule stays a pure function of its context and there is one notion of how long
	/// a sync claim is trusted rather than two. VER-05 needs it because unreleased work and a stale
	/// clone look identical from inside the clone: commits sitting past the newest local tag have
	/// usually been released by somebody else.
	/// </remarks>
	public bool IsConfirmedInSyncWithOrigin { get; init; }

	/// <summary>
	/// The CI run for <see cref="LatestTag"/>, or null when nothing is known about it — the
	/// repository was assessed without a GitHub client, or the tag has no run. Lets CI-11 tell a
	/// release in flight from one that failed, and gives CI-13 its subject.
	/// </summary>
	public ReleaseRun? ReleaseRun { get; init; }

	/// <summary>
	/// The names of this repository's GitHub Actions secrets, or null when they could not be read.
	/// </summary>
	/// <remarks>
	/// Names only — the API never returns values, which is what makes this safe to hold. Null means
	/// the question went unanswered (no client, or the token lacks the admin rights the endpoint
	/// needs) and must never be read as "no secrets": a rule that treats an unreadable list as an
	/// empty one reports every repository as misconfigured the moment a permission changes.
	/// </remarks>
	public IReadOnlyList<string>? ActionsSecretNames { get; init; }

	/// <summary>
	/// When each Actions secret was last created or updated, keyed by secret name, or null when it
	/// could not be read. Metadata only; GitHub never returns values.
	/// </summary>
	public IReadOnlyDictionary<string, DateTimeOffset>? ActionsSecretUpdatedAt { get; init; }

	/// <summary>
	/// Whether GitHub private vulnerability reporting is switched on for this repository, or null when
	/// it could not be read (no client, or the token lacks the rights). Null is an unanswered question,
	/// never "off".
	/// </summary>
	public bool? PrivateVulnerabilityReportingEnabled { get; init; }

	/// <summary>
	/// Whether the repository's Sponsorships setting (the Sponsor button) is on, or null when it could
	/// not be read. Without it the organisation FUNDING.yml shows nothing.
	/// </summary>
	public bool? SponsorshipsEnabled { get; init; }

	/// <summary>
	/// Whether the repository is private, or null when GitHub could not be asked. Null is an unanswered
	/// question, never "public".
	/// </summary>
	public bool? IsPrivateRepository { get; init; }

	/// <summary>
	/// The value of the organisation custom property <c>main_protection</c>, which puts the default branch
	/// under the PR-only rulesets. The empty string when the repository has none set; null when it could
	/// not be read. Null is an unanswered question, never "unprotected".
	/// </summary>
	public string? MainProtection { get; init; }

	/// <summary>
	/// Whether the repository is archived or a fork, or null when GitHub could not be asked.
	/// </summary>
	public bool? IsArchivedOrFork { get; init; }

	/// <summary>
	/// Measured line coverage as a percentage, or null when this repository's tests have not been run
	/// with coverage collection.
	/// </summary>
	public double? LineCoveragePercent { get; init; }

	/// <summary>
	/// Measured branch coverage as a percentage, or null when it has not been measured.
	/// </summary>
	public double? BranchCoveragePercent { get; init; }

	/// <summary>
	/// Gets the content of a file, or null if not fetched.
	/// </summary>
	/// <param name="path">The relative file path.</param>
	/// <returns>The file content, or null if not present.</returns>
	public string? GetFileContent(string path)
		=> FileContents.TryGetValue(path, out var content) ? content : null;

	/// <summary>
	/// Whether a file exists in the repository.
	/// </summary>
	/// <param name="path">The relative file path.</param>
	/// <returns>True if the file path exists in the repository tree.</returns>
	public bool FileExists(string path)
		=> FilePaths.Contains(path, StringComparer.OrdinalIgnoreCase);

	/// <summary>
	/// Gets the project-level config for a path, if any.
	/// </summary>
	public NugetManagementProjectConfig? GetProjectConfig(string projectPath)
		=> RepositoryConfig?.GetProjectConfig(projectPath);
}
