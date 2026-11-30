using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The finish members of <see cref="AiFixToolbox"/>.</summary>
public partial class AiFixToolbox
{
	private static AiToolResult Finish(AiToolCall call)
		=> new(
			call.Arguments.TryGetValue("summary", out var summary) && !string.IsNullOrWhiteSpace(summary)
				? summary
				: "Finished, with no summary given.",
			IsError: false,
			IsFinish: true);

	/// <summary>
	/// Resolves the call's <c>path</c> argument, refusing anything that leaves the clone.
	/// </summary>
	/// <remarks>
	/// The comparison is on the fully-resolved path, so <c>..</c>, a rooted path and a mixture of
	/// separators are all handled by the same check rather than by three string tests that each have to
	/// be right.
	/// </remarks>
	private bool TryResolve(
		AiToolCall call,
		out string relativePath,
		out string fullPath,
		out AiToolResult refusal)
	{
		relativePath = string.Empty;
		fullPath = string.Empty;

		if (!call.Arguments.TryGetValue("path", out var requested) || string.IsNullOrWhiteSpace(requested))
		{
			refusal = Error($"{call.Name} needs a 'path' argument, relative to the repository root.");
			return false;
		}

		var candidate = Path.GetFullPath(Path.Combine(_root, requested.Replace('\\', '/')));

		if (!candidate.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
			&& !string.Equals(candidate, _root, StringComparison.OrdinalIgnoreCase))
		{
			refusal = Error(
				$"'{requested}' is outside the repository. Paths must be relative to the repository root "
				+ "and must not leave it.");
			return false;
		}

		relativePath = Path.GetRelativePath(_root, candidate).Replace('\\', '/');
		fullPath = candidate;
		refusal = new AiToolResult(string.Empty);
		return true;
	}

	/// <summary>
	/// Resolves the call's <c>path</c> argument as <see cref="TryResolve"/> does, and also refuses a
	/// path this session may not write.
	/// </summary>
	private bool TryResolveWritable(
		AiToolCall call,
		out string relativePath,
		out string fullPath,
		out AiToolResult refusal)
	{
		if (!TryResolve(call, out relativePath, out fullPath, out refusal))
		{
			return false;
		}

		if (RefuseUnwritable(relativePath) is not { } refused)
		{
			return true;
		}

		refusal = refused;
		return false;
	}

	private static AiToolResult Error(string message) => new(message, IsError: true);

	/// <summary>Build and test output is long and the interesting part is at the end.</summary>
	private static string Tail(string output)
	{
		if (output.Length <= MaxReadBytes)
		{
			return output;
		}

		return "[earlier output omitted]\n" + output[^MaxReadBytes..];
	}

	/// <summary>
	/// Build output and version control are not the repository's source, and listing them buries what is.
	/// </summary>
	private static bool IsUninteresting(string path)
	{
		var normalised = path.Replace('\\', '/');

		return normalised.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
			|| normalised.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
			|| normalised.Contains("/.git/", StringComparison.OrdinalIgnoreCase);
	}
}
