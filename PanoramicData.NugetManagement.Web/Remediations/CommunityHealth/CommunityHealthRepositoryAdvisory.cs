using System.Text.RegularExpressions;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Web.Services;

namespace PanoramicData.NugetManagement.Web.Remediations.CommunityHealth;

/// <summary>
/// What the community-health remediations that switch on a GitHub repository setting share: reading the
/// repository the advisory names, and running <c>gh</c>.
/// </summary>
internal static partial class CommunityHealthRepositoryAdvisory
{
	/// <summary>Runs <c>gh</c> in a working directory with the given arguments.</summary>
	public static (int ExitCode, string Output) RunGh(string workingDirectory, IReadOnlyList<string> arguments)
		=> LocalRepoService
			.RunCommandAsync(workingDirectory, "gh", arguments, CancellationToken.None)
			.GetAwaiter()
			.GetResult();

	/// <summary>True when the rule failed and its advisory names a usable repository.</summary>
	public static bool CanRemediate(RuleResult result)
		=> !result.Passed && result.Advisory is not null && TryGetRepository(result) is not null;

	/// <summary>
	/// The repository the advisory names, or null unless it is a plain owner/name. The value ends up in a
	/// command line, so anything else is refused rather than escaped.
	/// </summary>
	public static string? TryGetRepository(RuleResult result, string key = "repository")
		=> result.Advisory?.Data.TryGetValue(key, out var value) == true
			&& value is string repository
			&& OwnerNamePattern().IsMatch(repository)
				? repository
				: null;

	/// <summary>The repository the advisory names, or null after reporting <paramref name="missingMessage"/>.</summary>
	public static string? RequireRepository(RuleResult result, Action<string>? onOutput, string missingMessage)
	{
		var repository = TryGetRepository(result);
		if (repository is null)
		{
			onOutput?.Invoke(missingMessage);
		}

		return repository;
	}

	/// <summary>The command output, or a note that none was captured.</summary>
	public static string Describe(string output)
		=> string.IsNullOrWhiteSpace(output) ? "no error output was captured" : output.Trim();

	[GeneratedRegex(@"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$")]
	private static partial Regex OwnerNamePattern();
}
