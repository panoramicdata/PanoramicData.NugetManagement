using Microsoft.Extensions.Time.Testing;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// Tests for <see cref="DependabotTriageService"/> verdicts on package bumps.
/// </summary>
public partial class DependabotTriageServiceTests
{
	[Fact]
	public void PackageDeclaredAtTheTargetVersion_IsAlreadySatisfied()
		=> TriageOne(
				PullRequest(1, "Bump refit from 6.3.2 to 7.2.22"),
				Ctx(Packages("refit", "7.2.22")))
			.Verdict.Should().Be(DependabotVerdict.AlreadySatisfied);

	[Fact]
	public void PackageDeclaredAboveTheTargetVersion_IsAlreadySatisfied()
		=> TriageOne(
				PullRequest(1, "Bump refit from 6.3.2 to 7.2.22"),
				Ctx(Packages("refit", "8.0.0")))
			.Verdict.Should().Be(DependabotVerdict.AlreadySatisfied);

	[Fact]
	public void PackageDeclaredBelowTarget_WithAFailingGoverningRule_IsCovered()
	{
		var triage = TriageOne(
			PullRequest(1, "Bump refit from 6.3.2 to 7.2.22"),
			Ctx(Packages("refit", "6.3.2")),
			[FailingNamingPackages("PKG-07", "refit")]);

		triage.Verdict.Should().Be(DependabotVerdict.ValidCovered);
		triage.CoveringRuleId.Should().Be("PKG-07");
	}

	[Fact]
	public void PackageDeclaredBelowTarget_WithNoFailingRule_IsUncovered()
		=> TriageOne(
				PullRequest(1, "Bump refit from 6.3.2 to 7.2.22"),
				Ctx(Packages("refit", "6.3.2")),
				ruleResults: [])
			.Verdict.Should().Be(DependabotVerdict.ValidUncovered,
				"a rule that is not failing will not be remediated, so it cannot cover this");

	[Fact]
	public void PackageDeclaredBelowTarget_WithNoFailingRule_IsNotARuleSetGap()
		=> TriageOne(
				PullRequest(1, "Bump refit from 6.3.2 to 7.2.22"),
				Ctx(Packages("refit", "6.3.2")),
				ruleResults: [])
			.IsRuleSetGap.Should().BeFalse(
				"the package rules govern every NuGet package and can see this one, so a pass today is "
				+ "a rule with nothing to say rather than a gap for somebody to fill");

	[Fact]
	public void APackageRuleFailingAboutAnotherPackage_DoesNotCoverThisOne()
	{
		var triage = TriageOne(
			PullRequest(1, "Bump refit from 6.3.2 to 7.2.22"),
			Ctx(Packages("refit", "6.3.2")),
			[FailingNamingPackages("PKG-07", "Newtonsoft.Json")]);

		triage.Verdict.Should().Be(DependabotVerdict.ValidUncovered,
			"the failure will move Newtonsoft.Json and nothing else, so reporting this as covered "
			+ "would leave it waiting for a fix that never touches it");
		triage.CoveringRuleId.Should().BeNull();
	}

	[Fact]
	public void ADependencyDeclaredWhereNoScannerReads_IsARuleSetGap()
	{
		// nbgv lives in .config/dotnet-tools.json, which PackageReferenceScanner does not read. The
		// package rules claim it all the same, so "governed" alone would hide it forever.
		var triage = TriageOne(
			PullRequest(1, "Bump nbgv from 3.9.50 to 3.10.94"),
			Ctx(
				Packages("refit", "7.2.22"),
				(".config/dotnet-tools.json", """{ "tools": { "nbgv": { "version": "3.9.50" } } }""")));

		triage.Verdict.Should().Be(DependabotVerdict.ValidUncovered);
		triage.IsRuleSetGap.Should().BeTrue(
			"no failure of the rule that claims it can ever name a package the scanner never sees");
		triage.Reason.Should().Contain("never reads where it is declared");
	}

