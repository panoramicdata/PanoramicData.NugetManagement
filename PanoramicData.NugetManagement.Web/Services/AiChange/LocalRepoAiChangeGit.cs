namespace PanoramicData.NugetManagement.Web.Services.AiChange;

/// <summary>
/// <see cref="IAiChangeGit"/> over a clone on disk.
/// </summary>
/// <param name="clonePath">The clone's working directory.</param>
/// <param name="expectedIdentity">
/// The repository, as <c>owner/name</c>, that the clone must hold. Null skips the check, which is for
/// tests against a local remote that has no GitHub identity.
/// </param>
public sealed partial class LocalRepoAiChangeGit(string clonePath, string? expectedIdentity = null) : IAiChangeGit
{
	/// <summary>
	/// Confirms the clone's origin is the repository the caller thinks it is.
	/// </summary>
	/// <remarks>
	/// The pipeline pushes, opens a pull request and merges against the caller's repository, on the
	/// strength of tests run in this directory. A directory holding some other repository would make that
	/// evidence about the wrong code, so it is refused before anything is created.
	/// </remarks>
	private async Task<string?> IdentityRefusalAsync(CancellationToken cancellationToken)
	{
		if (expectedIdentity is null)
		{
			return null;
		}

		var (ok, url) = await GitAsync(["remote", "get-url", "origin"], cancellationToken).ConfigureAwait(false);
		var actual = ok ? LocalRepoService.ParseRepoIdentity(url) : null;

		if (actual is null)
		{
			return $"the clone's origin is not a GitHub remote, so it cannot be confirmed to hold {expectedIdentity}.";
		}

		return string.Equals(actual, expectedIdentity, StringComparison.OrdinalIgnoreCase)
			? null
			: $"the clone holds {actual}, not {expectedIdentity}.";
	}

	/// <summary>
	/// Why the clone cannot be worked on yet: it is not the expected repository, or not on main.
	/// </summary>
	private async Task<string?> IdentityAndBranchRefusalAsync(CancellationToken cancellationToken)
	{
		if (await IdentityRefusalAsync(cancellationToken).ConfigureAwait(false) is { } identityProblem)
		{
			return identityProblem;
		}

		var (ok, branch) = await GitAsync(["rev-parse", "--abbrev-ref", "HEAD"], cancellationToken).ConfigureAwait(false);

		return !ok || branch.Trim() != "main" ? $"the clone is on '{branch.Trim()}', not main." : null;
	}

	/// <inheritdoc />
	public async Task<string?> RefusalAsync(CancellationToken cancellationToken)
	{
		if (await IdentityAndBranchRefusalAsync(cancellationToken).ConfigureAwait(false) is { } startProblem)
		{
			return startProblem;
		}

		var (statusOk, status) = await GitAsync(["status", "--porcelain"], cancellationToken).ConfigureAwait(false);

		if (!statusOk || status.Trim().Length > 0)
		{
			return "the clone has uncommitted changes.";
		}

		var (ok, output) = await LocalRepoService
			.RunNetworkGitWithRetryAsync(clonePath, ["pull", "--ff-only"], null, cancellationToken)
			.ConfigureAwait(false);

		return ok ? null : $"main could not be fast-forwarded: {output}";
	}
}
