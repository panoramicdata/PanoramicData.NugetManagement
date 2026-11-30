using System.Text.Json;
using PanoramicData.NugetManagement.Web.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// Tests for what a running AI fix session shows and records: the pane, the status line, the history the
/// model sees, the per-turn cost and the on-disk session log.
/// </summary>
public class AiFixSessionObservabilityTests(ITestOutputHelper output) : AiFixObservabilityTestBase(output)
{
	private static AiFixRequest Request() => new("owner/repo", "X-01", "Rule", "Do the thing.", "System.");

	private static Func<CancellationToken, Task<AiRuleCheck>> Passes()
		=> _ => Task.FromResult(new AiRuleCheck(true, "ok"));

	private static AiModelTurn WriteTurn(string content)
		=> new(null, [Call("write_file", ("path", "n.txt"), ("content", content))]);

	private Task<AiFixOutcome> RunAsync(IChatModel model, int turns, int attempts, Action<string> log)
	{
		Directory.CreateDirectory(Root);
		var session = new AiFixSession(
			model, new AiFixToolbox(Root), new AiFixOptions { MaxTurnsPerAttempt = turns, MaxAttempts = attempts }, log);

		return session.RunAsync(Request(), Passes(), TestContext.Current.CancellationToken);
	}

	[Fact]
	public void CallDetail_ShowsWhatAWritePutsIn_AndNothingForAReadOnlyCall()
	{
		AiFixSession.CallDetail(Call("replace_in_file", ("path", "a.cs"), ("old_text", "x\ny"), ("new_text", "z")))
			.Should().Be("replace in a.cs:\n- x\n- y\n+ z");
		AiFixSession.CallDetail(Call("write_file", ("path", "T.cs"), ("content", new string('a', 500))))
			.Should().StartWith("write T.cs:\n").And.Contain("500 characters");
		AiFixSession.CallDetail(Call("read_file", ("path", "a.cs"))).Should().BeNull();
	}

	[Fact]
	public async Task RunAsync_StreamsWhatTheModelWrote_ToThePane_EvenWithNoThinking()
	{
		Directory.CreateDirectory(Root);
		var model = new ScriptedModel(WriteTurn("hello"));
		var shown = new List<AiStreamDelta>();

		var session = new AiFixSession(
			model, new AiFixToolbox(Root), new AiFixOptions { MaxTurnsPerAttempt = 4, MaxAttempts = 1 }, _ => { }, shown.Add);

		await session.RunAsync(Request(), Passes(), TestContext.Current.CancellationToken);

		shown.Should().Contain(delta => delta.Kind == AiDeltaKind.Content && delta.Text.Contains("write n.txt:\nhello"));
	}

	/// <summary>
	/// The pane is a log of what happened; the status line is where the session stands. It has to carry the
	/// attempt, the turn, the clock, whatever the caller adds, and the last thing that came back.
	/// </summary>
	[Fact]
	public async Task RunAsync_ReportsAStatusLine_OfWhereItHasGotTo()
	{
		Directory.CreateDirectory(Root);
		var statuses = new List<string>();

		var session = new AiFixSession(
			new ScriptedModel(WriteTurn("x")),
			new AiFixToolbox(Root),
			new AiFixOptions { MaxTurnsPerAttempt = 6, MaxAttempts = 2, TimeBudget = TimeSpan.FromMinutes(25) },
			_ => { },
			sessionLog: null,
			onStatus: statuses.Add,
			statusDetail: () => "coverage 54.5% of 62%");

		await session.RunAsync(Request(), Passes(), TestContext.Current.CancellationToken);

		statuses.Should().Contain(status => status.StartsWith("attempt 1/2 · turn 1/6 · 0 of 25 min", StringComparison.Ordinal)
			&& status.Contains("coverage 54.5% of 62%") && status.EndsWith("waiting for the model", StringComparison.Ordinal));
		statuses.Should().Contain(status => status.Contains("last: write_file n.txt: Wrote n.txt."));
		statuses.Last().Should().EndWith("checking whether that fixed it");
	}

	[Fact]
	public void ToolSpecs_DescribeReplaceInFile()
		=> AiFixSession.ToolSpecs.Select(spec => spec.Name).Should().Contain("replace_in_file");

	/// <summary>
	/// The history has to carry the model's calls with their arguments. A line saying only "Calling
	/// write_file." left the model unable to see what it had written, which is how a session came to
	/// re-read a file it had just finished writing.
	/// </summary>
	[Fact]
	public async Task RunAsync_ShowsTheModelItsOwnEarlierCalls()
	{
		var model = new ScriptedModel(WriteTurn("hello"));

		await RunAsync(model, turns: 4, attempts: 1, _ => { });

		var assistant = model.Conversations[1].Single(m => m.Role == "assistant");

		assistant.ToolCalls.Should().ContainSingle()
			.Which.Arguments["content"].Should().Be("hello");
	}

