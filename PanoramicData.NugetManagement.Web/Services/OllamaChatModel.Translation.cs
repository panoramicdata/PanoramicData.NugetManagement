using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Ollama.Api;
using Ollama.Api.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The throw members of <see cref="OllamaChatModel"/>.</summary>
public partial class OllamaChatModel
{
	/// <summary>Fails the turn on an error the server reported, which is not an HTTP failure.</summary>
	private static void Throw(string? error)
	{
		if (error is not { Length: > 0 })
		{
			return;
		}

		throw IsMalformedOutput(error)
			? new AiModelOutputException($"Ollama reported: {error}")
			: new InvalidOperationException($"Ollama reported: {error}");
	}

	/// <summary>
	/// Whether a server error is the model's own badly formed output rather than a fault in the setup.
	/// </summary>
	/// <param name="error">The server's error text.</param>
	internal static bool IsMalformedOutput(string error)
		=> error.Contains("syntax error", StringComparison.OrdinalIgnoreCase)
			|| error.Contains("error parsing tool call", StringComparison.OrdinalIgnoreCase)
			|| error.Contains("unexpected end", StringComparison.OrdinalIgnoreCase)
			|| error.Contains("invalid character", StringComparison.OrdinalIgnoreCase);

	private static List<AiToolCall> Calls(ChatMessage? message)
		=> message?.ToolCalls?.Select(Translate).ToList() ?? [];

	private static ChatTool Translate(AiToolSpec spec) => new()
	{
		Type = McpType.Function,
		Function = new ChatToolFunction
		{
			Name = spec.Name,
			Description = spec.Description,
			Parameters = new ChatToolFunctionParameters
			{
				Type = McpType.Object,
				Properties = spec.Parameters.ToDictionary(
					p => p.Key,
					p => new ChatToolFunctionInputSchemaProperty
					{
						// Every argument is a string. A small model asked for an integer often sends "3"
						// anyway, and rejecting that as a schema violation loses a turn to a distinction
						// that does not matter to any of these tools.
						Type = McpType.String,
						Description = p.Value
					}),
				Required = [.. spec.Required]
			}
		}
	};

	/// <summary>
	/// One tool call, with every argument reduced to a string.
	/// </summary>
	/// <remarks>
	/// Ollama hands arguments back as loosely-typed objects because that is what the model produced. The
	/// toolbox wants strings, and a number or a boolean that arrives as one is still the right value —
	/// so it is converted rather than refused.
	/// </remarks>
	private static AiToolCall Translate(ChatToolCall call)
		=> new(
			call.Function.Name,
			call.Function.Arguments.ToDictionary(
				a => a.Key,
				a => a.Value?.ToString() ?? string.Empty,
				StringComparer.Ordinal));

	/// <inheritdoc />
	public async Task<AiModelTurn> NextAsync(
		string systemPrompt,
		IReadOnlyList<AiMessage> conversation,
		IReadOnlyList<AiToolSpec> tools,
		Action<AiStreamDelta>? onDelta,
		CancellationToken cancellationToken)
	{
		var messages = new List<ChatMessage>
		{
			new() { Role = "system", Content = systemPrompt }
		};

		messages.AddRange(conversation.Select(Translate));

		var request = new ChatRequest
		{
			Model = model,
			Messages = messages,
			Stream = false,
			Tools = [.. tools.Select(Translate)],

			// The window is stated rather than left to the server's default, which is commonly far smaller
			// than the model supports — a truncated conversation looks exactly like a model that has
			// forgotten what it was asked.
			Options = contextWindow is null ? null : new GenerateOptions { NumCtx = contextWindow }
		};

		// The direct route exists for one field the client cannot send: <c>think</c>, which Ollama reads
		// from the top level of the request and silently ignores inside options. A reasoning model left to
		// think spent four minutes and five thousand tokens deliberating one turn of a one-line fix.
		if (direct is not null)
		{
			return await StreamAsync(
				DirectChunksAsync(request, direct, cancellationToken),
				onDelta ?? (_ => { }),
				cancellationToken).ConfigureAwait(false);
		}

		return onDelta is null
			? await CompleteAsync(request, cancellationToken).ConfigureAwait(false)
			: await StreamAsync(client.Chat.ChatStreamAsync(request, cancellationToken), onDelta, cancellationToken)
				.ConfigureAwait(false);
	}
}
