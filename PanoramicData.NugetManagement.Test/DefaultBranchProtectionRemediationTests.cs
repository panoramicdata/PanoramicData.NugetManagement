using PanoramicData.NugetManagement.Web.Remediations;
using PanoramicData.NugetManagement.Web.Remediations.RepositoryHygiene;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// REPO-07 sets the organisation custom property that puts a repository under the PR-only org rulesets.
/// Every call goes to a fake <c>gh</c>, routed on its arguments; nothing here touches GitHub.
/// </summary>
public class DefaultBranchProtectionRemediationTests(ITestOutputHelper output) : TestWithOutput(output)
{
	private const string RuleId = "REPO-07";
	private const string Repository = "panoramicdata/New.Api";
	private const string Sha = "f9a414b49f0e469f498a5e8ca3655a00d05ad16d";
	private const string Protected = "[{\"property_name\":\"main_protection\",\"value\":\"org_ruleset\"}]";
	private const string MergeSettingsOn = "{\"allow_auto_merge\":true,\"delete_branch_on_merge\":true}";

	[Fact]
	public void ShouldBeRegisteredForRepo07()
		=> new RemediationRegistry().Get(RuleId).Should().BeOfType<DefaultBranchProtectionRemediation>();

	[Fact]
	public async Task ShouldSetOnlyMainProtection_WhenNoPullRequestHasReportedACheck()
	{
		var gh = new FakeGh { PullRequestShas = string.Empty };
		var applied = new List<string>();
		var messages = new List<string>();

		new DefaultBranchProtectionRemediation(gh.Run)
			.Apply("ignored", await FailingResultAsync(), applied, messages.Add);

		gh.PropertyPatches.Should().ContainSingle().Which.Should().Equal(
			"api", "-X", "PATCH", $"repos/{Repository}/properties/values",
			"-f", "properties[][property_name]=main_protection",
			"-f", "properties[][value]=org_ruleset");
		gh.MergeSettingsPatches.Should().ContainSingle().Which.Should().Equal(
			"api", "-X", "PATCH", $"repos/{Repository}",
			"-F", "allow_auto_merge=true",
			"-F", "delete_branch_on_merge=true");
		applied.Should().ContainSingle();
		messages.Should().Contain(m => m.Contains("required_check") && m.Contains("unset"));
	}

	[Fact]
	public async Task ShouldSayThatTheRepositoryBecomesPullRequestOnly_BeforeChangingAnything()
	{
		var gh = new FakeGh { PullRequestShas = string.Empty };
		var messages = new List<string>();

		new DefaultBranchProtectionRemediation(gh.Run)
			.Apply("ignored", await FailingResultAsync(), [], messages.Add);

		messages[0].Should().Contain("pull request").And.Contain("push");
	}

	[Fact]
	public async Task ShouldSetRequiredCheck_WhenAPullRequestReportsAnAllowedCheckFromGitHubActions()
	{
		var gh = new FakeGh { PullRequestShas = Sha + "\n", CheckRunNames = "publish\ncoverage\nbuild\nAnalyze (csharp)\n" };
		var applied = new List<string>();

		new DefaultBranchProtectionRemediation(gh.Run)
			.Apply("ignored", await FailingResultAsync(), applied, null);

		gh.CheckRunQueries.Should().ContainSingle().Which.Should().Contain(
			$"repos/{Repository}/commits/{Sha}/check-runs?app_id=15368&per_page=100");
		gh.PropertyPatches.Should().HaveCount(2);
		gh.PropertyPatches.Should().Contain(p => p.Contains("properties[][property_name]=required_check")
			&& p.Contains("properties[][value]=build"));
		applied.Should().ContainSingle();
	}

	[Fact]
	public async Task ShouldNotSetRequiredCheck_WhenNoPullRequestCheckHasAnAllowedName()
	{
		var gh = new FakeGh { PullRequestShas = Sha, CheckRunNames = "publish\nBuild and test\n" };

		new DefaultBranchProtectionRemediation(gh.Run)
			.Apply("ignored", await FailingResultAsync(), [], null);

		gh.PropertyPatches.Should().ContainSingle()
			.Which.Should().Contain("properties[][property_name]=main_protection");
	}

	[Fact]
	public async Task ShouldKeepAnExistingRequiredCheck()
	{
		var gh = new FakeGh
		{
			PropertiesBefore = "[{\"property_name\":\"required_check\",\"value\":\"unit\"}]",
			PullRequestShas = Sha,
			CheckRunNames = "build"
		};

		new DefaultBranchProtectionRemediation(gh.Run)
			.Apply("ignored", await FailingResultAsync(), [], null);

		gh.PropertyPatches.Should().ContainSingle()
			.Which.Should().Contain("properties[][property_name]=main_protection");
	}

	[Fact]
	public async Task ShouldNotQueryCheckRuns_WhenAPullRequestShaIsNotPlain()
	{
		var gh = new FakeGh { PullRequestShas = "abc; rm -rf /\n" };

		new DefaultBranchProtectionRemediation(gh.Run)
			.Apply("ignored", await FailingResultAsync(), [], null);

		gh.CheckRunQueries.Should().BeEmpty();
	}