	/// <summary>
	/// A garbled tool call is the model's mistake, and it costs a turn rather than the session. It used
	/// to escape as an exception and end the run with the model never told.
	/// </summary>
	[Fact]
	public async Task RunAsync_ASessionSurvivesOneMalformedToolCall_AndTellsTheModel()
	{
		var model = new FlakyModel();
		var lines = new List<string>();

		var outcome = await RunAsync(model, turns: 4, attempts: 1, lines.Add);

		outcome.Succeeded.Should().BeTrue();
		model.Conversations[1].Last().Content.Should().Contain("malformed");
		lines.Should().Contain(line => line.Contains("could not be read"));
	}

	[Fact]
	public async Task RunAsync_ReportsTheTurnsCost_WhenTheServerSaysWhatItWas()
	{
		var lines = new List<string>();

		var metrics = new AiTurnMetrics(
			3214, TimeSpan.FromSeconds(5.2), 412, TimeSpan.FromSeconds(12.1), TimeSpan.Zero, TimeSpan.FromSeconds(29.7));

		await RunAsync(new ScriptedModel(new AiModelTurn(null, [Finish()], Metrics: metrics)), turns: 2, attempts: 1, lines.Add);

		lines.Should().Contain(line => line.Contains("waited 12.4s") && line.Contains("3,214 tok"));
	}

	[Fact]
	public async Task RunAsync_TellsTheModelWhichFilesItHasAlreadyChanged_OnARetry()
	{
		Directory.CreateDirectory(Root);
		var model = new ScriptedModel(
			new AiModelTurn(null, [Call("write_file", ("path", "n.txt"), ("content", "x")), Call("finish", ("summary", "s"))]),
			new AiModelTurn(null, [Call("finish", ("summary", "s"))]));

		var checks = 0;
		var session = new AiFixSession(
			model, new AiFixToolbox(Root), new AiFixOptions { MaxTurnsPerAttempt = 4, MaxAttempts = 2 }, _ => { });

		await session.RunAsync(
			Request(),
			_ => Task.FromResult(++checks == 2 ? new AiRuleCheck(true, "ok") : new AiRuleCheck(false, "still wrong")),
			TestContext.Current.CancellationToken);

		model.Conversations[1].Last(m => m.Role == "user").Content
			.Should().Contain("still wrong").And.Contain("n.txt");
	}

	[Fact]
	public async Task RunAsync_WritesALogOfEverythingThatHappened()
	{
		Directory.CreateDirectory(Root);
		var logPath = Path.Combine(Root, "logs", "session.jsonl");

		using (var log = new AiSessionLog(logPath))
		{
			var model = new ScriptedModel(
				new AiModelTurn("narrating", [Call("write_file", ("path", "n.txt"), ("content", "hello"))], Thinking: "hmm"));

			var session = new AiFixSession(
				model,
				new AiFixToolbox(Root),
				new AiFixOptions { MaxTurnsPerAttempt = 4, MaxAttempts = 1 },
				_ => { },
				sessionLog: log);

			await session.RunAsync(Request(), Passes(), TestContext.Current.CancellationToken);
		}

		var events = (await File.ReadAllLinesAsync(logPath, TestContext.Current.CancellationToken))
			.Select(line => JsonDocument.Parse(line).RootElement)
			.ToList();

		events.Select(e => e.GetProperty("type").GetString()).Should().Contain(
			["attempt_start", "turn", "tool_result", "rule_check", "session_end"]);

		var turn = events.First(e => e.GetProperty("type").GetString() == "turn");
		turn.GetProperty("thinking").GetString().Should().Be("hmm");
		turn.GetProperty("tool_calls")[0].GetProperty("arguments").GetProperty("content").GetString().Should().Be("hello");

		events.First(e => e.GetProperty("type").GetString() == "tool_result")
			.GetProperty("content").GetString().Should().Be("Wrote n.txt.");
	}

	private abstract class RecordingModel : IChatModel
	{
		public List<IReadOnlyList<AiMessage>> Conversations { get; } = [];

		public Task<AiModelTurn> NextAsync(
			string systemPrompt,
			IReadOnlyList<AiMessage> conversation,
			IReadOnlyList<AiToolSpec> tools,
			Action<AiStreamDelta>? onDelta,
			CancellationToken cancellationToken)
		{
			FakeArguments.Accept(systemPrompt, tools, onDelta, cancellationToken);
			Conversations.Add([.. conversation]);

			return Next();
		}

		protected abstract Task<AiModelTurn> Next();
	}

	private sealed class ScriptedModel(params AiModelTurn[] turns) : RecordingModel
	{
		private int _index;

		protected override Task<AiModelTurn> Next()
			=> Task.FromResult(_index < turns.Length ? turns[_index++] : new AiModelTurn(null, [Finish()]));
	}

	private sealed class FlakyModel : RecordingModel
	{
		private int _calls;

		protected override Task<AiModelTurn> Next()
			=> _calls++ == 0
				? throw new AiModelOutputException("XML syntax error on line 3")
				: Task.FromResult(new AiModelTurn(null, [Finish()]));
	}
}
