using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>Builders and fake services for <see cref="CodacyFileGradesRuleTests"/>.</summary>
public partial class CodacyFileGradesRuleTests
{
	private static CodacyAnalysisState Analysing(int progress, string? analysedSha = null)
		=> new()
		{
			IsAnalysing = true,
			ProgressPercent = progress,
			StartedAt = DateTimeOffset.UtcNow.AddMinutes(-4),
			AnalysedSha = analysedSha,
			RetrievedAtUtc = DateTimeOffset.UtcNow
		};

	private static CodacyAnalysisState Analysed(string sha)
		=> new()
		{
			IsAnalysing = false,
			AnalysedSha = sha,
			AnalysedAtUtc = DateTimeOffset.UtcNow.AddHours(-3),
			RetrievedAtUtc = DateTimeOffset.UtcNow
		};

	private static CodacyFileGradesRule Rule(CodacyFileGradeReport report, params CodacyIssue[] issues)
		=> new(new FakeService(report), new FakeIssueService(issues));

	private static CodacyIssue Issue(string path, long line, string pattern, string message)
		=> new()
		{
			FilePath = path,
			Line = line,
			PatternId = pattern,
			Message = message
		};

	private static CodacyFileGradeReport Report(params CodacyFileGrade[] files)
		=> new() { IsTracked = true, Files = files };

	private static CodacyFileGradeReport Report(CodacyAnalysisState? state, params CodacyFileGrade[] files)
		=> new() { IsTracked = true, Files = files, AnalysisState = state };

	private static CodacyFileGrade File(
		string path,
		string? gradeLetter,
		int grade = 100,
		int totalIssues = 0,
		int? complexity = null,
		int? linesOfCode = null,
		int? duplication = null,
		int? numberOfClones = null)
		=> new()
		{
			Path = path,
			GradeLetter = gradeLetter,
			Grade = grade,
			TotalIssues = totalIssues,
			Complexity = complexity,
			Duplication = duplication,
			NumberOfClones = numberOfClones,
			LinesOfCode = linesOfCode
		};

	private static CodacyOptions Token(CodacyLevel minimumLevel = CodacyLevel.A)
		=> new() { ApiToken = "test-token", MinimumLevel = minimumLevel };

	private static RepositoryContext Context(CodacyOptions? codacy, string? headSha = null)
		=> new()
		{
			FullName = "panoramicdata/Sample.Api",
			Name = "Sample.Api",
			DefaultBranch = "main",
			CurrentBranch = "main",
			HeadSha = headSha,
			Options = new RepoOptions { Codacy = codacy },
			FilePaths = [],
			FileContents = []
		};

	private sealed class FakeService(CodacyFileGradeReport report) : ICodacyFileGradeService
	{
		public Task<CodacyFileGradeReport> GetGradesAsync(string apiToken, string organizationName, string repositoryName, string? branch, CancellationToken cancellationToken)
		{
			FakeArguments.Accept(apiToken, organizationName, repositoryName, branch, cancellationToken);
			return Task.FromResult(report);
		}
	}

	private sealed class ThrowingService : ICodacyFileGradeService
	{
		public Task<CodacyFileGradeReport> GetGradesAsync(string apiToken, string organizationName, string repositoryName, string? branch, CancellationToken cancellationToken)
		{
			FakeArguments.Accept(apiToken, organizationName, repositoryName, branch, cancellationToken);
			throw new InvalidOperationException("Codacy unreachable");
		}
	}

	private sealed class FakeIssueService(params CodacyIssue[] issues) : ICodacyIssueService
	{
		public Task<CodacyRepositoryReport> GetReportAsync(string apiToken, string organizationName, string repositoryName, string? branch, CancellationToken cancellationToken)
		{
			FakeArguments.Accept(apiToken, organizationName, repositoryName, branch, cancellationToken);
			return Task.FromResult(new CodacyRepositoryReport { IsTracked = true, Issues = issues });
		}
	}

	private sealed class ThrowingIssueService : ICodacyIssueService
	{
		public Task<CodacyRepositoryReport> GetReportAsync(string apiToken, string organizationName, string repositoryName, string? branch, CancellationToken cancellationToken)
		{
			FakeArguments.Accept(apiToken, organizationName, repositoryName, branch, cancellationToken);
			throw new InvalidOperationException("Codacy issues unreachable");
		}
	}
}
