using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// Tests for individual rules using a synthetic RepositoryContext.
/// </summary>
public partial class RuleEvaluationTests
{
	[Theory]
	[InlineData("Write-Host \"Tag $version pushed.\" -ForegroundColor Green", "Write-Host")]
	[InlineData("write-host \"done\"", "Write-Host")]
	[InlineData("# reached nuget.org — use it only if checking", "non-ASCII")]
	public async Task CI09_ShouldFail_WhenACompleteScriptWouldBeFlaggedByCodacy(string extraLine, string expectedReason)
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Publish.ps1"] = Standards.PublishPs1Content + "\n" + extraLine + "\n"
		});

		var result = await GetRule("CI-09").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Message.Should().Contain(expectedReason);
		result.Advisory!.Data["remediation_type"].Should().Be("replace_file_content");
		result.Advisory.Data["new_content"].Should().Be(Standards.PublishPs1Content);
	}

	[Fact]
	public async Task CI09_ShouldPass_ForANonAsciiScriptWithAByteOrderMark()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Publish.ps1"] = "﻿" + Standards.PublishPs1Content + "\n# café\n"
		});

		var result = await GetRule("CI-09").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue(result.Message);
	}

	[Fact]
	public async Task CI09_ShouldFail_WhenPublishPs1DoesNotMatchStandard()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Publish.ps1"] = "dotnet nuget push *.nupkg"
		});

		var result = await GetRule("CI-09").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── CI-10 ───────────────────────────────────────────────────────────

	[Fact]
	public async Task CI10_ShouldPass_WhenNugetKeyNotCommitted()
	{
		var context = CreateEmptyContext();

		var result = await GetRule("CI-10").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task CI10_ShouldFail_WhenNugetKeyCommitted()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["nuget-key.txt"] = "oy2abc123..."
		});

		var result = await GetRule("CI-10").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── CPM-02 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task CPM02_ShouldPass_WhenNoVersionInPackageReference()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject/MyProject.csproj"] = "<Project><ItemGroup><PackageReference Include=\"Newtonsoft.Json\" /></ItemGroup></Project>"
		});

		var result = await GetRule("CPM-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task CPM02_ShouldFail_WhenVersionInPackageReference()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject/MyProject.csproj"] = "<Project><ItemGroup><PackageReference Include=\"Newtonsoft.Json\" Version=\"13.0.3\" /></ItemGroup></Project>"
		});

		var result = await GetRule("CPM-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── CQ-01 ───────────────────────────────────────────────────────────

	[Fact]
	public async Task CQ01_ShouldPass_WhenEditorConfigExistsWithRoot()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".editorconfig"] = "root = true\n[*.cs]\nindent_style = tab\n"
		});

		var result = await GetRule("CQ-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task CQ01_ShouldFail_WhenEditorConfigMissing()
	{
		var context = CreateEmptyContext();

		var result = await GetRule("CQ-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── CQ-02 ───────────────────────────────────────────────────────────

	[Fact]
	public async Task CQ02_ShouldPass_WhenFileScopedNamespacesEnforced()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".editorconfig"] = "root = true\n[*.cs]\ncsharp_style_namespace_declarations = file_scoped:error\n"
		});

		var result = await GetRule("CQ-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task CQ02_ShouldFail_WhenFileScopedNamespacesNotEnforced()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".editorconfig"] = "root = true\n[*.cs]\nindent_style = tab\n"
		});

		var result = await GetRule("CQ-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── CQ-03 ───────────────────────────────────────────────────────────

	[Fact]
	public async Task CQ03_ShouldPass_WhenCodacyYmlExists()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".codacy.yml"] = "engines:\n  eslint:\n    enabled: true\n"
		});

		var result = await GetRule("CQ-03").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task CQ03_ShouldFail_WhenCodacyNotConfigured()
	{
		var context = CreateEmptyContext();

		var result = await GetRule("CQ-03").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	[Fact]
	public async Task CQ03_ShouldPass_WhenCodacyBadgeInReadme()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["README.md"] = "# My Package\n[![Codacy Badge](https://app.codacy.com/project/badge/Grade/abc123)](https://app.codacy.com/gh/org/repo/dashboard)"
		});

		var result = await GetRule("CQ-03").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	// ── COM-01 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task COM01_ShouldPass_WhenSecurityMdIsTheStandardPolicy()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["SECURITY.md"] = Standards.GetSecurityMdContent("test-org/test-repo")
		});

		var result = await GetRule("COM-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task COM01_ShouldPass_WhenTheStandardPolicyDiffersOnlyInLineEndingsAndTrailingWhitespace()
	{
		var crlf = Standards.GetSecurityMdContent("test-org/test-repo").Replace("\r\n", "\n").Replace("\n", "\r\n") + "\r\n\r\n";
		var context = CreateContext(new Dictionary<string, string> { ["SECURITY.md"] = crlf });

		var result = await GetRule("COM-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue("a Windows checkout must not read as a different policy");
	}

	[Fact]
	public async Task COM01_ShouldOfferReplacement_WhenSecurityMdIsHandWritten()
	{
		// The AlienFx.Api policy: a different text that Codacy grades F while the old exact-match check passed it.
		var context = CreateContext(new Dictionary<string, string>
		{
			["SECURITY.md"] = "# Security Policy\n\nTo report an issue, complete this form: https://panoramicdata.com/support\n"
		});

		var result = await GetRule("COM-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Advisory!.Data["remediation_type"].Should().Be("replace_file_content");
		result.Advisory.Data["file"].Should().Be("SECURITY.md");
		result.Advisory.Data["new_content"].Should().Be(Standards.GetSecurityMdContent("test-org/test-repo"));
	}

	[Fact]
	public async Task COM01_ShouldFail_WhenSecurityMdMissing()
	{
		var context = CreateEmptyContext();

		var result = await GetRule("COM-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── COM-02 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task COM02_ShouldPass_WhenContributingMdExists()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["CONTRIBUTING.md"] = Standards.ContributingMdContent
		});

		var result = await GetRule("COM-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task COM02_ShouldOfferReplacement_WhenContributingMdDiffersFromTheStandard()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["CONTRIBUTING.md"] = "# Contributing\nDo it our way.\n"
		});

		var result = await GetRule("COM-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Advisory!.Data["remediation_type"].Should().Be("replace_file_content");
	}

	[Fact]
	public async Task COM02_ShouldFail_WhenContributingMdMissing()
	{
		var context = CreateEmptyContext();

		var result = await GetRule("COM-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── COM-03 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task COM03_ShouldPass_WhenDependabotConfigured()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".github/dependabot.yml"] = "version: 2\nupdates:\n"
		});

		var result = await GetRule("COM-03").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task COM03_ShouldFail_WhenNoDependencyAutomation()
	{
		var context = CreateEmptyContext();

		var result = await GetRule("COM-03").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── COM-04 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task COM04_ShouldPass_WhenCodeQlWorkflowExists()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".github/workflows/codeql.yml"] = "name: CodeQL\non:\n  push:\n"
		});

		var result = await GetRule("COM-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task COM04_ShouldFail_WhenNoCodeQlWorkflow()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".github/workflows/ci.yml"] = "name: CI\non:\n  push:\n"
		});

		var result = await GetRule("COM-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	private const string ShallowCodeQl = "name: CodeQL\non:\n  push:\njobs:\n  analyze:\n    steps:\n    - uses: actions/checkout@v7\n    - uses: github/codeql-action/init@v4\n";
	private const string FullHistoryCodeQl = "name: CodeQL\non:\n  push:\njobs:\n  analyze:\n    steps:\n    - uses: actions/checkout@v7\n      with:\n        fetch-depth: 0\n    - uses: github/codeql-action/init@v4\n";

	[Fact]
	public async Task COM04_ShouldFail_WhenNbgvRepositoryChecksOutShallowClone()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".github/workflows/codeql.yml"] = ShallowCodeQl,
			["version.json"] = "{}"
		});

		var result = await GetRule("COM-04").EvaluateAsync(context, CancellationToken.None);

		result.Passed.Should().BeFalse("Nerdbank.GitVersioning cannot build from a shallow clone, so CodeQL never runs");
		result.Advisory!.Data["remediation_type"].Should().Be("ensure_checkout_fetch_depth");
		result.Advisory.Data["file"].Should().Be(".github/workflows/codeql.yml");
	}

	[Fact]
	public async Task COM04_ShouldPass_WhenNbgvRepositoryChecksOutFullHistory()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".github/workflows/codeql.yml"] = FullHistoryCodeQl,
			["version.json"] = "{}"
		});

		var result = await GetRule("COM-04").EvaluateAsync(context, CancellationToken.None);

		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task COM04_ShouldPass_WhenShallowCloneButRepositoryDoesNotUseNbgv()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".github/workflows/codeql.yml"] = ShallowCodeQl
		});

		var result = await GetRule("COM-04").EvaluateAsync(context, CancellationToken.None);

		result.Passed.Should().BeTrue("a repository without version.json has nothing that needs the history");
	}

	[Fact]
	public async Task COM04_ShouldFailWithoutMechanicalFix_WhenThereIsNoCheckoutStepToEdit()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".github/workflows/codeql.yml"] = "name: CodeQL\njobs:\n  analyze:\n    steps:\n    - uses: github/codeql-action/init@v4\n",
			["version.json"] = "{}"
		});

		var result = await GetRule("COM-04").EvaluateAsync(context, CancellationToken.None);

		result.Passed.Should().BeFalse();
		result.Advisory!.Data.Should().NotContainKey("remediation_type");
	}

	[Fact]
	public void COM04_Template_ShouldCheckOutFullHistory()
		=> Standards.CodeQlWorkflowContent.Should().Contain("fetch-depth: 0");

	// ── DOC-01 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task DOC01_ShouldPass_WhenGenerateDocumentationFileEnabled()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Build.props"] = "<Project><PropertyGroup><GenerateDocumentationFile>true</GenerateDocumentationFile></PropertyGroup></Project>"
		});

		var result = await GetRule("DOC-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task DOC01_ShouldFail_WhenGenerateDocumentationFileDisabled()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Build.props"] = "<Project><PropertyGroup></PropertyGroup></Project>",
			["MyProject/MyProject.csproj"] = "<Project><PropertyGroup></PropertyGroup></Project>"
		});

		var result = await GetRule("DOC-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── HTTP-01 ─────────────────────────────────────────────────────────

	[Fact]
	public async Task HTTP01_ShouldPass_WhenRefitReferenced()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Packages.props"] = "<Project><ItemGroup><PackageVersion Include=\"Refit\" Version=\"7.0.0\" /></ItemGroup></Project>"
		});

		var result = await GetRule("HTTP-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task HTTP01_ShouldFail_WhenRefitMissingButRepositoryDoesHttp()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Packages.props"] = "<Project><ItemGroup></ItemGroup></Project>",
			["MyProject/MyProject.csproj"] = "<Project><ItemGroup><PackageReference Include=\"RestSharp\" /></ItemGroup></Project>"
		});

		var result = await GetRule("HTTP-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.IsApplicable.Should().BeTrue();
	}

	[Fact]
	public async Task HTTP01_ShouldNotBeSatisfiedByACommentMentioningThePackage()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Packages.props"] = "<Project><ItemGroup></ItemGroup></Project>",
			["MyProject/MyProject.csproj"] =
				"<Project><ItemGroup>"
				+ "<!-- We should really switch this to Refit one day -->"
				+ "<PackageReference Include=\"RestSharp\" />"
				+ "</ItemGroup></Project>"
		});

		var result = await GetRule("HTTP-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse("a comment mentioning the package is not a reference to it");
	}

	[Fact]
	public async Task HTTP01_ShouldNotBeSatisfiedByACommentedOutReference()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Packages.props"] = "<Project><ItemGroup></ItemGroup></Project>",
			["MyProject/MyProject.csproj"] =
				"<Project><ItemGroup>"
				+ "<!-- <PackageReference Include=\"Refit\" /> -->"
				+ "<PackageReference Include=\"RestSharp\" />"
				+ "</ItemGroup></Project>"
		});

		var result = await GetRule("HTTP-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse("a commented-out reference is not an active reference");
	}

	[Fact]
	public async Task HTTP01_ShouldPass_WhenOnlyARefitSubPackageIsReferenced()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Packages.props"] = "<Project><ItemGroup><PackageVersion Include=\"Refit.HttpClientFactory\" Version=\"7.0.0\" /></ItemGroup></Project>"
		});

		var result = await GetRule("HTTP-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue("Refit.HttpClientFactory means Refit is in use");
	}

	[Fact]
	public async Task HTTP01_ShouldNotApply_WhenRepositoryDoesNoHttp()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Packages.props"] = "<Project><ItemGroup></ItemGroup></Project>",
			["MyProject/MyProject.csproj"] = "<Project><ItemGroup></ItemGroup></Project>"
		});

		var result = await GetRule("HTTP-01").EvaluateAsync(context, CancellationToken.None);
		result.IsApplicable.Should().BeFalse();
		result.Passed.Should().BeTrue("a not-applicable rule must never count as a failure");
	}

	[Fact]
	public async Task HTTP01_ShouldNotApply_WhenTheRepositoryTalksToAGraphQlEndpoint()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Packages.props"] = "<Project><ItemGroup><PackageVersion Include=\"GraphQL.Client\" Version=\"6.1.0\" /></ItemGroup></Project>",
			["MyProject/MyProject.csproj"] =
				"<Project><ItemGroup>"
				+ "<PackageReference Include=\"GraphQL.Client\" />"
				+ "<PackageReference Include=\"Microsoft.Extensions.Http\" />"
				+ "</ItemGroup></Project>"
		});

		var result = await GetRule("HTTP-01").EvaluateAsync(context, CancellationToken.None);
		result.IsApplicable.Should().BeFalse("a GraphQL client posts to one endpoint, so there are no routes for Refit to declare");
		result.Passed.Should().BeTrue("a not-applicable rule must never count as a failure");
	}

	[Fact]
	public async Task HTTP01_ShouldFail_WhenAGraphQlClientIsOnlyCentrallyPinned()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Packages.props"] = "<Project><ItemGroup><PackageVersion Include=\"GraphQL.Client\" Version=\"6.1.0\" /></ItemGroup></Project>",
			["MyProject/MyProject.csproj"] = "<Project><ItemGroup><PackageReference Include=\"RestSharp\" /></ItemGroup></Project>"
		});

		var result = await GetRule("HTTP-01").EvaluateAsync(context, CancellationToken.None);
		result.IsApplicable.Should().BeTrue("a version pin is not a decision to use the package");
		result.Passed.Should().BeFalse();
	}

	// ── LIC-02 ──────────────────────────────────────────────────────────
}
