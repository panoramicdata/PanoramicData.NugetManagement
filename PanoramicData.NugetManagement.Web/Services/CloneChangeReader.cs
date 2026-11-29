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
public sealed class CloneChangeReader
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

	private string? RunGit(string directory, params string[] args)
	{
		var bytes = RunGitBytes(directory, args);
		return bytes is null ? null : Encoding.UTF8.GetString(bytes);
	}

	private byte[]? RunGitBytes(string directory, params string[] args)
	{
		var info = new ProcessStartInfo(_gitExecutable)
		{
			WorkingDirectory = directory,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			UseShellExecute = false,
			CreateNoWindow = true
		};

		// The Changes tab polls while the app itself runs add/commit/checkout/reset on the same clone.
		// A plain `git status` refreshes the index and takes index.lock to do it, which would make the
		// app's own command fail. Never take optional locks: said twice, as the variable and the option.
		info.Environment["GIT_OPTIONAL_LOCKS"] = "0";
		info.ArgumentList.Add("--no-optional-locks");
		info.ArgumentList.Add("-c");
		info.ArgumentList.Add("core.quotepath=off");
		foreach (var arg in args)
		{
			info.ArgumentList.Add(arg);
		}

		using var process = Process.Start(info) ?? throw new InvalidOperationException("git did not start."); // nosemgrep
		using var stdout = new MemoryStream();
		var copying = process.StandardOutput.BaseStream.CopyToAsync(stdout);
		var errors = process.StandardError.ReadToEndAsync();

		bool finished;
		try
		{
			finished = process.WaitForExit(_gitTimeout) && Task.WaitAll([copying, errors], _gitTimeout);
		}
		catch (AggregateException)
		{
			finished = false;
		}

		if (!finished)
		{
			// Hung (a file system monitor, antivirus, a network share): never wait on it indefinitely.
			try
			{
				process.Kill(entireProcessTree: true);
			}
			catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
			{
				// It exited in the meantime.
			}

			return null;
		}

		return process.ExitCode == 0 ? stdout.ToArray() : null;
	}
}