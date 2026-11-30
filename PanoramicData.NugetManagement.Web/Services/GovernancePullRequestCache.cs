using System.Collections.Concurrent;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>
/// What asking for a repository's open governance pull requests produced.
/// </summary>
/// <param name="Succeeded">Whether GitHub answered.</param>
/// <param name="PullRequests">The open governance pull requests; empty when there are none or GitHub did not answer.</param>
/// <param name="Error">Why GitHub did not answer, when it did not.</param>
public sealed record GovernancePullRequestLookup(
	bool Succeeded,
	IReadOnlyList<GovernancePullRequest> PullRequests,
	string? Error);

/// <summary>
/// Where a Commit &amp; push looks for pull requests already carrying the same fix.
/// </summary>
/// <param name="Cache">The answers already held.</param>
/// <param name="Source">Asks GitHub when the cache has no fresh answer.</param>
public sealed record GovernancePullRequestCheck(
	GovernancePullRequestCache Cache,
	IGovernancePullRequestSource Source);

/// <summary>
/// The governance pull requests still open on each repository, as last asked, so a rule whose fix waits
/// on one is treated as pending rather than fixed and delivered again.
/// </summary>
/// <remarks>
/// Local main goes back to origin's as soon as a governance pull request is opened, so the rule keeps
/// failing locally until that pull request merges. Without this, the next sweep or autopilot pass fixes
/// it again and opens a second pull request. An answer is kept for <see cref="FreshFor"/>, so a sweep
/// fixing several rules on one repository asks GitHub once, and every pull request the app opens is
/// written through, so it is pending from that moment without waiting for another query.
/// </remarks>
public sealed class GovernancePullRequestCache(TimeProvider time)
{
	/// <summary>How long an answer is trusted before GitHub is asked again.</summary>
	public static TimeSpan FreshFor { get; } = TimeSpan.FromMinutes(5);

	private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>
	/// The open governance pull requests on a repository, from the cache while fresh, otherwise from
	/// GitHub. A failure is reported, not cached.
	/// </summary>
	/// <param name="source">Asks GitHub.</param>
	/// <param name="repoIdentity">The repository, as owner/name.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	public async Task<GovernancePullRequestLookup> FindAsync(
		IGovernancePullRequestSource source,
		string repoIdentity,
		CancellationToken cancellationToken)
	{
		if (_entries.TryGetValue(repoIdentity, out var held) && time.GetUtcNow() - held.AskedAt < FreshFor)
		{
			return new GovernancePullRequestLookup(true, held.PullRequests, null);
		}

		var slash = repoIdentity.IndexOf('/', StringComparison.Ordinal);

		try
		{
			var open = await source
				.GetOpenAsync(repoIdentity[..slash], repoIdentity[(slash + 1)..], cancellationToken)
				.ConfigureAwait(false);

			_entries[repoIdentity] = new Entry(time.GetUtcNow(), open);
			return new GovernancePullRequestLookup(true, open, null);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			return new GovernancePullRequestLookup(false, [], ex.Message);
		}
	}

	/// <summary>Remembers a governance pull request the app has just opened.</summary>
	/// <param name="repoIdentity">The repository, as owner/name.</param>
	/// <param name="pullRequest">The pull request.</param>
	public void Record(string repoIdentity, GovernancePullRequest pullRequest)
		=> _entries.AddOrUpdate(
			repoIdentity,
			_ => new Entry(time.GetUtcNow(), [pullRequest]),
			(_, held) => held with { PullRequests = [.. held.PullRequests.Where(pr => pr.Number != pullRequest.Number), pullRequest] });

	/// <summary>
	/// The pull requests that between them hold every one of the rules, or none when any rule is on no
	/// open pull request.
	/// </summary>
	/// <param name="open">The open governance pull requests.</param>
	/// <param name="ruleIds">The rules a change applies.</param>
	public static IReadOnlyList<GovernancePullRequest> Covering(
		IReadOnlyList<GovernancePullRequest> open,
		IReadOnlyCollection<string> ruleIds)
	{
		var holders = ruleIds
			.Select(rule => open.FirstOrDefault(pr => pr.RuleIds.Contains(rule, StringComparer.OrdinalIgnoreCase)))
			.ToList();

		return holders.Count == 0 || holders.Contains(null)
			? []
			: [.. holders.OfType<GovernancePullRequest>().DistinctBy(pr => pr.Number).OrderBy(pr => pr.Number)];
	}

	/// <summary>One line naming the pull requests, such as <c>pending pull request #5</c>.</summary>
	/// <param name="pending">The pull requests.</param>
	public static string Describe(IReadOnlyList<GovernancePullRequest> pending)
		=> $"pending pull request {string.Join(", ", pending.Select(pr => $"#{pr.Number}"))} ({string.Join(", ", pending.Select(pr => pr.Url))})";

	private sealed record Entry(DateTimeOffset AskedAt, IReadOnlyList<GovernancePullRequest> PullRequests);
}
