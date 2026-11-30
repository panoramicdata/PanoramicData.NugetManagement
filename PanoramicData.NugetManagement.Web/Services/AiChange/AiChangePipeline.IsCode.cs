using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Web.Services.AiChange;

/// <summary>The iscode members of <see cref="AiChangePipeline"/>.</summary>
public partial class AiChangePipeline
{
	private static bool IsCode(string path)
		=> path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
			|| path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase)
			|| path.EndsWith(".cshtml", StringComparison.OrdinalIgnoreCase);

	private async Task<AiChangeOutcome?> WaitForCiAsync(
		AiChangeRequest request,
		string sha,
		Action<string> say,
		CancellationToken cancellationToken)
	{
		var waited = TimeSpan.Zero;

		while (true)
		{
			var runs = await github
				.GetCheckRunsAsync(request.Owner, request.Name, sha, cancellationToken)
				.ConfigureAwait(false);

			var gate = CheckRunGate.Evaluate(runs);

			if (gate == CheckGateResult.Passed)
			{
				return null;
			}

			if (gate == CheckGateResult.Failed)
			{
				var failed = string.Join(", ", runs.Where(run => run.Conclusion == CheckRunConclusion.Failed).Select(run => run.Name));
				return new AiChangeOutcome(AiChangeOutcomeKind.LeftOpenCiFailed, $"CI failed ({failed}); the pull request is left open.");
			}

			if (gate == CheckGateResult.NoChecks && waited >= options.NoChecksGrace)
			{
				say("The repository has no CI checks, so the local gate alone decides the merge.");
				return null;
			}

			if (waited >= options.CiTimeout)
			{
				return new AiChangeOutcome(
					AiChangeOutcomeKind.LeftOpenCiTimedOut,
					$"CI had not finished after {options.CiTimeout.TotalMinutes:0} minutes; the pull request is left open.");
			}

			await options.Delay(options.PollInterval, cancellationToken).ConfigureAwait(false);
			waited += options.PollInterval;
		}
	}

	private static string BuildBody(AiChangeRequest request, string redEvidence, string coverageMessage)
	{
		var lines = new List<string>
		{
			request.IssueNumber is { } issue ? $"Fixes #{issue}" : $"Automated fix: {request.Title}",
			string.Empty,
			"Made and checked by this application; merged automatically once the gates passed."
		};

		if (redEvidence.Length > 0)
		{
			lines.Add(string.Empty);
			lines.Add("### Reproduction (failing before the fix)");
			lines.Add("```");
			lines.Add(redEvidence);
			lines.Add("```");
		}

		lines.Add(string.Empty);
		lines.Add("### Local gate");
		lines.Add("The build, the full suite and the reproducing test pass. " + coverageMessage);

		return string.Join('\n', lines);
	}

	private static string Tail(string output)
		=> output.Length <= _evidenceCharacters ? output : output[^_evidenceCharacters..];
}
