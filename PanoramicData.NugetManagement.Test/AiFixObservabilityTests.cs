using System.Text.Json;
using PanoramicData.NugetManagement.Web.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// Tests for the model request body, the per-turn timings and the on-disk session log store.
/// </summary>
public class AiFixObservabilityTests(ITestOutputHelper output) : AiFixObservabilityTestBase(output)
{
	/// <summary>
	/// Ollama reads <c>think</c> from the top level of the request and ignores it inside options. The
	/// body is built here from the client's own model, so this holds the two together: if the library's
	/// property names ever change, the model would stop receiving its tools or its context size without
	/// any error.
	/// </summary>
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void DirectBody_CarriesThinkAtTheTopLevel_AlongsideTheRequestTheClientBuilds(bool think)
	{
		var request = new Ollama.Api.Models.ChatRequest
		{
			Model = "qwen3.8:27b",
			Messages = [new() { Role = "user", Content = "hi" }],
			Tools = [.. AiFixSession.ToolSpecs.Select(spec => new Ollama.Api.Models.ChatTool
			{
				Type = Ollama.Api.Models.McpType.Function,
				Function = new Ollama.Api.Models.ChatToolFunction { Name = spec.Name, Description = spec.Description }
			})],
			Options = new Ollama.Api.Models.GenerateOptions { NumCtx = 131_072 }
		};

		var body = JsonDocument.Parse(OllamaChatModel.BuildDirectBody(request, think)).RootElement;

		body.GetProperty("think").GetBoolean().Should().Be(think);
		body.GetProperty("stream").GetBoolean().Should().BeTrue();
		body.GetProperty("model").GetString().Should().Be("qwen3.8:27b");
		body.GetProperty("messages")[0].GetProperty("content").GetString().Should().Be("hi");
		body.GetProperty("tools").GetArrayLength().Should().Be(AiFixSession.ToolSpecs.Count);
		body.GetProperty("options").GetProperty("num_ctx").GetInt32().Should().Be(131_072);
	}

	[Fact]
	public void DirectBody_CarriesAnAssistantsToolCalls()
	{
		var request = new Ollama.Api.Models.ChatRequest
		{
			Model = "m",
			Messages =
			[
				new()
				{
					Role = "assistant",
					Content = string.Empty,
					ToolCalls =
					[
						new Ollama.Api.Models.ChatToolCall
						{
							Function = new Ollama.Api.Models.ChatToolFunctionCall
							{
								Name = "write_file",
								Arguments = new Dictionary<string, object?> { ["path"] = "a.txt" }
							}
						}
					]
				}
			]
		};

		var call = JsonDocument.Parse(OllamaChatModel.BuildDirectBody(request, false)).RootElement
			.GetProperty("messages")[0].GetProperty("tool_calls")[0].GetProperty("function");

		call.GetProperty("name").GetString().Should().Be("write_file");
		call.GetProperty("arguments").GetProperty("path").GetString().Should().Be("a.txt");
	}

	[Fact]
	public void OllamaOptions_ThinkIsOffByDefault_AndSurvivesNormalising()
	{
		new PanoramicData.NugetManagement.Web.Models.OllamaOptions().Think.Should().BeFalse();

		new PanoramicData.NugetManagement.Web.Models.OllamaOptions { Think = true }
			.Normalised().Think.Should().BeTrue();
	}

	[Fact]
	public void Metrics_WaitedIsTotalMinusWhatWasWorkedOn()
	{
		var metrics = new AiTurnMetrics(
			PromptTokens: 811,
			PromptTime: TimeSpan.FromSeconds(1.3),
			GeneratedTokens: 42,
			GeneratedTime: TimeSpan.FromSeconds(1.2),
			LoadTime: TimeSpan.Zero,
			TotalTime: TimeSpan.FromSeconds(311));

		metrics.Waited.TotalSeconds.Should().BeApproximately(308.5, 0.01);
		metrics.TokensPerSecond.Should().BeApproximately(35, 0.01);
	}

	[Theory]
	[InlineData("XML syntax error on line 3: element <function> closed by </parameter>", true)]
	[InlineData("error parsing tool call: raw='{...' err=unexpected end of JSON input", true)]
	[InlineData("model 'qwen3.8:27b' not found", false)]
	[InlineData("connection refused", false)]
	public void MalformedOutput_IsTold_ApartFromARealFault(string error, bool malformed)
		=> OllamaChatModel.IsMalformedOutput(error).Should().Be(malformed);

	[Fact]
	public void SessionLog_None_RecordsNothingAndDoesNotThrow()
	{
		var act = () => AiSessionLog.None.Write("turn", new Dictionary<string, object?>());

		act.Should().NotThrow();
		AiSessionLog.None.Path.Should().BeEmpty();
	}

	/// <summary>
	/// Writes one event to a log for each name, ages the named log by the given days, and purges with the
	/// given retention. Returns the number of files deleted.
	/// </summary>
	private int PurgeWithAgedLog(int retentionDays, string agedRule, int ageDays, params string[] rules)
	{
		var store = new AiSessionLogStore(Root, () => retentionDays);

		foreach (var rule in rules)
		{
			using var log = store.Open("owner/repo", rule);
			log.Write("x", new Dictionary<string, object?>());
		}

		var aged = Directory.EnumerateFiles(Root, $"*{agedRule}.jsonl", SearchOption.AllDirectories).Single();
		File.SetLastWriteTimeUtc(aged, DateTime.UtcNow.AddDays(-ageDays));

		return store.Purge();
	}

	[Fact]
	public void LogStore_Purge_DeletesFilesOlderThanRetention_AndKeepsTheRest()
	{
		var deleted = PurgeWithAgedLog(30, "OLD-01", 31, "OLD-01", "NEW-01");

		deleted.Should().Be(1);
		Directory.EnumerateFiles(Root, "*OLD-01.jsonl", SearchOption.AllDirectories).Should().BeEmpty();
		Directory.EnumerateFiles(Root, "*NEW-01.jsonl", SearchOption.AllDirectories).Should().ContainSingle();
	}

	[Fact]
	public void LogStore_Purge_WithZeroRetention_KeepsEverything()
	{
		var deleted = PurgeWithAgedLog(0, "OLD-01", 400, "OLD-01");

		deleted.Should().Be(0);
		Directory.EnumerateFiles(Root, "*.jsonl", SearchOption.AllDirectories).Should().ContainSingle();
	}

	[Fact]
	public void LogStore_Open_NamesTheFileAfterTheRepositoryAndRule_WithNoPathCharacters()
	{
		using var log = new AiSessionLogStore(Root, () => 30).Open("panoramic data/Some:Repo", "TST-10");

		Path.GetFileName(log.Path).Should().EndWith("__panoramic_data_Some_Repo__TST-10.jsonl");
	}
}
