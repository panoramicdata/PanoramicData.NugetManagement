using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The measure members of <see cref="DuplicationMeasurement"/>.</summary>
public static partial class DuplicationMeasurement
{
	/// <summary>
	/// Measures one file against every C# file in the clone.
	/// </summary>
	/// <param name="cloneRoot">The clone's root folder.</param>
	/// <param name="targetRelativePath">The file to measure, relative to the root.</param>
	/// <param name="minTokens">The shortest run that counts as a repeat.</param>
	/// <returns>The report, or null when the file does not exist or is not C#.</returns>
	public static DuplicationReport? Measure(string cloneRoot, string targetRelativePath, int minTokens)
	{
		var root = Path.GetFullPath(cloneRoot);
		var target = targetRelativePath.Replace('\\', '/');

		if (!target.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
			|| !File.Exists(Path.Combine(root, target)))
		{
			return null;
		}

		var files = TokeniseClone(root);

		var targetFile = files.FirstOrDefault(file => string.Equals(file.RelativePath, target, StringComparison.OrdinalIgnoreCase));

		if (targetFile is null || targetFile.Tokens.Length == 0)
		{
			return new DuplicationReport(0, 0, 0, []);
		}

		var duplicated = new bool[targetFile.Tokens.Length];
		var peerOfToken = new (string File, int Line)?[targetFile.Tokens.Length];
		MarkRepeats(files, IndexWindows(files, minTokens), targetFile, minTokens, duplicated, peerOfToken);

		return Summarise(targetFile, duplicated, peerOfToken);
	}

	private static void MarkRepeats(
		List<FileTokens> files,
		Dictionary<long, List<(int File, int Position)>> windows,
		FileTokens targetFile,
		int minTokens,
		bool[] duplicated,
		(string File, int Line)?[] peerOfToken)
	{
		var targetIndex = files.IndexOf(targetFile);
		var targetHashes = WindowHashes(targetFile.Tokens, minTokens);

		for (var p = 0; p < targetHashes.Length; p++)
		{
			foreach (var (file, position) in windows[targetHashes[p]])
			{
				// The same place is not a repeat, and neither is an overlapping window in the same file:
				// a run only repeats itself when a whole other copy fits.
				if (file == targetIndex && Math.Abs(position - p) < minTokens)
				{
					continue;
				}

				for (var t = p; t < p + minTokens; t++)
				{
					duplicated[t] = true;
					peerOfToken[t] ??= (files[file].RelativePath, files[file].Lines[position]);
				}

				break;
			}
		}
	}

	private static List<FileTokens> TokeniseClone(string root)
	{
		var files = new List<FileTokens>();

		foreach (var path in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
		{
			var relative = Path.GetRelativePath(root, path).Replace('\\', '/');

			if (IsExcluded(relative))
			{
				continue;
			}

			files.Add(Tokenise(relative, File.ReadAllText(path)));
		}

		return files;
	}

	/// <summary>Every window of minTokens tokens, by hash, across the whole repository.</summary>
	private static Dictionary<long, List<(int File, int Position)>> IndexWindows(List<FileTokens> files, int minTokens)
	{
		var windows = new Dictionary<long, List<(int File, int Position)>>();

		for (var f = 0; f < files.Count; f++)
		{
			var hashes = WindowHashes(files[f].Tokens, minTokens);

			for (var p = 0; p < hashes.Length; p++)
			{
				if (!windows.TryGetValue(hashes[p], out var list))
				{
					windows[hashes[p]] = list = [];
				}

				list.Add((f, p));
			}
		}

		return windows;
	}
}
