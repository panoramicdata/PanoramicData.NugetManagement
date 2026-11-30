using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Remediations;

namespace PanoramicData.NugetManagement.Test;

/// <summary>Shared setup for the GitHub-settings remediation tests.</summary>
internal static class B3RemediationTestSupport
{
	public delegate (int ExitCode, string Output) GhRunner(string workingDirectory, IReadOnlyList<string> args);

	/// <summary>Evaluates the named rule against a repository whose GitHub setting is switched off, and returns the failure.</summary>
	public static async Task<RuleResult> FailingResultAsync(string ruleId, string repository)
	{
		var context = new RepositoryContext
		{
			FullName = repository,
			Name = "repo",
			DefaultBranch = "main",
			Options = new RepoOptions(),
			FilePaths = [],
			FileContents = new Dictionary<string, string>(),
			PrivateVulnerabilityReportingEnabled = false,
			SponsorshipsEnabled = false,
			IsPrivateRepository = false,
			MainProtection = string.Empty,
			IsArchivedOrFork = false
		};

		var result = await RuleRegistry.Rules.Single(r => r.RuleId == ruleId)
			.EvaluateAsync(context, CancellationToken.None)
			.ConfigureAwait(false);

		result.Passed.Should().BeFalse();
		return result;
	}

	/// <summary>Asserts a remediation never shells out for a repository name that is not a plain owner/name.</summary>
	public static async Task AssertRefusesNonPlainRepositoryAsync(
		Func<GhRunner, IRemediation> create,
		string ruleId,
		string repository)
	{
		var ran = false;
		var remediation = create((_, _) =>
		{
			ran = true;
			return (0, string.Empty);
		});
		var result = await FailingResultAsync(ruleId, repository).ConfigureAwait(false);

		remediation.CanRemediate(result).Should().BeFalse();
		remediation.Apply("ignored", result, [], null);
		ran.Should().BeFalse("the value is placed on a command line");
	}
}
