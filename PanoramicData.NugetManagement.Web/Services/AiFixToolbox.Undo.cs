using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The undo members of <see cref="AiFixToolbox"/>.</summary>
public partial class AiFixToolbox
{
	/// <summary>
	/// Puts back every file this session wrote, exactly as it was before the session touched it.
	/// </summary>
	/// <returns>How many files were restored or removed.</returns>
	/// <remarks>
	/// The alternative, discarding all local changes in the clone, also destroys whatever was already
	/// there: an earlier fix awaiting review, or a person's own edit. A failed session owes the tree
	/// only the removal of what it did itself. Bytes rather than text, so a byte-order mark or line
	/// ending survives the round trip.
	/// </remarks>
	public int Undo()
	{
		var restored = 0;

		foreach (var (relativePath, original) in _originals)
		{
			var fullPath = Path.GetFullPath(Path.Combine(_root, relativePath));

			if (original is null)
			{
				if (File.Exists(fullPath))
				{
					File.Delete(fullPath);
					restored++;
				}
			}
			else
			{
				File.WriteAllBytes(fullPath, original);
				restored++;
			}
		}

		_originals.Clear();
		_filesWritten.Clear();

		return restored;
	}

	/// <summary>Records a file's current bytes the first time the session is about to change it.</summary>
	private void Remember(string relativePath, string fullPath)
		=> _originals.TryAdd(relativePath, File.Exists(fullPath) ? File.ReadAllBytes(fullPath) : null);

	/// <summary>
	/// Executes one tool call.
	/// </summary>
	/// <param name="call">What the model asked for.</param>
	/// <param name="cancellationToken">Signalled when the user stops the work item.</param>
	public async Task<AiToolResult> ExecuteAsync(AiToolCall call, CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();

		try
		{
			return await DispatchAsync(call, cancellationToken).ConfigureAwait(false);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
		{
			// A tool that throws is a tool result the model can read and correct, not a dead session. One
			// malformed glob once ended a whole run, with the model never told what it had got wrong.
			return Error($"{call.Name} failed: {ex.Message}");
		}
	}

	private async Task<AiToolResult> DispatchAsync(AiToolCall call, CancellationToken cancellationToken)
	{
		return call.Name switch
		{
			"list_files" => ListFiles(call),
			"read_file" => await ReadFileAsync(call, cancellationToken).ConfigureAwait(false),
			"replace_in_file" => await ReplaceInFileAsync(call, cancellationToken).ConfigureAwait(false),
			"write_file" => await WriteFileAsync(call, cancellationToken).ConfigureAwait(false),
			"run_build" => await RunAsync(build, "run_build", cancellationToken).ConfigureAwait(false),
			"run_tests" => await RunAsync(test, "run_tests", cancellationToken).ConfigureAwait(false),
			"run_coverage" => await RunAsync(coverage, "run_coverage", cancellationToken).ConfigureAwait(false),
			"restore_file" => await RestoreFileAsync(call, cancellationToken).ConfigureAwait(false),
			"finish" => Finish(call),
			_ => Error(
				$"There is no tool called '{call.Name}'. The tools available are: "
				+ $"{string.Join(", ", ToolNames.Order(StringComparer.Ordinal))}.")
		};
	}

	private AiToolResult ListFiles(AiToolCall call)
	{
		var requested = call.Arguments.TryGetValue("glob", out var g) && !string.IsNullOrWhiteSpace(g)
			? g.Trim().Replace('\\', '/')
			: "*";

		var matcher = GlobToRegex(requested);

		var matches = Directory
			.EnumerateFiles(_root, "*", SearchOption.AllDirectories)
			.Where(path => !IsUninteresting(path))
			.Select(path => Path.GetRelativePath(_root, path).Replace('\\', '/'))
			.Where(path => matcher.IsMatch(path))
			.Order(StringComparer.OrdinalIgnoreCase)
			.Take(500)
			.ToList();

		return new AiToolResult(matches.Count == 0
			? "No files matched."
			: string.Join("\n", matches));
	}

	/// <summary>
	/// A glob as a model writes it, as a regular expression over repository-relative paths.
	/// </summary>
	/// <remarks>
	/// Models write globs the way they have seen them in other tools — <c>**/*.csproj</c>,
	/// <c>src/*.cs</c>, <c>*/*.csproj</c> — and the file system's own pattern matching accepts none of
	/// the ones with a folder in them, throwing instead. So the files are enumerated plainly and matched
	/// here. A glob with no folder part matches a file name anywhere in the repository, which is what
	/// <c>*.csproj</c> has always meant to this tool.
	/// </remarks>
	private static Regex GlobToRegex(string glob)
	{
		var builder = new StringBuilder(glob.Contains('/', StringComparison.Ordinal) ? "^" : "^(.*/)?");

		var i = 0;
		while (i < glob.Length)
		{
			switch (glob[i])
			{
				case '*' when i + 1 < glob.Length && glob[i + 1] == '*':
					i += AppendDoubleStar(builder, glob, i);
					break;
				case '*':
					builder.Append("[^/]*");
					break;
				case '?':
					builder.Append("[^/]");
					break;
				default:
					builder.Append(Regex.Escape(glob[i].ToString()));
					break;
			}

			i++;
		}

		return new Regex(builder.Append('$').ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
	}
}
