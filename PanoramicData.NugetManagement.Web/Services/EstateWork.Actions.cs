using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The actions members of <see cref="EstateWork"/>.</summary>
public static partial class EstateWork
{
	private static string Action(WorkflowStep step, string stepName) => step switch
	{
		WorkflowStep.GitSync => "fetch and fast-forward",
		WorkflowStep.Build => "build",
		WorkflowStep.Test => "run the tests of",
		WorkflowStep.CommitAndPush => "open a pull request into main for",
		_ => $"run {stepName.ToLowerInvariant()} on"
	};

	private static string Qualifier(WorkflowStep step) => step switch
	{
		WorkflowStep.GitSync => " not recently confirmed in sync with origin",
		WorkflowStep.CommitAndPush => " with uncommitted or unpushed changes",
		_ => string.Empty
	};

	private static string AlreadyDone(WorkflowStep step, int count) => step switch
	{
		WorkflowStep.Fix => $"{Has(count)} nothing to fix",
		WorkflowStep.GitSync => $"{Is(count)} already in sync with origin",
		WorkflowStep.CommitAndPush => $"{Has(count)} nothing to commit or push",
		_ => $"{Has(count)} nothing to do"
	};

	private static string Names(IReadOnlyList<RepositoryDashboardRow> rows)
	{
		var listed = string.Join(", ", rows.Take(NamesShown).Select(row => row.RepositoryName));
		var more = rows.Count - NamesShown;
		return more > 0 ? $"{listed} and {more} more" : listed;
	}

	private static string Is(int count) => count == 1 ? "is" : "are";

	private static string Has(int count) => count == 1 ? "has" : "have";

	private static string Repositories(int count) => count == 1 ? "repository" : "repositories";
}
