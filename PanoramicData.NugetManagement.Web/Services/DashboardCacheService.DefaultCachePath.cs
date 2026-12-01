using System.Text.Json;
using System.Text.Json.Serialization;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The defaultcachepath members of <see cref="DashboardCacheService"/>.</summary>
public partial class DashboardCacheService
{
	private List<RepositoryDashboardRow>? _cachedRows;
	private List<UngovernedPackage> _ungovernedPackages = [];
	private DateTimeOffset _lastRefreshUtc = DateTimeOffset.MinValue;

	/// <summary>
	/// The cache file's location under the user's local application data.
	/// </summary>
	public static string DefaultCachePath() => Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
		"PanoramicData.NugetManagement",
		"dashboard-cache.json");

	/// <summary>
	/// Gets the cached dashboard rows, or null if no cache exists.
	/// </summary>
	/// <remarks>
	/// A snapshot of the list, not the list itself. The caller walks it outside the lock — a tree
	/// rebuild is one long enumeration on the UI thread — while up to twenty runner threads upsert and
	/// remove rows. Handing over the live list meant an append during that walk threw
	/// <see cref="InvalidOperationException"/>, and an unhandled exception on a render kills the whole
	/// Blazor circuit rather than just the frame.
	/// <para>
	/// Shallow by design: the row objects stay shared, because that is how work in flight reports its
	/// results — an executor sets <c>row.Assessment</c> and the next render shows it. Only the
	/// list's own structure is private to the caller.
	/// </para>
	/// </remarks>
	public List<RepositoryDashboardRow>? GetCachedRows()
	{
		lock (_lock)
		{
			return _cachedRows is null ? null : [.. _cachedRows];
		}
	}

	/// <summary>
	/// Updates the cached rows and refresh timestamp, then persists to disk.
	/// Called when a full refresh cycle completes.
	/// </summary>
	public void Update(List<RepositoryDashboardRow> rows)
	{
		lock (_lock)
		{
			_cachedRows = rows;
			_lastRefreshUtc = DateTimeOffset.UtcNow;
		}

		SaveToDisk();
	}

	/// <summary>
	/// Sets the cached rows without updating the refresh timestamp.
	/// Used for incremental updates (e.g. after discovering packages but before full assessment).
	/// </summary>
	public void SetRows(List<RepositoryDashboardRow> rows)
	{
		lock (_lock)
		{
			_cachedRows = rows;
		}
	}

	/// <summary>
	/// Gets a single cached row by repository full name.
	/// </summary>
	/// <param name="repositoryFullName">The repository, as "owner/name".</param>
	public RepositoryDashboardRow? GetRow(string repositoryFullName)
	{
		lock (_lock)
		{
			return _cachedRows?.FirstOrDefault(r =>
				string.Equals(r.RepositoryFullName, repositoryFullName, StringComparison.OrdinalIgnoreCase));
		}
	}

	/// <summary>
	/// The cached repository whose packages include the given id, or null when none does.
	/// </summary>
	/// <remarks>
	/// For callers that still hold a package id — a remediation prompt, a deep link — now that the row
	/// they want is keyed on the repository that publishes it.
	/// </remarks>
	/// <param name="packageId">The NuGet package identifier.</param>
	public RepositoryDashboardRow? GetRowByPackageId(string packageId)
	{
		lock (_lock)
		{
			return _cachedRows?.FirstOrDefault(row => row.Packages
				.Any(package => string.Equals(package.PackageId, packageId, StringComparison.OrdinalIgnoreCase)));
		}
	}

	/// <summary>
	/// The packages that belong to no repository we govern, and why.
	/// </summary>
	public IReadOnlyList<UngovernedPackage> GetUngovernedPackages()
	{
		lock (_lock)
		{
			return [.. _ungovernedPackages];
		}
	}

	/// <summary>
	/// Replaces the ungoverned packages recorded by the last discovery.
	/// </summary>
	/// <param name="packages">The packages that belong to no repository we govern.</param>
	public void SetUngovernedPackages(List<UngovernedPackage> packages)
	{
		lock (_lock)
		{
			_ungovernedPackages = packages;
		}
	}

	/// <summary>
	/// Inserts or replaces a single cached row by repository full name and persists to disk.
	/// </summary>
	public void UpsertRow(RepositoryDashboardRow row)
	{
		lock (_lock)
		{
			_cachedRows ??= [];

			var index = _cachedRows.FindIndex(existing =>
				string.Equals(existing.RepositoryFullName, row.RepositoryFullName, StringComparison.OrdinalIgnoreCase));

			if (index >= 0)
			{
				_cachedRows[index] = row;
			}
			else
			{
				_cachedRows.Add(row);
			}

			_lastRefreshUtc = DateTimeOffset.UtcNow;
		}

		SaveToDisk();
	}

	/// <summary>
	/// Notifies that a single row's assessment was updated — persists to disk.
	/// </summary>
	public void NotifyRowUpdated()
	{
		lock (_lock)
		{
			_lastRefreshUtc = DateTimeOffset.UtcNow;
		}

		SaveToDisk();
	}

	/// <summary>
	/// Removes a row by repository full name from the cache and persists to disk.
	/// Returns true if the row was found and removed.
	/// </summary>
	public bool RemoveRow(string repositoryFullName)
	{
		bool removed;
		lock (_lock)
		{
			if (_cachedRows is null)
			{
				return false;
			}

			removed = _cachedRows.RemoveAll(r =>
				string.Equals(r.RepositoryFullName, repositoryFullName, StringComparison.OrdinalIgnoreCase)) > 0;

			if (removed)
			{
				_lastRefreshUtc = DateTimeOffset.UtcNow;
			}
		}

		if (removed)
		{
			_logger.LogInformation("Removed repository '{RepositoryFullName}' from cache", repositoryFullName);
			SaveToDisk();
		}

		return removed;
	}

	private void SaveToDisk()
	{
		try
		{
			List<RepositoryDashboardRow>? rows;
			List<UngovernedPackage> ungoverned;
			DateTimeOffset ts;

			lock (_lock)
			{
				rows = _cachedRows;
				ungoverned = _ungovernedPackages;
				ts = _lastRefreshUtc;
			}

			if (rows is null)
			{
				return;
			}

			var envelope = new CacheEnvelope
			{
				DiscoveryVersion = CurrentDiscoveryVersion,
				LastRefreshUtc = ts,
				Rows = rows,
				UngovernedPackages = ungoverned
			};

			var dir = Path.GetDirectoryName(_cachePath);
			if (dir is not null && !Directory.Exists(dir))
			{
				Directory.CreateDirectory(dir);
			}

			var json = JsonSerializer.Serialize(envelope, _jsonOptions);
			File.WriteAllText(_cachePath, json);
			_logger.LogDebug("Dashboard cache persisted to {Path} ({Count} rows)", _cachePath, rows.Count);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Failed to persist dashboard cache to disk");
		}
	}
}
