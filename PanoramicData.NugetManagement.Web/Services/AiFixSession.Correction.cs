using System.Diagnostics;
using System.Globalization;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The correction members of <see cref="AiFixSession"/>.</summary>
public partial class AiFixSession
{
	private int _turn;

	private string? _lastEvent;

	/// <summary>
	/// The correction sent when the rule still fails. The rule's own message, verbatim: it is the most
	/// precise correction available and it is already written for whoever has to act on it. Said
	/// alongside what has already been changed, because a model whose attempt ended mid-way has no other
	/// way to know what state the files are in.
	/// </summary>
	private AiMessage Correction(AiRuleCheck check)
	{
		var changed = toolbox.FilesWritten.Count == 0
			? "You have not changed any file yet."
			: $"Files you have changed so far: {string.Join(", ", WrittenFiles())}.";

		return new AiMessage(
			"user",
			$"That did not fix it. The rule still reports: {check.Message}\n\n{changed}\n\n"
			+ "Read the files again if you need to, then make the change that would satisfy the rule.");
	}

	/// <summary>Records how the session ended, and hands the outcome back.</summary>
	private AiFixOutcome Ended(AiFixOutcome outcome)
	{
		_log.Write("session_end", new Dictionary<string, object?>
		{
			["succeeded"] = outcome.Succeeded,
			["attempts"] = outcome.Attempts,
			["summary"] = outcome.Summary,
			["files_written"] = WrittenFiles()
		});

		return outcome;
	}

	/// <summary>
	/// One attempt: turns of tool calls until the model finishes or the turn limit is reached.
	/// </summary>
	/// <returns>What the model said when it called <c>finish</c>, or null when it ran out of turns.</returns>
	private async Task<string?> RunAttemptAsync(
		List<AiMessage> conversation,
		AiFixRequest request,
		int attempt,
		CancellationToken cancellationToken)
	{
		for (var turn = 0; turn < options.MaxTurnsPerAttempt; turn++)
		{
			cancellationToken.ThrowIfCancellationRequested();

			if (OutOfTime)
			{
				onOutput("   ⏱ Time budget spent; checking the rule with what has been done.");
				return null;
			}

			if (await TakeTurnAsync(conversation, request, attempt, turn + 1, cancellationToken).ConfigureAwait(false) is { } finishText)
			{
				return finishText;
			}
		}

		onOutput($"   ⚠️ Turn limit reached without finishing; checking the rule anyway.");

		return null;
	}