	[Fact]
	public async Task ShouldNotClaimSuccess_WhenGitHubRefusesThePropertyWrite()
	{
		var gh = new FakeGh
		{
			PullRequestShas = string.Empty,
			PropertyPatchResult = (1, "gh: Resource not accessible by integration (HTTP 403)")
		};
		var applied = new List<string>();
		var messages = new List<string>();

		new DefaultBranchProtectionRemediation(gh.Run)
			.Apply("ignored", await FailingResultAsync(), applied, messages.Add);

		applied.Should().BeEmpty("REPO-07 would still fail, so reporting it applied would hide that");
		messages.Should().Contain(m => m.Contains("HTTP 403"));
	}

	[Fact]
	public async Task ShouldNotClaimSuccess_WhenTheReadBackDoesNotShowTheProperty()
	{
		var gh = new FakeGh { PullRequestShas = string.Empty, PropertiesAfter = "[]" };
		var applied = new List<string>();

		new DefaultBranchProtectionRemediation(gh.Run)
			.Apply("ignored", await FailingResultAsync(), applied, null);

		applied.Should().BeEmpty();
	}

	[Fact]
	public async Task ShouldReport_WhenTheMergeSettingsAreNotSwitchedOn()
	{
		var gh = new FakeGh { PullRequestShas = string.Empty, MergeSettingsResult = (0, "{\"allow_auto_merge\":false,\"delete_branch_on_merge\":true}") };
		var messages = new List<string>();

		new DefaultBranchProtectionRemediation(gh.Run)
			.Apply("ignored", await FailingResultAsync(), [], messages.Add);

		messages.Should().Contain(m => m.Contains("allow_auto_merge"));
	}

	[Theory]
	[InlineData(new[] { "publish", "build" }, "build")]
	[InlineData(new[] { "unit", "build" }, "build")]
	[InlineData(new[] { "Static guards" }, "Static guards")]
	[InlineData(new[] { "Build", "static guards" }, null)]
	[InlineData(new string[0], null)]
	public void ChooseRequiredCheck_ShouldPickAnAllowedNameExactlyInSchemaOrder(string[] names, string? expected)
		=> DefaultBranchProtectionRemediation.ChooseRequiredCheck(names).Should().Be(expected);

	[Theory]
	[InlineData("panoramicdata/x; rm -rf /")]
	[InlineData("not-a-repo")]
	[InlineData("a/b/c")]
	public Task ShouldRefuseARepositoryThatIsNotPlainOwnerName(string repository)
		=> B3RemediationTestSupport.AssertRefusesNonPlainRepositoryAsync(
			run => new DefaultBranchProtectionRemediation((dir, args) => run(dir, args)),
			RuleId,
			repository);

	private static Task<Models.RuleResult> FailingResultAsync()
		=> B3RemediationTestSupport.FailingResultAsync(RuleId, Repository);

	/// <summary>A stand-in for <c>gh</c> that answers by what is asked, and records the writes.</summary>
	private sealed class FakeGh
	{
		private bool _propertyWritten;

		public string PropertiesBefore { get; init; } = "[]";

		public string PropertiesAfter { get; init; } = Protected;

		public string PullRequestShas { get; init; } = string.Empty;

		public string CheckRunNames { get; init; } = string.Empty;

		public (int ExitCode, string Output) PropertyPatchResult { get; init; } = (0, string.Empty);

		public (int ExitCode, string Output) MergeSettingsResult { get; init; } = (0, MergeSettingsOn);

		public List<IReadOnlyList<string>> PropertyPatches { get; } = [];

		public List<IReadOnlyList<string>> MergeSettingsPatches { get; } = [];

		public List<IReadOnlyList<string>> CheckRunQueries { get; } = [];

		/// <summary>The runner to hand the remediation; the working directory does not matter to a fake.</summary>
		public Func<string, IReadOnlyList<string>, (int ExitCode, string Output)> Run => (_, args) => Answer(args);

		private (int ExitCode, string Output) Answer(IReadOnlyList<string> args)
		{
			var path = args.FirstOrDefault(a => a.StartsWith("repos/", StringComparison.Ordinal)) ?? string.Empty;
			var isPatch = args.Contains("PATCH");
			if (path.EndsWith("/properties/values", StringComparison.Ordinal))
			{
				return isPatch ? PatchProperty(args) : (0, _propertyWritten ? PropertiesAfter : PropertiesBefore);
			}

			if (path.Contains("/check-runs", StringComparison.Ordinal))
			{
				CheckRunQueries.Add(args);
				return (0, CheckRunNames);
			}

			if (path.Contains("/pulls", StringComparison.Ordinal))
			{
				return (0, PullRequestShas);
			}

			MergeSettingsPatches.Add(args);
			return MergeSettingsResult;
		}

		private (int ExitCode, string Output) PatchProperty(IReadOnlyList<string> args)
		{
			PropertyPatches.Add(args);
			_propertyWritten = PropertyPatchResult.ExitCode == 0;
			return PropertyPatchResult;
		}
	}
}
