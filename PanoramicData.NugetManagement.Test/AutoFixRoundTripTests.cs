using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Remediations;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// Round-trip tests for the rules that used to be AI-only despite the fix being mechanical: assess a
/// repository on disk, apply the remediation the rule emitted, then re-assess and require a pass.
/// Asserting only that a payload exists would not catch a payload that edits nothing, which is what
/// TST-05 shipped — an <c>add_file</c> type no remediation knew how to apply.
/// </summary>
[Collection(ActionVersionCatalogCollection.Name)]
public class AutoFixRoundTripTests(ITestOutputHelper output) : AutoFixRoundTripFixture(output)
{
	[Fact]
	public async Task CI04_FixesACheckoutStepThatHasNoWithBlock()
	{
		var workflow = """
			jobs:
			  build:
			    steps:
			      - uses: actions/checkout@v7
			      - uses: actions/setup-dotnet@v6
			""";

		var fixedWorkflow = await FixAsync("CI-04", workflow);

		fixedWorkflow.Should().Contain("      - uses: actions/checkout@v7\n        with:\n          fetch-depth: 0\n");
		fixedWorkflow.Should().Contain("- uses: actions/setup-dotnet@v6", "the next step must survive intact");
	}

	[Fact]
	public async Task CI04_AddsFetchDepthToACheckoutStepThatAlreadyHasOtherInputs()
	{
		var workflow = """
			jobs:
			  build:
			    steps:
			      - name: Checkout
			        uses: actions/checkout@v7
			        with:
			          submodules: true
			""";

		var fixedWorkflow = await FixAsync("CI-04", workflow);

		fixedWorkflow.Should().Contain("          fetch-depth: 0");
		fixedWorkflow.Should().Contain("          submodules: true", "the existing input must not be replaced");
	}

	[Fact]
	public async Task CI04_ReplacesAShallowFetchDepthRatherThanAddingASecondOne()
	{
		var workflow = """
			jobs:
			  build:
			    steps:
			      - uses: actions/checkout@v7
			        with:
			          fetch-depth: 1
			""";

		var fixedWorkflow = await FixAsync("CI-04", workflow);

		fixedWorkflow.Should().Contain("fetch-depth: 0");
		fixedWorkflow.Should().NotContain("fetch-depth: 1");
	}

	[Fact]
	public async Task CI04_IsAiOnlyWhenThereIsNoCheckoutStepToChange()
	{
		var context = Context("jobs:\n  build:\n    steps:\n      - run: dotnet build\n");
		var result = await Rule("CI-04").EvaluateAsync(context, TestContext.Current.CancellationToken);

		result.Passed.Should().BeFalse();
		new RemediationRegistry().CanRemediate(result).Should()
			.BeFalse("where the checkout step belongs in the job is a judgement, not a rewrite");
	}

	[Fact]
	public async Task CI05_BumpsAnOutdatedCheckoutVersion()
	{
		var workflow = """
			jobs:
			  build:
			    steps:
			      - uses: actions/checkout@v4
			        with:
			          fetch-depth: 0
			""";

		var fixedWorkflow = await FixAsync("CI-05", workflow);

		fixedWorkflow.Should().NotContain("actions/checkout@v4");
	}

	[Fact]
	public async Task CI05_IsAiOnlyWhenTheWorkflowHasNoCheckoutStep()
	{
		var context = Context("jobs:\n  build:\n    steps:\n      - run: dotnet build\n");
		var result = await Rule("CI-05").EvaluateAsync(context, TestContext.Current.CancellationToken);

		result.Passed.Should().BeFalse();
		new RemediationRegistry().CanRemediate(result).Should().BeFalse("there is no version to bump");
	}

	[Fact]
	public async Task CI06_BumpsBothTheActionVersionAndTheSdkVersion()
	{
		var workflow = """
			jobs:
			  build:
			    steps:
			      - uses: actions/setup-dotnet@v3
			        with:
			          dotnet-version: 8.0.x
			""";

		var fixedWorkflow = await FixAsync("CI-06", workflow);

		fixedWorkflow.Should().NotContain("actions/setup-dotnet@v3");
		fixedWorkflow.Should().NotContain("8.0.x");
		fixedWorkflow.Should().Contain(Standards.LatestDotNetVersionSpecifier);
	}

	[Theory]
	[InlineData("\n", "v6", "10.0.x")]
	[InlineData("\r\n", "v6", "10.0.x")]
	[InlineData("\r\n", "v6", "'10.0.x'")]
	[InlineData("\n", "v5", "10.0.x")]
	public async Task CI06_MovesEveryDotnetVersionWhateverTheLineEndings(string eol, string action, string version)
	{
		var workflow = string.Join(eol,
		new[]
		{
			"jobs:",
			"  build:",
			"    steps:",
			$"    - uses: actions/setup-dotnet@{action}",
			"      with:",
			$"        dotnet-version: {version}",
			"  publish:",
			"    steps:",
			$"    - uses: actions/setup-dotnet@{action}",
			"      with:",
			$"        dotnet-version: {version}",
			string.Empty
		});

		var fixedWorkflow = await FixAsync("CI-06", workflow);

		fixedWorkflow.Should().NotContain("10.0.x");
		fixedWorkflow.Should().Contain(Standards.LatestDotNetVersionSpecifier);
	}

