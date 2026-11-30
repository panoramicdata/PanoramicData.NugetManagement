using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>Evaluates one rule against a repository made only of the given files.</summary>
internal static class B3RuleHarness
{
	public static async Task<RuleResult> EvaluateAsync(string ruleId, string fullName, Dictionary<string, string> files)
	{
		var context = new RepositoryContext
		{
			FullName = fullName,
			Name = fullName[(fullName.IndexOf('/') + 1)..],
			DefaultBranch = "main",
			CurrentBranch = "main",
			Options = new RepoOptions(),
			FilePaths = [.. files.Keys],
			FileContents = files
		};

		return await RuleRegistry.Rules.Single(r => r.RuleId == ruleId)
			.EvaluateAsync(context, CancellationToken.None)
			.ConfigureAwait(false);
	}
}
