using System.Text.RegularExpressions;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

public partial class LocalRepoService
{
	/// <summary>
	/// Commits all local changes to a new governance branch, carrying any local commits origin lacks, and
	/// pushes that branch. Main is never pushed: local main goes back to origin's, and the pull request
	/// opened from the branch is how the change reaches it.
	/// </summary>
	/// <param name="repoIdentity">The repository, as owner/name.</param>
	/// <param name="commitSubject">The commit subject; the body and trailer are added from what is staged.</param>
	/// <param name="ruleIds">The rules the change applied, for the commit body and trailer.</param>
	/// <param name="onOutput">Receives the git output.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	public async Task<BranchDelivery> CommitToPullRequestBranchAsync(
		string repoIdentity,
		string commitSubject,
		IReadOnlyCollection<string> ruleIds,
		Action<string>? onOutput,
		CancellationToken cancellationToken)
	{
		var path = GetLocalPath(repoIdentity);
		_logger.LogInformation("Committing to a pull request branch in {Path}", path);

		var current = await GetCurrentBranchAsync(repoIdentity, cancellationToken).ConfigureAwait(false);
		if (!string.Equals(current, MainBranch, StringComparison.Ordinal))
		{
			return BranchDelivery.Failed($"Commit & push delivers from {MainBranch}, but {repoIdentity} has '{current}' checked out.");
		}

		var (ok, output) = await RunCommandWithStreamingAsync(path, "git", ["add", "-A"], onOutput, cancellationToken, null).ConfigureAwait(false);
		if (!ok)
		{
			return BranchDelivery.Failed(output);
		}

		var (staged, _) = await RunCommandAsync(path, "git", ["diff", "--cached", "--quiet"], cancellationToken).ConfigureAwait(false);
		var message = staged == 1 ? await DescribeStagedChangeAsync(path, commitSubject, ruleIds, cancellationToken).ConfigureAwait(false) : null;

		(ok, output) = await RunNetworkGitWithRetryAsync(path, ["fetch", "--prune"], onOutput, cancellationToken).ConfigureAwait(false);
		return ok
			? await CommitOnNewBranchAndPushAsync(path, NewGovernanceBranchName(), message, onOutput, cancellationToken).ConfigureAwait(false)
			: BranchDelivery.Failed(output);
	}

	private const string MainBranch = "main";

	private const string OriginMain = "origin/main";

	/// <summary>A unique branch name such as <c>gov/20261128-120000-a1b2c3</c>.</summary>
	internal static string NewGovernanceBranchName()
		=> $"gov/{DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture)}-{Guid.NewGuid().ToString("N")[..6]}";

	private async Task<BranchDelivery> CommitOnNewBranchAndPushAsync(
		string path,
		string branch,
		string? message,
		Action<string>? onOutput,
		CancellationToken cancellationToken)
	{
		// The branch starts at HEAD, so local commits origin lacks come along with the new one.
		var (ok, output) = await RunCommandWithStreamingAsync(path, "git", ["checkout", "-b", branch], onOutput, cancellationToken, null).ConfigureAwait(false);
		if (!ok)
		{
			return BranchDelivery.Failed(output);
		}

		if (message is not null)
		{
			(ok, output) = await RunCommandWithStreamingAsync(path, "git", ["commit", "-m", message], onOutput, cancellationToken, null).ConfigureAwait(false);
			if (!ok)
			{
				await AbandonBranchAsync(path, branch, keepCommits: false, cancellationToken).ConfigureAwait(false);
				return BranchDelivery.Failed(output);
			}
		}

		var ahead = await CountCommitsAsync(path, $"{OriginMain}..HEAD", cancellationToken).ConfigureAwait(false);
		if (ahead is not > 0)
		{
			await AbandonBranchAsync(path, branch, keepCommits: true, cancellationToken).ConfigureAwait(false);
			onOutput?.Invoke(ahead == 0 ? $"ℹ️ Nothing to deliver: the clone has nothing {OriginMain} lacks." : $"❌ Could not compare with {OriginMain}.");
			return ahead == 0 ? BranchDelivery.Nothing : BranchDelivery.Failed($"Could not compare with {OriginMain}.");
		}

		return await PushBranchAsync(path, branch, onOutput, cancellationToken).ConfigureAwait(false);
	}

	private async Task<BranchDelivery> PushBranchAsync(string path, string branch, Action<string>? onOutput, CancellationToken cancellationToken)
	{
		var delivery = await DescribeHeadAsync(path, branch, cancellationToken).ConfigureAwait(false);

		var (ok, output) = await RunNetworkGitWithRetryAsync(path, ["push", "-u", "origin", branch], onOutput, cancellationToken).ConfigureAwait(false);
		if (!ok)
		{
			// Back onto main, so the commit stays visible as unpushed and the next attempt carries it.
			await AbandonBranchAsync(path, branch, keepCommits: true, cancellationToken).ConfigureAwait(false);
			return BranchDelivery.Failed(output);
		}

		await ReturnMainToOriginAsync(path, branch, onOutput, cancellationToken).ConfigureAwait(false);
		return delivery;
	}

	private static async Task<BranchDelivery> DescribeHeadAsync(string path, string branch, CancellationToken cancellationToken)
	{
		var (_, sha) = await RunCommandAsync(path, "git", ["rev-parse", "HEAD"], cancellationToken).ConfigureAwait(false);
		var (_, subject) = await RunCommandAsync(path, "git", ["log", "-1", "--format=%s"], cancellationToken).ConfigureAwait(false);
		var (_, message) = await RunCommandAsync(path, "git", ["log", "-1", "--format=%B"], cancellationToken).ConfigureAwait(false);

		return new BranchDelivery
		{
			Success = true,
			Branch = branch,
			HeadSha = sha.Trim(),
			Subject = subject.Trim(),
			Message = message.Trim()
		};
	}

	/// <summary>
	/// Goes back to main without the branch. With <paramref name="keepCommits"/> main fast-forwards to
	/// it first, so nothing committed is lost.
	/// </summary>
	private static async Task AbandonBranchAsync(string path, string branch, bool keepCommits, CancellationToken cancellationToken)
	{
		await RunCommandAsync(path, "git", ["checkout", MainBranch], cancellationToken).ConfigureAwait(false);

		if (keepCommits)
		{
			await RunCommandAsync(path, "git", ["merge", "--ff-only", branch], cancellationToken).ConfigureAwait(false);
		}

		await RunCommandAsync(path, "git", ["branch", "-D", branch], cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// Puts local main back on origin's main once the branch holding its commits is on origin.
	/// </summary>
	/// <remarks>
	/// <c>reset --keep</c> rather than <c>--hard</c>: it keeps unrelated uncommitted edits, and refuses
	/// rather than overwrite one. The local branch goes because its remote-tracking ref keeps the commit.
	/// </remarks>
	private static async Task ReturnMainToOriginAsync(string path, string branch, Action<string>? onOutput, CancellationToken cancellationToken)
	{
		var (checkout, checkoutOutput) = await RunCommandAsync(path, "git", ["checkout", MainBranch], cancellationToken).ConfigureAwait(false);
		var (reset, resetOutput) = checkout == 0
			? await RunCommandAsync(path, "git", ["reset", "--keep", OriginMain], cancellationToken).ConfigureAwait(false)
			: (checkout, checkoutOutput);

		if (reset != 0)
		{
			onOutput?.Invoke($"⚠️ {branch} is on origin, but local {MainBranch} could not be put back on {OriginMain}: {resetOutput.Trim()}");
			return;
		}

		await RunCommandAsync(path, "git", ["branch", "-D", branch], cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// How many times a git command that talks to the network is attempted before its failure stands.
	/// </summary>
	private const int _networkAttempts = 3;

	/// <summary>
	/// Runs a git command that talks to the network, trying again when it fails the way a flaky
	/// connection does.
	/// </summary>
	/// <remarks>
	/// The commit that precedes a push is local and stays local when the push fails, so a failure that
	/// would have cleared on its own leaves the clone ahead of origin with nothing to push it later.
	/// Only <see cref="IsTransientNetworkFailure"/> is retried: a refusal such as an archived repository
	/// or a rejected push is the same answer every time, and repeating it would only delay saying so.
	/// </remarks>
	internal static async Task<(bool Success, string Output)> RunNetworkGitWithRetryAsync(
		string workingDirectory,
		IReadOnlyList<string> arguments,
		Action<string>? onOutput,
		CancellationToken cancellationToken)
	{
		var attempt = 1;

		while (true)
		{
			var result = await RunCommandWithStreamingAsync(workingDirectory, "git", arguments, onOutput, cancellationToken, null).ConfigureAwait(false);

			if (result.Success || attempt >= _networkAttempts || !IsTransientNetworkFailure(result.Output))
			{
				return result;
			}

			onOutput?.Invoke($"↻ git {arguments[0]} failed on the network; retrying ({attempt + 1} of {_networkAttempts})...");
			await Task.Delay(TimeSpan.FromSeconds(2 * attempt), cancellationToken).ConfigureAwait(false);
			attempt++;
		}
	}

	/// <summary>
	/// Whether a failed git command's output looks like a connection that may work if asked again.
	/// </summary>
	/// <param name="output">Everything the command printed.</param>
	/// <returns>True for name-resolution, timeout and dropped-connection failures; false for anything else.</returns>
	public static bool IsTransientNetworkFailure(string output)
		=> _transientNetworkSignals.Any(signal => output.Contains(signal, StringComparison.OrdinalIgnoreCase));

	private static readonly string[] _transientNetworkSignals =
	[
		"getaddrinfo",
		"Could not resolve host",
		"Connection timed out",
		"Connection reset",
		"Failed to connect to",
		"Recv failure",
		"RPC failed",
		"early EOF",
		"The remote end hung up unexpectedly"
	];
}
