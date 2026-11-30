using System.Diagnostics;
using System.Globalization;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The describeturn members of <see cref="AiFixSession"/>.</summary>
public partial class AiFixSession
{
	/// <summary>
	/// One line saying what a turn cost: how long it queued, and how fast the model worked once it was
	/// being served.
	/// </summary>
	private static string DescribeTurn(int turn, AiTurnMetrics? metrics, TimeSpan wall)
		=> metrics is null
			? $"⏱ turn {turn.ToString(CultureInfo.InvariantCulture)}: {Seconds(wall)}"
			: $"⏱ turn {turn.ToString(CultureInfo.InvariantCulture)}: waited {Seconds(metrics.Waited)} · "
				+ $"prompt {metrics.PromptTokens.ToString("N0", CultureInfo.InvariantCulture)} tok in {Seconds(metrics.PromptTime)} · "
				+ $"generated {metrics.GeneratedTokens.ToString("N0", CultureInfo.InvariantCulture)} tok in "
				+ $"{Seconds(metrics.GeneratedTime)} ({metrics.TokensPerSecond.ToString("N0", CultureInfo.InvariantCulture)} tok/s)";

	private static string Seconds(TimeSpan span)
		=> $"{span.TotalSeconds.ToString("N1", CultureInfo.InvariantCulture)}s";

	/// <summary>The arguments worth showing in the log: the path, where there is one.</summary>
	/// <summary>
	/// The text a write puts into a file, shortened, for the pane. Null for a call with nothing worth showing.
	/// </summary>
	/// <param name="call">The tool call.</param>
	internal static string? CallDetail(AiToolCall call)
	{
		static string Cut(string text) => text.Length <= 400 ? text : text[..400] + $"… ({text.Length.ToString(CultureInfo.InvariantCulture)} characters)";

		return call.Name switch
		{
			"replace_in_file" when call.Arguments.TryGetValue("old_text", out var old) && call.Arguments.TryGetValue("new_text", out var replacement)
				=> $"replace in {call.Arguments.GetValueOrDefault("path")}:\n- {Cut(old).Replace("\n", "\n- ", StringComparison.Ordinal)}\n+ {Cut(replacement).Replace("\n", "\n+ ", StringComparison.Ordinal)}",
			"write_file" when call.Arguments.TryGetValue("content", out var content)
				=> $"write {call.Arguments.GetValueOrDefault("path")}:\n{Cut(content)}",
			"finish" when call.Arguments.TryGetValue("summary", out var summary)
				=> $"finish: {Cut(summary)}",
			_ => null
		};
	}

	private static string DescribeArguments(AiToolCall call)
		=> call.Arguments.TryGetValue("path", out var path) ? $" {path}" : string.Empty;

	/// <summary>
	/// One line of a tool result for the log. The full result goes to the model, not to the reader.
	/// </summary>
	private static string Summarise(string content)
	{
		var firstLine = content.Split('\n')[0].Trim();

		return firstLine.Length <= 160 ? firstLine : firstLine[..160] + "…";
	}

	private List<string> WrittenFiles()
		=> toolbox.FilesWritten.Order(StringComparer.OrdinalIgnoreCase).ToList();
}
