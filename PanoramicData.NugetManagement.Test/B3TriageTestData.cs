using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>Builds the Dependabot pull requests and verdicts the triage tests feed the runner.</summary>
internal static class B3TriageTestData
{
	public static RepositoryIssue Item(int number, bool isPullRequest = true) => new()
	{
		Number = number,
		Title = $"Item {number}",
		IsPullRequest = isPullRequest,
		HtmlUrl = $"https://github.com/panoramicdata/Athonet.Api/pull/{number}",
		AuthorLogin = "dependabot[bot]",
		CreatedAtUtc = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)
	};

	public static DependabotTriage Verdict(RepositoryIssue issue, DependabotVerdict outcome)
		=> new(issue, null, outcome, $"reason for {issue.Number}", null);
}
