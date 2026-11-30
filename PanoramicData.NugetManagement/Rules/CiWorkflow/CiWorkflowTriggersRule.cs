using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Rules;

/// <summary>
/// Checks that the CI workflow triggers on push and PR to main.
/// </summary>
public class CiWorkflowTriggersRule : CiWorkflowRuleBase
{
	/// <inheritdoc />
	public override string RuleId => "CI-02";

	/// <inheritdoc />
	public override string RuleName => "CI triggers on push+PR to main";

	/// <inheritdoc />
	public override AssessmentSeverity Severity => AssessmentSeverity.Error;

	/// <inheritdoc />
	protected override RuleResult WorkflowNotFound(string ciWorkflowPath)
		=> MissingWorkflowFailure(
			ciWorkflowPath,
			"CI workflow not found — cannot check triggers.",
			$"Create `{ciWorkflowPath}` with push and pull_request triggers for the main branch",
			$"Create `{ciWorkflowPath}` with `on: push: branches: [main]` and `on: pull_request: branches: [main]` triggers.");

	/// <inheritdoc />
	protected override RuleResult EvaluateWorkflow(RepositoryContext context, string ciWorkflowPath, string content)
	{
		var missingTriggers = new List<string>();
		AddIfMissing(missingTriggers, content, "push:", "push");
		AddIfMissing(missingTriggers, content, "pull_request:", "pull_request");
		AddIfMissing(missingTriggers, content, "main", "main branch");

		return missingTriggers.Count == 0
			? Pass("CI workflow triggers on push and pull_request to main.")
			: Fail(
				"CI workflow does not trigger on both push and pull_request to main.",
				new RuleAdvisory
				{
					Summary = "CI workflow should trigger on push and pull_request to main branch",
					Detail = "Add `on: push: branches: [main]` and `on: pull_request: branches: [main]` to the CI workflow.",
					Data = new()
					{
						["workflow_file"] = ciWorkflowPath,
						["missing_triggers"] = missingTriggers.ToArray()
					}
				});
	}

	private static void AddIfMissing(List<string> missing, string content, string search, string name)
	{
		if (!Contains(content, search))
		{
			missing.Add(name);
		}
	}
}
