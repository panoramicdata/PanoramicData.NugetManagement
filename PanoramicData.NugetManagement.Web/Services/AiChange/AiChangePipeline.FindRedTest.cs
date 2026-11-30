using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Web.Services.AiChange;

/// <summary>The findredtest members of <see cref="AiChangePipeline"/>.</summary>
public partial class AiChangePipeline
{
	private async Task<(string? Filter, string Evidence)> FindRedTestAsync(
		AiChangeRequest request,
		Action<string> say,
		CancellationToken cancellationToken)
	{
		string? feedback = null;

		for (var attempt = 1; attempt <= options.MaxRedAttempts; attempt++)
		{
			var filter = await work.WriteRedTestAsync(request, feedback, cancellationToken).ConfigureAwait(false);

			if (filter is null)
			{
				feedback = "No test was written. Write a test that fails while the reported bug is present.";
				continue;
			}

			var run = await tests.RunOnlyAsync(filter, cancellationToken).ConfigureAwait(false);
			var verdict = RedTestGate.Validate(run);

			if (verdict.IsValidRed)
			{
				say($"Red test confirmed on attempt {attempt}.");
				return (filter, Tail(run.Output));
			}

			say($"Red test attempt {attempt} rejected: {verdict.Message.Split('\n')[0]}");
			feedback = verdict.Message;
		}

		return (null, string.Empty);
	}

	private async Task ReportNoRedTestAsync(AiChangeRequest request, CancellationToken cancellationToken)
	{
		if (request.IssueNumber is not { } issue)
		{
			return;
		}

		await github
			.CommentAsync(
				request.Owner,
				request.Name,
				issue,
				"An automated attempt could not write a test that reproduces this report, so no fix was "
					+ "attempted. That points at a gap in the tests or at a report that needs more detail; "
					+ "once there is a failing test, a fix can follow.",
				cancellationToken)
			.ConfigureAwait(false);
	}

	private async Task<GateResult> RunLocalGateAsync(string? redFilter, CancellationToken cancellationToken)
	{
		var changed = await git.ChangedFilesAsync(cancellationToken).ConfigureAwait(false);

		var refusal = CheckChangedPaths(changed)
			?? await RunBuildAndTestsAsync(redFilter, cancellationToken).ConfigureAwait(false);

		return refusal ?? await CheckChangedLineCoverageAsync(changed, cancellationToken).ConfigureAwait(false);
	}

	private GateResult? CheckChangedPaths(IReadOnlyList<ChangedFileLines> changed)
	{
		var rejected = changed.FirstOrDefault(file => !options.Limits.IsAllowedPath(file.Path));

		if (rejected is not null)
		{
			return new GateResult(false, "path allowlist", $"{rejected.Path} may not be changed.");
		}

		var productionPaths = changed.Count(file => !options.Limits.IsTestPath(file.Path));

		return productionPaths > options.Limits.MaxPaths
			? new GateResult(false, "path cap", $"{productionPaths} files changed, and at most {options.Limits.MaxPaths} may be.")
			: null;
	}

	private async Task<GateResult?> RunBuildAndTestsAsync(string? redFilter, CancellationToken cancellationToken)
	{
		var build = await tests.BuildAsync(cancellationToken).ConfigureAwait(false);

		if (!build.Succeeded)
		{
			return new GateResult(false, "build", build.Output);
		}

		if (redFilter is not null)
		{
			var green = await tests.RunOnlyAsync(redFilter, cancellationToken).ConfigureAwait(false);

			if (!green.Passed)
			{
				return new GateResult(false, "reproducing test", "it still fails after the fix.");
			}
		}

		var all = await tests.RunAllAsync(cancellationToken).ConfigureAwait(false);

		return all.Passed ? null : new GateResult(false, "tests", Tail(all.Output));
	}

	private async Task<GateResult> CheckChangedLineCoverageAsync(IReadOnlyList<ChangedFileLines> changed, CancellationToken cancellationToken)
	{
		// Production code only. A test file's own lines run by definition, and pooled with the production
		// lines they would carry untested code over the bar.
		var code = changed.Where(file => IsCode(file.Path) && !options.Limits.IsTestPath(file.Path)).ToList();

		if (code.Count == 0)
		{
			return new GateResult(true, null, "No code changed, so no changed-line coverage was needed.");
		}

		var cobertura = await tests.CoberturaAsync(cancellationToken).ConfigureAwait(false);

		if (cobertura is null)
		{
			return new GateResult(false, "coverage", "no coverage report could be produced.");
		}

		var coverage = ChangedLineCoverage.Evaluate(code, cobertura);

		return new GateResult(coverage.Passed, coverage.Passed ? null : "coverage", coverage.Message);
	}
}