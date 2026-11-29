using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>
/// Runtime-editable settings persisted to a local JSON file.
/// </summary>
public class RuntimeSettings
{
	/// <summary>
	/// The local root directory where sibling repos are cloned.
	/// </summary>
	public string? LocalReposRoot { get; set; }

	/// <summary>
	/// The ID of the user's preferred IDE (e.g. "vs2022-professional", "vscode").
	/// </summary>
	public string? PreferredIdeId { get; set; }

	/// <summary>
	/// The GitHub/NuGet organisations to manage. When empty, the single organisation configured
	/// in <see cref="AppSettings.NuGetOrganization"/> is used, so existing single-organisation
	/// setups behave exactly as they did before multi-organisation support was added.
	/// </summary>
	public List<string> Organizations { get; set; } = [];

	/// <summary>
	/// Whether to include informational (Info-severity) items in the AI prompt.
	/// Defaults to false.
	/// </summary>
	public bool IncludeInfoInAiPrompt { get; set; }

	/// <summary>
	/// Whether Publish is offered for a repository that has built successfully but whose tests have
	/// not been run. Defaults to false.
	/// </summary>
	/// <remarks>
	/// A waiver of the test gate, not of the build gate: see <see cref="PublishGate"/>. Kept here
	/// rather than per repository because it is a decision about how this estate is managed, and one
	/// applied per repository would be forgotten in exactly the repository it was set on.
	/// </remarks>
	public bool AllowPublishWithoutTests { get; set; }

	/// <summary>
	/// Where the local model is and how hard to work it, or null when none is configured.
	/// </summary>
	public OllamaOptions? Ollama { get; set; }

	/// <summary>
	/// How many repository lanes may run at once. Defaults to 20.
	/// </summary>
	/// <remarks>
	/// A lane can run <c>dotnet build</c>, <c>dotnet test</c>, a clone and GitHub API calls, so the
	/// cap is what stops a large estate saturating the machine. Twenty is a working default for a
	/// developer machine, not a measured optimum.
	/// </remarks>
	public int? MaxConcurrentLanes { get; set; }

	/// <summary>
	/// Repositories excluded from governance, by full name.
	/// </summary>
	/// <remarks>
	/// Held here rather than in each repository's own config file, because the decision is ours about
	/// our estate rather than a fact about the repository — and because the repositories most in need
	/// of exclusion are the ones we cannot commit to. A package can declare a repository belonging to
	/// somebody else; that is exactly when governance must be told to leave it alone.
	/// </remarks>
	public List<string> ExcludedRepositories { get; set; } = [];

	/// <summary>
	/// The licence every repository is held to unless its organisation or itself says otherwise; null
	/// uses <see cref="AppSettings.ExpectedLicense"/>.
	/// </summary>
	public LicenseOverride? DefaultLicense { get; set; }

	/// <summary>
	/// Licence overrides per organisation, by name.
	/// </summary>
	public Dictionary<string, LicenseOverride> OrganizationLicenses { get; set; } = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>
	/// Licence overrides per repository, by full name.
	/// </summary>
	public Dictionary<string, LicenseOverride> RepositoryLicenses { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