	[Fact]
	public async Task DotNetUpgrade_MovesAProjectGlobalJsonAndCiInOneFix_WhateverTheLineEndings()
	{
		const string csprojPath = "Src/Widget/Widget.csproj";
		var csproj = "<Project Sdk=\"Microsoft.NET.Sdk\">\r\n\t<PropertyGroup>\r\n\t\t<TargetFramework>net10.0</TargetFramework>\r\n\t</PropertyGroup>\r\n\t<ItemGroup>\r\n\t\t<PackageReference Include=\"Microsoft.Extensions.Logging.Abstractions\" Version=\"11.0.0\" />\r\n\t\t<PackageReference Include=\"Refit\" Version=\"16.4.0\" />\r\n\t</ItemGroup>\r\n</Project>\r\n";
		var globalJson = "{\r\n\t\"sdk\": {\r\n\t\t\"version\": \"10.0.100\",\r\n\t\t\"rollForward\": \"latestMinor\"\r\n\t}\r\n}\r\n";
		var workflow = "jobs:\r\n  build:\r\n    steps:\r\n    - uses: actions/setup-dotnet@v6\r\n      with:\r\n        dotnet-version: 10.0.x\r\n";

		var files = new Dictionary<string, string>
		{
			[csprojPath] = csproj,
			["global.json"] = globalJson,
			[CiPath] = workflow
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

		// PKG-15 only fails once the retarget has landed, so the upgrade is passes of assess-then-apply over the
		// uncommitted working tree, the way DashboardService.ApplyRemediationsAsync follows on.
		var rules = new[] { "TFM-01", "VER-03", "CI-06", "PKG-15" };
		var passes = await ApplyUntilSettledAsync(rules, FromDisk);

		passes.Should().BeLessThan(3, "the upgrade must settle, not keep finding work");

		var fixedContext = FromDisk();
		foreach (var ruleId in rules)
		{
			var result = await Rule(ruleId).EvaluateAsync(fixedContext, TestContext.Current.CancellationToken);
			result.Passed.Should().BeTrue($"{ruleId} should pass once the upgrade fix has run: {result.Message}");
		}

		fixedContext.FileContents![csprojPath].Should().NotContain("Logging.Abstractions").And.Contain("Refit");
	}

	[Fact]
	public async Task TFM01_MovesATargetFrameworksListInsteadOfAddingAnIgnoredSingularProperty()
	{
		// MSBuild ignores a singular TargetFramework beside TargetFrameworks, so adding one left these projects
		// on the old framework with a restore that had no target for the new one (NETSDK1005).
		var previous = "net" + (int.Parse(Standards.LatestTargetFramework[3..Standards.LatestTargetFramework.IndexOf('.', StringComparison.Ordinal)], System.Globalization.CultureInfo.InvariantCulture) - 1) + ".0";
		string Project(string body) => $"<Project Sdk=\"Microsoft.NET.Sdk\">\r\n\t<PropertyGroup>\r\n{body}\t</PropertyGroup>\r\n</Project>\r\n";

		var files = new Dictionary<string, string>
		{
			["Single/Single.csproj"] = Project($"\t\t<TargetFrameworks>{previous}</TargetFrameworks>\r\n"),
			["Duplicated/Duplicated.csproj"] = Project($"\t\t<TargetFrameworks>{previous};{previous}</TargetFrameworks>\r\n"),
			["Mixed/Mixed.csproj"] = Project($"\t\t<TargetFrameworks>netstandard2.0;{previous}</TargetFrameworks>\r\n"),
			["Both/Both.csproj"] = Project($"\t\t<TargetFrameworks>{previous}</TargetFrameworks>\r\n\t\t<TargetFramework>{previous}</TargetFramework>\r\n"),
			["Plain/Plain.csproj"] = Project($"\t\t<TargetFramework>{previous}</TargetFramework>\r\n")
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

		var result = await Rule("TFM-01").EvaluateAsync(FromDisk(), TestContext.Current.CancellationToken);
		result.Passed.Should().BeFalse();

		Apply(result);

		var after = FromDisk().FileContents!;
		var latest = Standards.LatestTargetFramework;
		after["Single/Single.csproj"].Should().Contain($"<TargetFrameworks>{latest}</TargetFrameworks>").And.NotContain("<TargetFramework>");
		after["Duplicated/Duplicated.csproj"].Should().Contain($"<TargetFrameworks>{latest}</TargetFrameworks>");
		after["Mixed/Mixed.csproj"].Should().Contain($"<TargetFrameworks>netstandard2.0;{latest}</TargetFrameworks>");
		after["Both/Both.csproj"].Should().Contain($"<TargetFrameworks>{latest}</TargetFrameworks>").And.Contain($"<TargetFramework>{latest}</TargetFramework>");
		after["Plain/Plain.csproj"].Should().Contain($"<TargetFramework>{latest}</TargetFramework>");

		var reassessed = await Rule("TFM-01").EvaluateAsync(FromDisk(), TestContext.Current.CancellationToken);
		reassessed.Passed.Should().BeTrue(reassessed.Message);
	}

	/// <summary>
	/// Assesses and applies the given rules over the working copy until a pass changes nothing, or three
	/// passes have run. Returns how many passes ran.
	/// </summary>
	private async Task<int> ApplyUntilSettledAsync(string[] rules, Func<RepositoryContext> fromDisk)
	{
		var registry = new RemediationRegistry();
		var passes = 0;
		for (; passes < 3; passes++)
		{
			var context = fromDisk();
			var appliedThisPass = 0;
			foreach (var ruleId in rules)
			{
				var result = await Rule(ruleId).EvaluateAsync(context, TestContext.Current.CancellationToken).ConfigureAwait(false);
				if (result.Passed)
				{
					continue;
				}

				registry.CanRemediate(result).Should().BeTrue($"{ruleId} must be fixable without the AI");
				var applied = new List<string>();
				registry.Get(ruleId)!.Apply(Root, result, applied, Output.WriteLine);
				applied.Should().NotBeEmpty($"{ruleId} must change something");
				appliedThisPass += applied.Count;
			}

			if (appliedThisPass == 0)
			{
				break;
			}
		}

		return passes;
	}

	private const string _coverageStep =
		"    - run: ./Widget.Test/bin/Debug/{0}/Widget.Test --coverage --coverage-output coverage.cobertura.xml\r\n"
		+ "    # reports to bin/Debug/{0}/TestResults/coverage.cobertura.xml\r\n";

	[Fact]
	public async Task CI17_MovesAStaleFrameworkInAWorkflowPathToTheLatest_AndLeavesTheRestAlone()
	{
		// The coverage step ran bin/Debug/net10.0/... after the project moved to the new framework, so the
		// test host was not found (exit 127) and the release run failed.
		var latest = Standards.LatestTargetFramework;
		var stale = "net" + (int.Parse(latest[3..latest.IndexOf('.', StringComparison.Ordinal)], System.Globalization.CultureInfo.InvariantCulture) - 1) + ".0";
		var workflow = "jobs:\r\n  build:\r\n    steps:\r\n    - uses: actions/checkout@v7\r\n" + string.Format(System.Globalization.CultureInfo.InvariantCulture, _coverageStep, stale);
		var context = WorkflowRepoFromDisk(new()
		{
			["Widget/Widget.csproj"] = Csproj(latest),
			[CiPath] = workflow
		});

		var result = await Rule("CI-17").EvaluateAsync(context, TestContext.Current.CancellationToken);
		result.Passed.Should().BeFalse();

		Apply(result);

		var after = File.ReadAllText(Path.Combine(Root, CiPath));
		after.Should().NotContain(stale).And.Contain($"bin/Debug/{latest}/Widget.Test").And.Contain($"bin/Debug/{latest}/TestResults");
		after.Should().Contain("actions/checkout@v7", "only the framework folder changes");

		var reassessed = await Rule("CI-17").EvaluateAsync(
			WorkflowRepoFromDisk(new() { ["Widget/Widget.csproj"] = Csproj(latest), [CiPath] = after }),
			TestContext.Current.CancellationToken);
		reassessed.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task CI17_PassesWhileTheRepositoryIsStillOnTheOlderFramework()
	{
		var context = WorkflowRepoFromDisk(new()
		{
			["Widget/Widget.csproj"] = Csproj("net10.0"),
			[CiPath] = "jobs:\r\n  build:\r\n    steps:\r\n" + string.Format(System.Globalization.CultureInfo.InvariantCulture, _coverageStep, "net10.0")
		});

		var result = await Rule("CI-17").EvaluateAsync(context, TestContext.Current.CancellationToken);

		result.Passed.Should().BeTrue("the paths match what the projects target, and TFM-01 moves both");
	}

	[Fact]
	public async Task CI17_LeavesAPathAloneWhenTheRepositoryStillTargetsThatFramework()
	{
		var context = WorkflowRepoFromDisk(new()
		{
			["Widget/Widget.csproj"] = Csproj($"net10.0;{Standards.LatestTargetFramework}"),
			[CiPath] = "jobs:\r\n  build:\r\n    steps:\r\n" + string.Format(System.Globalization.CultureInfo.InvariantCulture, _coverageStep, "net10.0")
		});

		var result = await Rule("CI-17").EvaluateAsync(context, TestContext.Current.CancellationToken);

		result.Passed.Should().BeTrue("a multi-targeted repository may deliberately run its tests on the older framework");
	}
}
