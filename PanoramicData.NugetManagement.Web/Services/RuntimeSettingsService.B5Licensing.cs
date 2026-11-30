using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

public partial class RuntimeSettingsService
{
	/// <summary>
	/// The application-wide licence default set on the settings page, or null to use configuration.
	/// </summary>
	public LicenseOverride? DefaultLicense => Read(s => Copy(s.DefaultLicense));

	/// <summary>
	/// Sets the application-wide licence default and persists it; blank clears it.
	/// </summary>
	/// <param name="value">The default, or null.</param>
	public void SetDefaultLicense(LicenseOverride? value)
	{
		lock (_lock)
		{
			_runtimeSettings.DefaultLicense = value?.Normalised();
		}

		SaveToDisk();
	}

	/// <summary>
	/// An organisation's licence override, or null when it inherits.
	/// </summary>
	/// <param name="organization">The organisation name.</param>
	public LicenseOverride? GetOrganizationLicense(string? organization)
	{
		lock (_lock)
		{
			return Lookup(_runtimeSettings.OrganizationLicenses, organization);
		}
	}

	/// <summary>
	/// Sets an organisation's licence override and persists it; blank clears it.
	/// </summary>
	/// <param name="organization">The organisation name.</param>
	/// <param name="value">The override, or null.</param>
	public void SetOrganizationLicense(string organization, LicenseOverride? value)
		=> SetOverride(_runtimeSettings.OrganizationLicenses, organization, value);

	/// <summary>
	/// A repository's licence override, or null when it inherits.
	/// </summary>
	/// <param name="repositoryFullName">The repository, as "owner/name".</param>
	public LicenseOverride? GetRepositoryLicense(string? repositoryFullName)
	{
		lock (_lock)
		{
			return Lookup(_runtimeSettings.RepositoryLicenses, repositoryFullName);
		}
	}

	/// <summary>
	/// Sets a repository's licence override and persists it; blank clears it.
	/// </summary>
	/// <param name="repositoryFullName">The repository, as "owner/name".</param>
	/// <param name="value">The override, or null.</param>
	public void SetRepositoryLicense(string repositoryFullName, LicenseOverride? value)
		=> SetOverride(_runtimeSettings.RepositoryLicenses, repositoryFullName, value);

	/// <summary>
	/// The licence a repository is held to: its own override, else its owner's, else the application
	/// default, else configuration.
	/// </summary>
	/// <remarks>
	/// The LICENSE marker comes from the level that supplied the licence or a more specific one, so an
	/// organisation's marker never follows its licence onto a repository that has its own.
	/// </remarks>
	/// <param name="repositoryFullName">The repository, as "owner/name".</param>
	public EffectiveLicense ResolveLicense(string? repositoryFullName)
		=> Resolve(repositoryFullName, LicenseSource.Repository);

	/// <summary>
	/// What a level would inherit if it set nothing: the resolution of the levels below it.
	/// </summary>
	/// <param name="repositoryFullName">The repository, or for an organisation any "owner/" name.</param>
	/// <param name="level">The level asking; must be above <see cref="LicenseSource.Configuration"/>.</param>
	public EffectiveLicense ResolveInherited(string? repositoryFullName, LicenseSource level)
		=> Resolve(repositoryFullName, level == LicenseSource.Configuration ? level : level - 1);

	private EffectiveLicense Resolve(string? repositoryFullName, LicenseSource mostSpecific)
	{
		var owner = repositoryFullName?.Split('/')[0];
		var allLevels = new List<(LicenseSource Source, LicenseOverride? Override)>
		{
			(LicenseSource.Repository, GetRepositoryLicense(repositoryFullName)),
			(LicenseSource.Organization, GetOrganizationLicense(owner)),
			(LicenseSource.Application, DefaultLicense),
			(LicenseSource.Configuration, new LicenseOverride
			{
				License = string.IsNullOrWhiteSpace(_appSettings.ExpectedLicense)
					? PanoramicData.NugetManagement.Models.Standards.LicenseType
					: _appSettings.ExpectedLicense.Trim()
			})
		};

		var levels = allLevels.Where(level => level.Source <= mostSpecific).ToList();
		var supplier = levels.FindIndex(level => !string.IsNullOrWhiteSpace(level.Override?.License));
		var marker = levels
			.Take(supplier + 1)
			.Select(level => level.Override?.LicenseFileText)
			.FirstOrDefault(text => !string.IsNullOrWhiteSpace(text));

		return new EffectiveLicense(levels[supplier].Override!.License!, marker, levels[supplier].Source);
	}

	private static LicenseOverride? Copy(LicenseOverride? value)
		=> value is null ? null : new LicenseOverride { License = value.License, LicenseFileText = value.LicenseFileText };

	private static LicenseOverride? Lookup(Dictionary<string, LicenseOverride> overrides, string? key)
		=> string.IsNullOrWhiteSpace(key) ? null : Copy(overrides.GetValueOrDefault(key.Trim()));

	private void SetOverride(Dictionary<string, LicenseOverride> overrides, string key, LicenseOverride? value)
	{
		var trimmed = key?.Trim();
		if (string.IsNullOrEmpty(trimmed))
		{
			return;
		}

		var normalised = value?.Normalised();
		lock (_lock)
		{
			if (normalised is null)
			{
				overrides.Remove(trimmed);
			}
			else
			{
				overrides[trimmed] = normalised;
			}
		}

		SaveToDisk();
	}
}
