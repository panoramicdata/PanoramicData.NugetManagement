using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>
/// One tool invocation, as the model asked for it.
/// </summary>
/// <param name="Name">The tool's name.</param>
/// <param name="Arguments">Its arguments, by name.</param>
public sealed record AiToolCall(string Name, IReadOnlyDictionary<string, string> Arguments);

/// <summary>
/// What a tool invocation produced, in a form that goes straight back to the model.
/// </summary>
/// <param name="Content">What the model reads next.</param>
/// <param name="IsError">
/// Whether the call failed. Failure is still a result rather than an exception: the model is told what
/// went wrong so it can correct itself, which is the difference between one wasted turn and a dead run.
/// </param>
/// <param name="IsFinish">Whether the model declared itself done.</param>
public sealed record AiToolResult(string Content, bool IsError = false, bool IsFinish = false);

/// <summary>
/// The tools an AI fix session may use, and the only thing standing between the model and the
/// filesystem.
/// </summary>
/// <remarks>
/// Every path is resolved against the clone's root and refused if it escapes — refused, not sanitised:
/// quietly rewriting <c>../../etc/passwd</c> into something inside the clone would hide the fact that
/// the model tried, and a model that tried once will try again. Refusal comes back as a tool result it
/// can read.
/// <para>
/// Build and test arrive as delegates rather than a <see cref="DashboardService"/> dependency, so the
/// whole toolbox can be tested without a repository, a compiler or a network.
/// </para>
/// </remarks>
public sealed partial class AiFixToolbox(
	string cloneRoot,
	Func<CancellationToken, Task<string>>? build = null,
	Func<CancellationToken, Task<string>>? test = null,
	IReadOnlyCollection<string>? writablePaths = null,
	IReadOnlyCollection<string>? writableFolders = null,
	Func<CancellationToken, Task<string>>? coverage = null,
	bool newFilesOnly = false,
	Func<string, CancellationToken, Task<string?>>? afterWrite = null,
	bool offerRunTests = true,
	Func<string, CancellationToken, Task<string>>? restoreFile = null)
{
	/// <summary>
	/// What to append to a successful write's result: whether it still compiles, say.
	/// </summary>
	/// <remarks>
	/// A model that writes several files before it builds finds out about its first mistake after its
	/// fourth, and rewrites all four. Telling it in the result of the write that made the mistake costs
	/// one build and saves the rest. Null from the delegate means there is nothing to add.
	/// </remarks>
	private async Task<string> WithWriteFeedbackAsync(string message, string relativePath, CancellationToken cancellationToken)
	{
		if (afterWrite is null)
		{
			return message;
		}

		return await afterWrite(relativePath, cancellationToken).ConfigureAwait(false) is { Length: > 0 } note
			? $"{message}\n{note}"
			: message;
	}

	/// <summary>
	/// Folders this session may write anywhere under, in addition to <c>writablePaths</c>.
	/// </summary>
	/// <remarks>
	/// For work whose whole product is new files — a session writing tests cannot name them in advance, but
	/// can be confined to the test project's folder, which keeps it from "fixing" coverage by editing the
	/// production code the tests are meant to exercise.
	/// </remarks>
	private readonly string[]? _writableFolders = writableFolders?
		.Select(folder => folder.Replace('\\', '/').Trim('/') + "/")
		.ToArray();

	/// <summary>Whether this toolbox can run <paramref name="toolName"/>, which decides whether it is described to the model.</summary>
	/// <param name="toolName">The tool.</param>
	public bool Offers(string toolName) => toolName switch
	{
		"run_coverage" => coverage is not null,

		// Only a session untangling uncommitted edits has a committed version to go back to.
		"restore_file" => restoreFile is not null,

		// run_coverage already says whether the tests pass, and knows which failures were there before the
		// session began. A bare run_tests shows the model failures it did not cause and cannot fix, which
		// is how one session came to edit a library's integration tests.
		"run_tests" => coverage is null && offerRunTests,
		_ => true
	};

	/// <summary>
	/// The refusal for a path this session may not write, or null when it may.
	/// </summary>
	private AiToolResult? RefuseUnwritable(string relativePath)
	{
		if (_writable is null && _writableFolders is null)
		{
			return null;
		}

		if (IsWritableFile(relativePath))
		{
			return null;
		}

		if (IsInWritableFolder(relativePath))
		{
			return RefuseExistingFile(relativePath);
		}

		return Error($"You may not write '{relativePath}'. This session may only write: {string.Join(", ", WritableSummary())}.");
	}

	private bool IsWritableFile(string relativePath)
		=> _writable?.Contains(relativePath) == true;

	private bool IsInWritableFolder(string relativePath)
		=> _writableFolders?.Any(folder => relativePath.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) == true;

	private IEnumerable<string> WritableSummary()
		=> (_writable ?? []).Order(StringComparer.Ordinal)
			.Concat((_writableFolders ?? []).Select(folder => folder + "…"));

	/// <summary>
	/// New files only: a file this session created may be edited again, one that was already there may
	/// not. Adding tests cannot be done by changing the tests that exist, and refusing the attempt is the
	/// only guarantee that none was weakened, skipped or deleted along the way.
	/// </summary>
	private AiToolResult? RefuseExistingFile(string relativePath)
	{
		var existed = File.Exists(Path.Combine(_root, relativePath))
			&& !(_originals.TryGetValue(relativePath, out var original) && original is null);

		return newFilesOnly && existed
			? Error($"'{relativePath}' already exists, and in this session existing files are read-only. "
				+ "Create a new file with a different name instead; do not edit this one.")
			: null;
	}

	/// <summary>
	/// The only files this session may write, or null when it may write anywhere in the clone.
	/// </summary>
	/// <remarks>
	/// Set for a fix derived from a human-raised issue and left null for a rule-driven one, and the
	/// difference is the oracle. A rule re-evaluates for free, so a rule-driven session is bounded by
	/// something that can tell it it is wrong; an issue has no such check, so its bound is this list —
	/// the paths screened before the session was ever queued.
	/// <para>
	/// It is the containment that survives every upstream failure at once. If the analysis was fooled,
	/// the gate cleared it and the brief was wrong, a session can still only reach the handful of files
	/// a human-readable screen already accepted.
	/// </para>
	/// </remarks>
	private readonly HashSet<string>? _writable = writablePaths is null
		? null
		: new HashSet<string>(
			writablePaths.Select(path => path.Replace('\\', '/')),
			StringComparer.OrdinalIgnoreCase);

	/// <summary>
	/// How much of a file the model may see at once.
	/// </summary>
	/// <remarks>
	/// A guard on the context window, not on disk. One 2 MB generated file would fill a 131k window and
	/// leave no room for the instructions, so it is cut and said to be cut.
	/// </remarks>
	public static int MaxReadBytes { get; } = 60_000;

	/// <summary>Every tool this toolbox executes, which is also every tool described to the model.</summary>
	public static IReadOnlySet<string> ToolNames { get; } = new HashSet<string>(StringComparer.Ordinal)
	{
		"list_files", "read_file", "replace_in_file", "write_file", "run_build", "run_tests", "run_coverage", "restore_file", "finish"
	};

	private readonly string _root = Path.GetFullPath(cloneRoot);

	private readonly HashSet<string> _filesWritten = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>
	/// Each written file's bytes as they were before this session first touched it, or null where it did
	/// not exist.
	/// </summary>
	private readonly Dictionary<string, byte[]?> _originals = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>
	/// The files this session has written, relative to the clone root.
	/// </summary>
	/// <remarks>
	/// Kept because for some rules it is the only evidence of progress there is. A rule graded by Codacy
	/// on the published branch cannot answer whether the working tree improved, so the question asked
	/// instead is whether the model changed anything at all and left it building — and this is the first
	/// half of that.
	/// </remarks>
	public IReadOnlyCollection<string> FilesWritten => _filesWritten;
}
