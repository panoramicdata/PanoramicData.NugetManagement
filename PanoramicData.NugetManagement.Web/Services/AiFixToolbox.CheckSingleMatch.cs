using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The checksinglematch members of <see cref="AiFixToolbox"/>.</summary>
public partial class AiFixToolbox
{
	/// <summary>
	/// The error unless the text to replace appears exactly once, or null when it does.
	/// </summary>
	private static AiToolResult? CheckSingleMatch(string content, string search, int first, string relativePath)
	{
		if (first < 0)
		{
			return Error(
				$"old_text was not found in '{relativePath}'. It must match the file exactly, including "
				+ "whitespace. Use read_file to copy the text exactly, or use write_file to replace the whole file.");
		}

		return content.IndexOf(search, first + search.Length, StringComparison.Ordinal) >= 0
			? Error(
				$"old_text appears more than once in '{relativePath}'. Include more surrounding lines so it "
				+ "matches exactly one place.")
			: null;
	}

	private async Task<AiToolResult> WriteFileAsync(AiToolCall call, CancellationToken cancellationToken)
	{
		if (!TryResolveWritable(call, out var relativePath, out var fullPath, out var refusal))
		{
			return refusal;
		}

		if (!call.Arguments.TryGetValue("content", out var content))
		{
			return Error("write_file needs a 'content' argument holding the file's complete new text.");
		}

		var directory = Path.GetDirectoryName(fullPath);

		if (directory is { Length: > 0 })
		{
			Directory.CreateDirectory(directory);
		}

		Remember(relativePath, fullPath);

		await WriteTextKeepingStyleAsync(fullPath, content, cancellationToken).ConfigureAwait(false);

		_filesWritten.Add(relativePath);

		return new AiToolResult(await WithWriteFeedbackAsync($"Wrote {relativePath}.", relativePath, cancellationToken).ConfigureAwait(false));
	}

	/// <summary>
	/// Puts one file back as it is in the last commit, or removes it if the commit does not have it.
	/// </summary>
	/// <remarks>
	/// For a session untangling edits nobody reviewed: the quickest honest fix for a change that broke the
	/// build is often to not have made it. The file's current bytes are remembered first, so the session's
	/// own undo still returns the tree to how it stood before the session began.
	/// </remarks>
	private async Task<AiToolResult> RestoreFileAsync(AiToolCall call, CancellationToken cancellationToken)
	{
		if (restoreFile is null)
		{
			return Error("restore_file is not available for this repository.");
		}

		if (!TryResolveWritable(call, out var relativePath, out var fullPath, out var refusal))
		{
			return refusal;
		}

		Remember(relativePath, fullPath);

		var message = await restoreFile(relativePath, cancellationToken).ConfigureAwait(false);

		_filesWritten.Add(relativePath);

		return new AiToolResult(await WithWriteFeedbackAsync(message, relativePath, cancellationToken).ConfigureAwait(false));
	}

	/// <summary>
	/// Writes text the way the file it replaces was written: same byte-order mark, same line endings.
	/// </summary>
	/// <remarks>
	/// A model sees and emits plain text with <c>\n</c> line breaks and no byte-order mark, so a file
	/// written through it comes out different from how it went in even where not one character was meant
	/// to change. Across an estate that is thousands of lines of unrelated diff, and for a CRLF
	/// repository it is the whole file. A file that did not exist is written as given.
	/// </remarks>
	private static async Task WriteTextKeepingStyleAsync(string fullPath, string text, CancellationToken cancellationToken)
	{
		var bom = false;
		var crlf = false;

		if (File.Exists(fullPath))
		{
			var existing = await File.ReadAllBytesAsync(fullPath, cancellationToken).ConfigureAwait(false);

			bom = existing.Length >= 3 && existing[0] == 0xEF && existing[1] == 0xBB && existing[2] == 0xBF;
			crlf = Encoding.UTF8.GetString(existing).Contains("\r\n", StringComparison.Ordinal);
		}

		var normalised = text.Replace("\r\n", "\n", StringComparison.Ordinal);

		if (crlf)
		{
			normalised = normalised.Replace("\n", "\r\n", StringComparison.Ordinal);
		}

		await File.WriteAllTextAsync(fullPath, normalised, new UTF8Encoding(bom), cancellationToken).ConfigureAwait(false);
	}

	private static async Task<AiToolResult> RunAsync(
		Func<CancellationToken, Task<string>>? action,
		string toolName,
		CancellationToken cancellationToken)
		=> action is null
			? Error($"{toolName} is not available for this repository.")
			: new AiToolResult(Tail(await action(cancellationToken).ConfigureAwait(false)));
}
