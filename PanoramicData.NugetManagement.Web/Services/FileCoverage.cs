using System.Globalization;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>
/// One source file's line coverage.
/// </summary>
/// <param name="Path">The file, relative to the repository root where that could be worked out.</param>
/// <param name="Lines">Every line the instrumentation tracks, with whether it was hit.</param>
public sealed record FileCoverage(string Path, IReadOnlyDictionary<int, bool> Lines)
{
	/// <summary>How many tracked lines were never run.</summary>
	public int Uncovered => Lines.Count(line => !line.Value);

	/// <summary>The never-run lines as ranges, for example <c>12-18, 40, 52-55</c>.</summary>
	public string UncoveredRanges()
	{
		var missed = Lines.Where(line => !line.Value).Select(line => line.Key).Order().ToList();
		var parts = new List<string>();

		var i = 0;
		while (i < missed.Count)
		{
			var start = missed[i++];
			var end = start;

			while (i < missed.Count && missed[i] == end + 1)
			{
				end = missed[i++];
			}

			parts.Add(start == end
				? start.ToString(CultureInfo.InvariantCulture)
				: $"{start.ToString(CultureInfo.InvariantCulture)}-{end.ToString(CultureInfo.InvariantCulture)}");
		}

		return string.Join(", ", parts);
	}
}
