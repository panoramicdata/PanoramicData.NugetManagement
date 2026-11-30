namespace PanoramicData.NugetManagement.Services;

/// <summary>
/// An open pull request the app opened to deliver a governance change.
/// </summary>
/// <param name="Number">The pull request number.</param>
/// <param name="Url">The pull request on GitHub.</param>
/// <param name="HeadRef">Its governance branch, such as <c>gov/20261128-120000-a1b2c3</c>.</param>
/// <param name="RuleIds">The rules its body names in the <see cref="GovernanceCommitMessage.TrailerKey"/> trailer.</param>
public sealed record GovernancePullRequest(
	int Number,
	string Url,
	string HeadRef,
	IReadOnlyList<string> RuleIds);

/// <summary>
/// Reads the governance pull requests still open on a repository.
/// </summary>
/// <remarks>
/// Read-only, and apart from <see cref="IGitHubWriteApi"/> for the reason that port gives: the write
/// slice stays the only thing that can change GitHub.
/// </remarks>
public interface IGovernancePullRequestSource
{
	/// <summary>
	/// The open pull requests into main whose head is a <c>gov/</c> branch and whose body names at least
	/// one rule.
	/// </summary>
	/// <param name="owner">The repository owner.</param>
	/// <param name="name">The repository name.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <returns>The pull requests; empty when there are none.</returns>
	/// <exception cref="InvalidOperationException">GitHub's answer could not be read.</exception>
	Task<IReadOnlyList<GovernancePullRequest>> GetOpenAsync(
		string owner,
		string name,
		CancellationToken cancellationToken);
}
