using Microsoft.Extensions.Time.Testing;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// Tests for <see cref="DependabotTriageService"/> verdicts on GitHub Actions bumps and on every verdict carrying a reason.
/// </summary>
public partial class DependabotTriageServiceTests
{
	[Fact]
	public void ActionAtTheTargetMajorInEveryWorkflow_IsAlreadySatisfied()
		=> TriageOne(
				PullRequest(3, "Bump actions/checkout from 3 to 6"),
				Ctx(Workflow(_ciPath, "actions/checkout@v7"), Workflow(_codeQlPath, "actions/checkout@v6")))
			.Verdict.Should().Be(DependabotVerdict.AlreadySatisfied);

	[Fact]
	public void ActionBehindTheTargetInOneWorkflow_IsStillValid()
		=> TriageOne(
				PullRequest(3, "Bump actions/checkout from 3 to 6"),
				Ctx(Workflow(_ciPath, "actions/checkout@v7"), Workflow(_codeQlPath, "actions/checkout@v3")),
				[Failing("CI-05")])
			.Verdict.Should().Be(DependabotVerdict.ValidCovered);

	[Fact]
	public void ShaPinnedAction_IsNeverAlreadySatisfied()
		=> TriageOne(
				PullRequest(3, "Bump actions/checkout from 3 to 6"),
				Ctx(Workflow(_ciPath, "actions/checkout@8f4b7f84864484a7bf31766abe9204da3cbe65b3 # v7")),
				[Failing("CI-05")])
			.Verdict.Should().NotBe(DependabotVerdict.AlreadySatisfied,
				"a version we could not read must never justify closing a pull request");

	[Fact]
	public void ActionNoRuleGoverns_IsUncovered()
		=> TriageOne(
				PullRequest(5, "Bump github/codeql-action from 2 to 4"),
				Ctx(Workflow(_codeQlPath, "github/codeql-action@v2")),
				[Failing("CI-05"), Failing("COM-04")])
			.Verdict.Should().Be(DependabotVerdict.ValidUncovered,
				"COM-04 only checks the workflow exists, and CI-05 governs a different action");

	[Fact]
	public void EcosystemWideRule_CoversTheActionItsFailureNames()
	{
		var triage = TriageOne(
			PullRequest(5, "Bump github/codeql-action from 2 to 4"),
			Ctx(Workflow(_codeQlPath, "github/codeql-action/init@v2")),
			[FailingNaming("CI-12", "github/codeql-action")]);

		triage.Verdict.Should().Be(DependabotVerdict.ValidCovered);
		triage.CoveringRuleId.Should().Be("CI-12");
	}

	[Fact]
	public void EcosystemWideRule_DoesNotCoverAnActionItsFailureDoesNotName()
		=> TriageOne(
				PullRequest(6, "Bump actions/cache from 3 to 4"),
				Ctx(Workflow(_ciPath, "actions/cache@v3", "github/codeql-action/init@v2")),
				[FailingNaming("CI-12", "github/codeql-action")])
			.Verdict.Should().Be(DependabotVerdict.ValidUncovered,
				"the fix will rewrite codeql-action and nothing else, so calling this covered would "
				+ "leave the pull request open forever waiting on a fix that never touches it");

	[Fact]
	public void GoverningRuleFailsButHasNoRemediation_IsUncovered()
		=> TriageOne(
				PullRequest(3, "Bump actions/checkout from 3 to 6"),
				Ctx(Workflow(_ciPath, "actions/checkout@v3")),
				[Failing("CI-05")],
				canRemediate: _ => false)
			.Verdict.Should().Be(DependabotVerdict.ValidUncovered);

	[Fact]
	public void HumanPullRequest_IsUnrecognised()
		=> TriageOne(
				PullRequest(9, "Bump refit from 6.3.2 to 7.2.22", author: "davidbond"),
				Ctx(Packages("refit", "7.2.22")))
			.Verdict.Should().Be(DependabotVerdict.Unrecognised,
				"a human's pull request is never closed by triage, satisfied or not");

	[Fact]
	public void EveryVerdictCarriesAReason()
		=> new DependabotTriageService()
			.Triage(
				[
					PullRequest(1, "Bump the nuget group with 3 updates"),
					PullRequest(2, "Bump refit from 6.3.2 to 7.2.22"),
					PullRequest(3, "Bump actions/checkout from 3 to 6")
				],
				Ctx(Packages("refit", "7.2.22"), Workflow(_ciPath, "actions/checkout@v3")),
				[Failing("CI-05")],
				_ => true)
			.Should().OnlyContain(t => !string.IsNullOrWhiteSpace(t.Reason),
				"the reason is written into the closing comment and the work item log");
}
