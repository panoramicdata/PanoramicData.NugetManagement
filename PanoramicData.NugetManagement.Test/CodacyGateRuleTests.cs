using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Remediations;
using PanoramicData.NugetManagement.Web.Remediations.CiWorkflow;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// CI-19: a repository that uses Codacy has a job that fails a pull request Codacy has not passed.
/// </summary>
public sealed class CodacyGateRuleTests : IDisposable
{
	private const string _ciPath = ".github/workflows/ci.yml";

	private const string _ci = "name: CI\non:\n  pull_request:\n    branches: [main]\njobs:\n  build:\n    runs-on: [pdl-public]\n    steps:\n    - run: dotnet build\n  coverage:\n    runs-on: [pdl-public]\n    steps:\n    - uses: codacy/codacy-coverage-reporter-action@v1\n      with:\n        project-token: ${{ secrets.CODACY_PROJECT_TOKEN }}\n";

	private readonly string _root = Directory.CreateTempSubdirectory("codacygate").FullName;

	public void Dispose()
	{
		Directory.Delete(_root, recursive: true);
		GC.SuppressFinalize(this);
	}

	private static RepositoryContext ContextWith(Dictionary<string, string> files)
		=> new()
		{
			FullName = "test-org/Acme.Widget",
			Name = "Acme.Widget",
			DefaultBranch = "main",
			CurrentBranch = "main",
			Options = new RepoOptions(),
			FilePaths = [.. files.Keys],
			FileContents = files
		};

	private static Task<RuleResult> EvaluateAsync(Dictionary<string, string> files)
		=> new CodacyGateRule().EvaluateAsync(ContextWith(files), CancellationToken.None);

	private string WriteCi(string text)
	{
		var path = Path.Combine(_root, _ciPath);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, text);
		return path;
	}

	[Fact]
	public async Task ShouldBeNotApplicable_WhenTheRepositoryDoesNotUseCodacy()
	{
		var result = await EvaluateAsync(new() { [_ciPath] = _ci.Replace("CODACY_PROJECT_TOKEN", "OTHER_TOKEN", StringComparison.Ordinal) });

		result.IsApplicable.Should().BeFalse();
		result.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task ShouldBeNotApplicable_WhenThereIsNoWorkflowAtAll()
		=> (await EvaluateAsync([])).IsApplicable.Should().BeFalse();

	[Fact]
	public async Task ShouldFailWithAFix_WhenCodacyIsUsedAndNoWorkflowDefinesTheJob()
	{
		var result = await EvaluateAsync(new() { [_ciPath] = _ci });

		result.Passed.Should().BeFalse();
		result.RuleId.Should().Be("CI-19");
		result.Severity.Should().Be(AssessmentSeverity.Warning);
		result.Advisory!.Data["workflow_file"].Should().Be(_ciPath);
	}

	[Fact]
	public async Task ShouldFailWithoutAFix_WhenTheWorkflowCannotBeAppendedTo()
	{
		var result = await EvaluateAsync(new() { [_ciPath] = _ci.Replace("pull_request:", "workflow_dispatch:", StringComparison.Ordinal) });

		result.Passed.Should().BeFalse();
		result.Advisory!.Data.Should().NotContainKey("workflow_file");
		new RemediationRegistry().CanRemediate(result).Should().BeFalse();
	}

	[Fact]
	public async Task ShouldBeApplicable_ForCodacyConfigurationAloneWithoutTheToken()
	{
		var result = await EvaluateAsync(new() { [_ciPath] = _ci.Replace("CODACY_PROJECT_TOKEN", "OTHER", StringComparison.Ordinal), [".codacy.yml"] = "---\n" });

		result.IsApplicable.Should().BeTrue();
		result.Passed.Should().BeFalse();
	}

	[Fact]
	public async Task ShouldPass_WhenAnyWorkflowDefinesTheJob()
	{
		var result = await EvaluateAsync(new() { [_ciPath] = CodacyGateWorkflow.AddGate(_ci)! });

		result.Passed.Should().BeTrue();
		result.IsApplicable.Should().BeTrue();
	}

	[Fact]
	public void ShouldBeRegisteredForCi19()
		=> new RemediationRegistry().Get("CI-19").Should().BeOfType<CodacyGateRemediation>();

	[Fact]
	public async Task Fix_ShouldAppendTheJob_AndLeaveARepositoryThatPasses()
	{
		var failing = await EvaluateAsync(new() { [_ciPath] = _ci });
		var path = WriteCi(_ci);
		var applied = new List<string>();

		new CodacyGateRemediation().Apply(_root, failing, applied, null);

		applied.Should().Equal(_ciPath);
		var fixedText = File.ReadAllText(path);
		fixedText.Should().StartWith(_ci.TrimEnd('\n'));
		(await EvaluateAsync(new() { [_ciPath] = fixedText })).Passed.Should().BeTrue();
	}

	[Fact]
	public async Task Fix_ShouldKeepTheByteOrderMarkAndCrlf()
	{
		var failing = await EvaluateAsync(new() { [_ciPath] = _ci });
		var path = Path.Combine(_root, _ciPath);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, _ci.Replace("\n", "\r\n", StringComparison.Ordinal), new System.Text.UTF8Encoding(true));

		new CodacyGateRemediation().Apply(_root, failing, [], null);

		var bytes = File.ReadAllBytes(path);
		bytes.Take(3).Should().Equal(0xEF, 0xBB, 0xBF);
		bytes.Skip(3).Take(3).Should().Equal((byte)'n', (byte)'a', (byte)'m');
		System.Text.Encoding.UTF8.GetString(bytes).Replace("\r\n", string.Empty, StringComparison.Ordinal).Should().NotContain("\n");
	}

	[Fact]
	public async Task Fix_ShouldRevalidateAndLeaveAFileThatChangedSinceTheAssessment()
	{
		var failing = await EvaluateAsync(new() { [_ciPath] = _ci });
		var changed = _ci.Replace("pull_request:", "workflow_dispatch:", StringComparison.Ordinal);
		var path = WriteCi(changed);
		var applied = new List<string>();

		new CodacyGateRemediation().Apply(_root, failing, applied, null);

		applied.Should().BeEmpty();
		File.ReadAllText(path).Should().Be(changed);
	}

	[Fact]
	public async Task Fix_ShouldNotLeaveTheCloneThroughAnAdvisoryPath()
	{
		var failing = await EvaluateAsync(new() { [_ciPath] = _ci });
		failing.Advisory!.Data["workflow_file"] = "../outside.yml";
		var outside = Path.Combine(Path.GetDirectoryName(_root)!, "outside.yml");
		File.WriteAllText(outside, _ci);
		try
		{
			new CodacyGateRemediation().Apply(_root, failing, [], null);

			File.ReadAllText(outside).Should().Be(_ci);
		}
		finally
		{
			File.Delete(outside);
		}
	}

	[Fact]
	public async Task TheMerakiTemplate_ShouldCarryTheGate_OnlyForARepositoryThatUsesCodacy()
	{
		var rule = new CiWorkflowMatchesMerakiRule();
		var withCodacy = await rule.EvaluateAsync(ContextWith(new() { [_ciPath] = _ci }), CancellationToken.None);
		var without = await rule.EvaluateAsync(ContextWith(new() { [_ciPath] = "name: CI\n" }), CancellationToken.None);

		withCodacy.Advisory!.Data["new_content"].Should().BeOfType<string>().Which.Should().Contain("codacy-gate:");
		without.Advisory!.Data["new_content"].Should().BeOfType<string>().Which.Should().NotContain("codacy-gate");
	}
}
