using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The categoryclauses members of <see cref="LocalRepoService"/>.</summary>
public partial class LocalRepoService
{
	private static List<string> CategoryClauses(NugetManagementProjectConfig config)
	{
		var baseClauses = new List<string>();

		if (config.DefaultTestingLevel == ProjectTestingLevel.Smoke)
		{
			baseClauses.Add("(TestCategory!=Integration&Category!=Integration)");
			baseClauses.Add("(TestCategory!=Slow&Category!=Slow)");
		}

		var includeExpression = CollectionNames(config, ProjectTreatment.Include)
			.Select(value => $"(TestCategory={value}|Category={value})")
			.ToArray();

		if (includeExpression.Length > 0)
		{
			baseClauses.Add("(" + string.Join("|", includeExpression) + ")");
		}

		baseClauses.AddRange(CollectionNames(config, ProjectTreatment.Exclude)
			.Select(value => $"(TestCategory!={value}&Category!={value})"));

		return baseClauses;
	}

	private static string[] CollectionNames(NugetManagementProjectConfig config, ProjectTreatment treatment)
		=> [.. config.CollectionTreatments
			.Where(rule => !string.IsNullOrWhiteSpace(rule.Name) && rule.Treatment == treatment)
			.Select(rule => rule.Name.Trim())];

	private static string[] TestRuleExpressions(NugetManagementProjectConfig config, ProjectTreatment treatment, string prefix)
		=> [.. config.TestTreatments
			.Where(rule => !string.IsNullOrWhiteSpace(rule.Id) && rule.Treatment == treatment)
			.Select(rule => $"{prefix}{rule.Id.Trim()}")];

	private static bool IsLikelyTestProject(string projectPath)
	{
		var fileName = Path.GetFileName(projectPath);
		return _testProjectNameMarkers.Any(marker => fileName.Contains(marker, StringComparison.OrdinalIgnoreCase))
			|| _testProjectFileSuffixes.Any(suffix => fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
	}

	private static bool IsAutoIncludedProject(string projectPath)
		=> !_nonProductFolders.Any(folder => projectPath.Contains(folder, StringComparison.OrdinalIgnoreCase));

	/// <summary>
	/// Returns the latest git tag reachable from HEAD (e.g. "1.0.55").
	/// Returns null if the repo has no tags or the command fails.
	/// </summary>
	public async Task<string?> GetLatestTagAsync(string repoIdentity, CancellationToken cancellationToken)
	{
		return await GitTrimmedOutputAsync(repoIdentity, ["describe", "--tags", "--abbrev=0"], cancellationToken).ConfigureAwait(false);
	}
}
