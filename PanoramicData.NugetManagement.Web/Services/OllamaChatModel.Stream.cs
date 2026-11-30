using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Ollama.Api;
using Ollama.Api.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The stream members of <see cref="OllamaChatModel"/>.</summary>
public partial class OllamaChatModel
{
	/// <summary>
	/// One turn, reported fragment by fragment as it arrives and assembled into the same result.
	/// </summary>
	/// <remarks>
	/// The two channels are kept apart all the way through. Ollama sends a thinking model's reasoning
	/// on <c>thinking</c> and its answer on <c>content</c>, and gluing them together here would leave
	/// the pane no way to tell a long think from a long answer.
	/// <para>
	/// Tool calls are collected from whichever chunks carry them rather than from the last one: Ollama
	/// emits them on the chunk that completes them, which is not necessarily the chunk that ends the
	/// turn.
	/// </para>
	/// </remarks>
	private static async Task<AiModelTurn> StreamAsync(
		IAsyncEnumerable<ChatResponse> chunks,
		Action<AiStreamDelta> onDelta,
		CancellationToken cancellationToken)
	{
		var content = new StringBuilder();
		var thinkingText = new StringBuilder();
		var calls = new List<AiToolCall>();
		AiTurnMetrics? metrics = null;

		await foreach (var chunk in chunks.WithCancellation(cancellationToken).ConfigureAwait(false))
		{
			Throw(chunk.Error);

			// Only the closing chunk carries the server's measurements; earlier ones leave them null.
			metrics = Measure(chunk) ?? metrics;

			if (chunk.Message is not { } message)
			{
				continue;
			}

			if (message.Thinking is { Length: > 0 } thinking)
			{
				thinkingText.Append(thinking);
				onDelta(new AiStreamDelta(AiDeltaKind.Thinking, thinking));
			}

			if (message.Content is { Length: > 0 } fragment)
			{
				content.Append(fragment);
				onDelta(new AiStreamDelta(AiDeltaKind.Content, fragment));
			}

			calls.AddRange(Calls(message));
		}

		return new AiModelTurn(
			content.Length == 0 ? null : content.ToString(),
			calls,
			thinkingText.Length == 0 ? null : thinkingText.ToString(),
			metrics);
	}

	/// <summary>
	/// The server's own account of a turn, or null when it gave none.
	/// </summary>
	/// <remarks>
	/// Ollama reports durations in nanoseconds. A response with no total is one that was not the closing
	/// chunk, or came from a server that does not measure — either way there is nothing to report.
	/// </remarks>
	private static AiTurnMetrics? Measure(ChatResponse response)
	{
		if (response.TotalDuration is not { } total)
		{
			return null;
		}

		static TimeSpan Nanoseconds(long? value) => TimeSpan.FromTicks((value ?? 0) / 100);

		return new AiTurnMetrics(
			response.PromptEvalCount ?? 0,
			Nanoseconds(response.PromptEvalDuration),
			response.EvalCount ?? 0,
			Nanoseconds(response.EvalDuration),
			Nanoseconds(response.LoadDuration),
			Nanoseconds(total));
	}

	/// <summary>
	/// One conversation message in Ollama's form, with an assistant's tool calls carried across.
	/// </summary>
	private static ChatMessage Translate(AiMessage message) => new()
	{
		Role = message.Role,
		Content = message.Content,
		ToolCalls = message.ToolCalls is { Count: > 0 } calls
			? [.. calls.Select(call => new ChatToolCall
			{
				Function = new ChatToolFunctionCall
				{
					Name = call.Name,
					Arguments = call.Arguments.ToDictionary(a => a.Key, a => (object?)a.Value, StringComparer.Ordinal)
				}
			})]
			: null
	};

	/// <summary>
	/// One turn, waited for in full.
	/// </summary>
	private async Task<AiModelTurn> CompleteAsync(ChatRequest request, CancellationToken cancellationToken)
	{
		var response = await client.Chat.ChatAsync(request, cancellationToken).ConfigureAwait(false);

		Throw(response.Error);

		return new AiModelTurn(
			response.Message?.Content,
			Calls(response.Message),
			response.Message?.Thinking is { Length: > 0 } thinking ? thinking : null,
			Measure(response));
	}
}
