using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Web.Services.AiChange;

/// <summary>
/// Takes an AI change from a clean clone to a merged pull request, or says which gate stopped it.
/// </summary>
/// <remarks>
/// Every decision is a gate that either lets the change on or names why it cannot go. Nothing reaches
/// <c>main</c> except through the merge at the end, which needs the local gate and, where the repository
/// has CI, the CI gate too. The clone is always returned to <c>main</c>, however the attempt ends,
/// because a clone left on a branch or dirty is what blocks the next fix.
/// </remarks>
public sealed partial class AiChangePipeline(
	IAiChangeGit git,
	IAiChangeTests tests,
	IAiChangeWork work,
	IGitHubWriteApi github,
	AiChangeOptions options)
{
	private const int _evidenceCharacters = 2_000;

	/// <summary>
	/// Runs one attempt.
	/// </summary>
	/// <param name="request">What to change.</param>
	/// <param name="say">Where progress lines go.</param>
	/// <param name="cancellationToken">Signalled when the user stops the work.</param>
	public async Task<AiChangeOutcome> RunAsync(
		AiChangeRequest request,
		Action<string> say,
		CancellationToken cancellationToken)
	{
		var refusal = await git.RefusalAsync(cancellationToken).ConfigureAwait(false);

		if (refusal is not null)
		{
			return Finish(say, new AiChangeOutcome(AiChangeOutcomeKind.Refused, refusal));
		}

		return await OnBranchAsync(
			request,
			say,
			async () =>
			{
				string? redFilter = null;
				var redEvidence = string.Empty;

				if (request.RequiresRedTest)
				{
					(redFilter, redEvidence) = await FindRedTestAsync(request, say, cancellationToken).ConfigureAwait(false);

					if (redFilter is null)
					{
						await ReportNoRedTestAsync(request, cancellationToken).ConfigureAwait(false);

						return (new AiChangeOutcome(
							AiChangeOutcomeKind.NoValidRedTest,
							"No test could be made to reproduce the report, so no fix was attempted."), null, string.Empty);
					}
				}

				var fix = await work.FixAsync(request, redFilter, cancellationToken).ConfigureAwait(false);

				return fix.Succeeded
					? (null, redFilter, redEvidence)
					: (Failed("fix", fix.Summary), null, string.Empty);
			},
			cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// Delivers edits that are already in the working tree: branch, gate, pull request, CI, merge.
	/// </summary>
	/// <param name="request">What was changed.</param>
	/// <param name="ownedPaths">The repository-relative paths the caller wrote, which must be the only uncommitted changes.</param>
	/// <param name="say">Where progress lines go.</param>
	/// <param name="cancellationToken">Signalled when the user stops the work.</param>
	/// <remarks>
	/// For a task whose model session ran before delivery, such as a rule fix. There is no red step: a rule
	/// is its own specification and was re-checked by the session that made the edit.
	/// </remarks>
	public async Task<AiChangeOutcome> DeliverAsync(
		AiChangeRequest request,
		IReadOnlySet<string> ownedPaths,
		Action<string> say,
		CancellationToken cancellationToken)
	{
		var refusal = await git.DeliverRefusalAsync(ownedPaths, cancellationToken).ConfigureAwait(false);

		if (refusal is not null)
		{
			return Finish(say, new AiChangeOutcome(AiChangeOutcomeKind.Refused, refusal));
		}

		return await OnBranchAsync(
			request,
			say,
			() => Task.FromResult<(AiChangeOutcome?, string?, string)>((null, null, string.Empty)),
			cancellationToken).ConfigureAwait(false);
	}

	private async Task<AiChangeOutcome> OnBranchAsync(
		AiChangeRequest request,
		Action<string> say,
		Func<Task<(AiChangeOutcome? Early, string? RedFilter, string RedEvidence)>> prepare,
		CancellationToken cancellationToken)
	{
		var branch = $"ai/{request.Slug}";
		var state = new BranchState();

		await git.CreateBranchAsync(branch, cancellationToken).ConfigureAwait(false);

		try
		{
			return await DeliverBranchAsync(request, branch, say, prepare, state, cancellationToken).ConfigureAwait(false);
		}
		finally
		{
			// CancellationToken.None on purpose: a stop is the very case that needs the clone put back.
			var problem = await git.ReturnToMainAsync(branch, state.DeleteRemote, CancellationToken.None).ConfigureAwait(false);

			// Said, not swallowed: a clone left on an ai/ branch blocks every later fix on this repository,
			// and the outcome line alone (even "Merged") would not tell anyone.
			if (problem is not null)
			{
				say($"⚠️ {problem}");
			}
		}
	}

	/// <summary>
	/// Whether the branch may exist on origin with nothing to clean it up, which decides whether it is
	/// deleted there when the clone goes back to main.
	/// </summary>
	private sealed class BranchState
	{
		public bool DeleteRemote { get; set; }
	}

	private async Task<AiChangeOutcome> DeliverBranchAsync(
		AiChangeRequest request,
		string branch,
		Action<string> say,
		Func<Task<(AiChangeOutcome? Early, string? RedFilter, string RedEvidence)>> prepare,
		BranchState state,
		CancellationToken cancellationToken)
	{
		var (early, redFilter, redEvidence) = await prepare().ConfigureAwait(false);

		if (early is not null)
		{
			return Finish(say, early);
		}

		await KeepChangesAsync(say, cancellationToken).ConfigureAwait(false);

		var gate = await RunLocalGateAsync(redFilter, cancellationToken).ConfigureAwait(false);

		if (!gate.Passed)
		{
			return Finish(say, Failed(gate.FailedGate!, gate.Message));
		}

		// From here until a pull request owns the branch, it may exist on origin with nothing to clean it
		// up, so a failure below must delete it.
		state.DeleteRemote = true;

		var (sha, number, failure) = await OpenPullRequestAsync(request, branch, BuildBody(request, redEvidence, gate.Message), cancellationToken).ConfigureAwait(false);

		if (failure is not null)
		{
			return Finish(say, failure);
		}

		// The pull request now owns the branch, and a failed check or merge leaves both for a person.
		state.DeleteRemote = false;

		say($"Opened pull request #{number}.");

		var ci = await WaitForCiAsync(request, sha!, say, cancellationToken).ConfigureAwait(false);

		if (ci is not null)
		{
			return Finish(say, ci with { PullRequestNumber = number });
		}

		var merged = await MergeAsync(request, number, sha!, cancellationToken).ConfigureAwait(false);
		state.DeleteRemote = merged.Kind == AiChangeOutcomeKind.Merged;

		return Finish(say, merged);
	}

	private async Task KeepChangesAsync(Action<string> say, CancellationToken cancellationToken)
	{
		if (options.ChangesReady is not { } changesReady)
		{
			return;
		}

		try
		{
			await changesReady(cancellationToken).ConfigureAwait(false);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			say($"⚠️ Could not keep a copy of the changes for the Changes tab: {ex.Message}");
		}
	}

	/// <summary>
	/// Commits, pushes and opens the pull request. The failure is set, and the rest is not, when any of
	/// those steps went wrong.
	/// </summary>
	private async Task<(string? Sha, int Number, AiChangeOutcome? Failure)> OpenPullRequestAsync(
		AiChangeRequest request,
		string branch,
		string body,
		CancellationToken cancellationToken)
	{
		try
		{
			var sha = await git.CommitAsync(request.Title, cancellationToken).ConfigureAwait(false);
			await git.PushBranchAsync(branch, cancellationToken).ConfigureAwait(false);

			var number = await github
				.CreatePullRequestAsync(
					request.Owner,
					request.Name,
					branch,
					"main",
					request.Title,
					body,
					cancellationToken)
				.ConfigureAwait(false);

			return (sha, number, null);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			return (null, 0, new AiChangeOutcome(
				AiChangeOutcomeKind.DeliveryFailed,
				$"Delivery failed before a pull request existed: {ex.Message}"));
		}
	}

	private async Task<AiChangeOutcome> MergeAsync(AiChangeRequest request, int number, string sha, CancellationToken cancellationToken)
	{
		try
		{
			await github
				.MergePullRequestAsync(request.Owner, request.Name, number, sha, cancellationToken)
				.ConfigureAwait(false);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			return new AiChangeOutcome(
				AiChangeOutcomeKind.LeftOpenMergeRefused,
				$"GitHub refused the merge of #{number}: {ex.Message}",
				number);
		}

		return new AiChangeOutcome(
			AiChangeOutcomeKind.Merged,
			$"Merged pull request #{number}.",
			number);
	}

	private static AiChangeOutcome Finish(Action<string> say, AiChangeOutcome outcome)
	{
		say(outcome.Message);
		return outcome;
	}

	private static AiChangeOutcome Failed(string gate, string detail)
		=> new(AiChangeOutcomeKind.LocalGateFailed, $"The {gate} did not pass: {detail}");

	private sealed record GateResult(bool Passed, string? FailedGate, string Message);
}
