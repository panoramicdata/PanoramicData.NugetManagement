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
	public async Task LIC02_ShouldPass_WhenPackageLicenseExpressionMatches()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["test-repo/test-repo.csproj"] = "<Project><PropertyGroup><PackageLicenseExpression>MIT</PackageLicenseExpression></PropertyGroup></Project>"
		});

		var result = await GetRule("LIC-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task LIC02_ShouldFail_WhenPackageLicenseExpressionMissing()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["test-repo/test-repo.csproj"] = "<Project><PropertyGroup><GeneratePackageOnBuild>true</GeneratePackageOnBuild></PropertyGroup></Project>"
		});

		var result = await GetRule("LIC-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── LIC-03 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task LIC03_ShouldPass_WhenCopyrightMessagePresent()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Build.props"] = "<Project><PropertyGroup><Copyright>Copyright © 2025 Panoramic Data Limited</Copyright></PropertyGroup></Project>"
		});

		var result = await GetRule("LIC-03").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task LIC03_ShouldFail_WhenCopyrightMessageMissing()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Build.props"] = "<Project><PropertyGroup></PropertyGroup></Project>"
		});

		var result = await GetRule("LIC-03").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	[Fact]
	public async Task LIC03_ShouldFail_WhenHolderAppearsOutsideTheCopyrightProperty()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			// The holder is named, but not as the copyright: the Copyright property says someone else.
			["Directory.Build.props"] =
				"<Project><PropertyGroup>"
				+ "<Company>Panoramic Data Limited</Company>"
				+ "<Copyright>Copyright © 2025 Somebody Else</Copyright>"
				+ "</PropertyGroup></Project>"
		});

		var result = await GetRule("LIC-03").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse("the holder must be the copyright, not merely mentioned somewhere in the file");
	}

	// ── PKG-01 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task PKG01_ShouldPass_WhenSnupkgEnabled()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["test-repo/test-repo.csproj"] = "<Project><PropertyGroup><IncludeSymbols>true</IncludeSymbols><SymbolPackageFormat>snupkg</SymbolPackageFormat></PropertyGroup></Project>"
		});

		var result = await GetRule("PKG-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task PKG01_ShouldFail_WhenSnupkgDisabled()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["test-repo/test-repo.csproj"] = "<Project><PropertyGroup><GeneratePackageOnBuild>true</GeneratePackageOnBuild></PropertyGroup></Project>"
		});

		var result = await GetRule("PKG-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── PKG-02 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task PKG02_ShouldPass_WhenGeneratePackageOnBuildEnabled()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["test-repo/test-repo.csproj"] = "<Project><PropertyGroup><GeneratePackageOnBuild>true</GeneratePackageOnBuild></PropertyGroup></Project>"
		});

		var result = await GetRule("PKG-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task PKG02_ShouldFail_WhenGeneratePackageOnBuildMissing()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["test-repo/test-repo.csproj"] = "<Project><PropertyGroup><PackageId>test-repo</PackageId></PropertyGroup></Project>"
		});

		var result = await GetRule("PKG-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── PKG-03 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task PKG03_ShouldPass_WhenPackageReadmeFileSet()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["test-repo/test-repo.csproj"] = "<Project><PropertyGroup><PackageReadmeFile>README.md</PackageReadmeFile></PropertyGroup></Project>"
		});

		var result = await GetRule("PKG-03").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task PKG03_ShouldFail_WhenPackageReadmeFileMissing()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["test-repo/test-repo.csproj"] = "<Project><PropertyGroup><GeneratePackageOnBuild>true</GeneratePackageOnBuild></PropertyGroup></Project>"
		});

		var result = await GetRule("PKG-03").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── PKG-04 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task PKG04_ShouldPass_WhenNuGetAuditModeAll()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Build.props"] = "<Project><PropertyGroup><NuGetAuditMode>All</NuGetAuditMode></PropertyGroup></Project>"
		});

		var result = await GetRule("PKG-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task PKG04_ShouldFail_WhenNuGetAuditModeMissing()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Build.props"] = "<Project><PropertyGroup></PropertyGroup></Project>"
		});

		var result = await GetRule("PKG-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── PKG-05 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task PKG05_ShouldFail_WhenBuildLevelUpdatesAvailable()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Packages.props"] = "<Project><ItemGroup><PackageVersion Include=\"Example.Package\" Version=\"1.2.3\" /></ItemGroup></Project>"
		});

		var cache = new NuGetVersionCache(null);
		cache.Update("Example.Package", "1.2.4", DateTimeOffset.UtcNow.AddDays(-60), DateTimeOffset.UtcNow.AddDays(-60));
		var rule = new NuGetBuildLevelUpdatesRule(cache, new NuGetFloorCatalog(null), TimeProvider.System);

		var result = await rule.EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Severity.Should().Be(AssessmentSeverity.Warning);
		result.Advisory.Should().NotBeNull();
		result.Advisory!.Data["remediation_type"].Should().Be("update_package_versions");
	}

	// ── PKG-06 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task PKG06_ShouldFail_WhenMinorLevelUpdatesAvailable()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Packages.props"] = "<Project><ItemGroup><PackageVersion Include=\"Example.Package\" Version=\"1.2.3\" /></ItemGroup></Project>"
		});

		var cache = new NuGetVersionCache(null);
		cache.Update("Example.Package", "1.3.0", DateTimeOffset.UtcNow.AddDays(-120), DateTimeOffset.UtcNow.AddDays(-120));
		var rule = new NuGetMinorLevelUpdatesRule(cache, new NuGetFloorCatalog(null), TimeProvider.System);

		var result = await rule.EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Severity.Should().Be(AssessmentSeverity.Error);
	}

	// ── PKG-07 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task PKG07_ShouldFail_WhenMajorLevelUpdatesAvailable()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Packages.props"] = "<Project><ItemGroup><PackageVersion Include=\"Example.Package\" Version=\"1.2.3\" /></ItemGroup></Project>"
		});

		var cache = new NuGetVersionCache(null);
		cache.Update("Example.Package", "2.0.0", DateTimeOffset.UtcNow.AddDays(-400), DateTimeOffset.UtcNow.AddDays(-400));
		var rule = new NuGetMajorLevelUpdatesRule(cache, new NuGetFloorCatalog(null), TimeProvider.System);

		var result = await rule.EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Severity.Should().Be(AssessmentSeverity.Critical);
	}

	// ── PKG-09 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task PKG09_ShouldPass_WhenAncillaryProjectsAreExplicitlyNonPackable()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["test-repo/test-repo.csproj"] = "<Project><PropertyGroup><PackageId>test-repo</PackageId></PropertyGroup></Project>",
			["Generator/Generator.csproj"] = "<Project><PropertyGroup><IsPackable>false</IsPackable></PropertyGroup></Project>",
			["Tooling/Tooling.csproj"] = "<Project><PropertyGroup><IsPackable>false</IsPackable></PropertyGroup></Project>"
		});

		var result = await GetRule("PKG-09").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task PKG09_ShouldFail_WhenAncillaryProjectIsNotExplicitlyNonPackable()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["test-repo/test-repo.csproj"] = "<Project><PropertyGroup><PackageId>test-repo</PackageId></PropertyGroup></Project>",
			["Generator/Generator.csproj"] = "<Project><PropertyGroup></PropertyGroup></Project>"
		});

		var result = await GetRule("PKG-09").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.Advisory.Should().NotBeNull();
		result.Advisory!.Data["remediation_type"].Should().Be("ensure_csproj_property");
		result.Advisory!.Data["property_name"].Should().Be("IsPackable");
		result.Advisory!.Data["property_value"].Should().Be("false");
		result.Advisory!.Data["projects"].Should().BeOfType<string[]>();
		((string[])result.Advisory!.Data["projects"]).Should().Contain("Generator/Generator.csproj");
	}

	[Fact]
	public async Task PKG09_ShouldPass_WhenAncillaryCliProjectIsPackable()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["test-repo/test-repo.csproj"] = "<Project><PropertyGroup><PackageId>test-repo</PackageId></PropertyGroup></Project>",
			["Lifx.Cli/Lifx.Cli.csproj"] = "<Project><PropertyGroup></PropertyGroup></Project>",
			["Generator/Generator.csproj"] = "<Project><PropertyGroup><IsPackable>false</IsPackable></PropertyGroup></Project>"
		});

		var result = await GetRule("PKG-09").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	// ── META-01 ─────────────────────────────────────────────────────────

	[Fact]
	public async Task META01_ShouldPass_WhenPackageIdSet()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["MyProject/MyProject.csproj"] = "<Project><PropertyGroup><PackageId>MyProject</PackageId></PropertyGroup></Project>"
		});

		var result = await GetRule("META-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task META01_ShouldFail_WhenPackageIdMissing()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["test-repo/test-repo.csproj"] = "<Project><PropertyGroup><GeneratePackageOnBuild>true</GeneratePackageOnBuild></PropertyGroup></Project>"
		});

		var result = await GetRule("META-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── META-02 ─────────────────────────────────────────────────────────

	[Fact]
	public async Task META02_ShouldPass_WhenRepositoryUrlSet()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["test-repo/test-repo.csproj"] = "<Project><PropertyGroup><RepositoryUrl>https://github.com/org/repo</RepositoryUrl></PropertyGroup></Project>"
		});

		var result = await GetRule("META-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task META02_ShouldFail_WhenRepositoryUrlMissing()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["test-repo/test-repo.csproj"] = "<Project><PropertyGroup><GeneratePackageOnBuild>true</GeneratePackageOnBuild></PropertyGroup></Project>"
		});

		var result = await GetRule("META-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── META-03 ─────────────────────────────────────────────────────────

	[Fact]
	public async Task META03_ShouldPass_WhenAuthorsAndCompanySet()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Build.props"] = "<Project><PropertyGroup><Authors>Panoramic Data Limited</Authors><Company>Panoramic Data Limited</Company></PropertyGroup></Project>"
		});

		var result = await GetRule("META-03").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task META03_ShouldFail_WhenAuthorsOrCompanyMissing()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["Directory.Build.props"] = "<Project><PropertyGroup></PropertyGroup></Project>"
		});

		var result = await GetRule("META-03").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── META-04 ───────────────────────────────────────

	[Fact]
	public async Task META04_ShouldPass_WhenPackageProjectUrlSet()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["test-repo/test-repo.csproj"] = "<Project><PropertyGroup><PackageProjectUrl>https://github.com/org/repo</PackageProjectUrl></PropertyGroup></Project>"
		});

		var result = await GetRule("META-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task META04_ShouldFail_WhenPackageProjectUrlMissing()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["test-repo/test-repo.csproj"] = "<Project><PropertyGroup><GeneratePackageOnBuild>true</GeneratePackageOnBuild><PackageIcon>Logo.png</PackageIcon></PropertyGroup></Project>"
		});

		var result = await GetRule("META-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	[Fact]
	public async Task META04_ShouldPass_WhenNonPackableProjectMissingMetadata()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["test-repo/test-repo.csproj"] = "<Project><PropertyGroup><PackageProjectUrl>https://github.com/org/repo</PackageProjectUrl></PropertyGroup></Project>",
			["ExampleApp/ExampleApp.csproj"] = "<Project><PropertyGroup><OutputType>Exe</OutputType><IsPackable>false</IsPackable></PropertyGroup></Project>"
		});

		var result = await GetRule("META-04").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	// ── META-05 ───────────────────────────────────────

	[Fact]
	public async Task META05_ShouldPass_WhenPackageIconSet()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["test-repo/test-repo.csproj"] = "<Project><PropertyGroup><PackageIcon>Logo.png</PackageIcon></PropertyGroup></Project>"
		});

		var result = await GetRule("META-05").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task META05_ShouldFail_WhenPackageIconMissing()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["test-repo/test-repo.csproj"] = "<Project><PropertyGroup><GeneratePackageOnBuild>true</GeneratePackageOnBuild><PackageProjectUrl>https://github.com/org/repo</PackageProjectUrl></PropertyGroup></Project>"
		});

		var result = await GetRule("META-05").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	[Fact]
	public async Task META05_ShouldPass_WhenNonPackableProjectMissingMetadata()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["test-repo/test-repo.csproj"] = "<Project><PropertyGroup><PackageIcon>Logo.png</PackageIcon></PropertyGroup></Project>",
			["ExampleApp/ExampleApp.csproj"] = "<Project><PropertyGroup><OutputType>Exe</OutputType><IsPackable>false</IsPackable></PropertyGroup></Project>"
		});

		var result = await GetRule("META-05").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task META01_ShouldPass_WhenNonPackableProjectMissingPackageId()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["test-repo/test-repo.csproj"] = "<Project><PropertyGroup><PackageId>test-repo</PackageId></PropertyGroup></Project>",
			["ExampleApp/ExampleApp.csproj"] = "<Project><PropertyGroup><OutputType>Exe</OutputType><IsPackable>false</IsPackable></PropertyGroup></Project>"
		});

		var result = await GetRule("META-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	// ── README-01 ───────────────────────────────────────────────────────

	[Fact]
	public async Task README01_ShouldPass_WhenReadmeIsComprehensive()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["README.md"] = new string('x', 250)
		});

		var result = await GetRule("README-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task README01_ShouldFail_WhenReadmeTooShort()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["README.md"] = "# Hello"
		});

		var result = await GetRule("README-01").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── README-02 ───────────────────────────────────────────────────────

	[Fact]
	public async Task README02_ShouldPass_WhenCodacyBadgePresent()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["README.md"] = "[![Codacy Badge](https://app.codacy.com/project/badge/Grade/896c2da514fe4bcfbf271f54cbec908b)](https://app.codacy.com)"
		});

		var result = await GetRule("README-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task README02_ShouldFail_WhenCodacyBadgeMissing()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["README.md"] = "# My Project\nSome readme text"
		});

		var result = await GetRule("README-02").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── README-03 ───────────────────────────────────────────────────────

	[Fact]
	public async Task README03_ShouldPass_WhenNuGetBadgePresent()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["README.md"] = "[![NuGet](https://img.shields.io/nuget/v/MyPackage)](https://www.nuget.org/packages/MyPackage)"
		});

		var result = await GetRule("README-03").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task README03_ShouldFail_WhenNuGetBadgeMissing()
	{
		var context = CreateContext(new Dictionary<string, string>
		{
			["README.md"] = "# My Project"
		});

		var result = await GetRule("README-03").EvaluateAsync(context, CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	// ── README-04 ───────────────────────────────────────────────────────
}
