using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// Tests for package metadata and README badge rules using a synthetic RepositoryContext.
/// </summary>
public partial class RuleEvaluationTests
{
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

}
