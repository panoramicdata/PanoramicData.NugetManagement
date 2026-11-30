using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// Tests for REPO-07, the default branch protected by the organisation rulesets, using a synthetic RepositoryContext.
/// </summary>
public partial class RuleEvaluationTests
{
	// ── REPO-07 ─────────────────────────────────────────────────────────

	[Theory]
	[InlineData("org_ruleset")]
	[InlineData("repo_rulesets")]
	public async Task REPO07_ShouldPass_WhenMainProtectionIsSet(string value)
	{
		var result = await GetRule("REPO-07").EvaluateAsync(ProtectionContext(value, false), CancellationToken.None);
		result.Passed.Should().BeTrue();
		result.IsApplicable.Should().BeTrue();
	}

	[Theory]
	[InlineData("")]
	[InlineData("something_else")]
	public async Task REPO07_ShouldFailWithRepositoryInAdvisory_WhenMainProtectionIsNotSet(string value)
	{
		var result = await GetRule("REPO-07").EvaluateAsync(ProtectionContext(value, false), CancellationToken.None);
		result.Passed.Should().BeFalse();
		result.IsApplicable.Should().BeTrue();
		result.Advisory!.Data["repository"].Should().Be("test-org/test-repo");
		result.Advisory.Summary.Should().Contain("pull request");
	}

	[Fact]
	public async Task REPO07_ShouldFail_WhenArchivedOrForkIsUnknownButThePropertyIsUnset()
	{
		var result = await GetRule("REPO-07").EvaluateAsync(ProtectionContext(string.Empty, null), CancellationToken.None);
		result.Passed.Should().BeFalse();
	}

	[Theory]
	[InlineData(null, false)]
	[InlineData("", true)]
	[InlineData(null, null)]
	public async Task REPO07_ShouldBeNotApplicable_WhenUnknownArchivedOrFork(string? mainProtection, bool? archivedOrFork)
	{
		var result = await GetRule("REPO-07").EvaluateAsync(ProtectionContext(mainProtection, archivedOrFork), CancellationToken.None);
		result.Passed.Should().BeTrue();
		result.IsApplicable.Should().BeFalse();
	}

	[Theory]
	[InlineData("[{\"property_name\":\"main_protection\",\"value\":\"org_ruleset\"},{\"property_name\":\"required_check\",\"value\":\"build\"}]", "org_ruleset")]
	[InlineData("[{\"property_name\":\"repo_class\",\"value\":\"agentic\"}]", "")]
	[InlineData("[{\"property_name\":\"main_protection\",\"value\":null}]", "")]
	[InlineData("[]", "")]
	[InlineData("{\"message\":\"Not Found\"}", null)]
	[InlineData("not json", null)]
	[InlineData("", null)]
	public void CustomPropertyResponse_ShouldTellUnsetFromUnknown(string json, string? expected)
		=> RepositoryContextBuilder.ParseCustomPropertyValue(json, "main_protection").Should().Be(expected);

	private static RepositoryContext ProtectionContext(string? mainProtection, bool? archivedOrFork) => new()
	{
		FullName = "test-org/test-repo",
		Name = "test-repo",
		DefaultBranch = "main",
		Options = new RepoOptions(),
		FilePaths = [],
		FileContents = new Dictionary<string, string>(),
		MainProtection = mainProtection,
		IsArchivedOrFork = archivedOrFork
	};
}
