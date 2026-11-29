using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>
/// Remembers every work item the lanes have shown, including after they finish.
/// </summary>
/// <remarks>
/// <see cref="WorkLaneService"/> drops an item the moment it completes, which is the right thing for the
/// tree and the wrong thing for anyone who wants to know how it went. Holding the item itself, not a
/// copy, keeps its live transcript readable afterwards. Bounded, because a long estate sweep would
/// otherwise keep every transcript it ever produced.
/// </remarks>
public sealed class AgentWorkObserver
{
	private const int Capacity = 1000;

	private readonly Lock _gate = new();
	private readonly List<WorkItem> _seen = [];
	private readonly HashSet<string> _ids = [];

	/// <summary>Starts watching the lanes.</summary>
	/// <param name="lanes">The lanes to watch.</param>
	public AgentWorkObserver(WorkLaneService lanes)
	{
		lanes.Changed += () => Capture(lanes);
		Capture(lanes);
	}

	/// <summary>Every item seen, oldest first.</summary>
	public IReadOnlyList<WorkItem> Items => Snapshot();

	private List<WorkItem> Snapshot()
	{
		lock (_gate)
		{
			return [.. _seen];
		}
	}

	/// <summary>One item by id, or null.</summary>
	/// <param name="id">The work item id.</param>
	public WorkItem? Find(string id)
	{
		lock (_gate)
		{
			return _seen.FirstOrDefault(item => item.Id == id);
		}
	}

	private void Capture(WorkLaneService lanes)
	{
		lock (_gate)
		{
			foreach (var item in lanes.Lanes.SelectMany(lane => lane.Items))
			{
				if (_ids.Add(item.Id))
				{
					_seen.Add(item);
				}
			}

			while (_seen.Count > Capacity)
			{
				_ids.Remove(_seen[0].Id);
				_seen.RemoveAt(0);
			}
		}
	}
}
