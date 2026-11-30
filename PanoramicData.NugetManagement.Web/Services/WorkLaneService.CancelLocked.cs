using System.Globalization;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The cancellocked members of <see cref="WorkLaneService"/>.</summary>
public partial class WorkLaneService
{
	private void CancelLocked(string id)
	{
		foreach (var lane in _lanes.Values.ToList())
		{
			var item = lane.Items.Find(i => i.Id == id);
			if (item is null)
			{
				continue;
			}

			if (item.State == WorkItemState.Running)
			{
				item.State = WorkItemState.Cancelling;
				if (_tokenSources.TryGetValue(id, out var source))
				{
					source.Cancel();
				}
			}
			else if (item.State == WorkItemState.Pending)
			{
				item.State = WorkItemState.Cancelled;
				lane.Items.Remove(item);
				RemoveLaneIfEmptyLocked(lane);
			}

			return;
		}
	}

	private void RemoveLaneIfEmptyLocked(WorkLane lane)
	{
		if (lane.Items.Count == 0 && !lane.IsRunning)
		{
			_lanes.Remove(lane.Key);
		}
	}

	/// <summary>
	/// Everything outstanding, in a form that can be written to disk. A running item is recorded as
	/// having been running so that it can be cleaned up rather than resumed.
	/// </summary>
	/// <remarks>
	/// <see cref="WorkItemState.Cancelling"/> is deliberately excluded. It is work the user has
	/// explicitly stopped and which is only still present because it has yet to unwind; saving it
	/// would resurrect it on the next start, which is the one outcome the user has already ruled out.
	/// </remarks>
	public IReadOnlyList<PersistedWorkItem> Snapshot()
	{
		lock (_lock)
		{
			return
			[
				.. _lanes.Values
					.SelectMany(lane => lane.Items)
					.Where(i => i.State is WorkItemState.Pending or WorkItemState.Running)
					.Select(i => new PersistedWorkItem(
						i.Title,
						i.Descriptor,
						i.DedupKey,
						i.Step,
						i.ConsoleNodeKey,
						i.State is WorkItemState.Running))
			];
		}
	}

	/// <summary>
	/// Puts saved work back into its lanes at startup. Nothing is resumed mid-run: an item that was
	/// executing comes back pending and flagged, so the runner cleans its working tree first.
	/// </summary>
	/// <param name="items">What was saved.</param>
	public void Restore(IReadOnlyList<PersistedWorkItem> items)
	{
		foreach (var saved in items)
		{
			// Deduplication is judged once, when a request is first made. A snapshot already reflects
			// that judgement — a running item and a pending item sharing a dedup key were deliberately
			// both kept — so replaying it must not re-run the fold and silently drop the second one.
			Enqueue(
				saved.Title,
				saved.Descriptor,
				saved.DedupKey,
				saved.Step,
				saved.ConsoleNodeKey,
				wasInterrupted: saved.WasRunning,
				foldDuplicates: false);
		}
	}

	private WorkLane GetOrAddLane(WorkDescriptor descriptor)
	{
		var key = descriptor.LaneKey;
		if (_lanes.TryGetValue(key, out var lane))
		{
			return lane;
		}

		lane = new WorkLane
		{
			Key = key,
			Organization = descriptor.Organization,
			RepositoryFullName = descriptor.RepositoryFullName,
			Sequence = ++_nextLaneSequence
		};

		_lanes[key] = lane;
		return lane;
	}
}