	/// <summary>
	/// One turn: asks the model, then runs what it asked for.
	/// </summary>
	/// <returns>What the model said if it called <c>finish</c> on this turn, otherwise null.</returns>
	private async Task<string?> TakeTurnAsync(
		List<AiMessage> conversation,
		AiFixRequest request,
		int attempt,
		int turnNumber,
		CancellationToken cancellationToken)
	{
		_turn = turnNumber;
		ReportStatus("waiting for the model");
		var turnTimer = Stopwatch.StartNew();

		if (await AskModelAsync(conversation, request, attempt, turnNumber, turnTimer, cancellationToken).ConfigureAwait(false) is not { } next)
		{
			return null;
		}

		turnTimer.Stop();

		onOutput(DescribeTurn(turnNumber, next.Metrics, turnTimer.Elapsed));

		_log.Write("turn", TurnRecord(attempt, turnNumber, next, turnTimer.Elapsed));

		if (next.ToolCalls.Count == 0)
		{
			// Prose is not progress. Said plainly rather than treated as an answer, because a small
			// model that has started explaining itself will keep explaining itself.
			conversation.Add(new AiMessage("assistant", next.Text ?? string.Empty));
			conversation.Add(new AiMessage(
				"user",
				"Do not explain. Call a tool. Use replace_in_file or write_file to make the change, then call finish."));

			return null;
		}

		// The calls themselves, with their arguments, and not a sentence about them. Whatever the model
		// said alongside them is dropped from the history: it was narration, and repeating it back
		// teaches the next turn to narrate.
		conversation.Add(new AiMessage("assistant", string.Empty, next.ToolCalls));

		return await RunToolCallsAsync(conversation, next, attempt, turnNumber, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// Asks the model for its next turn. Null when its tool call could not be read, which has already
	/// been logged and answered.
	/// </summary>
	private async Task<AiModelTurn?> AskModelAsync(
		List<AiMessage> conversation,
		AiFixRequest request,
		int attempt,
		int turnNumber,
		Stopwatch turnTimer,
		CancellationToken cancellationToken)
	{
		try
		{
			return await model
				.NextAsync(request.SystemPrompt, conversation, _tools, onDelta, cancellationToken)
				.ConfigureAwait(false);
		}
		catch (AiModelOutputException ex)
		{
			// The model's own garbled tool call. Worth one turn and a plain telling-off, not the session:
			// the same call usually comes out right the second time once it knows it came out wrong.
			turnTimer.Stop();

			onOutput($"   ⚠️ Turn {turnNumber.ToString(CultureInfo.InvariantCulture)}: the model's tool call could not be read ({Summarise(ex.Message)}).");

			_log.Write("model_error", new Dictionary<string, object?>
			{
				["attempt"] = attempt,
				["turn"] = turnNumber,
				["message"] = ex.Message,
				["wall_seconds"] = Math.Round(turnTimer.Elapsed.TotalSeconds, 1)
			});

			conversation.Add(new AiMessage(
				"user",
				"Your last tool call was malformed and could not be read. Make it again. Keep every argument "
				+ "plain text, and do not put XML or tool-call markup inside file contents."));

			return null;
		}
	}

	private static Dictionary<string, object?> TurnRecord(int attempt, int turnNumber, AiModelTurn next, TimeSpan wall)
		=> new()
		{
			["attempt"] = attempt,
			["turn"] = turnNumber,
			["thinking"] = next.Thinking,
			["text"] = next.Text,
			["tool_calls"] = next.ToolCalls
				.Select(call => new Dictionary<string, object?> { ["name"] = call.Name, ["arguments"] = call.Arguments })
				.ToList(),
			["wall_seconds"] = Math.Round(wall.TotalSeconds, 1),
			["metrics"] = next.Metrics is { } m ? MetricsRecord(m) : null
		};

	private static Dictionary<string, object?> MetricsRecord(AiTurnMetrics m)
		=> new()
		{
			["prompt_tokens"] = m.PromptTokens,
			["prompt_seconds"] = Math.Round(m.PromptTime.TotalSeconds, 2),
			["generated_tokens"] = m.GeneratedTokens,
			["generated_seconds"] = Math.Round(m.GeneratedTime.TotalSeconds, 2),
			["load_seconds"] = Math.Round(m.LoadTime.TotalSeconds, 2),
			["total_seconds"] = Math.Round(m.TotalTime.TotalSeconds, 2),
			["waited_seconds"] = Math.Round(m.Waited.TotalSeconds, 2),
			["tokens_per_second"] = Math.Round(m.TokensPerSecond, 1)
		};

	/// <summary>
	/// Runs each tool call the model made, in order, and answers it in the conversation.
	/// </summary>
	/// <returns>What the <c>finish</c> call said, or null when none of them was <c>finish</c>.</returns>
	private async Task<string?> RunToolCallsAsync(
		List<AiMessage> conversation,
		AiModelTurn next,
		int attempt,
		int turnNumber,
		CancellationToken cancellationToken)
	{
		string? finishText = null;

		foreach (var call in next.ToolCalls)
		{
			var toolTimer = Stopwatch.StartNew();
			var result = await toolbox.ExecuteAsync(call, cancellationToken).ConfigureAwait(false);
			toolTimer.Stop();

			onOutput($"   {(result.IsError ? "⚠️" : "→")} {call.Name}{DescribeArguments(call)}: "
				+ $"{Summarise(result.Content)} ({Seconds(toolTimer.Elapsed)})");

			// With thinking off there is no reasoning to watch, so what the model is doing has to be shown
			// instead: the text it is putting in, which says more than a file name does.
			if (CallDetail(call) is { Length: > 0 } detail)
			{
				onDelta?.Invoke(new AiStreamDelta(AiDeltaKind.Content, detail + "\n"));
			}

			_log.Write("tool_result", new Dictionary<string, object?>
			{
				["attempt"] = attempt,
				["turn"] = turnNumber,
				["name"] = call.Name,
				["is_error"] = result.IsError,
				["seconds"] = Math.Round(toolTimer.Elapsed.TotalSeconds, 2),
				["content"] = result.Content
			});

			conversation.Add(new AiMessage("tool", result.Content));

			_lastEvent = $"{call.Name}{DescribeArguments(call)}: {Truncate(Summarise(result.Content), 70)}";
			ReportStatus("waiting for the model");

			if (result.IsFinish)
			{
				finishText = result.Content;
			}
		}

		return finishText;
	}
}
