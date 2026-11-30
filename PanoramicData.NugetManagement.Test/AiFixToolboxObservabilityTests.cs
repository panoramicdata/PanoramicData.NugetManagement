using System.Text;
using PanoramicData.NugetManagement.Web.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// Tests for the AI fix toolbox: the patch tool, the undo of a failed session, the file listing and the
/// way written files keep their byte-order mark and line endings.
/// </summary>
public class AiFixToolboxObservabilityTests(ITestOutputHelper output) : AiFixObservabilityTestBase(output)
{
	private static readonly byte[] _byteOrderMark = [0xEF, 0xBB, 0xBF];

	/// <summary>
	/// The model only ever writes "\n". A multi-line match against a CRLF file has to succeed anyway, and
	/// the file has to stay CRLF.
	/// </summary>
	[Theory]
	[InlineData("one\ntwo\nthree\n", "two", "TWO", "one\nTWO\nthree\n")]
	[InlineData("one\r\ntwo\r\nthree\r\n", "one\ntwo", "ONE\nTWO", "ONE\r\nTWO\r\nthree\r\n")]
	public async Task ReplaceInFile_ReplacesOneExactMatch_AndKeepsTheLineEndings(string content, string oldText, string newText, string expected)
	{
		var path = Write("a.txt", content);

		var result = await ReplaceAsync("a.txt", oldText, newText);

		result.IsError.Should().BeFalse();
		(await ReadAsync(path)).Should().Be(expected);
	}

	[Theory]
	[InlineData("one\n", "absent", "not found", "write_file")]
	[InlineData("x\nx\n", "x", "more than once", "more than once")]
	public async Task ReplaceInFile_WhenTheMatchIsNotExactlyOne_ErrorsAndWritesNothing(string content, string oldText, string firstFragment, string secondFragment)
	{
		var path = Write("a.txt", content);

		var result = await ReplaceAsync("a.txt", oldText, "y");

		result.IsError.Should().BeTrue();
		result.Content.Should().Contain(firstFragment).And.Contain(secondFragment);
		(await ReadAsync(path)).Should().Be(content);
	}

	[Fact]
	public async Task ReplaceInFile_RecordsTheFileAsWritten()
	{
		Write("a.txt", "one\n");
		var toolbox = new AiFixToolbox(Root);

		await toolbox.ExecuteAsync(
			Call("replace_in_file", ("path", "a.txt"), ("old_text", "one"), ("new_text", "two")),
			TestContext.Current.CancellationToken);

		toolbox.FilesWritten.Should().Contain("a.txt");
	}

	[Fact]
	public async Task ReplaceInFile_HonoursTheWriteAllowlist()
	{
		var blocked = Write("a.txt", "one\n");
		Write("b.txt", "one\n");
		var toolbox = new AiFixToolbox(Root, writablePaths: ["b.txt"]);

		var result = await toolbox.ExecuteAsync(
			Call("replace_in_file", ("path", "a.txt"), ("old_text", "one"), ("new_text", "two")),
			TestContext.Current.CancellationToken);

		result.IsError.Should().BeTrue();
		(await ReadAsync(blocked)).Should().Be("one\n");
	}

	/// <summary>
	/// A failed session must remove only its own work. The file it did not touch, and the edit that was
	/// already in a file before it started, both have to survive.
	/// </summary>
	[Fact]
	public async Task Undo_RestoresWhatTheSessionWrote_AndLeavesEverythingElse()
	{
		var edited = Write("edited.txt", "before\n");
		var untouched = Write("untouched.txt", "someone else's change\n");
		var toolbox = new AiFixToolbox(Root);

		await toolbox.ExecuteAsync(
			Call("replace_in_file", ("path", "edited.txt"), ("old_text", "before"), ("new_text", "after")),
			TestContext.Current.CancellationToken);
		await toolbox.ExecuteAsync(
			Call("write_file", ("path", "created.txt"), ("content", "new")),
			TestContext.Current.CancellationToken);

		toolbox.Undo().Should().Be(2);

		(await ReadAsync(edited)).Should().Be("before\n");
		File.Exists(Path.Combine(Root, "created.txt")).Should().BeFalse();
		(await ReadAsync(untouched)).Should().Be("someone else's change\n");
		toolbox.FilesWritten.Should().BeEmpty();
	}

	[Fact]
	public async Task Undo_RestoresTheOriginalOfAFileWrittenTwice_NotTheIntermediate()
	{
		var path = Write("a.txt", "v0");
		var toolbox = new AiFixToolbox(Root);

		await toolbox.ExecuteAsync(Call("write_file", ("path", "a.txt"), ("content", "v1")), TestContext.Current.CancellationToken);
		await toolbox.ExecuteAsync(Call("write_file", ("path", "a.txt"), ("content", "v2")), TestContext.Current.CancellationToken);

		toolbox.Undo();

		(await ReadAsync(path)).Should().Be("v0");
	}

