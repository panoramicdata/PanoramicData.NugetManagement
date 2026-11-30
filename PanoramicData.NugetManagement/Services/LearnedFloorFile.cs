using System.Text.Json;

namespace PanoramicData.NugetManagement.Services;

/// <summary>
/// Reads and writes the committed JSON files that hold a learned floor per key, so each catalogue
/// only decides what a value means and not how the file is stored.
/// </summary>
internal static class LearnedFloorFile
{
	private static readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

	/// <summary>
	/// Writes the entries, ordered by key, as indented JSON. Best-effort: a read-only environment
	/// (for example a deployed server) simply does not persist what it learned.
	/// </summary>
	/// <param name="filePath">The file to write, or null/empty to do nothing.</param>
	/// <param name="entries">The key and already-formatted value pairs.</param>
	public static void TryWrite(string? filePath, IEnumerable<KeyValuePair<string, string>> entries)
	{
		if (string.IsNullOrEmpty(filePath))
		{
			return;
		}

		try
		{
			var ordered = entries
				.OrderBy(kvp => kvp.Key, StringComparer.OrdinalIgnoreCase)
				.ToDictionary(kvp => kvp.Key, kvp => kvp.Value);
			File.WriteAllText(filePath, JsonSerializer.Serialize(ordered, _jsonOptions));
		}
		catch
		{
			// Learning is best-effort.
		}
	}

	/// <summary>
	/// Reads the entries of an existing file. Throws when the file cannot be read or parsed, so each
	/// caller decides how loudly to treat that.
	/// </summary>
	/// <param name="filePath">The file to read.</param>
	/// <returns>The parsed entries, or null when the file holds JSON null.</returns>
	public static Dictionary<string, string>? Read(string filePath)
		=> JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(filePath));
}
