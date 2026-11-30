using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// Tests for AI instruction and community health rules using a synthetic RepositoryContext.
/// </summary>
public partial class RuleEvaluationTests
{
	// ── AI-01 CLAUDE.md is absent ───────────────────────────────────────

	[Fact]
	public async Task AI01_ShouldPass_WhenNoClaudeMd()
	{
		var result = await GetRule("AI-01").EvaluateAsync(CreateEmptyContext(), CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task AI01_ShouldOfferDeletion_WhenClaudeMdIsGeneratedByThisTool()
	{
		var context = CreateContext(new Dictionary<string, string> { ["CLAUDE.md"] = Standards.PreviousClaudeMdContent });

		var result = await GetRule("AI-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Advisory!.Data["remediation_type"].Should().Be("delete_file");
		result.Advisory.Data["file"].Should().Be("CLAUDE.md");
	}

	[Fact]
	public async Task AI01_ShouldOfferDeletion_WhenClaudeMdIsTheEarlierV12Wording()
	{
		var v12 = Standards.PreviousClaudeMdContent
			.Replace("Version: 1.3", "Version: 1.2")
			.Replace("following the repository's contributing guidelines where present", "following `CONTRIBUTING.md` where present");
		var context = CreateContext(new Dictionary<string, string> { ["CLAUDE.md"] = v12.Replace("\n", "\r\n") });

		var result = await GetRule("AI-01").EvaluateAsync(context, CancellationToken.None);
		result.Advisory!.Data["remediation_type"].Should().Be("delete_file");
	}

	[Fact]
	public async Task AI01_ShouldOfferDeletion_WhenClaudeMdIsTheLegacyTwoLineTemplate()
	{
		var context = CreateContext(new Dictionary<string, string> { ["CLAUDE.md"] = Standards.LegacyClaudeMdContent });

		var result = await GetRule("AI-01").EvaluateAsync(context, CancellationToken.None);
		result.Advisory!.Data["remediation_type"].Should().Be("delete_file");
	}

	[Fact]
	public async Task AI01_ShouldFailWithoutFix_WhenClaudeMdHoldsSomeoneElsesText()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["CLAUDE.md"] = Standards.PreviousClaudeMdContent + "\n- Always run the database seeder first.\n"
		});

		var result = await GetRule("AI-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Advisory!.Data.Should().NotContainKey("remediation_type");
	}

	// ── AI-02 AGENTS.md follows the standard ────────────────────────────

	[Fact]
	public async Task AI02_ShouldOfferTemplate_WhenAgentsMdMissing()
	{
		var result = await GetRule("AI-02").EvaluateAsync(CreateEmptyContext(), CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Advisory!.Data["expected_path"].Should().Be("AGENTS.md");
		result.Advisory.Data["template_content"].Should().Be(Standards.AgentsMdContent);
	}

	[Fact]
	public async Task AI02_ShouldPass_WhenAgentsMdIsTheCurrentTemplate()
	{
		var context = CreateContext(new Dictionary<string, string> { ["AGENTS.md"] = Standards.AgentsMdContent });

		var result = await GetRule("AI-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task AI02_ShouldPass_WhenAgentsMdCarriesTheSkillsManagedBlock()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["AGENTS.md"] = "<!-- BEGIN PanoramicData.Skills managed block. Edit it there. -->\n@../PanoramicData.Skills/.github/skills/copilot-instructions.md\n<!-- END PanoramicData.Skills managed block -->\n\n# Mine\n"
		});

		var result = await GetRule("AI-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task AI02_ShouldOfferReplacement_WhenAgentsMdIsAnEarlierGeneratedTemplate()
	{
		foreach (var generated in new[] { Standards.PreviousAgentsMdContent, Standards.LegacyAgentsMdContent })
		{
			var context = CreateContext(new Dictionary<string, string> { ["AGENTS.md"] = generated.Replace("\n", "\r\n") });

			var result = await GetRule("AI-02").EvaluateAsync(context, CancellationToken.None);
			result.Passed.Should().BeFalse();
			result.Advisory!.Data["remediation_type"].Should().Be("replace_file_content");
			result.Advisory.Data["new_content"].Should().Be(Standards.AgentsMdContent);
		}
	}

	[Theory]
	[InlineData("See ../PanoramicData.Skills/.github/skills/copilot-instructions.md")]
	[InlineData("@.github/copilot-instructions.md")]
	[InlineData("Use the jira skill in PanoramicData.Skills for tickets.")]
	public async Task AI02_ShouldFailWithoutFix_WhenHandWrittenAgentsMdMentionsInternalTooling(string line)
	{
		var context = CreateContext(new Dictionary<string, string> { ["AGENTS.md"] = "# Agent instructions\n\nBuild with dotnet.\n\n" + line + "\n" });

		var result = await GetRule("AI-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Advisory!.Data.Should().NotContainKey("remediation_type");
	}

	[Fact]
	public async Task AI02_ShouldPass_WhenHandWrittenAgentsMdIsPublicSafe()
	{
		var context = CreateContext(new Dictionary<string, string> { ["AGENTS.md"] = "# Agent instructions\n\nBuild with `dotnet build`; tests need Docker.\n" });

		var result = await GetRule("AI-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public void PublicTemplate_ShouldMentionPanoramicDataOnlyInTheStaffSection()
	{
		var withoutStaff = Standards.AgentsMdContent[..Standards.AgentsMdContent.IndexOf("## PanoramicData staff", StringComparison.Ordinal)];

		withoutStaff.Should().NotContain("PanoramicData").And.NotContain("Panoramic Data").And.NotContain("../").And.NotContain("@");
		Standards.AgentsMdContent.Should().Contain(Standards.NoAiAttributionInstruction)
			.And.NotContain("—")
			.And.NotContain("CONTRIBUTING.md")
			.And.Contain("# Agent instructions");
		Standards.FindPublicAgentsMdLeaks(Standards.AgentsMdContent).Should().BeEmpty();
	}

	// ── AI-03 to AI-05 retired ──────────────────────────────────────────

	[Theory]
	[InlineData("AI-03")]
	[InlineData("AI-04")]
	[InlineData("AI-05")]
	public void RetiredAiRules_ShouldNotBeRegistered(string ruleId)
		=> RuleRegistry.Rules.Select(rule => rule.RuleId).Should().NotContain(ruleId);

	// ── AI-06 AGENTS.md forbids AI attribution ──────────────────────────

	[Fact]
	public async Task AI06_ShouldPass_WhenAgentsMdHasTheInstruction()
	{
		var context = CreateContext(new Dictionary<string, string> { ["AGENTS.md"] = Standards.AgentsMdContent });

		var result = await GetRule("AI-06").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task AI06_ShouldOfferAppend_WhenAgentsMdLacksTheInstruction()
	{
		var context = CreateContext(new Dictionary<string, string> { ["AGENTS.md"] = "# Agent instructions\n\nBuild with dotnet.\n" });

		var result = await GetRule("AI-06").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Advisory!.Data["remediation_type"].Should().Be("append_line");
		result.Advisory.Data["file"].Should().Be("AGENTS.md");
	}

	[Fact]
	public async Task AI06_ShouldBeNotApplicable_WhenAgentsMdMissingOrManagedBySkills()
	{
		var managed = CreateContext(new Dictionary<string, string> { ["AGENTS.md"] = "<!-- BEGIN PanoramicData.Skills managed block. -->\n" });

		foreach (var context in new[] { CreateEmptyContext(), managed })
		{
			var result = await GetRule("AI-06").EvaluateAsync(context, CancellationToken.None);
			result.IsApplicable.Should().BeFalse();
		}
	}

	// ── COM-01 legacy / COM-05 ──────────────────────────────────────────

	[Fact]
	public async Task COM01_ShouldOfferReplacement_WhenSecurityMdIsTheGeneratedMailboxVersion()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["SECURITY.md"] = Standards.LegacySecurityMdContent
		});

		var result = await GetRule("COM-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Advisory!.Data["remediation_type"].Should().Be("replace_file_content");
		((string)result.Advisory.Data["new_content"]).Should().NotContain("@panoramicdata.com");
	}

	[Fact]
	public void SecurityMdTemplate_ShouldPublishNoMailboxAddress()
		=> Standards.GetSecurityMdContent("test-org/test-repo").Should()
			.NotContain("@").And.Contain("https://github.com/test-org/test-repo/security/advisories/new");

	[Fact]
	public async Task COM05_ShouldPass_WhenEnabled()
	{
		var context = CreateContext(new Dictionary<string, string>(), privateVulnerabilityReporting: true);

		var result = await GetRule("COM-05").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task COM05_ShouldFail_WhenDisabled()
	{
		var context = CreateContext(new Dictionary<string, string>(), privateVulnerabilityReporting: false);

		var result = await GetRule("COM-05").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	[Fact]
	public async Task COM05_ShouldBeNotApplicable_WhenUnknown()
	{
		var result = await GetRule("COM-05").EvaluateAsync(CreateEmptyContext(), CancellationToken.None);
		result.Passed.Should().BeTrue();
		result.IsApplicable.Should().BeFalse();
	}

	// ── COM-06 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task COM06_ShouldPass_WhenPublicAndEnabled()
	{
		var context = CreateContext([], sponsorships: true, isPrivate: false);

		var result = await GetRule("COM-06").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
		result.IsApplicable.Should().BeTrue();
	}

	[Fact]
	public async Task COM06_ShouldFailWithRepositoryInAdvisory_WhenPublicAndDisabled()
	{
		var context = CreateContext([], sponsorships: false, isPrivate: false);

		var result = await GetRule("COM-06").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Advisory!.Data["repository"].Should().Be("test-org/test-repo");
	}

	[Theory]
	[InlineData(null, false)]
	[InlineData(false, true)]
	[InlineData(false, null)]
	public async Task COM06_ShouldBeNotApplicable_WhenUnknownOrNotKnownPublic(bool? sponsorships, bool? isPrivate)
	{
		var context = CreateContext([], sponsorships: sponsorships, isPrivate: isPrivate);

		var result = await GetRule("COM-06").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
		result.IsApplicable.Should().BeFalse();
	}

	[Theory]
	[InlineData("{\"data\":{\"repository\":{\"hasSponsorshipsEnabled\":true}}}", true)]
	[InlineData("{\"data\":{\"repository\":{\"hasSponsorshipsEnabled\":false}}}", false)]
	[InlineData("{\"data\":{\"repository\":null},\"errors\":[{\"message\":\"Not found\"}]}", null)]
	[InlineData("not json", null)]
	[InlineData("", null)]
	public void SponsorshipsResponse_ShouldParseOnlyAnExplicitBoolean(string json, bool? expected)
		=> RepositoryContextBuilder.ParseSponsorshipsEnabled(json).Should().Be(expected);

}
