using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>Freshness tests for <see cref="CodacyFileGradesRule"/>: what it says when Codacy is behind or busy.</summary>
public partial class CodacyFileGradesRuleTests
{
	[Fact]
	public async Task SaysCodacyIsReanalysing_WhenAnAnalysisIsInFlight()
	{
		// Without this the grades read as current fact, and the reader goes and fixes a file whose
		// grade is being recalculated as they look at it.
		var result = await Rule(Report(Analysing(progress: 60), File("src/Bad.cs", "F")))
			.EvaluateAsync(Context(Token()), TestContext.Current.CancellationToken);

		result.Message.Should().Contain("re-analysing");
		result.Message.Should().Contain("60%");
	}

	[Fact]
	public async Task NamesTheCommitTheGradesDescribe_WhenCodacyIsBehindTheCheckout()
	{
		var result = await Rule(Report(Analysed("abc1234"), File("src/Bad.cs", "F")))
			.EvaluateAsync(Context(Token(), headSha: "9f8e7d6"), TestContext.Current.CancellationToken);

		result.Message.Should().Contain("abc1234");
	}

	[Fact]
	public async Task SaysNothingAboutFreshness_WhenCodacyHasAnalysedTheCheckedOutCommit()
	{
		// Forty-odd repositories are current at any time. A caveat on every one of them is noise that
		// trains the reader to ignore the caveat that matters.
		var result = await Rule(Report(Analysed("abc1234"), File("src/Bad.cs", "F")))
			.EvaluateAsync(Context(Token(), headSha: "abc1234"), TestContext.Current.CancellationToken);

		result.Message.Should().NotContain("abc1234");
		result.Message.Should().NotContain("re-analysing");
	}

	[Fact]
	public async Task SaysNothingAboutFreshness_WhenTheCheckedOutCommitIsUnknown()
	{
		// A remote-only context has no head SHA. Reporting "behind" from a comparison we cannot make
		// would invent a staleness nobody can act on.
		var result = await Rule(Report(Analysed("abc1234"), File("src/Bad.cs", "F")))
			.EvaluateAsync(Context(Token()), TestContext.Current.CancellationToken);

		result.Message.Should().NotContain("abc1234");
	}

	[Fact]
	public async Task KeepsTheGradesAndTheTargets_WhenTheAnalysisStateIsUnavailable()
	{
		// Codacy's progress endpoint is a second call on a path that already worked. Losing the whole
		// finding because the caveat could not be fetched would be worse than reporting it uncaveated.
		var result = await Rule(Report(state: null, File("src/Bad.cs", "F")))
			.EvaluateAsync(Context(Token()), TestContext.Current.CancellationToken);

		result.Passed.Should().BeFalse();
		result.Message.Should().Contain("src/Bad.cs");
		result.Advisory!.Targets.Should().HaveCount(1);
	}

	[Fact]
	public async Task KeepsTheTargets_WhenAnAnalysisIsInFlight()
	{
		// The grades are annotated, not withheld. Fix with AI still has work to offer.
		var result = await Rule(Report(Analysing(progress: 60), File("src/Bad.cs", "F")))
			.EvaluateAsync(Context(Token()), TestContext.Current.CancellationToken);

		result.Advisory!.Targets.Should().HaveCount(1);
	}

	[Fact]
	public async Task WarnsTheAiSessionTheGradesMayMove_WhenAnAnalysisIsInFlight()
	{
		// A model reads the advisory table as ground truth unless told otherwise.
		var result = await Rule(Report(Analysing(progress: 60), File("src/Bad.cs", "F")))
			.EvaluateAsync(Context(Token()), TestContext.Current.CancellationToken);

		result.Advisory!.Detail.Should().Contain("re-analysing");
	}

	[Fact]
	public async Task PublishesTheFreshnessFactsForMachines()
	{
		var result = await Rule(Report(Analysing(progress: 60, analysedSha: "abc1234"), File("src/Bad.cs", "F")))
			.EvaluateAsync(Context(Token()), TestContext.Current.CancellationToken);

		result.Advisory!.Data["codacy_is_analysing"].Should().Be(true);
		result.Advisory.Data["codacy_analysed_sha"].Should().Be("abc1234");
	}
}
