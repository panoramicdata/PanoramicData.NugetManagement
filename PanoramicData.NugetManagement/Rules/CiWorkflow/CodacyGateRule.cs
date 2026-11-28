using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Rules;

/// <summary>
/// A repository that uses Codacy has a CI job that fails a pull request Codacy has not passed.
/// </summary>
/// <remarks>
/// Codacy's own checks do not fail the CI workflow, so a pull request can introduce new issues and
/// still merge. The <c>codacy-gate</c> job turns Codacy's verdict into one required status. The rule
/// is about the job existing, not about Codacy being healthy: CQ-03 asks whether the repository is
/// set up in Codacy, and a repository that is not has nothing to gate on.
/// </remarks>
public class CodacyGateRule : RuleBase
{
	/// <inheritdoc />
	public override string RuleId => "CI-19";

	/// <inheritdoc />
	public override string RuleName => "CI gates pull requests on Codacy";

	/// <inheritdoc />
	public override AssessmentCategory Category => AssessmentCategory.CiCd;

	/// <inheritdoc />
	public override AssessmentSeverity Severity => AssessmentSeverity.Warning;

	/// <inheritdoc />
	public override Task<RuleResult> EvaluateAsync(RepositoryContext context, CancellationToken cancellationToken)
	{
		if (!CodacyGateWorkflow.RepositoryUsesCodacy(context))
		{
			return Task.FromResult(NotApplicable("This repository does not use Codacy, so there is nothing to gate on."));
		}

		var workflows = CodacyGateWorkflow.WorkflowPaths(context);
		var gated = workflows.FirstOrDefault(path => context.GetFileContent(path) is { } text && CodacyGateWorkflow.HasGate(text));
		if (gated is not null)
		{
			return Task.FromResult(Pass($"{gated} defines the {CodacyGateWorkflow.JobName} job."));
		}

		var data = new Dictionary<string, object> { ["workflow_count"] = workflows.Count };
		var ciPath = CiWorkflowPathResolver.Resolve(context);
		if (context.GetFileContent(ciPath) is { } ci && CodacyGateWorkflow.AddGate(ci) is not null)
		{
			data["workflow_file"] = ciPath;
		}

		return Task.FromResult(FailMissing(ciPath, data));
	}

	private RuleResult FailMissing(string ciPath, Dictionary<string, object> data)
		=> Fail(
			$"No workflow defines the {CodacyGateWorkflow.JobName} job, so a pull request can merge with new Codacy issues.",
			new RuleAdvisory
			{
				Summary = $"Add the {CodacyGateWorkflow.JobName} job to the CI workflow.",
				Detail = $"""
					Codacy reports through its own GitHub App, so its failures never fail CI and branch
					protection cannot require them without a job that waits for them.

					Add the `{CodacyGateWorkflow.JobName}` job from panoramicdata/PanoramicData.NugetManagement's
					.github/workflows/ci.yml to `{ciPath}`, with the same `runs-on` as the repository's other
					jobs (a private repository must stay on its self-hosted pool). It runs on pull_request
					only, needs no secret, and fails unless the `{CodacyGateWorkflow.CheckName}` check run
					for the pull request's head commit completes with success.

					Do not add it to the publish job's `needs`: publish runs on tags, the gate on pull requests.

					Then require the `{CodacyGateWorkflow.JobName}` check in the repository's branch protection
					or ruleset for the default branch. That setting is not a file and is made by a person.
					""",
				Data = data
			});
}
