namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>
/// Splits an <c>owner/name</c> repository full name into its two parts.
/// </summary>
internal static class B5FullNameSplitter
{
	/// <summary>Splits <paramref name="fullName"/> on its first slash.</summary>
	/// <param name="fullName">The repository full name, as <c>owner/name</c>.</param>
	/// <exception cref="ArgumentException">The value is not an owner/name pair.</exception>
	internal static (string Owner, string Name) Split(string fullName)
	{
		var parts = fullName.Split('/', 2);

		return parts.Length == 2
			? (parts[0], parts[1])
			: throw new ArgumentException(
				$"'{fullName}' is not an owner/name repository.", nameof(fullName));
	}
}
