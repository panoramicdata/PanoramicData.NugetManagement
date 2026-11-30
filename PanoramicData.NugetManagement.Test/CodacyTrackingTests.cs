using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// Tests for what the code is allowed to conclude from a 404 on a Codacy repository-scoped listing.
/// </summary>
/// <remarks>
/// Codacy answered the file listing for panoramicdata/ConnectWise.Manage.Api with a 404 while
/// holding the repository — added 2026-09-01, default branch main, enabled — and CQ-03 reported
/// "Codacy does not know this repository — it has not been added". Six of the eleven repositories
/// that failed that way in one sweep answered 200 an hour later, all six of them the batch added on
/// 2026-09-01. A listing 404 therefore does not establish absence, and only the repository endpoint
/// answering 404 for the same name does.
/// <para>
/// That endpoint is case-sensitive — Dell.CloudIQ.Api 404s where Dell.CloudIq.Api does not — so
/// corroborating through it keeps the wrong-casing defect visible rather than tolerating it, which
/// is what the reverted case-insensitive fallback got wrong.
/// </para>
/// </remarks>
public class CodacyTrackingTests(ITestOutputHelper output) : TestWithOutput(output)
{
	private static readonly DateTimeOffset _now = new(2026, 9, 3, 10, 41, 42, TimeSpan.Zero);

	/// <summary>
	/// Resolves a repository's tracking state against stubbed Codacy answers, recording every key the
	/// listing was retried for.
	/// </summary>
	/// <param name="isAdded">Whether the repository endpoint finds the repository.</param>
	/// <param name="retryFinds">Whether a retried listing finds something.</param>
	private sealed class TrackingProbe(bool isAdded, bool retryFinds)
	{
		public List<string> Retried { get; } = [];

		public Task<CodacyTrackingState> ResolveAsync(CodacyRetryWindow window, string key, DateTimeOffset now)
			=> CodacyTracking.ResolveAsync(
				isAddedAsync: _ => Task.FromResult(isAdded),
				retryListingAsync: _ =>
				{
					Retried.Add(key);

					return Task.FromResult(retryFinds);
				},
				window: window,
				key: key,
				now: now,
				cancellationToken: TestContext.Current.CancellationToken);
	}

	private static CodacyRetryWindow HourWindow() => new(TimeSpan.FromHours(1));

	[Fact]
	public async Task ShouldReportNotAdded_WhenTheRepositoryEndpointAlsoAnswers404()
	{
		// The one case that establishes absence: Codacy holds nothing under this exact name.
		var probe = new TrackingProbe(isAdded: false, retryFinds: true);

		var state = await probe.ResolveAsync(HourWindow(), "acme/Absent", _now);

		state.Should().Be(CodacyTrackingState.NotAdded);
		probe.Retried.Should().BeEmpty("a repository Codacy does not hold will not start answering on a retry");
	}

	[Fact]
	public async Task ShouldRetryTheListing_WhenTheRepositoryIsThereAfterAll()
	{
		// The 404 was about something other than absence, so the listing is worth asking again.
		var probe = new TrackingProbe(isAdded: true, retryFinds: true);

		var state = await probe.ResolveAsync(HourWindow(), "acme/Present", _now);

		state.Should().Be(CodacyTrackingState.Listed);
		probe.Retried.Should().HaveCount(1);
	}

	[Fact]
	public async Task ShouldReportAddedButNotListed_WhenTheRetry404sAsWell()
	{
		// Added to Codacy with nothing listed for the branch. CQ-03 has a sentence for exactly this
		// state, and it is the one the reader can act on.
		var probe = new TrackingProbe(isAdded: true, retryFinds: false);

		var state = await probe.ResolveAsync(HourWindow(), "acme/Unanalysed", _now);

		state.Should().Be(CodacyTrackingState.AddedButNotListed);
	}

	[Fact]
	public async Task ShouldNotRetryTwiceWithinTheHour()
	{
		// Three rules ask for the same repository in one sweep. One retry an hour is the whole budget,
		// and the repositories that need it are the ones a retry cannot help quickly anyway.
		var window = HourWindow();
		var probe = new TrackingProbe(isAdded: true, retryFinds: false);

		await probe.ResolveAsync(window, "acme/Unanalysed", _now);
		await probe.ResolveAsync(window, "acme/Unanalysed", _now.AddMinutes(30));
		await probe.ResolveAsync(window, "acme/Unanalysed", _now.AddMinutes(59));

		probe.Retried.Should().HaveCount(1, "the second and third asks fall inside the hour");
		(await probe.ResolveAsync(window, "acme/Unanalysed", _now.AddMinutes(30))).Should().Be(
			CodacyTrackingState.AddedButNotListed,
			"a skipped retry still reports the repository as present");
	}

	[Fact]
	public async Task ShouldRetryAgain_OnceTheHourHasPassed()
	{
		var window = HourWindow();
		var probe = new TrackingProbe(isAdded: true, retryFinds: false);

		await probe.ResolveAsync(window, "acme/Unanalysed", _now);
		await probe.ResolveAsync(window, "acme/Unanalysed", _now.AddHours(1).AddSeconds(1));

		probe.Retried.Should().HaveCount(2);
	}

	[Fact]
	public async Task ShouldBudgetEachRepositorySeparately()
	{
		// A sweep of eighty repositories must not spend one repository's retry on another's behalf.
		var window = HourWindow();
		var probe = new TrackingProbe(isAdded: true, retryFinds: false);

		await probe.ResolveAsync(window, "acme/One", _now);
		await probe.ResolveAsync(window, "acme/Two", _now);
		await probe.ResolveAsync(window, "acme/One", _now);

		probe.Retried.Should().Equal("acme/One", "acme/Two");
	}

	[Fact]
	public void ShouldKeepTheWholeHourForOneCaller_WhenManyThreadsAskAtOnce()
	{
		// Every rule in a parallel sweep reaches the window at once, and a check-then-record that is
		// not atomic hands all of them the retry.
		var window = HourWindow();
		var granted = 0;

		Parallel.For(0, 64, _ =>
		{
			if (window.TryBeginRetry("acme/One", _now))
			{
				Interlocked.Increment(ref granted);
			}
		});

		granted.Should().Be(1);
	}
}
