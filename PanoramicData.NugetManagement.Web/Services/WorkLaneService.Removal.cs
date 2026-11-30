using System.Globalization;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The removal members of <see cref="WorkLaneService"/>.</summary>
public partial class WorkLaneService
{
	/// <summary>Removes a pending item. A running item is left to <see cref="Cancel"/>, which unwinds it.</summary>
	/// <param name="id">The item's identifier.</param>
	public void Remove(string id)
	{
		lock (_lock)
		{
			foreach (var lane in _lanes.Values.ToList())
			{
				var pending = lane.Items.Find(i => i.Id == id && i.State == WorkItemState.Pending);
				if (pending is null)
				{
					continue;
				}

				pending.State = WorkItemState.Cancelled;
				lane.Items.Remove(pending);
				RemoveLaneIfEmptyLocked(lane);
				break;
			}
		}

		RaiseChanged();
		RaiseQueueChanged();
	}

	/// <summary>Stops everything in one lane.</summary>
	/// <param name="laneKey">The lane to clear.</param>
	public void CancelLane(string laneKey)
	{
		lock (_lock)
		{
			if (_lanes.TryGetValue(laneKey, out var lane))
			{
				foreach (var item in lane.Items.ToList())
				{
					CancelLocked(item.Id);
				}
			}
		}

		RaiseChanged();
		RaiseQueueChanged();
	}

	/// <summary>
	/// Stops everything in every lane belonging to an organisation — its own lane and its
	/// repositories'. What the organisation node's "stop all" offers, now that a bulk action is many
	/// items rather than one.
	/// </summary>
	/// <param name="organization">The organisation to clear.</param>
	public void CancelUnder(string organization)
	{
		lock (_lock)
		{
			foreach (var lane in _lanes.Values
				.Where(l => string.Equals(l.Organization, organization, StringComparison.OrdinalIgnoreCase))
				.ToList())
			{
				foreach (var item in lane.Items.ToList())
				{
					CancelLocked(item.Id);
				}
			}
		}

		RaiseChanged();
		RaiseQueueChanged();
	}

	/// <summary>
	/// Raises one event, calling each subscriber inside its own try/catch.
	/// </summary>
	/// <remarks>
	/// A subscriber that throws must not take the lane service — or the process — with it. These
	/// events are raised from three places that all treat an escaping exception as fatal: the runner's
	/// claim loop, where it faults the <c>BackgroundService</c> and, under the default
	/// <c>BackgroundServiceExceptionBehavior.StopHost</c>, shuts down the web application; a
	/// <c>Progress&lt;T&gt;</c> callback, where it is unhandled on a thread-pool thread and terminates
	/// the process; and the <c>finally</c> of a completing item, where it would stop
	/// <c>ItemCompleted</c> ever firing and leave every open circuit stale.
	/// <para>
	/// The realistic thrower is a circuit that has just been disposed: <c>Changed</c> captures its
	/// invocation list before calling into it, so a handler unsubscribed mid-raise still runs, and
	/// anything it touches — a disposed timer, say — throws. Calling subscribers individually also
	/// means one bad circuit does not deprive the others of the event.
	/// </para>
	/// </remarks>
	/// <param name="handlers">The event's current subscribers, or null when there are none.</param>
	/// <param name="eventName">Which event this is, for the log line.</param>
	private void Raise(Action? handlers, string eventName)
	{
		if (handlers is null)
		{
			return;
		}

		foreach (var handler in handlers.GetInvocationList())
		{
			try
			{
				((Action)handler)();
			}
			catch (Exception ex)
			{
				logger?.LogError(ex, "A {Event} subscriber threw; the lanes carried on regardless.", eventName);
			}
		}
	}

	/// <summary>Raises <see cref="Changed"/> without trusting its subscribers.</summary>
	private void RaiseChanged() => Raise(Changed, nameof(Changed));

	/// <summary>Raises <see cref="QueueChanged"/> without trusting its subscribers.</summary>
	private void RaiseQueueChanged() => Raise(QueueChanged, nameof(QueueChanged));
}
