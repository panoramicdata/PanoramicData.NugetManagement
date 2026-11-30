using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The linestarts members of <see cref="DuplicationMeasurement"/>.</summary>
public static partial class DuplicationMeasurement
{
	private static List<int> LineStarts(string source)
	{
		var lineStarts = new List<int> { 0 };
		for (var i = 0; i < source.Length; i++)
		{
			if (source[i] == '\n')
			{
				lineStarts.Add(i + 1);
			}
		}

		return lineStarts;
	}

	private static bool IsComment(string value)
		=> value.StartsWith("//", StringComparison.Ordinal) || value.StartsWith("/*", StringComparison.Ordinal);

	private static bool IsLiteral(string value)
		=> value[0] == '"' || value[0] == '\''
			|| value.StartsWith("@\"", StringComparison.Ordinal)
			|| value.StartsWith("$\"", StringComparison.Ordinal);

	private static long[] WindowHashes(string[] tokens, int window)
	{
		if (tokens.Length < window)
		{
			return [];
		}

		var tokenHashes = tokens.Select(StableHash).ToArray();
		var result = new long[tokens.Length - window + 1];

		for (var p = 0; p < result.Length; p++)
		{
			var hash = 1469598103934665603L;

			for (var t = p; t < p + window; t++)
			{
				hash = unchecked((hash ^ tokenHashes[t]) * 1099511628211L);
			}

			result[p] = hash;
		}

		return result;
	}

	private static long StableHash(string token)
	{
		var hash = 1469598103934665603L;

		foreach (var c in token)
		{
			hash = unchecked((hash ^ c) * 1099511628211L);
		}

		return hash;
	}
}
