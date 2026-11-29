using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// Tests for individual rules using a synthetic RepositoryContext.
/// </summary>
public partial class RuleEvaluationTests : TestWithOutput
{
	/// <summary>
	/// Initializes a new instance of the <see cref="RuleEvaluationTests"/> class.
	/// </summary>
	/// <param name="output">The test output helper.</param>
	public RuleEvaluationTests(ITestOutputHelper output) : base(output)
	{
	}

	[Fact]
	public async Task AllRules_ShouldReturnResult_WhenContextIsEmpty()
	{
		var context = CreateEmptyContext();

		foreach (var rule in RuleRegistry.Rules)
		{
			var result = await rule.EvaluateAsync(context, CancellationToken.None);
			result.Should().NotBeNull($"Rule {rule.RuleId} returned null");
			result.RuleId.Should().Be(rule.RuleId);
		}
	}

	[Fact]
	public async Task CI01_ShouldPass_WhenCiWorkflowExists()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".github/workflows/ci.yml"] = "name: CI\non:\n  push:\n  pull_request:\n"
		});

		var rule = GetRule("CI-01");
		var result = await rule.EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task CI01_ShouldFail_WhenCiWorkflowMissing()
	{
		var context = CreateEmptyContext();

		var rule = GetRule("CI-01");
		var result = await rule.EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Advisory.Should().NotBeNull();
	}

	[Fact]
	public async Task CPM01_ShouldPass_WhenCpmEnabled()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Packages.props"] = "<Project><PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup></Project>"
		});

		var rule = GetRule("CPM-01");
		var result = await rule.EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task BLD03_ShouldIgnoreExcludedProjectFromRepositoryConfig()
	{
		var repoConfig = new NugetManagementRepositoryConfig
		{
			Projects = new Dictionary<string, NugetManagementProjectConfig>
			{
				["Fixtures/FailArmy/FailArmy.csproj"] = new() { Treatment = ProjectTreatment.Exclude }
			}
		};

		var context = CreateContext(new Dictionary<string, string>
		{
			["Fixtures/FailArmy/FailArmy.csproj"] = "<Project><PropertyGroup></PropertyGroup></Project>"
		}, config: repoConfig);

		var rule = GetRule("BLD-03");
		var result = await rule.EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task TST01_ShouldTreatTestingIncludeProjectAsTestProject()
	{
		var repoConfig = new NugetManagementRepositoryConfig
		{
			Projects = new Dictionary<string, NugetManagementProjectConfig>
			{
				["Fixtures/FailArmy/FailArmy.csproj"] = new()
				{
					Treatment = ProjectTreatment.Exclude,
					TestingTreatment = ProjectTreatment.Include
				}
			}
		};

		var context = CreateContext(new Dictionary<string, string>
		{
			["Fixtures/FailArmy/FailArmy.csproj"] = "<Project><PropertyGroup></PropertyGroup></Project>"
		}, config: repoConfig);

		var rule = GetRule("TST-01");
		var result = await rule.EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task LIC01_ShouldPass_WhenMitLicenseExists()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["LICENSE"] = "MIT License\n\nCopyright (c) 2025 Panoramic Data Limited\n"
		});

		var rule = GetRule("LIC-01");
		var result = await rule.EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task SER01_ShouldFail_WhenNewtonsoftReferencedByAProject()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Packages.props"] = "<Project><ItemGroup><PackageVersion Include=\"Newtonsoft.Json\" Version=\"13.0.3\" /></ItemGroup></Project>",
			["MyProject/MyProject.csproj"] = "<Project><ItemGroup><PackageReference Include=\"Newtonsoft.Json\" /></ItemGroup></Project>"
		});

		var rule = GetRule("SER-01");
		var result = await rule.EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.IsApplicable.Should().BeTrue();
	}

	[Fact]
	public async Task SER01_ShouldNotApply_WhenNewtonsoftIsOnlyPinnedForATransitiveDependency()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			// Pinned centrally, but no project asks for it: it can only be arriving transitively.
			["Directory.Packages.props"] = "<Project><ItemGroup><PackageVersion Include=\"Newtonsoft.Json\" Version=\"13.0.3\" /></ItemGroup></Project>",
			["MyProject/MyProject.csproj"] = "<Project><ItemGroup><PackageReference Include=\"Octokit\" /></ItemGroup></Project>"
		});

		var result = await GetRule("SER-01").EvaluateAsync(context, CancellationToken.None);
		result.IsApplicable.Should().BeFalse("pinning a transitive dependency is not choosing to use it");
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task SER01_ShouldPass_WhenNewtonsoftIsAbsentEntirely()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Packages.props"] = "<Project><ItemGroup><PackageVersion Include=\"Octokit\" Version=\"14.0.0\" /></ItemGroup></Project>",
			["MyProject/MyProject.csproj"] = "<Project><ItemGroup><PackageReference Include=\"Octokit\" /></ItemGroup></Project>"
		});

		var result = await GetRule("SER-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
		result.IsApplicable.Should().BeTrue();
	}

	[Fact]
	public async Task VER01_ShouldPass_WhenVersionJsonMatchesDefaultPublishingRefSpec()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["version.json"] = """
				{
					"version": "1.0",
					"publicReleaseRefSpec": [
						"^refs/heads/main$",
						"^refs/tags/\\d+\\.\\d+\\.\\d+$"
					]
				}
				"""
		});

		var rule = GetRule("VER-01");
		var result = await rule.EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task VER01_ShouldPass_WhenVersionJsonMatchesOverriddenPublishingRefSpec()
	{
		var options = new RepoOptions
		{
			Publishing = new PublishingOptions
			{
				PublicReleaseRefSpec =
				[
					"^refs/heads/main$",
					"^refs/tags/v\\d+\\.\\d+\\.\\d+$"
				]
			}
		};

		var context = CreateContext(new Dictionary<string, string>
		{
			["version.json"] = """
				{
					"version": "1.0",
					"publicReleaseRefSpec": [
						"^refs/heads/main$",
						"^refs/tags/v\\d+\\.\\d+\\.\\d+$"
					]
				}
				"""
		}, options);

		var rule = GetRule("VER-01");
		var result = await rule.EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task REPO04_ShouldPass_WhenSlnxExists()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject.slnx"] = "<Solution><Project Path=\"MyProject/MyProject.csproj\" /></Solution>"
		});

		var rule = GetRule("REPO-04");
		var result = await rule.EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task REPO04_ShouldFail_WhenSlnxMissing()
	{
		var context = CreateEmptyContext();

		var rule = GetRule("REPO-04");
		var result = await rule.EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Advisory.Should().NotBeNull();
	}

	[Fact]
	public async Task REPO05_ShouldPass_WhenSolutionItemsContainsAllStandardFiles()
	{
		var slnxContent = """
			<Solution>
			  <Folder Name="/Solution Items/">
				<File Path=".editorconfig" />
				<File Path=".gitignore" />
				<File Path="Directory.Build.props" />
				<File Path="Directory.Packages.props" />
				<File Path="global.json" />
				<File Path="LICENSE" />
				<File Path="README.md" />
				<File Path="SECURITY.md" />
				<File Path="CONTRIBUTING.md" />
				<File Path="version.json" />
			  </Folder>
			</Solution>
			""";

		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject.slnx"] = slnxContent,
			[".editorconfig"] = "root = true",
			[".gitignore"] = "[Bb]in/",
			["Directory.Build.props"] = "<Project/>",
			["Directory.Packages.props"] = "<Project/>",
			["global.json"] = "{}",
			["LICENSE"] = "MIT",
			["README.md"] = "# Readme",
			["SECURITY.md"] = "# Security",
			["CONTRIBUTING.md"] = Standards.ContributingMdContent,
			["version.json"] = "{}"
		});

		var rule = GetRule("REPO-05");
		var result = await rule.EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task REPO05_ShouldFail_WhenSolutionItemsMissing()
	{
		var slnxContent = """
			<Solution>
			  <Project Path="MyProject/MyProject.csproj" />
			</Solution>
			""";

		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject.slnx"] = slnxContent,
			[".editorconfig"] = "root = true"
		});

		var rule = GetRule("REPO-05");
		var result = await rule.EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	[Fact]
	public async Task REPO05_ShouldFail_WhenSolutionItemsMissingFiles()
	{
		var slnxContent = """
			<Solution>
			  <Folder Name="/Solution Items/">
				<File Path=".editorconfig" />
			  </Folder>
			</Solution>
			""";

		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject.slnx"] = slnxContent,
			[".editorconfig"] = "root = true",
			["README.md"] = "# Readme",
			["LICENSE"] = "MIT"
		});

		var rule = GetRule("REPO-05");
		var result = await rule.EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Message.Should().Contain("README.md");
		result.Message.Should().Contain("LICENSE");
	}

	[Fact]
	public async Task REPO06_ShouldPass_WhenDefaultAndCurrentBranchAreMain()
	{
		var context = CreateEmptyContext();

		var rule = GetRule("REPO-06");
		var result = await rule.EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task REPO06_ShouldFail_WhenDefaultBranchIsMaster()
	{
		var context = CreateEmptyContext(defaultBranch: "master", currentBranch: "master");

		var rule = GetRule("REPO-06");
		var result = await rule.EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Advisory.Should().NotBeNull();
		result.Message.Should().Contain("master");
	}

	[Fact]
	public async Task CQ04_ShouldPass_WhenTabIndentationEnforced()
	{
		var editorconfig = """
			root = true

			[*]
			indent_style = tab
			indent_size = 4
			""";

		var context = CreateContext(new Dictionary<string, string>
		{
			[".editorconfig"] = editorconfig
		});

		var rule = GetRule("CQ-04");
		var result = await rule.EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task CQ04_ShouldFail_WhenSpaceIndentationUsed()
	{
		var editorconfig = """
			root = true

			[*]
			indent_style = space
			indent_size = 4
			""";

		var context = CreateContext(new Dictionary<string, string>
		{
			[".editorconfig"] = editorconfig
		});

		var rule = GetRule("CQ-04");
		var result = await rule.EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	[Fact]
	public async Task CQ04_ShouldFail_WhenCsSectionOverridesToSpaces()
	{
		var editorconfig = """
			root = true

			[*]
			indent_style = tab

			[*.cs]
			indent_style = space
			""";

		var context = CreateContext(new Dictionary<string, string>
		{
			[".editorconfig"] = editorconfig
		});

		var rule = GetRule("CQ-04");
		var result = await rule.EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Message.Should().Contain("[*.cs]");
	}

	// ── BLD-01 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task BLD01_ShouldPass_WhenTreatWarningsAsErrorsEnabled()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Build.props"] = "<Project><PropertyGroup><TreatWarningsAsErrors>true</TreatWarningsAsErrors></PropertyGroup></Project>"
		});

		var result = await GetRule("BLD-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task BLD01_ShouldFail_WhenTreatWarningsAsErrorsMissing()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Build.props"] = "<Project><PropertyGroup></PropertyGroup></Project>"
		});

		var result = await GetRule("BLD-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── BLD-02 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task BLD02_ShouldPass_WhenNullableEnabled()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Build.props"] = "<Project><PropertyGroup><Nullable>enable</Nullable></PropertyGroup></Project>"
		});

		var result = await GetRule("BLD-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task BLD02_ShouldFail_WhenNullableMissing()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Build.props"] = "<Project><PropertyGroup></PropertyGroup></Project>"
		});

		var result = await GetRule("BLD-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	[Fact]
	public async Task BLD02_ShouldFail_WhenNullableIsCommentedOut()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Build.props"] = "<Project><PropertyGroup><!-- <Nullable>enable</Nullable> --></PropertyGroup></Project>"
		});

		var result = await GetRule("BLD-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse("a commented-out property is not set");
	}

	[Fact]
	public async Task BLD02_ShouldPass_WhenNullableValueIsPaddedWithWhitespace()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Build.props"] = "<Project><PropertyGroup><Nullable>\n\t\tenable\n\t</Nullable></PropertyGroup></Project>"
		});

		var result = await GetRule("BLD-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue("the property is set; the surrounding whitespace is not significant");
	}

	// ── BLD-03 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task BLD03_ShouldPass_WhenImplicitUsingsEnabled()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject/MyProject.csproj"] = "<Project><PropertyGroup><ImplicitUsings>enable</ImplicitUsings></PropertyGroup></Project>"
		});

		var result = await GetRule("BLD-03").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}
}
