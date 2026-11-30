using Microsoft.Extensions.Time.Testing;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// Finding the governance pull requests the app has already opened, so a rule whose fix waits on one is
/// treated as pending instead of being fixed and delivered a second time.
/// </summary>
public class GovernancePullRequestTests(ITestOutputHelper output) : TestWithOutput(output)
{
	private const string Repository = "panoramicdata/Widget";

	[Fact]
	public void ReadTrailerRuleIds_ReadsTheRulesFromAGovernanceMessage()
		=> GovernanceCommitMessage.ReadTrailerRuleIds(GovernanceCommitMessage.Compose("s", ["PKG-05", "CQ-05"], ["a.cs"], []))
			.Should().Equal("CQ-05", "PKG-05");

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("A pull request somebody wrote\n\nNo trailer here.")]
	[InlineData("s\n\nGovernance-Remediation: unspecified")]
	public void ReadTrailerRuleIds_WithoutANamedRule_IsEmpty(string? message)
		=> GovernanceCommitMessage.ReadTrailerRuleIds(message).Should().BeEmpty();

	[Fact]
	public void ReadTrailerRuleIds_ToleratesWindowsLineEndings()
		=> GovernanceCommitMessage.ReadTrailerRuleIds("s\r\n\r\nRules: COM-01\r\n\r\nGovernance-Remediation: COM-01\r\n")
			.Should().Equal("COM-01");

	[Fact]
	public void Parse_KeepsOnlyGovernanceBranchesThatNameARule()
	{
		const string json = """
			{"data":{"repository":{"pullRequests":{"nodes":[
				{"number":11,"url":"https://github.com/panoramicdata/Widget/pull/11","headRefName":"gov/20261128-120000-abc123","body":"NuGet governance remediation\n\nGovernance-Remediation: COM-01, CQ-05"},
				{"number":12,"url":"https://github.com/panoramicdata/Widget/pull/12","headRefName":"feature/x","body":"Governance-Remediation: COM-01"},
				{"number":13,"url":"https://github.com/panoramicdata/Widget/pull/13","headRefName":"gov/recovered-20261128-120000-abc123","body":"Recovered commits"},
				{"number":14,"url":"https://github.com/panoramicdata/Widget/pull/14","headRefName":"gov/20261129-120000-def456","body":null}
			]}}}}
			""";

		var pullRequests = OctokitGovernancePullRequestSource.Parse(json);

		pullRequests.Should().ContainSingle();
		pullRequests[0].Number.Should().Be(11);
		pullRequests[0].Url.Should().Be("https://github.com/panoramicdata/Widget/pull/11");
		pullRequests[0].RuleIds.Should().Equal("COM-01", "CQ-05");
	}

	[Theory]
	[InlineData("""{"errors":[{"message":"Could not resolve to a Repository"}]}""")]
	[InlineData("not json")]
	[InlineData("")]
	[InlineData("""{"data":{"repository":null}}""")]
	public void Parse_OfAnAnswerWithoutPullRequests_Throws(string json)
	{
		var act = () => OctokitGovernancePullRequestSource.Parse(json);

		act.Should().Throw<InvalidOperationException>("an unreadable answer is not the same as no pending pull request");
	}

	[Fact]
	public void Covering_FindsThePullRequestsThatHoldEveryRule()
	{
		GovernancePullRequest[] open = [Pr(5, "COM-01"), Pr(6, "CQ-05", "PKG-05")];

		GovernancePullRequestCache.Covering(open, ["COM-01", "pkg-05"]).Select(pr => pr.Number).Should().Equal(5, 6);
	}

	[Fact]
	public void Covering_IsEmptyWhenAnyRuleHasNoPullRequest()
		=> GovernancePullRequestCache.Covering([Pr(5, "COM-01")], ["COM-01", "CI-15"]).Should().BeEmpty();

	[Fact]
	public void Covering_NoRules_IsEmpty()
		=> GovernancePullRequestCache.Covering([Pr(5, "COM-01")], []).Should().BeEmpty();

	[Fact]
	public async Task FindAsync_AsksGitHubOncePerRepositoryWhileTheAnswerIsFresh()
	{
		var time = new FakeTimeProvider();
		var cache = new GovernancePullRequestCache(time);
		var source = new FakeGovernancePullRequestSource(Pr(5, "COM-01"));

		var first = await cache.FindAsync(source, Repository, TestContext.Current.CancellationToken);
		var second = await cache.FindAsync(source, Repository, TestContext.Current.CancellationToken);

		first.Succeeded.Should().BeTrue();
		second.PullRequests.Should().ContainSingle().Which.Number.Should().Be(5);
		source.Calls.Should().Be(1, "a sweep fixing several rules on one repository must not query once per rule");

		time.Advance(GovernancePullRequestCache.FreshFor + TimeSpan.FromSeconds(1));
		await cache.FindAsync(source, Repository, TestContext.Current.CancellationToken);

		source.Calls.Should().Be(2, "a stale answer is asked again");
	}

	[Fact]
	public async Task FindAsync_WhenGitHubCannotBeAsked_SaysSoAndCachesNothing()
	{
		var cache = new GovernancePullRequestCache(new FakeTimeProvider());
		var source = new FakeGovernancePullRequestSource { Throws = true };

		var lookup = await cache.FindAsync(source, Repository, TestContext.Current.CancellationToken);
		await cache.FindAsync(source, Repository, TestContext.Current.CancellationToken);

		lookup.Succeeded.Should().BeFalse();
		lookup.Error.Should().Contain("secondary rate limit");
		source.Calls.Should().Be(2, "a failure is not remembered as an empty answer");
	}

	[Fact]
	public async Task Record_MakesAPullRequestJustOpenedPendingWithoutAskingGitHub()
	{
		var cache = new GovernancePullRequestCache(new FakeTimeProvider());
		var source = new FakeGovernancePullRequestSource();
		await cache.FindAsync(source, Repository, TestContext.Current.CancellationToken);

		cache.Record(Repository, Pr(9, "COM-01"));
		var lookup = await cache.FindAsync(source, Repository, TestContext.Current.CancellationToken);

		lookup.PullRequests.Should().ContainSingle().Which.Number.Should().Be(9);
		source.Calls.Should().Be(1);
	}

	internal static GovernancePullRequest Pr(int number, params string[] ruleIds)
		=> new(number, $"https://github.com/{Repository}/pull/{number}", $"gov/20261128-120000-{number:000000}", ruleIds);
}

/// <summary>Answers with a fixed set of open governance pull requests and counts the questions.</summary>
internal sealed class FakeGovernancePullRequestSource(params GovernancePullRequest[] open) : IGovernancePullRequestSource
{
	public int Calls { get; private set; }

	public bool Throws { get; set; }

	public Task<IReadOnlyList<GovernancePullRequest>> GetOpenAsync(string owner, string name, CancellationToken cancellationToken)
	{
		FakeArguments.Accept(owner, name, cancellationToken);
		Calls++;

		return Throws
			? throw new InvalidOperationException("You have exceeded a secondary rate limit")
			: Task.FromResult<IReadOnlyList<GovernancePullRequest>>(open);
	}
}
