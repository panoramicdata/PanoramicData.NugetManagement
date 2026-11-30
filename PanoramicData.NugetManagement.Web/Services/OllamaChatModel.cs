using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Ollama.Api;
using Ollama.Api.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>
/// How to reach Ollama directly, for the one thing the client library cannot do.
/// </summary>
/// <param name="BaseUri">The server's base address.</param>
/// <param name="ApiKey">An optional bearer key.</param>
/// <param name="IdleTimeout">How long the server may be silent before the turn is abandoned.</param>
/// <param name="Think">Whether the model may reason before answering.</param>
public sealed record OllamaDirectOptions(Uri BaseUri, string? ApiKey, TimeSpan IdleTimeout, bool Think);

/// <summary>
/// <see cref="IChatModel"/> backed by an Ollama server, via the Ollama.Api client.
/// </summary>
/// <remarks>
/// Translation only, as <c>OctokitGitHubIssueApi</c> is. Nothing here decides anything: the loop, the
/// tools and the prompt all live behind <see cref="IChatModel"/> so they can be tested without a GPU,
/// and this is the thin piece that cannot be.
/// <para>
/// Native tool calling rather than a text protocol. Ollama.Api models it directly and qwen3 was trained
/// on it, so there is no parser of ours to get wrong; a model that emits nothing usable is handled by
/// the loop, which tells it to call a tool and moves on.
/// </para>
/// </remarks>
public sealed partial class OllamaChatModel(
	OllamaClient client,
	string model,
	int? contextWindow,
	OllamaDirectOptions? direct = null) : IChatModel
{
	private static readonly HttpClient _http = new() { Timeout = Timeout.InfiniteTimeSpan };

	private static readonly JsonSerializerOptions _json = new()
	{
		DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
	};

	/// <summary>
	/// The request as the JSON Ollama receives it, with <c>think</c> added at the top level.
	/// </summary>
	/// <param name="request">The request to send.</param>
	/// <param name="think">Whether the model may reason before answering.</param>
	internal static string BuildDirectBody(ChatRequest request, bool think)
	{
		var body = JsonSerializer.SerializeToNode(request, _json)!.AsObject();
		body["stream"] = true;
		body["think"] = think;

		return body.ToJsonString();
	}

	/// <summary>
	/// Streams a chat turn over plain HTTP, one decoded chunk per line the server sends.
	/// </summary>
	/// <remarks>
	/// The timeout is idle rather than total: it is reset on every line, so a long turn that keeps
	/// producing tokens is never cut off and a stalled one is.
	/// </remarks>
	private static async IAsyncEnumerable<ChatResponse> DirectChunksAsync(
		ChatRequest request,
		OllamaDirectOptions options,
		[EnumeratorCancellation] CancellationToken cancellationToken)
	{
		using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		idle.CancelAfter(options.IdleTimeout);

		using var message = new HttpRequestMessage(HttpMethod.Post, new Uri(options.BaseUri, "api/chat"))
		{
			Content = new StringContent(BuildDirectBody(request, options.Think), Encoding.UTF8, "application/json")
		};

		if (!string.IsNullOrWhiteSpace(options.ApiKey))
		{
			message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.ApiKey);
		}

		using var response = await _http
			.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, idle.Token)
			.ConfigureAwait(false);

		if (!response.IsSuccessStatusCode)
		{
			var detail = await response.Content.ReadAsStringAsync(idle.Token).ConfigureAwait(false);

			throw IsMalformedOutput(detail)
				? new AiModelOutputException($"Ollama returned {(int)response.StatusCode}: {detail}")
				: new InvalidOperationException($"Ollama returned {(int)response.StatusCode}: {detail}");
		}

		var stream = await response.Content.ReadAsStreamAsync(idle.Token).ConfigureAwait(false);
		await using var disposeStream = stream.ConfigureAwait(false);
		using var reader = new StreamReader(stream);

		while (await reader.ReadLineAsync(idle.Token).ConfigureAwait(false) is { } line)
		{
			idle.CancelAfter(options.IdleTimeout);

			if (line.Length == 0)
			{
				continue;
			}

			yield return JsonSerializer.Deserialize<ChatResponse>(line, _json)
				?? throw new InvalidOperationException("Ollama sent a line that was not a chat response.");
		}
	}
}
