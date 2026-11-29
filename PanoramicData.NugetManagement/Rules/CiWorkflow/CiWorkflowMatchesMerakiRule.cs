using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Rules;

/// <summary>
/// Checks that ci.yml matches the Meraki.Api trusted publishing workflow shape.
/// </summary>
public class CiWorkflowMatchesMerakiRule : RuleBase, IGovernsDependency
{
	/// <summary>
	/// The actions this rule carries to a known version: <c>actions/upload-artifact</c> is checked
	/// against the learned floor outright, and <c>actions/download-artifact</c> comes along because
	/// the remediation replaces the whole workflow with a template that pins it.
	/// </summary>
	private static readonly DependencyRef[] _governed =
	[
		new(DependencyEcosystem.GitHubActions, "actions/upload-artifact"),
		new(DependencyEcosystem.GitHubActions, "actions/download-artifact")
	];

	private const string SkipDuplicateRemovalPattern = @"(nuget\s+push[^\r\n]*?)[ \t]+--skip-duplicate(?=\s|$)";

	private static readonly System.Text.RegularExpressions.Regex SkipDuplicatePushPattern = new(
		SkipDuplicateRemovalPattern,
		System.Text.RegularExpressions.RegexOptions.CultureInvariant,
		TimeSpan.FromSeconds(2));

	/// <inheritdoc />
	public override string RuleId => "CI-08";

	/// <inheritdoc />
	public bool Governs(DependencyRef dependency) => _governed.Contains(dependency);

	/// <inheritdoc />
	/// <remarks>
	/// The remediation replaces the whole workflow with the template, so any failure of this rule
	/// carries both governed actions to the template's versions. Nothing to narrow.
	/// </remarks>
	public bool WillMove(RuleResult failure, DependencyRef dependency) => Governs(dependency);

	/// <inheritdoc />
	public override string RuleName => "CI workflow matches Meraki.Api standard";

	/// <inheritdoc />
	public override AssessmentCategory Category => AssessmentCategory.CiCd;

	/// <inheritdoc />
	public override AssessmentSeverity Severity => AssessmentSeverity.Error;

	/// <inheritdoc />
	public override Task<RuleResult> EvaluateAsync(RepositoryContext context, CancellationToken cancellationToken)
	{
		var ciWorkflowPath = CiWorkflowPathResolver.Resolve(context);
		var content = context.GetFileContent(ciWorkflowPath);
		var expectedNuGetUser = context.Options.NuGetUser;
		if (content is null)
		{
			return Task.FromResult(WorkflowNotFound(ciWorkflowPath));
		}

		var requiredSnippets = new[]
		{
			"tags: ['[0-9]*.[0-9]*.[0-9]*']",
			"publish:",
			"if: startsWith(github.ref, 'refs/tags/')",
			"id-token: write",
			"uses: NuGet/login@v1",
		 $"user: {expectedNuGetUser}",
			"dotnet nuget push ./artifacts/*.nupkg --api-key ${{ steps.login.outputs.NUGET_API_KEY }}"
		};

		var missing = requiredSnippets
			.Where(snippet => !Contains(content, snippet))
			.ToList();

		// upload-artifact is checked version-aware: at or above the learned floor (repos ahead are fine).
		var uploadFloor = Services.ActionVersionCatalog.Default.GetFloorSpec("actions/upload-artifact", Standards.LatestActionsUploadArtifactVersion);
		var (usesUploadFloor, uploadUsed) = GitHubActionVersion.UsesAtLeast(content, "actions/upload-artifact", uploadFloor);
		if (!usesUploadFloor)
		{
			missing.Add($"uses: actions/upload-artifact@{uploadFloor} (or later)");
		}

		if (uploadUsed is not null)
		{
			Services.ActionVersionCatalog.Default.Observe("actions/upload-artifact", uploadUsed.Value, Standards.LatestActionsUploadArtifactVersion, context.FullName);
		}

		var skipsDuplicates = SkipDuplicatePushPattern.IsMatch(content);
		if (missing.Count == 0 && skipsDuplicates)
		{
			// Everything else matches, so only the flag needs to go: a targeted rewrite keeps any
			// repository-specific steps the whole-file template would discard.
			return Task.FromResult(SkipDuplicateFound(ciWorkflowPath));
		}

		if (skipsDuplicates)
		{
			missing.Add("no --skip-duplicate on the nuget push step (a Conflict must fail the job)");
		}

		return Task.FromResult(missing.Count == 0
			? Pass("CI workflow matches the Meraki.Api trusted publishing standard.")
			: WorkflowMismatch(context, ciWorkflowPath, missing));
	}

	private RuleResult WorkflowNotFound(string ciWorkflowPath)
		=> Fail(
			"CI workflow not found.",
			new RuleAdvisory
			{
				Summary = "Create CI workflow matching the standard Trusted Publishing pattern",
				Detail = "Copy the standard CI workflow from Meraki.Api and adapt only repository-specific project paths. The workflow must include tag triggers, artifact upload, NuGet login, and nuget push steps.",
				Data = new() { ["expected_path"] = ciWorkflowPath }
			});

	private RuleResult SkipDuplicateFound(string ciWorkflowPath)
		=> Fail(
			"The nuget push step uses --skip-duplicate, which turns a nuget.org Conflict into a green run that published nothing.",
			new RuleAdvisory
			{
				Summary = "Remove --skip-duplicate from the nuget push step",
				Detail = $"""
					Remove `--skip-duplicate` from the `dotnet nuget push` step in `{ciWorkflowPath}`.

					With the flag, a nuget.org 409 Conflict (an already-published version, or an identifier
					nuget.org refuses) is reported as success, so the run is green and nothing was published.
					Without it, a Conflict fails the job, which is the point.

					Consequence, by design: re-running the publish job for a tag whose package is already on
					nuget.org now fails with a Conflict. Do not re-add `--skip-duplicate` to make it green;
					publish a new version instead.
					""",
				Data = new()
				{
					["remediation_type"] = "replace_regex_in_file",
					["file"] = ciWorkflowPath,
					["patterns"] = new[] { SkipDuplicateRemovalPattern },
					["replacements"] = new[] { "${1}" }
				}
			});

	private RuleResult WorkflowMismatch(RepositoryContext context, string ciWorkflowPath, List<string> missing)
		=> Fail(
			"CI workflow does not match the Meraki.Api standard trusted publishing shape.",
			new RuleAdvisory
			{
				Summary = "Update CI workflow to match the standard Trusted Publishing pattern",
				Detail = $"Ensure `{ciWorkflowPath}` includes all standard sections for trusted publishing including tag triggers, artifact upload, NuGet login, and push.",
				Data = new()
				{
					["remediation_type"] = "replace_file_content",
					["file"] = ciWorkflowPath,
					["new_content"] = Standards.GetTrustedPublishingCiWorkflowContent(context.Options.NuGetUser, includeCodacyGate: Services.CodacyGateWorkflow.RepositoryUsesCodacy(context)),
					["missing_snippets"] = missing.ToArray()
				}
			});
}
