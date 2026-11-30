using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>What happened to a file in the clone relative to git HEAD.</summary>
public enum ChangeKind
{
	/// <summary>The file exists in HEAD and differs, or was renamed.</summary>
	Modified,

	/// <summary>The file is new: untracked or newly added.</summary>
	Added,

	/// <summary>The file exists in HEAD but not in the clone.</summary>
	Deleted
}

/// <summary>A file changed in the clone.</summary>
/// <param name="Path">The repo-relative path, with forward slashes.</param>
/// <param name="Kind">What happened to the file.</param>
/// <param name="OriginalPath">The path in HEAD, set for a rename.</param>
public sealed record ChangedFile(string Path, ChangeKind Kind, string? OriginalPath = null);

/// <summary>The two sides of one file's diff, or why there is none.</summary>
/// <param name="Original">The text in HEAD.</param>
/// <param name="Modified">The text on disk.</param>
/// <param name="NotDiffableReason">Why the file cannot be diffed, or null when it can.</param>
public sealed record FilePair(string Original, string Modified, string? NotDiffableReason);

/// <summary>Reads what an AI fix session has changed in a clone: git HEAD against the working tree.</summary>
public sealed partial class CloneChangeReader
{
	private const int MaxBytes = 1_048_576;
	private const string CouldNotRead = "could not read file";

	private readonly TimeSpan _gitTimeout;
	private readonly string _gitExecutable;

	/// <summary>Creates a reader that gives each git command ten seconds.</summary>
	public CloneChangeReader() : this(TimeSpan.FromSeconds(10), "git")
	{
	}

	/// <summary>The seam for tests: how long a git command may run, and what to run as git.</summary>
	/// <param name="gitTimeout">A command still running after this long is killed (with its children) and counts as failed.</param>
	/// <param name="gitExecutable">The program to run in place of git.</param>
	internal CloneChangeReader(TimeSpan gitTimeout, string gitExecutable)
	{
		_gitTimeout = gitTimeout;
		_gitExecutable = gitExecutable;
	}
	/// <summary>Lists the files that differ from HEAD, or nothing when the clone cannot be read.</summary>
	/// <param name="clonePath">The clone's directory.</param>
	public IReadOnlyList<ChangedFile> ReadChanges(string clonePath)
	{
		if (!Directory.Exists(clonePath))
		{
			return [];
		}

		try
		{
			if (RunGitBytes(clonePath, "rev-parse", "--verify", "-q", "HEAD") is null)
			{
				return [];
			}

			var output = RunGit(clonePath, "status", "--porcelain=v1", "-z", "--untracked-files=all");
			return output is null ? [] : Parse(output);
		}
		catch (Exception ex) when (ex is IOException or Win32Exception or InvalidOperationException)
		{
			return [];
		}
	}

	/// <summary>
	/// A fingerprint of <paramref name="file"/>'s on-disk state: lowercase hex SHA-256 of its bytes,
	/// "deleted" when it is absent, "size:{length}:{lastWriteUtcTicks}" over the size cap, or
	/// "unreadable". Never throws.
	/// </summary>
	/// <param name="clonePath">The clone's directory.</param>
	/// <param name="file">The change to fingerprint.</param>
	public string Fingerprint(string clonePath, ChangedFile file)
	{
		try
		{
			var diskPath = System.IO.Path.Combine(clonePath, file.Path);
			if (file.Kind == ChangeKind.Deleted || !File.Exists(diskPath))
			{
				return "deleted";
			}

			var info = new FileInfo(diskPath);
			if (info.Length > MaxBytes)
			{
				return $"size:{info.Length}:{info.LastWriteTimeUtc.Ticks}";
			}

			using var stream = new FileStream(diskPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(stream));
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
		{
			return "unreadable";
		}
	}

	/// <summary>
	/// The files already changed in the clone, each with its <see cref="Fingerprint"/>, keyed by
	/// repository-relative path (ordinal). Empty when the clone cannot be read.
	/// </summary>
	/// <param name="clonePath">The clone's directory.</param>
	public IReadOnlyDictionary<string, string> Baseline(string clonePath)
	{
		var baseline = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach (var change in ReadChanges(clonePath))
		{
			baseline[change.Path] = Fingerprint(clonePath, change);
		}

		return baseline;
	}

	/// <summary>Reads both sides of <paramref name="file"/>.</summary>
	/// <param name="clonePath">The clone's directory.</param>
	/// <param name="file">The file, as returned by <see cref="ReadChanges"/>.</param>
	public FilePair ReadPair(string clonePath, ChangedFile file)
	{
		try
		{
			var (modified, problem) = ReadModifiedSide(clonePath, file);
			if (problem is not null)
			{
				return problem;
			}

			(var original, problem) = ReadOriginalSide(clonePath, file);

			return problem ?? BuildPair(original, modified);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
		{
			return NotDiffable(CouldNotRead);
		}
	}

	private static (byte[] Bytes, FilePair? Problem) ReadModifiedSide(string clonePath, ChangedFile file)
	{
		var diskPath = System.IO.Path.Combine(clonePath, file.Path);
		if (file.Kind == ChangeKind.Deleted || !File.Exists(diskPath))
		{
			return ([], null);
		}

		var length = new FileInfo(diskPath).Length;

		return length > MaxBytes
			? ([], NotDiffable($"file too large ({length} bytes)"))
			: (File.ReadAllBytes(diskPath), null);
	}
}