	private Task<AiToolResult> ListAsync(string glob)
		=> ExecuteAsync(Call("list_files", ("glob", glob)));

	private void CreateFiles(params string[] relativePaths)
	{
		foreach (var relativePath in relativePaths)
		{
			Write(relativePath, "x");
		}
	}

	[Theory]
	[InlineData("**/*.csproj")]
	[InlineData("*.csproj")]
	[InlineData("src/*.csproj")]
	[InlineData("src/**/*.csproj")]
	[InlineData("src\\*.csproj")]
	[InlineData("*/*.csproj")]
	public async Task ListFiles_AcceptsTheGlobsModelsActuallyWrite(string glob)
	{
		CreateFiles("root.txt", Path.Combine("src", "A.csproj"), Path.Combine("src", "deep", "B.csproj"));

		var result = await ListAsync(glob);

		result.IsError.Should().BeFalse();
		result.Content.Should().Contain("src/A.csproj");
	}

	[Fact]
	public async Task ListFiles_WithAFolderPrefix_ReturnsOnlyThatFolder()
	{
		CreateFiles(Path.Combine("a", "X.cs"), Path.Combine("b", "Y.cs"));

		var result = await ListAsync("a/*.cs");

		result.Content.Should().Be("a/X.cs");
	}

	/// <summary>
	/// "*/*.csproj" is exactly one folder deep, as in any other glob implementation. It is the pattern
	/// that once killed a session, and matching it must not also sweep in everything below.
	/// </summary>
	[Fact]
	public async Task ListFiles_SingleStarFolder_IsExactlyOneLevelDeep()
	{
		CreateFiles(Path.Combine("src", "A.csproj"), Path.Combine("src", "deep", "B.csproj"), "Top.csproj");

		var result = await ListAsync("*/*.csproj");

		result.Content.Should().Be("src/A.csproj");
	}

	/// <summary>
	/// A malformed argument must come back as a result the model can read. It used to escape as an
	/// IOException and end the whole session.
	/// </summary>
	[Fact]
	public async Task AToolThatThrows_IsAnErrorResult_NotAnException()
	{
		Directory.CreateDirectory(Root);

		var result = await ExecuteAsync(Call("read_file", ("path", "a\0b")));

		result.IsError.Should().BeTrue();
		result.Content.Should().Contain("read_file failed");
	}

	private async Task<string> WriteWithByteOrderMarkAsync(string name, string text)
	{
		var path = Path.Combine(Root, name);
		Directory.CreateDirectory(Root);
		await File.WriteAllBytesAsync(path, [.. _byteOrderMark, .. Encoding.UTF8.GetBytes(text)], TestContext.Current.CancellationToken).ConfigureAwait(false);

		return path;
	}

	/// <summary>
	/// A model emits plain text with <c>\n</c> and no byte-order mark. Writing a file through it must not
	/// change either: the whole-file diff that results is what buried a one-line fix in noise.
	/// </summary>
	[Fact]
	public async Task WriteFile_KeepsTheExistingFilesByteOrderMarkAndLineEndings()
	{
		var path = await WriteWithByteOrderMarkAsync("p.csproj", "<a>\r\n</a>\r\n");

		await ExecuteAsync(Call("write_file", ("path", "p.csproj"), ("content", "<a>\n<b/>\n</a>\n")));

		var bytes = await ReadBytesAsync(path);

		bytes.Take(3).Should().Equal(_byteOrderMark);
		Encoding.UTF8.GetString(bytes).Should().Be("﻿<a>\r\n<b/>\r\n</a>\r\n");
	}

	[Fact]
	public async Task ReplaceInFile_KeepsTheByteOrderMark()
	{
		var path = await WriteWithByteOrderMarkAsync("p.csproj", "<a>x</a>");

		await ReplaceAsync("p.csproj", "x", "y");

		(await ReadBytesAsync(path)).Take(3).Should().Equal(_byteOrderMark);
	}

	[Fact]
	public async Task WriteFile_ForANewFile_WritesItAsGiven_WithNoByteOrderMark()
	{
		Directory.CreateDirectory(Root);

		await ExecuteAsync(Call("write_file", ("path", "new.txt"), ("content", "a\nb\n")));

		(await ReadBytesAsync(Path.Combine(Root, "new.txt"))).Should().Equal(Encoding.UTF8.GetBytes("a\nb\n"));
	}
}
