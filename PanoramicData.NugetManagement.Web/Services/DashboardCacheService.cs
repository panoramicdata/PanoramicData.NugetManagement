using System.Text.Json;
using System.Text.Json.Serialization;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>
/// Singleton cache for dashboard state, backed by a JSON file on disk.
/// On startup the previous cache is loaded so the UI is immediately populated.
/// </summary>
public partial class DashboardCacheService
{
	private readonly Lock _lock = new();
	private readonly string _cachePath;
	private readonly ILogger<DashboardCacheService> _logger;
	private List<RepositoryDashboardRow>? _cachedRows;
	private List<UngovernedPackage> _ungovernedPackages = [];
	private DateTimeOffset _lastRefreshUtc = DateTimeOffset.MinValue;

	private static readonly JsonSerializerOptions _jsonOptions = new()
	{
		WriteIndented = false,
		DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		Converters = { new ObjectDictionaryConverter() }
	};

	/// <summary>
	/// The duration after which the cache is considered stale and should be refreshed.
	/// </summary>
	public static readonly TimeSpan CacheDuration = TimeSpan.FromHours(1);

	/// <summary>
	/// Which understanding of governance produced the rows in the cache file.
	/// </summary>
	/// <remarks>
	/// Bump this whenever a change alters what discovery would produce for the same estate — a new rule,
	/// a changed rule, a change to which repositories are governed at all. A cache stamped with anything
	/// else is discarded on load, so the screen is rebuilt rather than showing rows the current rules
	/// would never have produced. Without it, the rows that governed rimland/EPPlus survived the fix that
	/// stopped them being produced, and went on offering actions against somebody else's repository.
	///
	/// 1: repositories outside the configured organisations are no longer governed.
	/// 2: packages unlisted on NuGet are no longer discovered.
	/// 3: the row is the repository, not the package, and ungoverned packages are held separately.
	/// 4: rows carry their repository's open issues and pull requests.
	/// </remarks>
	public static int CurrentDiscoveryVersion { get; } = 4;

	/// <summary>
	/// The governance pull requests still open on each repository, as last asked. In memory only: it is
	/// minutes-fresh knowledge, and a restart costs one query per repository.
	/// </summary>
	public GovernancePullRequestCache GovernancePullRequests { get; } = new(TimeProvider.System);

	/// <summary>
	/// Initializes the cache service and loads any persisted state from disk.
	/// </summary>
	public DashboardCacheService(ILogger<DashboardCacheService> logger)
		: this(logger, DefaultCachePath())
	{
	}

	/// <summary>
	/// Initializes the cache service against a specific cache file, and loads any state it holds.
	/// </summary>
	/// <remarks>
	/// Where the cache lives is a parameter rather than a fact of the machine. It has to be: on Windows
	/// <see cref="Environment.GetFolderPath(Environment.SpecialFolder)"/> asks the Known Folder API and
	/// pays no attention to the <c>LOCALAPPDATA</c> variable, so redirecting it is not something a caller
	/// can do from the outside.
	/// </remarks>
	public DashboardCacheService(ILogger<DashboardCacheService> logger, string cachePath)
	{
		_logger = logger;
		_cachePath = cachePath;

		LoadFromDisk();
	}

	/// <summary>
	/// Gets the UTC time of the last successful refresh.
	/// </summary>
	public DateTimeOffset LastRefreshUtc
	{
		get
		{
			lock (_lock)
			{
				return _lastRefreshUtc;
			}
		}
	}

	/// <summary>
	/// Whether the cache is stale and needs refreshing.
	/// </summary>
	public bool IsStale
	{
		get
		{
			lock (_lock)
			{
				return _cachedRows is null || DateTimeOffset.UtcNow - _lastRefreshUtc > CacheDuration;
			}
		}
	}

	/// <summary>
	/// Serialization envelope for the persisted cache file.
	/// </summary>
	private sealed class CacheEnvelope
	{
		/// <summary>
		/// Which <see cref="DashboardCacheService.CurrentDiscoveryVersion"/> wrote this file. Absent in files
		/// written before versioning existed, which deserialize as zero and are therefore discarded.
		/// </summary>
		public int DiscoveryVersion { get; set; }

		public DateTimeOffset LastRefreshUtc { get; set; }
		public List<RepositoryDashboardRow> Rows { get; set; } = [];

		/// <summary>
		/// The packages that belong to no repository we govern. Absent in files written before the
		/// repository layer, which deserialize as empty — harmless, since such a file is discarded for
		/// its version anyway.
		/// </summary>
		public List<UngovernedPackage> UngovernedPackages { get; set; } = [];
	}
}
