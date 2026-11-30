using System.Text.Json;
using Microsoft.Extensions.Options;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The setrepositoryexcluded members of <see cref="RuntimeSettingsService"/>.</summary>
public partial class RuntimeSettingsService
{
	/// <summary>
	/// Excludes a repository from governance, or brings it back, and persists the decision.
	/// </summary>
	/// <param name="repositoryFullName">The repository, as "owner/name".</param>
	/// <param name="excluded">True to exclude it; false to govern it again.</param>
	public void SetRepositoryExcluded(string repositoryFullName, bool excluded)
	{
		var trimmed = repositoryFullName?.Trim();
		if (string.IsNullOrEmpty(trimmed))
		{
			return;
		}

		lock (_lock)
		{
			var existing = _runtimeSettings.ExcludedRepositories
				.FindIndex(name => string.Equals(name, trimmed, StringComparison.OrdinalIgnoreCase));

			if (excluded && existing < 0)
			{
				_runtimeSettings.ExcludedRepositories.Add(trimmed);
			}
			else if (!excluded && existing >= 0)
			{
				_runtimeSettings.ExcludedRepositories.RemoveAt(existing);
			}
			else
			{
				return;
			}
		}

		SaveToDisk();
		_logger.LogInformation(
			excluded ? "Excluded {Repository} from governance." : "Brought {Repository} back into governance.",
			trimmed);
	}

	/// <summary>
	/// Removes an organisation and persists the list. Returns false when the organisation is not
	/// present, or when it is the only one left — at least one organisation must remain, otherwise
	/// the list would fall back to the configured organisation and the removal would appear to
	/// have silently failed.
	/// </summary>
	public bool RemoveOrganization(string name)
	{
		var trimmed = name?.Trim();
		if (string.IsNullOrEmpty(trimmed))
		{
			return false;
		}

		lock (_lock)
		{
			SeedOrganizationsFromConfigurationIfEmpty();

			if (_runtimeSettings.Organizations.Count <= 1)
			{
				return false;
			}

			var match = _runtimeSettings.Organizations
				.FirstOrDefault(o => string.Equals(o, trimmed, StringComparison.OrdinalIgnoreCase));

			if (match is null)
			{
				return false;
			}

			_runtimeSettings.Organizations.Remove(match);
		}

		SaveToDisk();
		_logger.LogInformation("Removed organisation '{Organization}'.", trimmed);
		return true;
	}

	/// <summary>
	/// Materialises the implicit single-organisation default into the persisted list.
	/// Callers must already hold <see cref="_lock"/>.
	/// </summary>
	private void SeedOrganizationsFromConfigurationIfEmpty()
	{
		if (_runtimeSettings.Organizations.Count == 0 && !string.IsNullOrWhiteSpace(_appSettings.NuGetOrganization))
		{
			_runtimeSettings.Organizations.Add(_appSettings.NuGetOrganization);
		}
	}
}
