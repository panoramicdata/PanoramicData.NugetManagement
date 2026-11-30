using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// Builds the navigation tree over a scratch dashboard cache, so each nav-tree test class does not
/// repeat the cache and provider wiring.
/// </summary>
public abstract class B3NavTreeTestBase(ITestOutputHelper output) : TestWithOutput(output), IDisposable
{
	private readonly string _cacheDirectory = Path.Combine(
		Path.GetTempPath(),
		"nugetmanagement-tests",
		Guid.NewGuid().ToString("n"));

	/// <summary>Builds the whole navigation tree over the given dashboard rows.</summary>
	protected List<NavItem> BuildNavTree(List<RepositoryDashboardRow> rows)
	{
		Directory.CreateDirectory(_cacheDirectory);
		var cache = new DashboardCacheService(
			NullLogger<DashboardCacheService>.Instance,
			Path.Combine(_cacheDirectory, "dashboard-cache.json"));
		cache.SetRows(rows);

		var settings = Options.Create(new AppSettings { NuGetOrganization = "panoramicdata" });

		return new NavTreeDataProvider(
			cache,
			new RuntimeSettingsService(settings, NullLogger<RuntimeSettingsService>.Instance),
			settings, null).BuildNavItems();
	}

	/// <summary>An assessment of the repository holding the given rule results.</summary>
	protected static RepoAssessment AssessmentOf(string repository, params RuleResult[] results)
		=> new()
		{
			RepositoryFullName = repository,
			DefaultBranch = "main",
			AssessedAtUtc = DateTimeOffset.UtcNow,
			RuleResults = [.. results]
		};

	/// <summary>An error-severity rule result.</summary>
	protected static RuleResult ErrorRule(string id, string name, AssessmentCategory category, bool passed, string message)
		=> new()
		{
			RuleId = id,
			RuleName = name,
			Category = category,
			Severity = AssessmentSeverity.Error,
			Passed = passed,
			Message = message
		};

	/// <inheritdoc />
	public void Dispose()
	{
		try
		{
			if (Directory.Exists(_cacheDirectory))
			{
				Directory.Delete(_cacheDirectory, recursive: true);
			}
		}
		catch (IOException)
		{
			// A leftover temp directory is not worth failing a test over.
		}

		GC.SuppressFinalize(this);
	}
}
