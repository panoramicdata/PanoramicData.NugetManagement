using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The appenddoublestar members of <see cref="AiFixToolbox"/>.</summary>
public partial class AiFixToolbox
{
	/// <summary>
	/// Appends the pattern for a "**" at <paramref name="index"/>, and returns how many characters beyond
	/// the one the caller steps over it also consumed.
	/// </summary>
	private static int AppendDoubleStar(StringBuilder builder, string glob, int index)
	{
		// "**/" is any number of folders, including none; a bare "**" is anything.
		if (index + 2 < glob.Length && glob[index + 2] == '/')
		{
			builder.Append("(.*/)?");
			return 2;
		}

		builder.Append(".*");
		return 1;
	}

	private async Task<AiToolResult> ReadFileAsync(AiToolCall call, CancellationToken cancellationToken)
	{
		if (!TryResolve(call, out var relativePath, out var fullPath, out var refusal))
		{
			return refusal;
		}

		if (!File.Exists(fullPath))
		{
			return Error($"There is no file at '{relativePath}'. Use list_files to see what is there.");
		}

		var content = await File.ReadAllTextAsync(fullPath, cancellationToken).ConfigureAwait(false);

		return new AiToolResult(content.Length <= MaxReadBytes
			? content
			: content[..MaxReadBytes]
				+ $"\n\n[truncated: {relativePath} is "
				+ $"{content.Length.ToString(CultureInfo.InvariantCulture)} characters and only the first "
				+ $"{MaxReadBytes.ToString(CultureInfo.InvariantCulture)} are shown]");
	}

	/// <summary>
	/// Replaces one exact piece of a file, which costs the model a few tokens instead of the whole file.
	/// </summary>
	/// <remarks>
	/// <c>write_file</c> makes the model re-emit every line it keeps, and at local-model speeds a large
	/// file is minutes of generation for a one-line change. The match must be exact and unique: a miss or
	/// an ambiguity is an error that says so, because guessing which of several matches was meant would
	/// edit the wrong place and look like success.
	/// </remarks>
	private async Task<AiToolResult> ReplaceInFileAsync(AiToolCall call, CancellationToken cancellationToken)
	{
		if (!TryResolveWritable(call, out var relativePath, out var fullPath, out var refusal))
		{
			return refusal;
		}

		if (CheckReplaceArguments(call, relativePath, fullPath) is { } invalid)
		{
			return invalid;
		}

		var oldText = call.Arguments["old_text"];
		var newText = call.Arguments["new_text"];
		var content = await File.ReadAllTextAsync(fullPath, cancellationToken).ConfigureAwait(false);

		// A file with CRLF line endings holds "\r\n" where the model, which only ever sees and emits "\n",
		// wrote "\n". Matching on the file's own convention is what keeps a correct multi-line match from
		// failing for a reason the model cannot see.
		var crlf = content.Contains("\r\n", StringComparison.Ordinal);
		var search = crlf ? oldText.Replace("\r\n", "\n").Replace("\n", "\r\n") : oldText;
		var replacement = crlf ? newText.Replace("\r\n", "\n").Replace("\n", "\r\n") : newText;

		var first = content.IndexOf(search, StringComparison.Ordinal);

		if (CheckSingleMatch(content, search, first, relativePath) is { } ambiguous)
		{
			return ambiguous;
		}

		Remember(relativePath, fullPath);

		await WriteTextKeepingStyleAsync(
			fullPath,
			string.Concat(content.AsSpan(0, first), replacement, content.AsSpan(first + search.Length)),
			cancellationToken).ConfigureAwait(false);

		_filesWritten.Add(relativePath);

		return new AiToolResult(await WithWriteFeedbackAsync($"Replaced the text in {relativePath}.", relativePath, cancellationToken).ConfigureAwait(false));
	}

	/// <summary>
	/// The error for a replace that is missing an argument or names a file that is not there, or null.
	/// </summary>
	private static AiToolResult? CheckReplaceArguments(AiToolCall call, string relativePath, string fullPath)
	{
		if (!call.Arguments.TryGetValue("old_text", out var oldText) || oldText.Length == 0)
		{
			return Error("replace_in_file needs an 'old_text' argument: the exact existing text to replace.");
		}

		if (!call.Arguments.ContainsKey("new_text"))
		{
			return Error("replace_in_file needs a 'new_text' argument: what to put in its place.");
		}

		return File.Exists(fullPath)
			? null
			: Error($"There is no file at '{relativePath}'. Use write_file to create a new file.");
	}
}
