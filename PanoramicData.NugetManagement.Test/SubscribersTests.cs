using PanoramicData.NugetManagement.Web.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// Tests for the subscribe-and-dispose replacement for the services' public events: the Razor
/// components subscribe in their setup and must be able to stop on dispose, exactly as
/// <c>-=</c> did.
/// </summary>
public class SubscribersTests(ITestOutputHelper output) : TestWithOutput(output)
{
	[Fact]
	public void Notify_CallsEverySubscriberInOrder()
	{
		var subscribers = new Subscribers<int>();
		var calls = new List<string>();
		using var first = subscribers.Add(value => calls.Add($"first:{value}"));
		using var second = subscribers.Add(value => calls.Add($"second:{value}"));

		subscribers.Notify(7);

		calls.Should().Equal("first:7", "second:7");
	}

	[Fact]
	public void Dispose_StopsNotifications()
	{
		var subscribers = new Subscribers<int>();
		var count = 0;
		var subscription = subscribers.Add(_ => count++);

		subscribers.Notify(1);
		subscription.Dispose();
		subscribers.Notify(2);

		count.Should().Be(1);
		subscribers.Any.Should().BeFalse();
	}

	[Fact]
	public void Dispose_Twice_IsHarmlessAndLeavesOthersSubscribed()
	{
		var subscribers = new Subscribers<int>();
		var kept = 0;
		var removed = subscribers.Add(_ => { });
		using var other = subscribers.Add(_ => kept++);

		removed.Dispose();
		removed.Dispose();
		subscribers.Notify(1);

		kept.Should().Be(1);
		subscribers.Any.Should().BeTrue();
	}

	[Fact]
	public void Notify_SubscriberMayUnsubscribeWhileBeingCalled()
	{
		var subscribers = new Subscribers<int>();
		var calls = 0;
		IDisposable? self = null;
		self = subscribers.Add(_ =>
		{
			calls++;
			self!.Dispose();
		});

		subscribers.Notify(1);
		subscribers.Notify(2);

		calls.Should().Be(1);
	}

	[Fact]
	public void Notify_WithNoSubscribers_DoesNothing()
	{
		var subscribers = new Subscribers<int>();

		var act = () => subscribers.Notify(1);

		act.Should().NotThrow();
		subscribers.Any.Should().BeFalse();
	}

	[Fact]
	public void Notify_ThrowingSubscriber_PropagatesLikeAnEventDid()
	{
		var subscribers = new Subscribers<int>();
		var laterCalled = false;
		using var thrower = subscribers.Add(_ => throw new InvalidOperationException("boom"));
		using var later = subscribers.Add(_ => laterCalled = true);

		var act = () => subscribers.Notify(1);

		act.Should().Throw<InvalidOperationException>();
		laterCalled.Should().BeFalse();
	}

	[Fact]
	public void Add_NullHandler_Throws()
	{
		var act = () => new Subscribers<int>().Add(null!);

		act.Should().Throw<ArgumentNullException>();
	}

	[Fact]
	public void Parameterless_NotifyCallsSubscribersUntilDisposed()
	{
		var subscribers = new Subscribers();
		var count = 0;
		var subscription = subscribers.Add(() => count++);

		subscribers.Notify();
		subscription.Dispose();
		subscribers.Notify();

		count.Should().Be(1);
		subscribers.Any.Should().BeFalse();
	}

	[Fact]
	public void UiConsoleLogSink_Subscribe_TracksSubscribersUntilDisposed()
	{
		var sink = new UiConsoleLogSink();
		sink.HasSubscribers.Should().BeFalse();

		var subscription = sink.Subscribe(_ => { });
		sink.HasSubscribers.Should().BeTrue();

		subscription.Dispose();
		sink.HasSubscribers.Should().BeFalse();
	}
}
