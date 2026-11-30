using PanoramicData.NugetManagement.Web.Remediations;
using PanoramicData.NugetManagement.Web.Remediations.CommunityHealth;

namespace PanoramicData.NugetManagement.Test;

public class SponsorshipsRemediationTests(ITestOutputHelper output) : TestWithOutput(output)
{
	private const string RuleId = "COM-06";
	private const string NodeId = "R_kgDOR2GqOQ";
	private const string Repository = "panoramicdata/AlienFx.Api";

	[Fact]
	public void ShouldBeRegisteredForCom06()
		=> new RemediationRegistry().Get(RuleId).Should().BeOfType<SponsorshipsRemediation>();

	[Fact]
	public async Task ShouldLookUpTheNodeIdThenEnableAndRecordItAsApplied()
	{
		var calls = new List<IReadOnlyList<string>>();
		var remediation = new SponsorshipsRemediation((_, args) =>
		{
			calls.Add(args);
			return calls.Count == 1
				? (0, NodeId + "\n")
				: (0, "{\"data\":{\"updateRepository\":{\"repository\":{\"hasSponsorshipsEnabled\":true}}}}");
		});
		var applied = new List<string>();

		remediation.Apply("ignored", await B3RemediationTestSupport.FailingResultAsync(RuleId, Repository), applied, null);

		calls.Should().HaveCount(2);
		calls[0].Should().Equal("api", "repos/panoramicdata/AlienFx.Api", "--jq", ".node_id");
		calls[1].Should().Contain("graphql").And.Contain($"id={NodeId}");
		applied.Should().ContainSingle();
	}

	[Fact]
	public async Task ShouldNotClaimSuccess_WhenGitHubRefusesTheMutation()
	{
		var calls = 0;
		var remediation = new SponsorshipsRemediation((_, _) => ++calls == 1
			? (0, NodeId)
			: (1, "Must have admin rights to Repository."));
		var applied = new List<string>();
		var messages = new List<string>();

		remediation.Apply("ignored", await B3RemediationTestSupport.FailingResultAsync(RuleId, Repository), applied, messages.Add);

		applied.Should().BeEmpty("COM-06 would still fail, so reporting it applied would hide that");
		messages.Should().ContainSingle().Which.Should().Contain("admin rights");
	}

	[Fact]
	public async Task ShouldNotClaimSuccess_WhenTheMutationLeavesItOff()
	{
		var calls = 0;
		var remediation = new SponsorshipsRemediation((_, _) => ++calls == 1
			? (0, NodeId)
			: (0, "{\"data\":{\"updateRepository\":{\"repository\":{\"hasSponsorshipsEnabled\":false}}}}"));
		var applied = new List<string>();

		remediation.Apply("ignored", await B3RemediationTestSupport.FailingResultAsync(RuleId, Repository), applied, null);

		applied.Should().BeEmpty();
	}

	[Fact]
	public async Task ShouldNotRunTheMutation_WhenTheNodeIdIsNotPlain()
	{
		var calls = 0;
		var remediation = new SponsorshipsRemediation((_, _) => ++calls == 1 ? (0, "x y; z") : (0, string.Empty));

		remediation.Apply("ignored", await B3RemediationTestSupport.FailingResultAsync(RuleId, Repository), [], null);

		calls.Should().Be(1);
	}

	[Theory]
	[InlineData("panoramicdata/x; rm -rf /")]
	[InlineData("not-a-repo")]
	[InlineData("a/b/c")]
	public Task ShouldRefuseARepositoryThatIsNotPlainOwnerName(string repository)
		=> B3RemediationTestSupport.AssertRefusesNonPlainRepositoryAsync(
			run => new SponsorshipsRemediation((dir, args) => run(dir, args)),
			RuleId,
			repository);
}
