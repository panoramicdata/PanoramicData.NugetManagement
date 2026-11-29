namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>
/// The subscriber list behind a service's <c>Subscribe</c> method: hands out a disposable per
/// subscription and calls every current subscriber, in subscription order, on the caller's thread.
/// </summary>
/// <remarks>
/// This replaces a public event. Subscribers are called exactly as a multicast delegate would call
/// them, so an exception in one propagates to the notifier and the later ones are skipped, and
/// disposing a subscription twice is harmless. Notification works from a snapshot, so a subscriber
/// may unsubscribe while it is being called.
/// </remarks>
/// <typeparam name="T">What each notification carries.</typeparam>
public sealed class Subscribers<T>
{
	private readonly Lock _gate = new();
	private Subscription[] _subscriptions = [];

	/// <summary>True when at least one subscriber is registered.</summary>
	public bool Any => Volatile.Read(ref _subscriptions).Length > 0;

	/// <summary>Registers a subscriber; dispose the result to stop receiving notifications.</summary>
	public IDisposable Add(Action<T> handler)
	{
		ArgumentNullException.ThrowIfNull(handler);
		var subscription = new Subscription(this, handler);
		lock (_gate)
		{
			_subscriptions = [.. _subscriptions, subscription];
		}

		return subscription;
	}

	/// <summary>Calls every current subscriber with <paramref name="value"/>.</summary>
	public void Notify(T value)
	{
		foreach (var subscription in Volatile.Read(ref _subscriptions))
		{
			subscription.Handler(value);
		}
	}

	private void Remove(Subscription subscription)
	{
		lock (_gate)
		{
			_subscriptions = [.. _subscriptions.Where(s => !ReferenceEquals(s, subscription))];
		}
	}

	private sealed class Subscription(Subscribers<T> owner, Action<T> handler) : IDisposable
	{
		public Action<T> Handler { get; } = handler;

		public void Dispose() => owner.Remove(this);
	}
}

/// <summary>
/// <see cref="Subscribers{T}"/> for notifications that carry nothing.
/// </summary>
public sealed class Subscribers
{
	private readonly Subscribers<bool> _inner = new();

	/// <summary>True when at least one subscriber is registered.</summary>
	public bool Any => _inner.Any;

	/// <summary>Registers a subscriber; dispose the result to stop receiving notifications.</summary>
	public IDisposable Add(Action handler)
	{
		ArgumentNullException.ThrowIfNull(handler);
		return _inner.Add(_ => handler());
	}

	/// <summary>Calls every current subscriber.</summary>
	public void Notify() => _inner.Notify(true);
}
