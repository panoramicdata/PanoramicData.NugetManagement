using PanoramicData.NugetManagement.Web.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// The scratch folder, tool-call builders and file helpers shared by the AI fix observability tests.
/// </summary>
public abstract class AiFixObservabilityTestBase(ITestOutputHelper output) : TestWithOutput(output), IDisposable
{
	protected string Root { get; } = Path.Combine(
		Path.GetTempPath(),
		"nugetmanagement-tests",
		$"observability-{Guid.NewGuid():n}");

	public void Dispose()
	{
		if (Directory.Exists(Root))
		{
			Directory.Delete(Root, recursive: true);
		}

		GC.SuppressFinalize(this);
	}

	protected static AiToolCall Call(string name, params (string Name, string Value)[] arguments)
		=> new(name, arguments.ToDictionary(a => a.Name, a => a.Value, StringComparer.Ordinal));

	protected static AiToolCall Finish() => Call("finish", ("summary", "done"));

	protected Task<AiToolResult> ExecuteAsync(AiToolCall call)
		=> new AiFixToolbox(Root).ExecuteAsync(call, TestContext.Current.CancellationToken);

	protected Task<AiToolResult> ReplaceAsync(string path, string oldText, string newText)
		=> ExecuteAsync(Call("replace_in_file", ("path", path), ("old_text", oldText), ("new_text", newText)));

	protected string Write(string name, string content)
	{
		var path = Path.Combine(Root, name);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, content);

		return path;
	}

	protected Task<string> ReadAsync(string path)
		=> File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);

	protected Task<byte[]> ReadBytesAsync(string path)
		=> File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
}
