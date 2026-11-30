using System.Diagnostics.CodeAnalysis;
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

	/// <summary>The shape of a value parser: false means the entry is skipped.</summary>
	/// <typeparam name="T">The parsed value type.</typeparam>
	/// <param name="text">The stored text.</param>
	/// <param name="value">The parsed value.</param>
	public delegate bool TryParse<T>(string? text, [NotNullWhen(true)] out T? value);

	/// <summary>
	/// Loads a file into a case-insensitive dictionary, skipping entries the parser rejects. An
	/// absent file is normal (nothing learned yet) and yields an empty result; a file that exists
	/// but cannot be read or parsed yields an empty result and reports why through
	/// <paramref name="loadFailure"/>.
	/// </summary>
	/// <typeparam name="T">The parsed value type.</typeparam>
	/// <param name="filePath">The file to load, or null/empty for none.</param>
	/// <param name="tryParse">Parses one stored value.</param>
	/// <param name="loadFailure">Why the file was unreadable, or null.</param>
	public static Dictionary<string, T> Load<T>(string? filePath, TryParse<T> tryParse, out string? loadFailure)
	{
		loadFailure = null;
		var result = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
		if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
		{
			return result;
		}

		try
		{
			foreach (var (key, text) in Read(filePath) ?? [])
			{
				if (tryParse(text, out var value))
				{
					result[key] = value;
				}
			}
		}
		catch (Exception ex)
		{
			loadFailure = $"{filePath}: {ex.Message}";
			result.Clear();
		}

		return result;
	}
}
