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
		bool? isPrivate = null) => new()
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
			IsPrivateRepository = isPrivate
		};
}
