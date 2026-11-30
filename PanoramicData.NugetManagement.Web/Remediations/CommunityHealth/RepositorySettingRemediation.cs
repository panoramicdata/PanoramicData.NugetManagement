using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Web.Services;

namespace PanoramicData.NugetManagement.Web.Remediations.CommunityHealth;

/// <summary>
/// The shared shape of a community-health remediation that switches on a GitHub repository setting through <c>gh</c>.
/// </summary>
/// <remarks>
/// A repository setting rather than a file, so nothing is committed. Success is recorded only when GitHub
/// accepted the change: a token without admin rights is refused, and reporting that as applied would leave
/// the rule failing under a green Fix.
/// </remarks>
public abstract class RepositorySettingRemediation : IRemediation
{
	/// <summary>
	/// The <c>gh</c> runner: runs <c>gh</c> in a working directory with the given arguments.
	/// </summary>
	protected Func<string, IReadOnlyList<string>, (int ExitCode, string Output)> RunGh { get; }

	/// <summary>
	/// Initializes a new instance with the <c>gh</c> runner to use.
	/// </summary>
	/// <param name="runGh">Runs <c>gh</c> in a working directory with the given arguments.</param>
	protected RepositorySettingRemediation(Func<string, IReadOnlyList<string>, (int ExitCode, string Output)> runGh)
		=> RunGh = runGh;

	/// <inheritdoc />
	public abstract string RuleId { get; }

	/// <summary>Reported when the advisory names no valid owner/name repository.</summary>
	protected abstract string NoRepositoryMessage { get; }

	/// <inheritdoc />
	public bool CanRemediate(RuleResult result)
		=> CommunityHealthRepositoryAdvisory.CanRemediate(result);

	/// <inheritdoc />
	public void Apply(string localPath, RuleResult result, List<string> applied, Action<string>? onOutput)
	{
		var repository = CommunityHealthRepositoryAdvisory.RequireRepository(result, onOutput, NoRepositoryMessage);
		if (repository is null)
		{
			return;
		}

		if (TryEnable(localPath, repository, onOutput))
		{
			applied.Add(AppliedEntry(repository));
			onOutput?.Invoke(SuccessMessage(repository));
		}
	}

	/// <summary>Asks GitHub to switch the setting on, reporting any refusal itself.</summary>
	/// <param name="localPath">The working directory to run <c>gh</c> in.</param>
	/// <param name="repository">The owner/name repository.</param>
	/// <param name="onOutput">Receives progress and failure messages.</param>
	/// <returns>True only when GitHub accepted the change.</returns>
	protected abstract bool TryEnable(string localPath, string repository, Action<string>? onOutput);

	/// <summary>The entry recorded in the applied list for the repository.</summary>
	/// <param name="repository">The owner/name repository.</param>
	protected abstract string AppliedEntry(string repository);

	/// <summary>The message reported once the setting is on.</summary>
	/// <param name="repository">The owner/name repository.</param>
	protected abstract string SuccessMessage(string repository);
}
