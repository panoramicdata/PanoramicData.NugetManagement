using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;
using static PanoramicData.NugetManagement.Rules.CodacyFileGradeAdvisory;

namespace PanoramicData.NugetManagement.Rules;

/// <summary>
/// Reports the individual files Codacy grades below the configured minimum level.
/// </summary>
/// <remarks>
/// Informational, always. A file's grade folds in duplication and complexity as well as issues, so a
/// file can grade F in a repository with zero open issues — which is exactly what CQ-03 used to
/// report as a compliance failure, in the words "minimum file grade F, total issues 0". That named
/// no file, gave no cause, and read as a contradiction of the Codacy issues page. Poor file grades
/// are worth seeing and are not a gate, so this rule never fails a repository.
/// </remarks>
public sealed class CodacyFileGradesRule : RuleBase, IRemotelyGraded
{
	private readonly ICodacyFileGradeService _fileGradeService;
	private readonly ICodacyIssueService? _issueService;

	/// <summary>
	/// The number of files listed in the failure message before it is summarised.
	/// </summary>
	private const int _messageFileLimit = 3;
	/// <summary>
	/// Initializes a new instance of the <see cref="CodacyFileGradesRule"/> class.
	/// </summary>
	public CodacyFileGradesRule()
		: this(new CodacyFileGradeService(), new CodacyIssueService())
	{
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="CodacyFileGradesRule"/> class with an explicit
	/// file grade service (for testing).
	/// </summary>
	public CodacyFileGradesRule(ICodacyFileGradeService fileGradeService)
		: this(fileGradeService, issueService: null)
	{
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="CodacyFileGradesRule"/> class with explicit
	/// services (for testing).
	/// </summary>
	/// <param name="fileGradeService">Supplies the per-file grades this rule reports on.</param>
	/// <param name="issueService">
	/// Supplies the issues behind those grades, or null to report grades alone. Separate from the grade
	/// service because it is a different Codacy endpoint and a different failure: grades that arrive
	/// without issues are still worth reporting.
	/// </param>
	public CodacyFileGradesRule(ICodacyFileGradeService fileGradeService, ICodacyIssueService? issueService)
	{
		_fileGradeService = fileGradeService;
		_issueService = issueService;
	}

	/// <inheritdoc />
	public override string RuleId => "CQ-06";

	/// <inheritdoc />
	public override string RuleName => "Codacy file grades";

	/// <inheritdoc />
	public override AssessmentCategory Category => AssessmentCategory.CodeQuality;

	/// <inheritdoc />
	public override AssessmentSeverity Severity => AssessmentSeverity.Info;

	/// <inheritdoc />
	public override async Task<RuleResult> EvaluateAsync(RepositoryContext context, CancellationToken cancellationToken)
	{
		var codacy = context.Options.Codacy;
		if (codacy is null || string.IsNullOrWhiteSpace(codacy.ApiToken))
		{
			return NotApplicable("Codacy file grade analysis is not configured for this repository.");
		}

		var parts = context.FullName.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		if (parts.Length != 2)
		{
			return Pass($"Repository full name '{context.FullName}' is not in 'organization/repository' form; skipping Codacy file grade lookup.");
		}

		var (report, early) = await FetchReportAsync(codacy, parts, context.DefaultBranch, cancellationToken).ConfigureAwait(false);
		if (report is null)
		{
			return early!;
		}

		var graded = report.GradedFiles.ToList();
		if (graded.Count == 0)
		{
			return Pass($"Codacy has graded no files on {context.DefaultBranch} — see CQ-03.");
		}

		var belowMinimum = FindBelowMinimum(graded, codacy.MinimumLevel);
		if (belowMinimum.Count == 0)
		{
			return Pass($"All {graded.Count} graded file(s) meet the minimum grade of {codacy.MinimumLevel}.");
		}

		// The issues behind the grades. Without them the finding says a file is poor and no more, and
		// whoever acts on it — a person or a model — has to go and guess which nine things Codacy meant.
		var issuesByFile = await GetIssuesByFileAsync(
			codacy.ApiToken!,
			parts[0],
			parts[1],
			context.DefaultBranch,
			cancellationToken).ConfigureAwait(false);

		return BuildFailure(context, codacy, report, graded.Count, belowMinimum, issuesByFile);
	}

	/// <summary>
	/// Fetches the grades. Null in the first element means there is nothing to judge, and the second is
	/// then the result to return.
	/// </summary>
	private async Task<(CodacyFileGradeReport? Report, RuleResult? Early)> FetchReportAsync(
		CodacyOptions codacy,
		string[] parts,
		string defaultBranch,
		CancellationToken cancellationToken)
	{
		CodacyFileGradeReport report;
		try
		{
			report = await _fileGradeService
				.GetGradesAsync(codacy.ApiToken!, parts[0], parts[1], defaultBranch, cancellationToken)
				.ConfigureAwait(false);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			// A broken integration is CQ-03's finding. Repeating it here would put the same problem in
			// front of the reader twice, which is the habit this rule exists to break.
			return (null, Pass($"Codacy file grades could not be retrieved ({ex.Message})."));
		}

		// Whether the repository is in Codacy at all, and whether anything has been analysed, are both
		// CQ-03's question and are answered there.
		return report.IsTracked
			? (report, null)
			: (null, Pass("Repository is not tracked by Codacy yet (no file grades to report)."));
	}

	private static List<(CodacyFileGrade File, CodacyLevel Level)> FindBelowMinimum(
		List<CodacyFileGrade> graded,
		CodacyLevel minimumLevel)
	{
		var minimumRank = GetLevelRank(minimumLevel);

		return graded
			.Select(file => (File: file, Level: ParseLevel(file.GradeLetter)))
			.Where(entry => GetLevelRank(entry.Level) < minimumRank)
			.OrderBy(entry => GetLevelRank(entry.Level))
			.ThenBy(entry => entry.File.Path, StringComparer.OrdinalIgnoreCase)
			.ToList();
	}

	private RuleResult BuildFailure(
		RepositoryContext context,
		CodacyOptions codacy,
		CodacyFileGradeReport report,
		int gradedCount,
		List<(CodacyFileGrade File, CodacyLevel Level)> belowMinimum,
		Dictionary<string, List<CodacyIssue>> issuesByFile)
	{
		var named = string.Join(", ", belowMinimum
			.Take(_messageFileLimit)
			.Select(entry => $"{entry.File.Path} ({Describe(entry.File, entry.Level)})"));

		var message = belowMinimum.Count > _messageFileLimit
			? $"{belowMinimum.Count} file(s) graded below {codacy.MinimumLevel}: {named}, and {belowMinimum.Count - _messageFileLimit} more."
			: $"{belowMinimum.Count} file(s) graded below {codacy.MinimumLevel}: {named}.";

		// What these grades actually describe. Appended rather than folded in, so the finding reads the
		// same as it always did and the caveat is visibly a caveat.
		var caveat = CodacyFreshness.Describe(report.AnalysisState, context.HeadSha);
		if (caveat is not null)
		{
			message += $" {caveat}";
		}

		var data = new Dictionary<string, object>
		{
			["files_below_minimum"] = belowMinimum.Count,
			["graded_files"] = gradedCount,
			["required_min_grade"] = codacy.MinimumLevel.ToString(),
			["worst_grade"] = belowMinimum[0].Level.ToString(),
			["files"] = belowMinimum
				.Select(entry => BuildFileData(entry.File, entry.Level, IssuesFor(issuesByFile, entry.File.Path)))
				.ToList()
		};

		CodacyFreshness.AddData(data, report.AnalysisState);

		return Fail(message, new RuleAdvisory
		{
			Summary = $"Improve {belowMinimum.Count} file(s) graded below {codacy.MinimumLevel} in {context.FullName}.",
			Detail = BuildDetail(context, codacy.MinimumLevel, belowMinimum, issuesByFile, report.AnalysisState),
			Data = data,

			// One session per file, worst first. The list is capped because each entry costs a queued
			// item and a turn on the GPU, and BuildDetail says so where the reader can see it.
			Targets =
			[
				.. belowMinimum
					.Take(TargetLimit)
					.Select(entry => BuildTarget(entry.File, entry.Level, IssuesFor(issuesByFile, entry.File.Path)))
			]
		});
	}

	/// <summary>
	/// The repository's open issues, grouped by the file they were found in.
	/// </summary>
	/// <remarks>
	/// Failure here is quiet on purpose. The grades are the finding; the issues make it actionable. An
	/// issues endpoint that is unreachable, or absent because no issue service was supplied, costs the
	/// detail and nothing else — reporting it would raise a second alarm for a problem CQ-03 already
	/// owns, and losing the grades over it would be worse still.
	/// </remarks>
	private async Task<Dictionary<string, List<CodacyIssue>>> GetIssuesByFileAsync(
		string apiToken,
		string organizationName,
		string repositoryName,
		string? branch,
		CancellationToken cancellationToken)
	{
		if (_issueService is null)
		{
			return [];
		}

		try
		{
			var report = await _issueService
				.GetReportAsync(apiToken, organizationName, repositoryName, branch, cancellationToken)
				.ConfigureAwait(false);

			return report.Issues
				.GroupBy(issue => Normalise(issue.FilePath), StringComparer.OrdinalIgnoreCase)
				.ToDictionary(
					group => group.Key,
					group => group.OrderBy(issue => issue.Line).ToList(),
					StringComparer.OrdinalIgnoreCase);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			return [];
		}
	}
}
