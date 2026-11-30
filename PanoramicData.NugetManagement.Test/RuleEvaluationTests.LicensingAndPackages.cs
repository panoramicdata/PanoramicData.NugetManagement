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
		var result = await EvaluateFailingUpdateRule(
			cache => new NuGetBuildLevelUpdatesRule(cache, new NuGetFloorCatalog(null), TimeProvider.System),
			"1.2.4",
			60,
			AssessmentSeverity.Warning);
		result.Advisory.Should().NotBeNull();
		result.Advisory!.Data["remediation_type"].Should().Be("update_package_versions");
	}

	private static RepositoryContext ExampleUpdateContext()
		=> CreateContext(new Dictionary<string, string>
		{
			["Directory.Packages.props"] = "<Project><ItemGroup><PackageVersion Include=\"Example.Package\" Version=\"1.2.3\" /></ItemGroup></Project>"
		});

	private static async Task<RuleResult> EvaluateFailingUpdateRule(
		Func<NuGetVersionCache, IRule> createRule,
		string latestVersion,
		int daysOld,
		AssessmentSeverity expectedSeverity)
	{
		var rule = createRule(CacheWithUpdate(latestVersion, daysOld));
		var result = await rule.EvaluateAsync(ExampleUpdateContext(), CancellationToken.None).ConfigureAwait(true);
		result.Passed.Should().BeFalse();
		result.Severity.Should().Be(expectedSeverity);
		return result;
	}

	private static NuGetVersionCache CacheWithUpdate(string latestVersion, int daysOld)
	{
		var cache = new NuGetVersionCache(null);
		cache.Update("Example.Package", latestVersion, DateTimeOffset.UtcNow.AddDays(-daysOld), DateTimeOffset.UtcNow.AddDays(-daysOld));
		return cache;
	}

	// ── PKG-06 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task PKG06_ShouldFail_WhenMinorLevelUpdatesAvailable()
	{
		await EvaluateFailingUpdateRule(
			cache => new NuGetMinorLevelUpdatesRule(cache, new NuGetFloorCatalog(null), TimeProvider.System),
			"1.3.0",
			120,
			AssessmentSeverity.Error);
	}

	// ── PKG-07 ──────────────────────────────────────────────────────────

	[Fact]
	public async Task PKG07_ShouldFail_WhenMajorLevelUpdatesAvailable()
	{
		await EvaluateFailingUpdateRule(
			cache => new NuGetMajorLevelUpdatesRule(cache, new NuGetFloorCatalog(null), TimeProvider.System),
			"2.0.0",
			400,
			AssessmentSeverity.Critical);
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
}