	[Fact]
	public void APackageTheRepositoryDoesNotReferenceAnywhere_IsObsolete()
	{
		var triage = TriageOne(
			PullRequest(1, "Bump coverlet.collector from 8.0.1 to 10.0.1"),
			Ctx(Packages("refit", "7.2.22")));

		triage.Verdict.Should().Be(
			DependabotVerdict.Obsolete,
			"the pull request proposes moving something this repository no longer has");
		triage.Reason.Should().Contain("no longer referenced");
	}

	[Fact]
	public void APackageTheRepositoryDoesNotReferenceAnywhere_IsNotARuleSetGap()
		=> TriageOne(
				PullRequest(1, "Bump coverlet.collector from 8.0.1 to 10.0.1"),
				Ctx(Packages("refit", "7.2.22")))
			.IsRuleSetGap.Should().BeFalse(
				"a dependency the repository does not have is nobody's missing remediation, and an "
				+ "issue raised against it asks for a fix to something that is not broken");

	[Fact]
	public void APackageReferencedWithoutAVersion_IsNotObsolete()
		=> TriageOne(
				PullRequest(1, "Bump coverlet.collector from 8.0.1 to 10.0.1"),
				Ctx(("src/Sample.Test.csproj",
					"""<Project><ItemGroup><PackageReference Include="coverlet.collector" /></ItemGroup></Project>""")))
			.Verdict.Should().NotBe(
				DependabotVerdict.Obsolete,
				"the version scanner cannot read a versionless reference, but the repository plainly "
				+ "still uses the package");

	[Fact]
	public void AnObsoletePackage_StaysObsoleteOnceOldEnoughToAdopt()
		=> TriageOne(
				PullRequest(1, "Bump coverlet.collector from 8.0.1 to 10.0.1"),
				Ctx(Packages("refit", "7.2.22")),
				age: DependabotTriageService.AdoptAfter + TimeSpan.FromDays(3))
			.Verdict.Should().Be(
				DependabotVerdict.Obsolete,
				"there is nothing to adopt into a repository that does not declare it, and age does not "
				+ "make an absent dependency present");

	[Fact]
	public void AGroupWhereOnlyOneBumpIsUnreferenced_IsNotObsolete()
	{
		var triage = TriageOne(
			GroupedPullRequest(
				1, ("refit", "6.3.2", "7.2.22"), ("coverlet.collector", "8.0.1", "10.0.1")),
			Ctx(Packages("refit", "6.3.2")));

		triage.Verdict.Should().NotBe(
			DependabotVerdict.Obsolete,
			"closing it would silently drop the half of the group that is still worth doing");
		triage.IsRuleSetGap.Should().BeFalse(
			"the half that is missing is not a gap either — one absent dependency does not make the "
			+ "pull request somebody's work");
	}

	[Fact]
	public void AnActionNoWorkflowUses_IsObsolete()
		=> TriageOne(
				PullRequest(1, "Bump github/codeql-action from 3 to 4"),
				Ctx(Workflow(_ciPath, "actions/checkout@v5")))
			.Verdict.Should().Be(
				DependabotVerdict.Obsolete,
				"the workflow that used it has gone, so the pull request updates nothing");

	[Fact]
	public void PackageDeclaredInTwoPlaces_OneBehind_IsNotSatisfied()
	{
		var context = Ctx(
			Packages("refit", "7.2.22"),
			("src/Sample.csproj",
				"""<Project><ItemGroup><PackageReference Include="refit" Version="6.3.2" /></ItemGroup></Project>"""));

		TriageOne(
				PullRequest(1, "Bump refit from 6.3.2 to 7.2.22"),
				context,
				[FailingNamingPackages("PKG-07", "refit")])
			.Verdict.Should().Be(DependabotVerdict.ValidCovered,
				"one declaration left behind means the bump still has work to do");
	}

	[Fact]
	public void PackageNotDeclaredAnywhere_IsNotSatisfied()
		=> TriageOne(PullRequest(1, "Bump refit from 6.3.2 to 7.2.22"), Ctx())
			.Verdict.Should().NotBe(DependabotVerdict.AlreadySatisfied,
				"nothing declared means nothing proven, and an unprovable claim must not close a pull request");
}
