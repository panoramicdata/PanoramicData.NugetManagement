using System.Runtime.CompilerServices;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;
using YamlDotNet.RepresentationModel;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// The codacy-gate job and the editor that appends it to a repository's CI workflow.
/// </summary>
public class CodacyGateWorkflowTests
{
	private const string _workflow = "name: CI\non:\n  push:\n    branches: [main]\n  pull_request:\n    branches: [main]\njobs:\n  build:\n    runs-on: [pdl-public]\n    steps:\n    - run: dotnet build\n";

	private static YamlMappingNode Jobs(string workflow)
	{
		var stream = new YamlStream();
		stream.Load(new StringReader(workflow));
		var root = (YamlMappingNode)stream.Documents[0].RootNode;
		return (YamlMappingNode)root.Children[new YamlScalarNode("jobs")];
	}

	private static string Scalar(YamlMappingNode node, string key)
		=> ((YamlScalarNode)node.Children[new YamlScalarNode(key)]).Value!;

	[Fact]
	public void AddGate_ShouldAppendTheJobAndLeaveEveryExistingByteUntouched()
	{
		var edited = CodacyGateWorkflow.AddGate(_workflow);

		edited.Should().StartWith(_workflow.TrimEnd('\n') + "\n\n  codacy-gate:");
		edited.Should().EndWith("\n");
	}

	[Fact]
	public void AddGate_ShouldKeepCrlfLineEndings()
	{
		var edited = CodacyGateWorkflow.AddGate(_workflow.Replace("\n", "\r\n", StringComparison.Ordinal));

		edited.Should().NotBeNull();
		edited!.Replace("\r\n", string.Empty, StringComparison.Ordinal).Should().NotContain("\n", "every line ending must stay CRLF");
		edited.Should().Contain("\r\n  codacy-gate:\r\n");
	}

	[Theory]
	[InlineData("[pdl-public]")]
	[InlineData("ubuntu-latest")]
	[InlineData("[pdl-test-cluster]")]
	public void AddGate_ShouldRunOnTheRunnerTheWorkflowAlreadyUses(string runner)
	{
		var edited = CodacyGateWorkflow.AddGate(_workflow.Replace("[pdl-public]", runner, StringComparison.Ordinal));

		edited.Should().Contain($"    runs-on: {runner}\n    timeout-minutes: 30");
	}

	[Fact]
	public void AddGate_ShouldSkipAWindowsJobAndUseTheNextRunner()
	{
		var workflow = _workflow.Replace("[pdl-public]", "windows-latest", StringComparison.Ordinal)
			+ "  pack:\n    runs-on: ubuntu-latest\n    steps:\n    - run: dotnet pack\n";

		CodacyGateWorkflow.AddGate(workflow).Should().Contain("    runs-on: ubuntu-latest\n    timeout-minutes: 30");
	}

	[Fact]
	public void AddGate_ShouldPreferTheSelfHostedPoolWhenTheWorkflowMixesItWithHostedImages()
	{
		var workflow = _workflow.Replace("[pdl-public]", "ubuntu-latest", StringComparison.Ordinal)
			+ "  coverage:\n    runs-on: [pdl-public]\n    steps:\n    - run: dotnet test\n";

		CodacyGateWorkflow.AddGate(workflow).Should().Contain("    runs-on: [pdl-public]\n    timeout-minutes: 30");
	}
	[Fact]
	public void AddGate_ShouldProduceAJobThatRunsOnPullRequestsOnlyWithReadOnlyPermissions()
	{
		var gate = (YamlMappingNode)Jobs(CodacyGateWorkflow.AddGate(_workflow)!).Children[new YamlScalarNode("codacy-gate")];
		var permissions = (YamlMappingNode)gate.Children[new YamlScalarNode("permissions")];
		var step = (YamlMappingNode)((YamlSequenceNode)gate.Children[new YamlScalarNode("steps")]).Children.Single();

		Scalar(gate, "if").Should().Be("github.event_name == 'pull_request'");
		permissions.Children.Should().HaveCount(2);
		Scalar(permissions, "contents").Should().Be("read");
		Scalar(permissions, "checks").Should().Be("read");
		gate.Children.Should().NotContainKey(new YamlScalarNode("needs"));
		Scalar(step, "run").Should().Contain("sleep 30").And.Contain(CodacyGateWorkflow.CheckName)
			.And.Contain("check_name=Codacy%20Static%20Code%20Analysis").And.Contain("did not report");
	}

