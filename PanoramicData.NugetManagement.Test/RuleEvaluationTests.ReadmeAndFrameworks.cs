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
	public async Task README04_ShouldPass_WhenLicenseBadgePresent()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["README.md"] = "[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)"
		});

		var result = await GetRule("README-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task README04_ShouldFail_WhenLicenseBadgeMissing()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["README.md"] = "# My Project"
		});

		var result = await GetRule("README-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── REPO-01 ─────────────────────────────────────────────────────────

	[Fact]
	public async Task REPO01_ShouldPass_WhenGitignoreHasEssentials()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".gitignore"] = "[Bb]in/\n[Oo]bj/\n.vs/\n"
		});

		var result = await GetRule("REPO-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task REPO01_ShouldFail_WhenGitignoreMissing()
	{
		var context = CreateEmptyContext();

		var result = await GetRule("REPO-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── REPO-02 ─────────────────────────────────────────────────────────

	[Fact]
	public async Task REPO02_ShouldPass_WhenNugetKeyGitignored()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".gitignore"] = "nuget-key.txt\n"
		});

		var result = await GetRule("REPO-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task REPO02_ShouldFail_WhenNugetKeyNotGitignored()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			[".gitignore"] = "[Bb]in/\n"
		});

		var result = await GetRule("REPO-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── REPO-03 ─────────────────────────────────────────────────────────

	[Fact]
	public async Task REPO03_ShouldPass_WhenNeutralResourcesLanguageSet()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject/MyProject.csproj"] = "<Project><PropertyGroup><NeutralResourcesLanguage>en</NeutralResourcesLanguage></PropertyGroup></Project>"
		});

		var result = await GetRule("REPO-03").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task REPO03_ShouldFail_WhenNeutralResourcesLanguageMissing()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject/MyProject.csproj"] = "<Project><PropertyGroup></PropertyGroup></Project>"
		});

		var result = await GetRule("REPO-03").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── TFM-01 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task TFM01_ShouldPass_WhenLatestFrameworkTargeted()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject/MyProject.csproj"] = $"<Project><PropertyGroup><TargetFramework>{Standards.LatestTargetFramework}</TargetFramework></PropertyGroup></Project>"
		});

		var result = await GetRule("TFM-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task TFM01_ShouldFail_WhenOutdatedFrameworkTargeted()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject/MyProject.csproj"] = "<Project><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>"
		});

		var result = await GetRule("TFM-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	[Fact]
	public async Task TFM01_ShouldExemptAnAnalyzerProject_WhenExtendedAnalyzerRulesAreEnforced()
	{
		// A compiler extension has to stay on netstandard2.0 to load into the .NET Framework compiler
		// host; rewriting it to the latest framework broke Meraki.Api's build outright.
		var context = CreateContext(new Dictionary<string, string>
		{
			["Gen/Gen.csproj"] = "<Project><PropertyGroup><TargetFramework>netstandard2.0</TargetFramework><EnforceExtendedAnalyzerRules>true</EnforceExtendedAnalyzerRules></PropertyGroup></Project>"
		});

		var result = await GetRule("TFM-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task TFM01_ShouldExemptAnAnalyzerProject_WhenItReferencesRoslynOnNetStandard()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Gen/Gen.csproj"] = "<Project><PropertyGroup><TargetFramework>netstandard2.0</TargetFramework></PropertyGroup><ItemGroup><PackageReference Include=\"Microsoft.CodeAnalysis.CSharp\" /></ItemGroup></Project>"
		});

		var result = await GetRule("TFM-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task TFM01_ShouldExemptAnAnalyzerProject_WhenConsumedAsAnAnalyzerElsewhere()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Gen/Gen.csproj"] = "<Project><PropertyGroup><TargetFramework>netstandard2.0</TargetFramework></PropertyGroup></Project>",
			["Src/Src.csproj"] = $"<Project><PropertyGroup><TargetFramework>{Standards.LatestTargetFramework}</TargetFramework></PropertyGroup><ItemGroup><ProjectReference Include=\"..\\Gen\\Gen.csproj\" OutputItemType=\"Analyzer\" ReferenceOutputAssembly=\"false\" /></ItemGroup></Project>"
		});

		var result = await GetRule("TFM-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task TFM01_ShouldStillFailTheOtherProjects_WhenAnAnalyzerIsExempt()
	{
		// The exemption is per project, not per repository: the five projects that should be on the
		// latest framework still have to be.
		var context = CreateContext(new Dictionary<string, string>
		{
			["Gen/Gen.csproj"] = "<Project><PropertyGroup><TargetFramework>netstandard2.0</TargetFramework><EnforceExtendedAnalyzerRules>true</EnforceExtendedAnalyzerRules></PropertyGroup></Project>",
			["Src/Src.csproj"] = "<Project><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>"
		});

		var result = await GetRule("TFM-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();

		// The remediation rewrites whatever is in "projects", so the exemption has to hold there too or
		// the report passes while the autofix still breaks the build.
		var projects = result.Advisory!.Data["projects"].Should().BeOfType<string[]>().Subject;
		projects.Should().Equal("Src/Src.csproj");
	}

	[Fact]
	public async Task TFM01_ShouldNotExemptANonAnalyzerReferencingRoslyn()
	{
		// A tool may use Roslyn and still belong on the latest framework.
		var context = CreateContext(new Dictionary<string, string>
		{
			["Tool/Tool.csproj"] = "<Project><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup><ItemGroup><PackageReference Include=\"Microsoft.CodeAnalysis.CSharp\" /></ItemGroup></Project>"
		});

		var result = await GetRule("TFM-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── TST-01 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task TST01_ShouldPass_WhenTestProjectExists()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject.Test/MyProject.Test.csproj"] = "<Project/>"
		});

		var result = await GetRule("TST-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task TST01_ShouldFail_WhenNoTestProject()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject/MyProject.csproj"] = "<Project/>"
		});

		var result = await GetRule("TST-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── TST-02 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task TST02_ShouldPass_WhenXunitV3Referenced()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Packages.props"] = "<Project><ItemGroup><PackageVersion Include=\"xunit.v3\" Version=\"1.0.0\" /></ItemGroup></Project>"
		});

		var result = await GetRule("TST-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task TST02_ShouldFail_WhenXunitV3NotReferenced()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Packages.props"] = "<Project><ItemGroup><PackageVersion Include=\"xunit\" Version=\"2.4.2\" /></ItemGroup></Project>"
		});

		var result = await GetRule("TST-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── TST-03 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task TST03_ShouldPass_WhenTestSdkReferenced()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Packages.props"] = "<Project><ItemGroup><PackageVersion Include=\"Microsoft.NET.Test.Sdk\" Version=\"17.0.0\" /></ItemGroup></Project>"
		});

		var result = await GetRule("TST-03").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task TST03_ShouldFail_WhenTestSdkMissing()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Packages.props"] = "<Project><ItemGroup></ItemGroup></Project>"
		});

		var result = await GetRule("TST-03").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	[Fact]
	public async Task TST03_ShouldFail_WhenTestSdkIsOnlyMentionedInAComment()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Packages.props"] =
				"<Project><ItemGroup>"
				+ "<!-- <PackageVersion Include=\"Microsoft.NET.Test.Sdk\" Version=\"17.0.0\" /> -->"
				+ "</ItemGroup></Project>"
		});

		var result = await GetRule("TST-03").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse("a commented-out reference is not a reference");
	}

	// ── PKG-08 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task PKG08_ShouldFail_WhenRoslynatorIsDirectlyReferenced()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject/MyProject.csproj"] = "<Project><ItemGroup><PackageReference Include=\"Roslynator.Analyzers\" /></ItemGroup></Project>"
		});

		var result = await GetRule("PKG-08").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	[Fact]
	public async Task PKG08_ShouldPass_WhenRoslynatorIsOnlyMentionedInAComment()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject/MyProject.csproj"] =
				"<Project><ItemGroup>"
				+ "<!-- Roslynator.Analyzers is inherited, do not reference it here -->"
				+ "</ItemGroup></Project>"
		});

		var result = await GetRule("PKG-08").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue("a comment mentioning the package is not a direct reference to it");
	}

	// ── TST-04 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task TST04_ShouldFail_WhenCoverageCollectorOnlyPinnedInDirectoryPackagesPropsWithCpm()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Packages.props"] = "<Project><PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup><ItemGroup><PackageVersion Include=\"Microsoft.Testing.Extensions.CodeCoverage\" Version=\"18.9.0\" /></ItemGroup></Project>",
			["MyProject.Test/MyProject.Test.csproj"] = "<Project><ItemGroup><PackageReference Include=\"xunit.v3\" /></ItemGroup></Project>"
		});

		var result = await GetRule("TST-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Advisory.Should().NotBeNull();
		result.Advisory!.Data["remediation_type"].Should().Be("ensure_code_coverage_setup");
	}

	[Fact]
	public async Task TST04_ShouldPass_WhenCoverageCollectorPinnedAndReferencedWithCpm()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Packages.props"] = "<Project><PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup><ItemGroup><PackageVersion Include=\"Microsoft.Testing.Extensions.CodeCoverage\" Version=\"18.9.0\" /></ItemGroup></Project>",
			["MyProject.Test/MyProject.Test.csproj"] = "<Project><ItemGroup><PackageReference Include=\"xunit.v3\" /><PackageReference Include=\"Microsoft.Testing.Extensions.CodeCoverage\" /></ItemGroup></Project>"
		});

		var result = await GetRule("TST-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task TST04_ShouldPass_WhenCoverageCollectorReferencedInTestProjectWithoutCpm()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject.Test/MyProject.Test.csproj"] = "<Project><ItemGroup><PackageReference Include=\"xunit.v3\" Version=\"4.0.0\" /><PackageReference Include=\"Microsoft.Testing.Extensions.CodeCoverage\" Version=\"18.9.0\" /></ItemGroup></Project>"
		});

		var result = await GetRule("TST-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task TST04_ShouldFail_WhenCoverageCollectorMissing()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Packages.props"] = "<Project><ItemGroup></ItemGroup></Project>",
			["MyProject.Test/MyProject.Test.csproj"] = "<Project><ItemGroup><PackageReference Include=\"xunit.v3\" Version=\"4.0.0\" /></ItemGroup></Project>"
		});

		var result = await GetRule("TST-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Advisory.Should().NotBeNull();
		result.Advisory!.Data["remediation_type"].Should().Be("ensure_code_coverage_setup");
	}

	[Fact]
	public async Task TST04_ShouldFail_WhenCoverletIsStillPresentAlongsideTheCoverageCollector()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject.Test/MyProject.Test.csproj"] =
				"<Project><ItemGroup>"
				+ "<PackageReference Include=\"xunit.v3\" Version=\"4.0.0\" />"
				+ "<PackageReference Include=\"Microsoft.Testing.Extensions.CodeCoverage\" Version=\"18.9.0\" />"
				+ "<PackageReference Include=\"coverlet.collector\" Version=\"10.0.1\" />"
				+ "</ItemGroup></Project>"
		});

		var result = await GetRule("TST-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse("coverlet is a VSTest data collector and collects nothing under Microsoft.Testing.Platform");
		result.Advisory!.Data["dead_packages"].Should().BeEquivalentTo(new[] { "coverlet.collector" });
		result.Advisory!.Data["projects"].Should().BeEquivalentTo(new[] { "MyProject.Test/MyProject.Test.csproj" });
	}

	[Fact]
	public async Task TST04_ShouldFail_WhenCoverletMsbuildIsOnlyPinnedInDirectoryPackagesProps()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Packages.props"] = "<Project><ItemGroup><PackageVersion Include=\"coverlet.msbuild\" Version=\"10.0.1\" /></ItemGroup></Project>",
			["MyProject.Test/MyProject.Test.csproj"] = "<Project><ItemGroup><PackageReference Include=\"xunit.v3\" Version=\"4.0.0\" /><PackageReference Include=\"Microsoft.Testing.Extensions.CodeCoverage\" Version=\"18.9.0\" /></ItemGroup></Project>"
		});

		var result = await GetRule("TST-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Advisory!.Data["dead_packages"].Should().BeEquivalentTo(new[] { "coverlet.msbuild" });
	}

	[Fact]
	public async Task TST04_ShouldNotApply_WhenThereAreNoTestProjects()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject/MyProject.csproj"] = "<Project/>"
		});

		var result = await GetRule("TST-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
		result.IsApplicable.Should().BeFalse();
	}

	[Fact]
	public async Task TST04_ShouldNotApply_WhenTheRepositoryIsNotOnXunitV3()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject.Test/MyProject.Test.csproj"] =
				"<Project><ItemGroup>"
				+ "<PackageReference Include=\"xunit\" Version=\"2.9.3\" />"
				+ "<PackageReference Include=\"coverlet.collector\" Version=\"10.0.1\" />"
				+ "</ItemGroup></Project>"
		});

		var result = await GetRule("TST-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
		result.IsApplicable.Should().BeFalse("coverlet is the collector that works under VSTest, so there is nothing to ask for");
	}

	[Fact]
	public async Task TST04_ShouldFail_WhenTheMtpCollectorIsOnAVsTestRepository()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject.Test/MyProject.Test.csproj"] =
				"<Project><ItemGroup>"
				+ "<PackageReference Include=\"xunit\" Version=\"2.9.3\" />"
				+ "<PackageReference Include=\"Microsoft.Testing.Extensions.CodeCoverage\" Version=\"18.11.2\" />"
				+ "</ItemGroup></Project>"
		});

		var result = await GetRule("TST-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse("it selects a platform xunit v2 cannot serve, so no test is discovered");
		result.Severity.Should().Be(AssessmentSeverity.Error, "nothing runs at all, which is what TST-06 calls an error");
		result.Advisory!.Data["package_name"].Should().Be("coverlet.collector");
		result.Advisory!.Data["dead_packages"].Should().BeEquivalentTo(new[] { "Microsoft.Testing.Extensions.CodeCoverage" });
		result.Advisory!.Data["projects"].Should().BeEquivalentTo(new[] { "MyProject.Test/MyProject.Test.csproj" });
		result.Advisory!.Data["target_project"].Should().Be("MyProject.Test/MyProject.Test.csproj");
	}

	[Fact]
	public async Task TST04_ShouldFail_WhenTheMtpCollectorIsOnlyPinnedOnAVsTestRepository()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Packages.props"] =
				"<Project><PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup><ItemGroup>"
				+ "<PackageVersion Include=\"xunit\" Version=\"2.9.3\" />"
				+ "<PackageVersion Include=\"Microsoft.Testing.Extensions.CodeCoverage\" Version=\"18.11.2\" />"
				+ "</ItemGroup></Project>",
			["MyProject.Test/MyProject.Test.csproj"] = "<Project><ItemGroup><PackageReference Include=\"xunit\" /></ItemGroup></Project>"
		});

		var result = await GetRule("TST-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse("the pin alone is still the only thing putting Microsoft.Testing.Platform in the graph");
		result.Advisory!.Data["package_name"].Should().Be("coverlet.collector", "coverlet is what a VSTest repository should be collecting with");
		result.Advisory!.Data["projects"].Should().BeEquivalentTo(Array.Empty<string>());
		result.Advisory!.Data["target_project"].Should().Be("MyProject.Test/MyProject.Test.csproj");
	}

	// ── TST-06 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task TST06_ShouldPass_WhenGlobalJsonDeclaresTheMtpRunner()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject.Test/MyProject.Test.csproj"] = "<Project><ItemGroup><PackageReference Include=\"xunit.v3\" Version=\"4.0.0\" /></ItemGroup></Project>",
			["global.json"] = """{"sdk":{"version":"10.0.400"},"test":{"runner":"Microsoft.Testing.Platform"}}"""
		});

		var result = await GetRule("TST-06").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task TST06_ShouldFail_WhenGlobalJsonHasNoTestRunner()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject.Test/MyProject.Test.csproj"] = "<Project><ItemGroup><PackageReference Include=\"xunit.v3\" Version=\"4.0.0\" /></ItemGroup></Project>",
			["global.json"] = """{"sdk":{"version":"10.0.400","rollForward":"latestFeature"}}"""
		});

		var result = await GetRule("TST-06").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Advisory!.Data["remediation_type"].Should().Be("ensure_json_property");
		result.Advisory!.Data["property_path"].Should().Be("test.runner");
		result.Advisory!.Data["property_value"].Should().Be("Microsoft.Testing.Platform");
	}
}
