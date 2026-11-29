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
	public async Task BLD03_ShouldFail_WhenImplicitUsingsMissing()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject/MyProject.csproj"] = "<Project><PropertyGroup></PropertyGroup></Project>"
		});

		var result = await GetRule("BLD-03").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── CI-02 ───────────────────────────────────────────────────────────

	[Fact]
	public async Task CI02_ShouldPass_WhenTriggersOnPushAndPrToMain()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".github/workflows/ci.yml"] = "on:\n  push:\n    branches: [main]\n  pull_request:\n    branches: [main]\n"
		});

		var result = await GetRule("CI-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task CI02_ShouldFail_WhenTriggersMissing()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".github/workflows/ci.yml"] = "on:\n  workflow_dispatch:\n"
		});

		var result = await GetRule("CI-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── CI-03 ───────────────────────────────────────────────────────────

	[Fact]
	public async Task CI03_ShouldPass_WhenAllBuildStepsPresent()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".github/workflows/ci.yml"] = "steps:\n- run: dotnet restore\n- run: dotnet build --configuration Release\n- run: dotnet pack\n"
		});

		var result = await GetRule("CI-03").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task CI03_ShouldFail_WhenBuildStepsMissing()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".github/workflows/ci.yml"] = "steps:\n- run: echo hello\n"
		});

		var result = await GetRule("CI-03").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── CI-04 ───────────────────────────────────────────────────────────

	[Fact]
	public async Task CI04_ShouldPass_WhenFetchDepthZero()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".github/workflows/ci.yml"] = "steps:\n- uses: actions/checkout@v4\n  with:\n    fetch-depth: 0\n"
		});

		var result = await GetRule("CI-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task CI04_ShouldFail_WhenFetchDepthNotSet()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".github/workflows/ci.yml"] = "steps:\n- uses: actions/checkout@v4\n"
		});

		var result = await GetRule("CI-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── CI-05 ───────────────────────────────────────────────────────────

	[Fact]
	public async Task CI05_ShouldPass_WhenLatestCheckoutUsed()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".github/workflows/ci.yml"] = $"steps:\n- uses: actions/checkout@{Standards.LatestActionsCheckoutVersion}\n"
		});

		var result = await GetRule("CI-05").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task CI05_ShouldFail_WhenOldCheckoutUsed()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".github/workflows/ci.yml"] = "steps:\n- uses: actions/checkout@v2\n"
		});

		var result = await GetRule("CI-05").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── CI-06 ───────────────────────────────────────────────────────────

	[Fact]
	public async Task CI06_ShouldPass_WhenLatestSetupDotnetUsed()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".github/workflows/ci.yml"] = $"- uses: actions/setup-dotnet@{Standards.LatestActionsSetupDotnetVersion}\n  with:\n    dotnet-version: {Standards.LatestDotNetVersionSpecifier}\n"
		});

		var result = await GetRule("CI-06").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task CI06_ShouldFail_WhenOldSetupDotnetUsed()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".github/workflows/ci.yml"] = "- uses: actions/setup-dotnet@v1\n  with:\n    dotnet-version: 6.0.x\n"
		});

		var result = await GetRule("CI-06").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── CI-07 ───────────────────────────────────────────────────────────

	[Fact]
	public async Task CI07_ShouldPass_WhenPublishPs1Exists()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Publish.ps1"] = "# publish script"
		});

		var result = await GetRule("CI-07").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task CI07_ShouldFail_WhenPublishPs1Missing()
	{
		var context = CreateEmptyContext();

		var result = await GetRule("CI-07").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── CI-08 ───────────────────────────────────────────────────────────

	[Fact]
	public async Task CI08_ShouldPass_WhenAllRequiredSnippetsPresent()
	{
		var ci = string.Join("\n",
		new[]
		{
			"on:",
			"  push:",
			"    tags: ['[0-9]*.[0-9]*.[0-9]*']",
			"jobs:",
			"  build:",
			"    steps:",
			"    - uses: actions/upload-artifact@v7",
			"  publish:",
			"    if: startsWith(github.ref, 'refs/tags/')",
			"    permissions:",
			"      id-token: write",
			"    steps:",
			"    - uses: NuGet/login@v1",
			"      with:",
			"        user: david_n_m_bond",
			"    - run: dotnet nuget push ./artifacts/*.nupkg --api-key ${{ steps.login.outputs.NUGET_API_KEY }}"
		});

		var context = CreateContext(new Dictionary<string, string>
		{
			[".github/workflows/ci.yml"] = ci
		});

		var result = await GetRule("CI-08").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task CI08_ShouldFail_WhenSnippetsMissing()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".github/workflows/ci.yml"] = "name: CI\non:\n  push:\n"
		});

		var result = await GetRule("CI-08").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	[Fact]
	public async Task CI08_ShouldFail_WhenNuGetLoginUsesServerUrlInsteadOfNamedUser()
	{
		var ci = string.Join("\n",
		new[]
		{
			"on:",
			"  push:",
			"    tags: ['[0-9]*.[0-9]*.[0-9]*']",
			"jobs:",
			"  build:",
			"    steps:",
			"    - uses: actions/upload-artifact@v7",
			"  publish:",
			"    if: startsWith(github.ref, 'refs/tags/')",
			"    permissions:",
			"      id-token: write",
			"    steps:",
			"    - uses: NuGet/login@v1",
			"      with:",
			"        nuget-server-url: https://api.nuget.org/v3/index.json",
			"    - run: dotnet nuget push ./artifacts/*.nupkg --api-key ${{ steps.login.outputs.NUGET_API_KEY }}"
		});

		var context = CreateContext(new Dictionary<string, string>
		{
			[".github/workflows/ci.yml"] = ci
		});

		var result = await GetRule("CI-08").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	private static string CiWithPushLine(string pushLine) => string.Join("\n",
	new[]
	{
		"on:",
		"  push:",
		"    tags: ['[0-9]*.[0-9]*.[0-9]*']",
		"jobs:",
		"  build:",
		"    steps:",
		"    - uses: actions/upload-artifact@v7",
		"  publish:",
		"    if: startsWith(github.ref, 'refs/tags/')",
		"    permissions:",
		"      id-token: write",
		"    steps:",
		"    - uses: NuGet/login@v1",
		"      with:",
		"        user: david_n_m_bond",
		"    - name: Extra step",
		"      run: echo kept",
		$"    - run: {pushLine}"
	});

	[Fact]
	public async Task CI08_ShouldFailWithTargetedRemoval_WhenPushStepUsesSkipDuplicate()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".github/workflows/ci.yml"] = CiWithPushLine("dotnet nuget push ./artifacts/*.nupkg --api-key ${{ steps.login.outputs.NUGET_API_KEY }} --source https://api.nuget.org/v3/index.json --skip-duplicate")
		});

		var result = await GetRule("CI-08").EvaluateAsync(context, CancellationToken.None);

		result.Passed.Should().BeFalse();
		result.Message.Should().Contain("--skip-duplicate");
		result.Advisory!.Data["remediation_type"].Should().Be("replace_regex_in_file");
		result.Advisory.Detail.Should().Contain("by design");

		var pattern = ((string[])result.Advisory.Data["patterns"]).Single();
		var replacement = ((string[])result.Advisory.Data["replacements"]).Single();
		var fixedContent = System.Text.RegularExpressions.Regex.Replace(
			context.GetFileContent(".github/workflows/ci.yml")!, pattern, replacement);
		fixedContent.Should().NotContain("--skip-duplicate");
		fixedContent.Should().Contain("--source https://api.nuget.org/v3/index.json");
		fixedContent.Should().Contain("echo kept");
	}

	[Fact]
	public async Task CI08_ShouldPass_WhenPushStepHasNoSkipDuplicate()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".github/workflows/ci.yml"] = CiWithPushLine("dotnet nuget push ./artifacts/*.nupkg --api-key ${{ steps.login.outputs.NUGET_API_KEY }} --source https://api.nuget.org/v3/index.json")
		});

		var result = await GetRule("CI-08").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task CI08_ShouldFailWithFullReplacement_WhenSkipDuplicateAndOtherSnippetsMissing()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".github/workflows/ci.yml"] = "jobs:\n  publish:\n    steps:\n    - run: dotnet nuget push x.nupkg --skip-duplicate\n"
		});

		var result = await GetRule("CI-08").EvaluateAsync(context, CancellationToken.None);

		result.Passed.Should().BeFalse();
		result.Advisory!.Data["remediation_type"].Should().Be("replace_file_content");
		result.Advisory.Data["missing_snippets"].Should().BeOfType<string[]>()
			.Which.Should().Contain(snippet => snippet.Contains("--skip-duplicate"));
		((string)result.Advisory.Data["new_content"]).Should().NotContain("--skip-duplicate");
	}

	[Fact]
	public void StandardCiWorkflow_ShouldNotSkipDuplicates()
	{
		Standards.GetTrustedPublishingCiWorkflowContent("someone").Should().NotContain("--skip-duplicate");
	}

	// ── CI-09 ───────────────────────────────────────────────────────────

	[Fact]
	public async Task CI09_ShouldFail_WhenPublishPs1StopsAtTheTagPush()
	{
		// The shape every repository had before this: it pushes a tag and reports success, whether or
		// not the run it triggered ever published a package.
		var ps1 = """
			$status = git status --porcelain
			$branch = git rev-parse --abbrev-ref HEAD
			git fetch origin main --quiet
			$buildOutput = dotnet build proj.csproj -t:GetBuildVersion --getProperty:NuGetPackageVersion
			$exists = git tag -l $version
			git tag $version
			git push origin $version
			Write-Host "Tag $version pushed. CI will publish the package."
			""";

		var context = CreateContext(new Dictionary<string, string>
		{
			["Publish.ps1"] = ps1
		});

		var result = await GetRule("CI-09").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse("pushing a tag is not evidence that a package was published");
		result.Advisory!.Data["missing_snippets"].Should().BeOfType<string[]>()
			.Which.Should().Contain("gh run watch");
	}

	[Fact]
	public async Task CI09_ShouldPass_WhenPublishPs1MatchesStandard()
	{
		var ps1 = """
			param([switch]$SkipPublishVerification)
			Set-Location -LiteralPath $PSScriptRoot
			$status = git status --porcelain
			$branch = git rev-parse --abbrev-ref HEAD
			git fetch origin main --quiet
			gh auth token
			$buildOutput = dotnet build proj.csproj -t:GetBuildVersion --getProperty:NuGetPackageVersion
			$exists = git tag -l $version
			git tag $version
			git push origin $version
			if ($LASTEXITCODE -ne 0) { exit 1 }
			gh run watch $runId --repo $repoFullName --exit-status --interval 20
			""";

		var context = CreateContext(new Dictionary<string, string>
		{
			["Publish.ps1"] = ps1
		});

		var result = await GetRule("CI-09").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task CI09_ShouldFail_WhenPublishPs1DoesNotCheckTheTagPush()
	{
		// A failed push (Rapid7.Api 3.0.34: a DNS error) was reported as "Tag pushed", and the local tag it
		// left behind then blocked the re-run.
		var ps1 = """
			param([switch]$SkipPublishVerification)
			Set-Location -LiteralPath $PSScriptRoot
			$status = git status --porcelain
			$branch = git rev-parse --abbrev-ref HEAD
			git fetch origin main --quiet
			gh auth token
			$buildOutput = dotnet build proj.csproj -t:GetBuildVersion --getProperty:NuGetPackageVersion
			$exists = git tag -l $version
			git tag $version
			git push origin $version
			Write-Information "Tag $version pushed."
			gh run watch $runId --repo $repoFullName --exit-status --interval 20
			""";

		var context = CreateContext(new Dictionary<string, string>
		{
			["Publish.ps1"] = ps1
		});

		var result = await GetRule("CI-09").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse("a failed tag push must not be reported as pushed");
		result.Message.Should().Contain("does not check that the tag push succeeded");
		result.Advisory!.Data["new_content"].Should().Be(Standards.PublishPs1Content);
	}

	[Theory]
	[InlineData("git push origin $version\nif ($LASTEXITCODE -ne 0) { exit 1 }", true)]
	[InlineData("git push origin $version\r\n\t\tif ($LASTEXITCODE -eq 0) {", true)]
	[InlineData("git push origin $version; if (-not $?) { exit 1 }", true)]
	[InlineData("git push origin $version\nWrite-Information \"pushed\"", false)]
	[InlineData("git push origin $version\nif ($LASTEXITCODE -ne 0) { exit 1 }\ngit push origin $version\n", false)]
	public void CI09_PushResultChecked_RequiresEveryPushToBeTested(string content, bool expected)
		=> PanoramicData.NugetManagement.Rules.PublishScriptMatchesMerakiRule.PushResultChecked(content).Should().Be(expected);

	[Fact]
	public async Task CI09_ShouldFail_WhenPublishPs1ChecksLoginWithGhAuthStatus()
	{
		// 'gh auth status' calls the API, so a GitHub rate limit makes it claim the token is invalid.
		var ps1 = """
			param([switch]$SkipPublishVerification)
			Set-Location -LiteralPath $PSScriptRoot
			$status = git status --porcelain
			$branch = git rev-parse --abbrev-ref HEAD
			git fetch origin main --quiet
			gh auth status
			$buildOutput = dotnet build proj.csproj -t:GetBuildVersion --getProperty:NuGetPackageVersion
			$exists = git tag -l $version
			git tag $version
			git push origin $version
			gh run watch $runId --repo $repoFullName --exit-status --interval 20
			""";

		var context = CreateContext(new Dictionary<string, string>
		{
			["Publish.ps1"] = ps1
		});

		var result = await GetRule("CI-09").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse("gh auth status reports a rate limit as an invalid token");
		result.Advisory!.Data["new_content"].Should().Be(Standards.PublishPs1Content);
	}

	[Fact]
	public void PublishPs1Template_ChecksTheTagPushAndRemovesTheTagOnFailure()
	{
		PanoramicData.NugetManagement.Rules.PublishScriptMatchesMerakiRule.PushResultChecked(Standards.PublishPs1Content).Should().BeTrue();
		Standards.PublishPs1Content.Should().Contain("git tag -d $version");
	}

	[Fact]
	public void PublishPs1Template_SetsItsLocationBeforeRunningAnyGitCommand()
	{
		var template = Standards.PublishPs1Content;
		var location = template.IndexOf("Set-Location -LiteralPath $PSScriptRoot", StringComparison.Ordinal);
		location.Should().BeGreaterThan(-1);
		location.Should().BeLessThan(template.IndexOf("git ", StringComparison.Ordinal));
	}

	[Fact]
	public async Task CI09_ShouldFail_WhenPublishPs1DoesNotSetItsLocation()
	{
		var ps1 = Standards.PublishPs1Content.Replace("Set-Location -LiteralPath $PSScriptRoot", "# no location");
		var context = CreateContext(new Dictionary<string, string>
		{
			["Publish.ps1"] = ps1
		});

		var result = await GetRule("CI-09").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse("run from another repository's folder it would tag that repository");
		result.Advisory!.Data["missing_snippets"].Should().BeOfType<string[]>()
			.Which.Should().Contain("Set-Location -LiteralPath $PSScriptRoot");
	}

	[Fact]
	public void PublishPs1Template_ChecksLoginWithoutCallingTheApi()
	{
		Standards.PublishPs1Content.Should().Contain("gh auth token");
		Standards.PublishPs1Content.Should().NotContain("gh auth status");
	}

	[Fact]
	public async Task CI09_ShouldPass_ForTheGeneratedTemplate()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Publish.ps1"] = Standards.PublishPs1Content
		});

		var result = await GetRule("CI-09").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task CI09_ShouldPass_ForTheStandardScript()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Publish.ps1"] = Standards.PublishPs1Content
		});

		var result = await GetRule("CI-09").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue(result.Message);
		Standards.PublishPs1Content.Should().NotContain("Write-Host");
		Standards.PublishPs1Content.Should().MatchRegex("^[\\x00-\\x7F]*$", "Codacy's PSScriptAnalyzer reports a non-ASCII file without a byte order mark");
	}
}