	[Fact]
	public void AddGate_ShouldNotUseAnySecretButTheBuiltInToken()
	{
		var edited = CodacyGateWorkflow.AddGate(_workflow)!;

		edited.Split("secrets.", StringSplitOptions.None).Skip(1)
			.Should().OnlyContain(rest => rest.StartsWith("GITHUB_TOKEN", StringComparison.Ordinal));
	}

	[Theory]
	[InlineData("already has the job")]
	[InlineData("windows only")]
	[InlineData("no pull request trigger")]
	[InlineData("pull_request_target only")]
	[InlineData("tab indented")]
	[InlineData("mixed line endings")]
	[InlineData("keeps trailing blanks")]
	[InlineData("jobs is not last")]
	[InlineData("runs-on is an expression")]
	[InlineData("no runs-on")]
	public void AddGate_ShouldDeclineWhatItCannotAppendToSafely(string shape)
	{
		var workflow = shape switch
		{
			"already has the job" => CodacyGateWorkflow.AddGate(_workflow)!,
			"windows only" => _workflow.Replace("[pdl-public]", "windows-latest", StringComparison.Ordinal),
			"no pull request trigger" => _workflow.Replace("  pull_request:\n    branches: [main]\n", string.Empty, StringComparison.Ordinal),
			"pull_request_target only" => _workflow.Replace("pull_request:", "pull_request_target:", StringComparison.Ordinal),
			"tab indented" => _workflow.Replace("    steps:", "\tsteps:", StringComparison.Ordinal),
			"mixed line endings" => _workflow.Replace("name: CI\n", "name: CI\r\n", StringComparison.Ordinal),
			"keeps trailing blanks" => _workflow.Replace("- run: dotnet build", "- run: |+\n      dotnet build", StringComparison.Ordinal),
			"jobs is not last" => _workflow + "env:\n  A: b\n",
			"runs-on is an expression" => _workflow.Replace("[pdl-public]", "${{ matrix.os }}", StringComparison.Ordinal),
			_ => _workflow.Replace("    runs-on: [pdl-public]\n", string.Empty, StringComparison.Ordinal)
		};

		CodacyGateWorkflow.AddGate(workflow).Should().BeNull(shape);
	}

	[Fact]
	public void TheStandardCiTemplate_ShouldCarryTheJobOnlyWhenAskedTo()
	{
		var with = Standards.GetTrustedPublishingCiWorkflowContent("someone", includeCodacyGate: true);
		var without = Standards.GetTrustedPublishingCiWorkflowContent("someone");

		without.Should().NotContain("codacy-gate");
		with.Should().StartWith(without);
		var jobs = Jobs(with);
		jobs.Children.Keys.OfType<YamlScalarNode>().Select(k => k.Value).Should().Equal("build", "publish", "codacy-gate");
		Scalar((YamlMappingNode)jobs.Children[new YamlScalarNode("codacy-gate")], "runs-on").Should().Be("ubuntu-latest");
		with.Should().Contain("needs: build\n", "the publish job must not wait for the gate");
	}

	[Fact]
	public void ThisRepositorysOwnCiWorkflow_ShouldDefineTheJobExactlyAsTheStandardWritesIt()
	{
		var ci = File.ReadAllText(Path.Combine(RepositoryRoot(), ".github", "workflows", "ci.yml")).Replace("\r\n", "\n", StringComparison.Ordinal);

		ci.Should().Contain(string.Join("\n", CodacyGateWorkflow.JobLines("[pdl-public]")));
		var jobs = Jobs(ci);
		Scalar((YamlMappingNode)jobs.Children[new YamlScalarNode("publish")], "needs").Should().Be("build");
	}

	private static string RepositoryRoot([CallerFilePath] string sourceFile = "")
		=> Path.GetFullPath(Path.Combine(Path.GetDirectoryName(sourceFile)!, ".."));
}
