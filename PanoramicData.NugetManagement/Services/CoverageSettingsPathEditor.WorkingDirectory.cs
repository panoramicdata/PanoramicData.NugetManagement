using System.Text.RegularExpressions;

namespace PanoramicData.NugetManagement.Services;

/// <summary>
/// Resolves which path a relative settings argument points at, against the step's working directory.
/// </summary>
public static partial class CoverageSettingsPathEditor
{
	private static string? ResolveTarget(string[] lines, int i, string matchedPath, bool prefixed)
	{
		var path = matchedPath.StartsWith("./", StringComparison.Ordinal) ? matchedPath[2..] : matchedPath;

		var workingDirectory = WorkingDirectory(lines, i);
		if (workingDirectory is not null && (!prefixed || path.StartsWith("../", StringComparison.Ordinal)))
		{
			return Resolve(workingDirectory, path);
		}

		return prefixed ? null : path;
	}

	/// <summary>
	/// Joins a path to a working directory and removes the <c>..</c> segments, or returns null when the
	/// result would leave the repository.
	/// </summary>
	private static string? Resolve(string workingDirectory, string path)
	{
		var segments = new List<string>();
		foreach (var segment in $"{workingDirectory}/{path}".Split('/', StringSplitOptions.RemoveEmptyEntries))
		{
			if (segment == ".")
			{
				continue;
			}

			if (segment != "..")
			{
				segments.Add(segment);
			}
			else if (segments.Count == 0)
			{
				return null;
			}
			else
			{
				segments.RemoveAt(segments.Count - 1);
			}
		}

		return segments.Count == 0 ? null : string.Join('/', segments);
	}

	/// <summary>
	/// The <c>working-directory</c> of the step that holds <paramref name="argumentLine"/>, or null.
	/// </summary>
	private static string? WorkingDirectory(string[] lines, int argumentLine)
	{
		var start = argumentLine;
		while (start > 0 && !StepStartPattern().IsMatch(lines[start]))
		{
			start--;
		}

		for (var j = start; j < lines.Length; j++)
		{
			if (j > start && StepStartPattern().IsMatch(lines[j]))
			{
				break;
			}

			if (WorkingDirectoryPattern().Match(lines[j]) is { Success: true } match)
			{
				return NormaliseDirectory(match.Groups["dir"].Value);
			}
		}

		return null;
	}

	private static string? NormaliseDirectory(string raw)
	{
		var value = raw.Trim().Trim('\'', '"').Trim('/');
		return value.Length == 0 || value.Contains("${{", StringComparison.Ordinal) || (value.StartsWith('.') && value.Length == 1)
			? null
			: value;
	}

	[GeneratedRegex(@"^\s*(?:-\s+)?working-directory:\s*(?<dir>\S.*?)\s*$")]
	private static partial Regex WorkingDirectoryPattern();
}
