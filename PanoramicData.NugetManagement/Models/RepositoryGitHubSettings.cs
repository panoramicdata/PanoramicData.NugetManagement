namespace PanoramicData.NugetManagement.Models;

/// <summary>
/// The GitHub-sourced repository settings shared by <see cref="RepositoryContext"/> and the facts a caller
/// supplies for a local clone. A null value means GitHub could not be asked.
/// </summary>
public abstract class RepositoryGitHubSettings
{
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
}
