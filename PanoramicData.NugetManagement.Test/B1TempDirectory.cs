using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// A throwaway directory under the shared test folder, removed on disposal, and the settings and cache
/// services a test points at it so nothing touches the developer's real files.
/// </summary>
internal sealed class B1TempDirectory : IDisposable
{
	/// <summary>The directory's full path. It is not created until <see cref="Create"/> is called.</summary>
	public string FullPath { get; } = Path.Combine(
		Path.GetTempPath(),
		"nugetmanagement-tests",
		Guid.NewGuid().ToString("n"));

	/// <summary>A path inside the directory.</summary>
	public string Combine(string name) => Path.Combine(FullPath, name);

	/// <summary>Creates the directory and returns its path.</summary>
	public string Create()
	{
		Directory.CreateDirectory(FullPath);

		return FullPath;
	}

	/// <summary>Runtime settings backed by a file of this directory's own.</summary>
	public RuntimeSettingsService CreateSettings()
	{
		Create();

		return new RuntimeSettingsService(
			Options.Create(new AppSettings { NuGetOrganization = "panoramicdata" }),
			NullLogger<RuntimeSettingsService>.Instance,
			Combine("runtime-settings.json"));
	}

	/// <summary>A dashboard cache backed by a file of this directory's own, holding <paramref name="rows"/>.</summary>
	public DashboardCacheService CreateCache(List<RepositoryDashboardRow> rows)
	{
		Create();
		var cache = new DashboardCacheService(
			NullLogger<DashboardCacheService>.Instance,
			Combine("dashboard-cache.json"));
		cache.SetRows(rows);

		return cache;
	}

	/// <inheritdoc />
	public void Dispose()
	{
		try
		{
			if (Directory.Exists(FullPath))
			{
				Directory.Delete(FullPath, recursive: true);
			}
		}
		catch (IOException)
		{
			// A leftover temp directory is not worth failing a test over.
		}
	}
}
