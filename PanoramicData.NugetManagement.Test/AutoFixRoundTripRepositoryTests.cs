using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Remediations;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// Round-trip tests for the workflow, documentation, tool-manifest and test-runner rules: assess a
/// repository on disk, apply the remediation the rule emitted, then re-assess and require a pass.
/// </summary>
[Collection(ActionVersionCatalogCollection.Name)]
public class AutoFixRoundTripRepositoryTests(ITestOutputHelper output) : AutoFixRoundTripFixture(output)
{
	private const string _codeQlPath = ".github/workflows/codeql.yml";

	private static string FlowStyleWorkflow(string version)
		=> $"jobs:\n  build:\n    steps:\n      - uses: actions/setup-dotnet@v6\n        with: {{ dotnet-version: '{version}' }}\n      - run: dotnet build\n";

	[Fact]
	public async Task CI06_RewritesAFlowStyleDotnetVersion()
	{
		// with: { dotnet-version: '10.0.x' } is one line, so it can be rewritten like any other scalar.
		var fixedWorkflow = await FixAsync("CI-06", FlowStyleWorkflow("10.0.x"));

		fixedWorkflow.Should().Contain($"{{ dotnet-version: '{Standards.LatestDotNetVersionSpecifier}' }}", "the braces and spacing are kept");
		fixedWorkflow.Should().NotContain("10.0.x");
	}

