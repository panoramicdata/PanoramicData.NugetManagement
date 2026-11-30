using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The helpers members of <see cref="CloneChangeReader"/>.</summary>
public partial class CloneChangeReader
{
	private (byte[] Bytes, FilePair? Problem) ReadOriginalSide(string clonePath, ChangedFile file)
	{
		if (file.Kind == ChangeKind.Added)
		{
			return ([], null);
		}

		var spec = $"HEAD:{file.OriginalPath ?? file.Path}";
		var sizeBytes = RunGitBytes(clonePath, "cat-file", "-s", spec);
		if (sizeBytes is null || !long.TryParse(Encoding.ASCII.GetString(sizeBytes).Trim(), out var size))
		{
			return ([], NotDiffable(CouldNotRead));
		}

		if (size > MaxBytes)
		{
			return ([], NotDiffable($"file too large ({size} bytes)"));
		}

		// --filters gives the working-tree form (eol/smudge applied), so it lines up with the disk side.
		var filtered = RunGitBytes(clonePath, "cat-file", "--filters", spec);

		return filtered is null
			? ([], NotDiffable(CouldNotRead))
			: (filtered, null);
	}

	private static FilePair BuildPair(byte[] original, byte[] modified)
	{
		foreach (var side in new[] { modified, original })
		{
			if (side.Length > MaxBytes)
			{
				return NotDiffable($"file too large ({side.Length} bytes)");
			}

			if (Array.IndexOf(side, (byte)0) >= 0)
			{
				return NotDiffable($"binary file ({side.Length} bytes)");
			}
		}

		return new FilePair(Encoding.UTF8.GetString(original), Encoding.UTF8.GetString(modified), null);
	}

	private static FilePair NotDiffable(string reason) => new(string.Empty, string.Empty, reason);

	private static List<ChangedFile> Parse(string porcelainZ)
	{
		var tokens = porcelainZ.Split('\0', StringSplitOptions.RemoveEmptyEntries);
		var changes = new List<ChangedFile>();
		var i = 0;
		while (i < tokens.Length)
		{
			var token = tokens[i++];
			if (token.Length < 4)
			{
				continue;
			}

			var status = token[..2];
			var path = token[3..];
			if (status.Contains('R', StringComparison.Ordinal) || status.Contains('C', StringComparison.Ordinal))
			{
				var oldPath = i < tokens.Length ? tokens[i++] : null;
				changes.Add(new ChangedFile(path, ChangeKind.Modified, oldPath));
				continue;
			}

			changes.Add(new ChangedFile(path, KindOf(status)));
		}

		return changes;
	}

	private static ChangeKind KindOf(string status)
		=> status == "??" || status.Contains('A', StringComparison.Ordinal) ? ChangeKind.Added
			: status.Contains('D', StringComparison.Ordinal) ? ChangeKind.Deleted
			: ChangeKind.Modified;
}
