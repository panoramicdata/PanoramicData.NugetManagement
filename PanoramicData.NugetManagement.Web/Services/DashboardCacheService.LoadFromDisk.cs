using System.Text.Json;
using System.Text.Json.Serialization;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The loadfromdisk members of <see cref="DashboardCacheService"/>.</summary>
public partial class DashboardCacheService
{
	private void LoadFromDisk()
	{
		try
		{
			if (!File.Exists(_cachePath))
			{
				_logger.LogInformation("No persisted dashboard cache found at {Path}", _cachePath);
				return;
			}

			var json = File.ReadAllText(_cachePath);
			var envelope = JsonSerializer.Deserialize<CacheEnvelope>(json, _jsonOptions);
			if (envelope?.Rows is null)
			{
				return;
			}

			if (envelope.DiscoveryVersion != CurrentDiscoveryVersion)
			{
				_logger.LogInformation(
					"Discarding the dashboard cache: it was written by discovery version {Found}, and this is version {Current}. Rediscovery will rebuild it.",
					envelope.DiscoveryVersion,
					CurrentDiscoveryVersion);
				return;
			}

			lock (_lock)
			{
				_cachedRows = envelope.Rows;
				_ungovernedPackages = envelope.UngovernedPackages;
				_lastRefreshUtc = envelope.LastRefreshUtc;
			}

			_logger.LogInformation(
				"Loaded {Count} cached rows from disk (last refresh: {Time})",
				envelope.Rows.Count,
				envelope.LastRefreshUtc);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Failed to load dashboard cache from disk — starting fresh");
		}
	}
}
