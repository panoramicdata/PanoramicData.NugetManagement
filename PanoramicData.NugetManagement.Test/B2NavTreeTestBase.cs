using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// Builds a real navigation tree over a handful of dashboard rows held in a throwaway cache folder,
/// and removes the folder afterwards.
/// </summary>
public abstract class B2NavTreeTestBase(ITestOutputHelper output) : TestWithOutput(output), IDisposable
{
	private readonly string _directory = B2GitTestSupport.NewRoot();

	/// <summary>
	/// A provider over the given rows, with the optional unmanaged packages and work lanes.
	/// </summary>
	protected NavTreeDataProvider CreateProvider(List<RepositoryDashboardRow> rows)
		=> CreateProvider(rows, null, null);

	/// <summary>
	/// A provider over the given rows, with unmanaged packages and work lanes.
	/// </summary>
	protected NavTreeDataProvider CreateProvider(
		List<RepositoryDashboardRow> rows,
		List<UngovernedPackage>? ungoverned,
		WorkLaneService? lanes)
	{
		Directory.CreateDirectory(_directory);
		var cache = new DashboardCacheService(
			NullLogger<DashboardCacheService>.Instance,
			Path.Combine(_directory, "dashboard-cache.json"));
		cache.SetRows(rows);
		if (ungoverned is not null)
		{
			cache.SetUngovernedPackages(ungoverned);
		}

		var settings = Options.Create(new AppSettings { NuGetOrganization = "panoramicdata" });
		var runtimeSettings = new RuntimeSettingsService(
			settings,
			NullLogger<RuntimeSettingsService>.Instance,
			Path.Combine(_directory, "runtime-settings.json"));

		return new NavTreeDataProvider(cache, runtimeSettings, settings, null, lanes);
	}

	/// <summary>
	/// The whole navigation tree over the given rows.
	/// </summary>
	protected List<NavItem> BuildNavItems(List<RepositoryDashboardRow> rows)
		=> CreateProvider(rows).BuildNavItems();

	/// <summary>
	/// The whole navigation tree over the given rows and unmanaged packages.
	/// </summary>
	protected List<NavItem> BuildNavItems(List<RepositoryDashboardRow> rows, List<UngovernedPackage> ungoverned)
		=> CreateProvider(rows, ungoverned, null).BuildNavItems();

	/// <inheritdoc />
	public void Dispose()
	{
		B2GitTestSupport.DeleteTree(_directory);
		GC.SuppressFinalize(this);
	}
}