	[Fact]
	public async Task CI06_AlsoMovesACodeQlWorkflowThatBuildsTheSameProjects()
	{
		var latest = Standards.LatestDotNetVersionSpecifier;
		var context = WorkflowRepoFromDisk(new()
		{
			["Widget/Widget.csproj"] = Csproj(Standards.LatestTargetFramework),
			[CiPath] = FlowStyleWorkflow(latest),
			[_codeQlPath] = FlowStyleWorkflow("10.0.x")
		});

		var result = await Rule("CI-06").EvaluateAsync(context, TestContext.Current.CancellationToken);
		result.Passed.Should().BeFalse("CodeQL on an older SDK cannot build the latest framework");

		Apply(result);

		var codeQl = File.ReadAllText(Path.Combine(Root, _codeQlPath));
		codeQl.Should().Contain($"'{latest}'").And.NotContain("10.0.x");

		var reassessed = await Rule("CI-06").EvaluateAsync(
			WorkflowRepoFromDisk(new()
			{
				["Widget/Widget.csproj"] = Csproj(Standards.LatestTargetFramework),
				[CiPath] = File.ReadAllText(Path.Combine(Root, CiPath)),
				[_codeQlPath] = codeQl
			}),
			TestContext.Current.CancellationToken);
		reassessed.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task CI06_MovesAnSdkVersionHeldInAnEnvironmentVariable()
	{
		// env: DOTNET_VERSION: 6.0.x with dotnet-version: ${{ env.DOTNET_VERSION }}, so global.json's SDK was never installed.
		var latest = Standards.LatestDotNetVersionSpecifier;
		var codeQl = "env:\n  DOTNET_VERSION: 6.0.x\njobs:\n  analyze:\n    steps:\n      - uses: actions/setup-dotnet@v6\n        with:\n          dotnet-version: ${{ env.DOTNET_VERSION }}\n";
		var context = WorkflowRepoFromDisk(new()
		{
			["Widget/Widget.csproj"] = Csproj(Standards.LatestTargetFramework),
			[CiPath] = FlowStyleWorkflow(latest),
			[_codeQlPath] = codeQl
		});

		var result = await Rule("CI-06").EvaluateAsync(context, TestContext.Current.CancellationToken);
		result.Passed.Should().BeFalse();

		Apply(result);

		var after = File.ReadAllText(Path.Combine(Root, _codeQlPath)).Replace("\r\n", "\n", StringComparison.Ordinal);
		after.Should().Contain($"DOTNET_VERSION: {latest}").And.NotContain("6.0.x");
		after.Should().Contain("dotnet-version: ${{ env.DOTNET_VERSION }}", "the reference to the variable is not a version and stays");
	}

	[Fact]
	public async Task CI06_KeepsATrailingCommentWhenItMovesAnSdkVersion()
	{
		var latest = Standards.LatestDotNetVersionSpecifier;
		var publish = "env:\n  DOTNET_VERSION: '9.0.x'  # pinned\njobs:\n  publish:\n    steps:\n      - uses: actions/setup-dotnet@v6\n";
		var context = WorkflowRepoFromDisk(new()
		{
			["Widget/Widget.csproj"] = Csproj(Standards.LatestTargetFramework),
			[CiPath] = FlowStyleWorkflow(latest),
			[".github/workflows/publish-nuget.yml"] = publish
		});

		var result = await Rule("CI-06").EvaluateAsync(context, TestContext.Current.CancellationToken);
		Apply(result);

		File.ReadAllText(Path.Combine(Root, ".github/workflows/publish-nuget.yml")).Should().Contain($"DOTNET_VERSION: '{latest}'  # pinned");
	}

	[Fact]
	public async Task CI06_LeavesAnOlderSdkInAnotherWorkflowWhenAProjectStillTargetsIt()
	{
		var context = WorkflowRepoFromDisk(new()
		{
			["Widget/Widget.csproj"] = Csproj($"net10.0;{Standards.LatestTargetFramework}"),
			[CiPath] = FlowStyleWorkflow(Standards.LatestDotNetVersionSpecifier),
			[_codeQlPath] = FlowStyleWorkflow("10.0.x")
		});

		var result = await Rule("CI-06").EvaluateAsync(context, TestContext.Current.CancellationToken);

		result.Passed.Should().BeTrue("a multi-targeted repository may build the older framework in CodeQL on purpose");
	}

	[Fact]
	public async Task DOC01_DocumentsOnlyTheNonTestProjectsNotTheWholeRepository()
	{
		// Directory.Build.props reaches test projects too, whose undocumented members then fail the build
		// under TreatWarningsAsErrors (CS1591), so the fix must name the projects instead.
		var files = new Dictionary<string, string>
		{
			["Directory.Build.props"] = "<Project>\r\n\t<PropertyGroup>\r\n\t\t<TreatWarningsAsErrors>true</TreatWarningsAsErrors>\r\n\t</PropertyGroup>\r\n</Project>\r\n",
			["Widget/Widget.csproj"] = "<Project Sdk=\"Microsoft.NET.Sdk\">\r\n\t<PropertyGroup>\r\n\t\t<TargetFramework>net11.0</TargetFramework>\r\n\t</PropertyGroup>\r\n</Project>\r\n",
			["Widget.Test/Widget.Test.csproj"] = "<Project Sdk=\"Microsoft.NET.Sdk\">\r\n\t<PropertyGroup>\r\n\t\t<TargetFramework>net11.0</TargetFramework>\r\n\t</PropertyGroup>\r\n\t<ItemGroup>\r\n\t\t<PackageReference Include=\"xunit.v3\" />\r\n\t</ItemGroup>\r\n</Project>\r\n"
		};

		foreach (var (path, content) in files)
		{
			WriteFile(path, content);
		}

		RepositoryContext FromDisk() => new()
		{
			FullName = "panoramicdata/Sample",
			Name = "Sample",
			DefaultBranch = "main",
			CurrentBranch = "main",
			Options = new RepoOptions(),
			FilePaths = [.. files.Keys],
			FileContents = files.Keys.ToDictionary(path => path, path => File.ReadAllText(Path.Combine(Root, path)))
		};

		var result = await Rule("DOC-01").EvaluateAsync(FromDisk(), TestContext.Current.CancellationToken);
		result.Passed.Should().BeFalse();

		Apply(result);

		var after = FromDisk().FileContents!;
		after["Widget/Widget.csproj"].Should().Contain("GenerateDocumentationFile");
		after["Widget.Test/Widget.Test.csproj"].Should().NotContain("GenerateDocumentationFile", "tests are not documented");
		after["Directory.Build.props"].Should().NotContain("GenerateDocumentationFile", "that file reaches the test projects");

		var reassessed = await Rule("DOC-01").EvaluateAsync(FromDisk(), TestContext.Current.CancellationToken);
		reassessed.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task CI06_IsAiOnlyWhenDotnetVersionIsAList()
	{
		// A multi-version block is there for a reason this rule cannot see, so rewriting one line of
		// it would be a guess. The AI gets to read why the other entries exist.
		var workflow = "jobs:\n  build:\n    steps:\n      - uses: actions/setup-dotnet@v6\n"
			+ "        with:\n          dotnet-version: |\n            8.0.x\n            9.0.x\n";

		var result = await Rule("CI-06").EvaluateAsync(Context(workflow), TestContext.Current.CancellationToken);

		result.Passed.Should().BeFalse();
		new RemediationRegistry().CanRemediate(result).Should().BeFalse();
	}

	[Fact]
	public async Task CI12_BumpsEverySubActionInEveryWorkflow()
	{
		const string codeQlPath = ".github/workflows/codeql.yml";
		const string workflow = """
			jobs:
			  analyze:
			    steps:
			      - uses: github/codeql-action/init@v2
			      - uses: github/codeql-action/analyze@v2
			""";

		var seedFile = Path.Combine(Root, "seed-action-versions.json");
		Directory.CreateDirectory(Root);
		await File.WriteAllTextAsync(
			seedFile,
			"""{"github/codeql-action":"v4"}""",
			TestContext.Current.CancellationToken);

		var previous = ActionVersionCatalog.Default;
		ActionVersionCatalog.Default = new ActionVersionCatalog(seedFile);

		try
		{
			WriteFile(codeQlPath, workflow);
			var context = WorkflowContext(codeQlPath, workflow);

			var result = await Rule("CI-12").EvaluateAsync(context, TestContext.Current.CancellationToken);
			result.Passed.Should().BeFalse("the fixture pins v2 while the organization is on v4");

			Apply(result);

			var fixedWorkflow = await File.ReadAllTextAsync(
				Path.Combine(Root, codeQlPath),
				TestContext.Current.CancellationToken);

			Output.WriteLine(fixedWorkflow);

			fixedWorkflow.Should().Contain("github/codeql-action/init@v4")
				.And.Contain("github/codeql-action/analyze@v4")
				.And.NotContain("@v2", "every usage moves, not just the first");

			var reassessed = await Rule("CI-12")
				.EvaluateAsync(WorkflowContext(codeQlPath, fixedWorkflow), TestContext.Current.CancellationToken);

			reassessed.Passed.Should().BeTrue("the remediation is supposed to satisfy the rule it came from");
		}
		finally
		{
			ActionVersionCatalog.Default = previous;
		}
	}

	[Fact]
	public async Task VER04_DeletesAToolManifestThatOnlyEverPinnedNbgv()
	{
		const string manifestPath = ".config/dotnet-tools.json";
		const string manifest = """{"version":1,"isRoot":true,"tools":{"nbgv":{"version":"3.9.50","commands":["nbgv"]}}}""";

		WriteFile(manifestPath, manifest);

		var result = await Rule("VER-04")
			.EvaluateAsync(WorkflowContext(manifestPath, manifest), TestContext.Current.CancellationToken);
		result.Passed.Should().BeFalse("the fixture pins a tool nothing invokes");

		Apply(result);

		File.Exists(Path.Combine(Root, ".config", "dotnet-tools.json"))
			.Should().BeFalse("the remediation is a deletion, so the file has to be gone");

		var reassessed = await Rule("VER-04").EvaluateAsync(
			new RepositoryContext
			{
				FullName = "panoramicdata/Sample",
				Name = "Sample",
				DefaultBranch = "main",
				CurrentBranch = "main",
				Options = new RepoOptions(),
				FilePaths = [],
				FileContents = []
			},
			TestContext.Current.CancellationToken);

		reassessed.Passed.Should().BeTrue("the remediation is supposed to satisfy the rule it came from");
	}

	private static RepositoryContext WorkflowContext(string path, string content) => new()
	{
		FullName = "panoramicdata/Sample",
		Name = "Sample",
		DefaultBranch = "main",
		CurrentBranch = "main",
		Options = new RepoOptions(),
		FilePaths = [path],
		FileContents = new() { [path] = content }
	};

	[Fact]
	public async Task TST05_CreatesAMissingRunnerConfigForEveryTestProject()
	{
		var context = TestProjectContext(runnerConfigs: []);
		var result = await Rule("TST-05").EvaluateAsync(context, TestContext.Current.CancellationToken);

		Apply(result);

		foreach (var project in new[] { "Acme.Widget.Test", "Acme.Widget.Integration.Tests" })
		{
			var written = await File.ReadAllTextAsync(
				Path.Combine(Root, project, "xunit.runner.json"),
				TestContext.Current.CancellationToken);

			written.Should().Contain("\"failSkips\": true", $"{project} had no config at all");
		}
	}

	[Fact]
	public async Task TST05_AddsFailSkipsToAnExistingConfigWithoutDiscardingIt()
	{
		var context = TestProjectContext(runnerConfigs: new()
		{
			["Acme.Widget.Test/xunit.runner.json"] = """{"parallelizeTestCollections": false}""",
			["Acme.Widget.Integration.Tests/xunit.runner.json"] = """{"failSkips": true}"""
		});

		var result = await Rule("TST-05").EvaluateAsync(context, TestContext.Current.CancellationToken);

		Apply(result);

		var written = await File.ReadAllTextAsync(
			Path.Combine(Root, "Acme.Widget.Test", "xunit.runner.json"),
			TestContext.Current.CancellationToken);

		written.Should().Contain("\"failSkips\": true");
		written.Should().Contain("parallelizeTestCollections", "the rest of the config is not this rule's to discard");
	}

	[Fact]
	public async Task TST05_AcceptsAnIntegrationProjectThatDeliberatelyTurnedFailSkipsOff()
	{
		var context = TestProjectContext(runnerConfigs: new()
		{
			["Acme.Widget.Test/xunit.runner.json"] = """{"failSkips": true}""",
			["Acme.Widget.Integration.Tests/xunit.runner.json"] = """{"failSkips": false}"""
		});

		var result = await Rule("TST-05").EvaluateAsync(context, TestContext.Current.CancellationToken);

		result.Passed.Should().BeTrue("the advisory permits an explicit false in an integration project");
	}

	[Fact]
	public async Task TST05_IsAiOnlyWhenAProjectHasDeliberatelyTurnedFailSkipsOff()
	{
		var context = TestProjectContext(runnerConfigs: new()
		{
			["Acme.Widget.Test/xunit.runner.json"] = """{"failSkips": false}""",
			["Acme.Widget.Integration.Tests/xunit.runner.json"] = """{"failSkips": true}"""
		});

		var result = await Rule("TST-05").EvaluateAsync(context, TestContext.Current.CancellationToken);

		result.Passed.Should().BeFalse();
		new RemediationRegistry().CanRemediate(result).Should()
			.BeFalse("an explicit false is somebody's decision, not an omission to fill in");
	}

	/// <summary>
	/// A repository still on xunit v2 that took the TST-04 remediation: the Microsoft.Testing.Platform
	/// collector replaced coverlet, so no test can be discovered any more. Reproduces
	/// panoramicdata/winforms-datavisualization, and the state panoramicdata/LogicMonitor.Datamart was
	/// in between ae96519 and 8f12693.
	/// </summary>
	[Fact]
	public async Task TST04_TakesTheMtpCollectorBackOutOfAVsTestRepository()
	{
		const string testProjectPath = "Acme.Widget.Test/Acme.Widget.Test.csproj";
		var files = new Dictionary<string, string>
		{
			["Directory.Packages.props"] =
				"<Project><PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup><ItemGroup>"
				+ "<PackageVersion Include=\"xunit\" Version=\"2.9.3\" />"
				+ "<PackageVersion Include=\"Microsoft.Testing.Extensions.CodeCoverage\" Version=\"18.11.2\" />"
				+ "</ItemGroup></Project>",
			[testProjectPath] =
				"<Project><ItemGroup>"
				+ "<PackageReference Include=\"xunit\" />"
				+ "<PackageReference Include=\"Microsoft.Testing.Extensions.CodeCoverage\" PrivateAssets=\"all\" />"
				+ "</ItemGroup></Project>"
		};

		var result = await Rule("TST-04")
			.EvaluateAsync(FilesContext(files), TestContext.Current.CancellationToken);

		result.Passed.Should().BeFalse("the fixture is meant to violate the rule");
		Apply(result);

		var fixedProps = await ReadFixedAsync("Directory.Packages.props");
		var fixedProject = await ReadFixedAsync(testProjectPath);

		fixedProps.Should().NotContain(
			"Microsoft.Testing.Extensions.CodeCoverage",
			"the pin is the last thing putting Microsoft.Testing.Platform in the graph once the reference is gone");
		fixedProject.Should().NotContain("Microsoft.Testing.Extensions.CodeCoverage");
		fixedProject.Should().Contain("coverlet.collector", "coverlet is the collector that works under VSTest");

		var reassessed = await Rule("TST-04").EvaluateAsync(
			FilesContext(
				new Dictionary<string, string>
				{
					["Directory.Packages.props"] = fixedProps,
					[testProjectPath] = fixedProject
				},
				write: false),
			TestContext.Current.CancellationToken);

		reassessed.Passed.Should().BeTrue("the remediation is supposed to satisfy the rule it came from");
		reassessed.IsApplicable.Should().BeFalse("the repository is still on VSTest, so the rule has nothing left to ask for");
	}
}
