using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// Tests for individual rules using a synthetic RepositoryContext.
/// </summary>
public partial class RuleEvaluationTests
{
	[Fact]
	public async Task TST06_ShouldFail_WhenTestRunnerUsesTheInternalIdentifier()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject.Test/MyProject.Test.csproj"] = "<Project><ItemGroup><PackageReference Include=\"xunit.v3\" Version=\"4.0.0\" /></ItemGroup></Project>",
			["global.json"] = """{"test":{"runner":"MicrosoftTestingPlatform"}}"""
		});

		var result = await GetRule("TST-06").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse("the SDK rejects 'MicrosoftTestingPlatform' at runtime");
		result.Message.Should().Contain("MicrosoftTestingPlatform");
	}

	[Fact]
	public async Task TST06_ShouldFail_WhenGlobalJsonIsMissing()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject.Test/MyProject.Test.csproj"] = "<Project><ItemGroup><PackageReference Include=\"xunit.v3\" Version=\"4.0.0\" /></ItemGroup></Project>"
		});

		var result = await GetRule("TST-06").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Advisory!.Data["expected_path"].Should().Be("global.json");
		result.Advisory!.Data["template_content"].Should().BeOfType<string>()
			.Which.Should().Contain("\"runner\": \"Microsoft.Testing.Platform\"");
	}

	[Fact]
	public async Task TST06_ShouldNotApply_WhenThereAreNoTestProjects()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject/MyProject.csproj"] = "<Project/>"
		});

		var result = await GetRule("TST-06").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
		result.IsApplicable.Should().BeFalse();
	}

	[Fact]
	public async Task TST06_ShouldNotApply_WhenTheRepositoryIsNotOnXunitV3()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject.Test/MyProject.Test.csproj"] = "<Project><ItemGroup><PackageReference Include=\"xunit\" Version=\"2.9.3\" /></ItemGroup></Project>"
		});

		var result = await GetRule("TST-06").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
		result.IsApplicable.Should().BeFalse("a VSTest repository would find nothing to run under Microsoft.Testing.Platform");
	}

	// ── VER-02 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task VER02_ShouldPass_WhenNerdbankReferenced()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Packages.props"] = "<Project><ItemGroup><PackageVersion Include=\"Nerdbank.GitVersioning\" Version=\"3.6.0\" /></ItemGroup></Project>"
		});

		var result = await GetRule("VER-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task VER02_ShouldFail_WhenNerdbankNotReferenced()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Packages.props"] = "<Project><ItemGroup></ItemGroup></Project>",
			["MyProject/MyProject.csproj"] = "<Project/>"
		});

		var result = await GetRule("VER-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── VER-03 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task VER03_ShouldPass_WhenGlobalJsonHasCorrectSdk()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["global.json"] = $"{{\"sdk\":{{\"version\":\"{Standards.DotNetSdkPinVersion}\",\"rollForward\":\"latestMinor\"}}}}"
		});

		var result = await GetRule("VER-03").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task VER03_ShouldFail_WhenGlobalJsonMissing()
	{
		var context = CreateEmptyContext();

		var result = await GetRule("VER-03").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	[Fact]
	public async Task VER03_ShouldProvideAutoFix_WhenGlobalJsonHasWrongSdk()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["global.json"] = "{\"sdk\":{\"version\":\"9.0.100\",\"rollForward\":\"latestFeature\"}}"
		});

		var result = await GetRule("VER-03").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Advisory.Should().NotBeNull();
		// Sets the offending properties rather than rewriting the file: a whole-file replacement
		// discarded whatever else the repository kept in global.json. This fixture is wrong twice over
		// — 9.0.100 is below the floor, and latestFeature cannot cross feature bands.
		result.Advisory!.Data["remediation_type"].Should().Be("ensure_json_properties");
		result.Advisory!.Data["properties"].Should().BeOfType<Dictionary<string, string>>()
			.Which.Keys.Should().BeEquivalentTo(["sdk.version", "sdk.rollForward"]);
	}

	// ── VER-04 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task VER04_ShouldPass_WhenThereIsNoToolManifest()
	{
		var context = CreateEmptyContext();

		var result = await GetRule("VER-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task VER04_ShouldPass_WhenTheManifestDeclaresToolsOtherThanNbgv()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".config/dotnet-tools.json"] =
				"""{"version":1,"isRoot":true,"tools":{"dotnet-ef":{"version":"9.0.0","commands":["dotnet-ef"]}}}"""
		});

		var result = await GetRule("VER-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue("a real toolchain is none of this rule's business");
	}

	[Fact]
	public async Task VER04_ShouldOfferDeletion_WhenNbgvIsTheOnlyTool()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".config/dotnet-tools.json"] =
				"""{"version":1,"isRoot":true,"tools":{"nbgv":{"version":"3.9.50","commands":["nbgv"]}}}"""
		});

		var result = await GetRule("VER-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Advisory!.Data["remediation_type"].Should().Be("delete_file");
		result.Advisory!.Data["file"].Should().Be(".config/dotnet-tools.json");
	}

	[Fact]
	public async Task VER04_ShouldOfferDeletion_WhenTheManifestDeclaresNoToolsAtAll()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".config/dotnet-tools.json"] = """{"version":1,"isRoot":true,"tools":{}}"""
		});

		var result = await GetRule("VER-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse("a manifest that declares nothing is left-over noise");
		result.Advisory!.Data["remediation_type"].Should().Be("delete_file");
	}

	[Fact]
	public async Task VER04_ShouldIgnoreACommentThatMerelyMentionsNbgv()
	{
		// Publish.ps1 in a migrated repository explains that it deliberately does *not* use the CLI.
		// Reading that as a usage would withhold the fix from exactly the repositories that earned it.
		var context = CreateContext(new Dictionary<string, string>
		{
			[".config/dotnet-tools.json"] =
				"""{"version":1,"isRoot":true,"tools":{"nbgv":{"version":"3.9.50","commands":["nbgv"]}}}""",
			["Publish.ps1"] = "# so this does not depend on the global 'nbgv' CLI tool\ndotnet build -t:GetBuildVersion\n"
		});

		var result = await GetRule("VER-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Advisory!.Data["remediation_type"].Should().Be("delete_file");
	}

	[Fact]
	public async Task VER04_ShouldWithholdTheAutoFix_WhenAScriptStillInvokesNbgv()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".config/dotnet-tools.json"] =
				"""{"version":1,"isRoot":true,"tools":{"nbgv":{"version":"3.7.115","commands":["nbgv"]}}}""",
			["Release.ps1"] = "$nbgvVersion = dotnet nbgv get-version --format json\n"
		});

		var result = await GetRule("VER-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Advisory!.Data.Should().NotContainKey(
			"remediation_type",
			"deleting the manifest out from under a script that runs the tool would break the release");
	}

	[Fact]
	public async Task VER04_ShouldWithholdTheAutoFix_WhenNbgvSitsAlongsideAnotherTool()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".config/dotnet-tools.json"] =
				"""{"version":1,"isRoot":true,"tools":{"nbgv":{"version":"3.9.50","commands":["nbgv"]},"dotnet-ef":{"version":"9.0.0","commands":["dotnet-ef"]}}}"""
		});

		var result = await GetRule("VER-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Advisory!.Data.Should().NotContainKey(
			"remediation_type",
			"only the nbgv entry should go, and that is an edit this rule will not guess at");
	}

	[Fact]
	public async Task VER04_ShouldWithholdTheAutoFix_WhenAWorkflowRestoresTheToolManifest()
	{
		// Deleting a manifest a workflow restores turns `dotnet tool restore` into a hard error, and
		// removing that step as well is a second edit in a second file — not one to guess at.
		var context = CreateContext(new Dictionary<string, string>
		{
			[".config/dotnet-tools.json"] =
				"""{"version":1,"isRoot":true,"tools":{"nbgv":{"version":"3.9.50","commands":["nbgv"]}}}""",
			[".github/workflows/ci.yml"] = "jobs:\n  build:\n    steps:\n      - run: dotnet tool restore\n"
		});

		var result = await GetRule("VER-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Advisory!.Data.Should().NotContainKey("remediation_type");
	}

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

	// ── REPO-07 ─────────────────────────────────────────────────────────

	[Theory]
	[InlineData("org_ruleset")]
	[InlineData("repo_rulesets")]
	public async Task REPO07_ShouldPass_WhenMainProtectionIsSet(string value)
	{
		var context = CreateContext([], mainProtection: value, archivedOrFork: false);

		var result = await GetRule("REPO-07").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
		result.IsApplicable.Should().BeTrue();
	}

	[Theory]
	[InlineData("")]
	[InlineData("something_else")]
	public async Task REPO07_ShouldFailWithRepositoryInAdvisory_WhenMainProtectionIsNotSet(string value)
	{
		var context = CreateContext([], mainProtection: value, archivedOrFork: false);

		var result = await GetRule("REPO-07").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.IsApplicable.Should().BeTrue();
		result.Advisory!.Data["repository"].Should().Be("test-org/test-repo");
		result.Advisory.Summary.Should().Contain("pull request");
	}

	[Fact]
	public async Task REPO07_ShouldFail_WhenArchivedOrForkIsUnknownButThePropertyIsUnset()
	{
		var context = CreateContext([], mainProtection: string.Empty, archivedOrFork: null);

		var result = await GetRule("REPO-07").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	[Theory]
	[InlineData(null, false)]
	[InlineData("", true)]
	[InlineData(null, null)]
	public async Task REPO07_ShouldBeNotApplicable_WhenUnknownArchivedOrFork(string? mainProtection, bool? archivedOrFork)
	{
		var context = CreateContext([], mainProtection: mainProtection, archivedOrFork: archivedOrFork);

		var result = await GetRule("REPO-07").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
		result.IsApplicable.Should().BeFalse();
	}

	[Theory]
	[InlineData("[{\"property_name\":\"main_protection\",\"value\":\"org_ruleset\"},{\"property_name\":\"required_check\",\"value\":\"build\"}]", "org_ruleset")]
	[InlineData("[{\"property_name\":\"repo_class\",\"value\":\"agentic\"}]", "")]
	[InlineData("[{\"property_name\":\"main_protection\",\"value\":null}]", "")]
	[InlineData("[]", "")]
	[InlineData("{\"message\":\"Not Found\"}", null)]
	[InlineData("not json", null)]
	[InlineData("", null)]
	public void CustomPropertyResponse_ShouldTellUnsetFromUnknown(string json, string? expected)
		=> RepositoryContextBuilder.ParseCustomPropertyValue(json, "main_protection").Should().Be(expected);

	private static IRule GetRule(string ruleId)
		=> RuleRegistry.Rules.Single(r => r.RuleId == ruleId);

	private static RepositoryContext CreateEmptyContext(string defaultBranch = "main", string? currentBranch = "main") => new()
	{
		FullName = "test-org/test-repo",
		Name = "test-repo",
		DefaultBranch = defaultBranch,
		CurrentBranch = currentBranch,
		Options = new RepoOptions(),
		FilePaths = [],
		FileContents = new Dictionary<string, string>(),
		RepositoryConfig = null
	};

	private static RepositoryContext CreateContext(
		Dictionary<string, string> files,
		RepoOptions? options = null,
		string defaultBranch = "main",
		string? currentBranch = "main",
		NugetManagementRepositoryConfig? config = null,
		bool? privateVulnerabilityReporting = null,
		bool? sponsorships = null,
		bool? isPrivate = null,
		string? mainProtection = null,
		bool? archivedOrFork = null) => new()
		{
			FullName = "test-org/test-repo",
			Name = "test-repo",
			DefaultBranch = defaultBranch,
			CurrentBranch = currentBranch,
			Options = options ?? new RepoOptions(),
			FilePaths = [.. files.Keys],
			FileContents = files,
			RepositoryConfig = config,
			PrivateVulnerabilityReportingEnabled = privateVulnerabilityReporting,
			SponsorshipsEnabled = sponsorships,
			IsPrivateRepository = isPrivate,
			MainProtection = mainProtection,
			IsArchivedOrFork = archivedOrFork
		};
}
