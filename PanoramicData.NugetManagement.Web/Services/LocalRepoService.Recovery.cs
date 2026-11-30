using System.Globalization;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The members of <see cref="LocalRepoService"/> that free a clone whose main is stuck.</summary>
public partial class LocalRepoService
{
	/// <summary>
	/// Where a clone's main stands against origin's, when Sync has to deal with it before fast-forwarding.
	/// </summary>
	/// <param name="Ahead">Commits local main has that origin's main lacks.</param>
	/// <param name="Behind">Commits origin's main has that local main lacks.</param>
	/// <param name="Unsaved">Local commits on no origin branch at all, which only this clone holds.</param>
	internal sealed record StrandedMain(int Ahead, int Behind, int Unsaved);

	/// <summary>
	/// Whether local main needs freeing before Sync can fast-forward it: it has diverged from origin's,
	/// or every commit it is ahead by is already on an origin branch.
	/// </summary>
	/// <remarks>
	/// Diverged is the stuck state: a governance branch push failed, its commit stayed on local main, and
	/// another pull request has merged since, so the fast-forward fails, Commit &amp; push refuses as
	/// behind, and Fix says run Sync. Ahead with commits already on origin is a delivery whose reset
	/// failed; carrying them again would put the same change on a second pull request. Ahead with commits
	/// only this clone holds is left alone, because Commit &amp; push still delivers those.
	/// </remarks>
	internal static bool IsStranded(StrandedMain main)
		=> main.Ahead > 0 && (main.Behind > 0 || main.Unsaved == 0);

	/// <summary>A unique branch name such as <c>gov/recovered-20261128-120000-a1b2c3</c>.</summary>
	internal static string NewRecoveredBranchName()
		=> $"gov/recovered-{DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}-{Guid.NewGuid().ToString("N")[..6]}";

	/// <summary>
	/// Frees a stuck main, never by rebasing: the local commits may be another session's or a person's
	/// own, so they are pushed to a <c>gov/recovered-</c> branch where nothing can lose them, and only then
	/// is main put back on origin's with <c>reset --keep</c>, which refuses rather than lose an
	/// uncommitted edit.
	/// </summary>
	/// <returns>Whether Sync may go on, and what was done, for the Sync result; empty when nothing was needed.</returns>
	private async Task<(bool Proceed, string Report)> RecoverStrandedMainAsync(
		string path,
		string repoIdentity,
		Action<string>? onOutput,
		CancellationToken cancellationToken)
	{
		var main = await ReadStrandedMainAsync(path, cancellationToken).ConfigureAwait(false);
		if (main is null || !IsStranded(main))
		{
			return (true, string.Empty);
		}

		var (saved, savedReport) = main.Unsaved > 0
			? await SaveStrandedCommitsAsync(path, repoIdentity, main, onOutput, cancellationToken).ConfigureAwait(false)
			: (true, $"Local {MainBranch} was {main.Ahead} commit(s) ahead of {OriginMain} with all of them already on an origin branch, so nothing needed saving.");

		var (proceed, report) = saved
			? await LevelMainAsync(path, savedReport, cancellationToken).ConfigureAwait(false)
			: (false, savedReport);

		_logger.LogWarning("Freed a stuck main in {Path}: {Report}", path, report);
		onOutput?.Invoke(report);
		return (proceed, report);
	}

	private static async Task<StrandedMain?> ReadStrandedMainAsync(string path, CancellationToken cancellationToken)
	{
		var (branchExit, branch) = await RunCommandAsync(path, "git", ["branch", "--show-current"], cancellationToken).ConfigureAwait(false);
		if (branchExit != 0 || !string.Equals(branch.Trim(), MainBranch, StringComparison.Ordinal))
		{
			return null;
		}

		var ahead = await CountCommitsAsync(path, $"{OriginMain}..HEAD", cancellationToken).ConfigureAwait(false);
		var behind = await CountCommitsAsync(path, $"HEAD..{OriginMain}", cancellationToken).ConfigureAwait(false);
		var (unsavedExit, unsaved) = await RunCommandAsync(path, "git", ["rev-list", "--count", "HEAD", "--not", "--remotes=origin"], cancellationToken).ConfigureAwait(false);

		return ahead is { } a && behind is { } b && unsavedExit == 0 && int.TryParse(unsaved.Trim(), out var u)
			? new StrandedMain(a, b, u)
			: null;
	}

	private static async Task<(bool Saved, string Report)> SaveStrandedCommitsAsync(
		string path,
		string repoIdentity,
		StrandedMain main,
		Action<string>? onOutput,
		CancellationToken cancellationToken)
	{
		var branch = NewRecoveredBranchName();
		var situation = $"Local {MainBranch} had {main.Unsaved} commit(s) on no origin branch and was {main.Behind} behind {OriginMain}.";

		var (created, createOutput) = await RunCommandAsync(path, "git", ["branch", branch, "HEAD"], cancellationToken).ConfigureAwait(false);
		if (created != 0)
		{
			return (false, $"❌ {situation} They could not be put on a branch ({createOutput.Trim()}), so {MainBranch} was left as it is.");
		}

		var (pushed, pushOutput) = await RunNetworkGitWithRetryAsync(path, ["push", "origin", branch], onOutput, cancellationToken).ConfigureAwait(false);

		// The local branch goes either way: on success origin's copy keeps the commits, and on failure
		// local main still has them.
		await RunCommandAsync(path, "git", ["branch", "-D", branch], cancellationToken).ConfigureAwait(false);

		return pushed
			? (true, $"♻️ {situation} They are saved on {branch}; open a pull request from it if they are still wanted: https://github.com/{repoIdentity}/compare/{MainBranch}...{branch}?expand=1")
			: (false, $"❌ {situation} They could not be pushed to {branch} ({pushOutput.Trim()}), so {MainBranch} was left as it is.");
	}

	private static async Task<(bool Levelled, string Report)> LevelMainAsync(string path, string savedReport, CancellationToken cancellationToken)
	{
		var (reset, resetOutput) = await RunCommandAsync(path, "git", ["reset", "--keep", OriginMain], cancellationToken).ConfigureAwait(false);

		return reset == 0
			? (true, $"{savedReport} Local {MainBranch} is back on {OriginMain}.")
			: (false, $"{savedReport} ⚠️ Local {MainBranch} was not put back on {OriginMain}, because uncommitted changes would have been lost ({resetOutput.Trim()}). Commit or clear them, then Sync again.");
	}
}
