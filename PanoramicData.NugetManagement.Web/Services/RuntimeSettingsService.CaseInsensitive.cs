using System.Text.Json;
using Microsoft.Extensions.Options;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The caseinsensitive members of <see cref="RuntimeSettingsService"/>.</summary>
public partial class RuntimeSettingsService
{
	private static Dictionary<string, LicenseOverride> CaseInsensitive(Dictionary<string, LicenseOverride>? source)
	{
		var copy = new Dictionary<string, LicenseOverride>(StringComparer.OrdinalIgnoreCase);
		foreach (var (key, value) in source ?? [])
		{
			if (value?.Normalised() is { } normalised)
			{
				copy[key] = normalised;
			}
		}

		return copy;
	}

	private RuntimeSettings LoadFromDisk()
	{
		try
		{
			if (File.Exists(_settingsPath))
			{
				var json = File.ReadAllText(_settingsPath);
				var settings = JsonSerializer.Deserialize<RuntimeSettings>(json);
				if (settings is not null)
				{
					_logger.LogInformation("Loaded runtime settings from {Path}", _settingsPath);

					// A settings file written before multi-organisation support, or one hand-edited to
					// "Organizations": null, would otherwise leave the list null and throw on first use.
					settings.Organizations ??= [];

					// The deserialiser builds these with the default, case-sensitive comparer.
					settings.OrganizationLicenses = CaseInsensitive(settings.OrganizationLicenses);
					settings.RepositoryLicenses = CaseInsensitive(settings.RepositoryLicenses);

					// Apply the persisted LocalReposRoot to AppSettings so
					// LocalRepoService uses it from the start
					if (settings.LocalReposRoot is not null)
					{
						_appSettings.LocalReposRoot = settings.LocalReposRoot;
					}

					return settings;
				}
			}
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Failed to load runtime settings from {Path}", _settingsPath);
		}

		return new RuntimeSettings();
	}

	private void SaveToDisk()
	{
		try
		{
			var dir = Path.GetDirectoryName(_settingsPath)!;
			if (!Directory.Exists(dir))
			{
				Directory.CreateDirectory(dir);
			}

			RuntimeSettings snapshot;
			lock (_lock)
			{
				// Every property of RuntimeSettings must be copied here. This snapshot is what gets
				// written, so a property left out is not merely stale on disk — it is erased, and erased
				// by every unrelated setter too, since they all save the whole file. ExcludedRepositories
				// was missing, so excluding a repository appeared to work and was gone by the next run.
				snapshot = new RuntimeSettings
				{
					LocalReposRoot = _runtimeSettings.LocalReposRoot,
					PreferredIdeId = _runtimeSettings.PreferredIdeId,
					IncludeInfoInAiPrompt = _runtimeSettings.IncludeInfoInAiPrompt,
					AllowPublishWithoutTests = _runtimeSettings.AllowPublishWithoutTests,
					MaxConcurrentLanes = _runtimeSettings.MaxConcurrentLanes,
					Ollama = _runtimeSettings.Ollama,
					Organizations = [.. _runtimeSettings.Organizations],
					ExcludedRepositories = [.. _runtimeSettings.ExcludedRepositories],
					DefaultLicense = Copy(_runtimeSettings.DefaultLicense),
					OrganizationLicenses = CaseInsensitive(_runtimeSettings.OrganizationLicenses),
					RepositoryLicenses = CaseInsensitive(_runtimeSettings.RepositoryLicenses)
				};
			}

			var json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true });
			File.WriteAllText(_settingsPath, json);
			_logger.LogInformation("Saved runtime settings to {Path}", _settingsPath);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Failed to save runtime settings to {Path}", _settingsPath);
		}
	}
}
