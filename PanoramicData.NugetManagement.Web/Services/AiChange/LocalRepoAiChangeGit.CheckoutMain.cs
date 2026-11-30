namespace PanoramicData.NugetManagement.Web.Services.AiChange;

/// <summary>The checkoutmain members of <see cref="LocalRepoAiChangeGit"/>.</summary>
public partial class LocalRepoAiChangeGit
{
	private async Task CheckoutMainAsync(string branch, List<string> problems, CancellationToken cancellationToken)
	{
		var (onMain, checkoutText) = await GitAsync(["checkout", "main"], cancellationToken).ConfigureAwait(false);

		if (!onMain)
		{
			// Once more after a moment: on Windows a test host that has only just exited can still hold a
			// file that the checkout needs to replace.
			await Task.Delay(TimeSpan.FromSeconds(1), CancellationToken.None).ConfigureAwait(false);
			(onMain, checkoutText) = await GitAsync(["checkout", "main"], cancellationToken).ConfigureAwait(false);
		}

		if (!onMain)
		{
			problems.Add($"could not return to main, so the clone is still on {branch}: {checkoutText.Trim()}");
			return;
		}

		var (deleted, deleteText) = await GitAsync(["branch", "-D", branch], cancellationToken).ConfigureAwait(false);

		if (!deleted)
		{
			problems.Add($"the local branch {branch} could not be deleted: {deleteText.Trim()}");
		}
	}

	private async Task DeleteRemoteBranchAsync(string branch, List<string> problems, CancellationToken cancellationToken)
	{
		var (remoteDeleted, remoteText) = await LocalRepoService
			.RunNetworkGitWithRetryAsync(clonePath, ["push", "origin", "--delete", branch], null, cancellationToken)
			.ConfigureAwait(false);

		if (!remoteDeleted)
		{
			problems.Add($"the branch {branch} could not be deleted on origin: {remoteText.Trim()}");
		}
	}

	private Task<(bool Success, string Output)> GitAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
		=> LocalRepoService.RunCommandWithStreamingAsync(clonePath, "git", arguments, null, cancellationToken, null);

	private async Task<string> RequireAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
	{
		var (ok, output) = await GitAsync(arguments, cancellationToken).ConfigureAwait(false);

		return ok
			? output
			: throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed: {output}");
	}
}
