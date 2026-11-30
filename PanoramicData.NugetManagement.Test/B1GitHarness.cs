using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// Running git, building throwaway repositories and removing them again, for the tests that need a real one.
/// </summary>
internal static class B1GitHarness
{
	/// <summary>A path under the shared test folder that does not exist yet.</summary>
	public static string NewPath(string prefix)
		=> Path.Combine(Path.GetTempPath(), "nugetmanagement-tests", $"{prefix}-{Guid.NewGuid():n}");

	/// <summary>Writes a file at a forward-slash relative path under <paramref name="root"/>, creating its folders.</summary>
	public static void WriteFile(string root, string relativePath, string content)
	{
		var full = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)); // nosemgrep
		Directory.CreateDirectory(Path.GetDirectoryName(full)!);
		File.WriteAllText(full, content); // nosemgrep
	}

	/// <summary>Creates and returns an empty directory under the shared test folder.</summary>
	public static string CreateTempDirectory(string prefix)
	{
		var path = NewPath(prefix);
		Directory.CreateDirectory(path);

		return path;
	}

	/// <summary>Runs git in <paramref name="directory"/>, failing the test unless it exits zero.</summary>
	public static void RunGit(string directory, params string[] args)
	{
		var info = new ProcessStartInfo("git") { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true };
		foreach (var arg in args)
		{
			info.ArgumentList.Add(arg);
		}

		using var process = Process.Start(info)!; // nosemgrep
		process.StandardOutput.ReadToEnd();
		process.StandardError.ReadToEnd();
		process.WaitForExit();
		process.ExitCode.Should().Be(0);
	}

	/// <summary>Runs git in <paramref name="workingDirectory"/> and returns its trimmed output.</summary>
	public static string Git(string workingDirectory, params string[] arguments)
	{
		var (exitCode, output) = LocalRepoService
			.RunCommandAsync(workingDirectory, "git", arguments, CancellationToken.None)
			.GetAwaiter()
			.GetResult();

		return exitCode == 0
			? output.Trim()
			: throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed: {output}");
	}

	/// <summary>Deletes a directory tree, clearing the read-only flag git puts on its object files.</summary>
	public static void DeleteTree(string path)
	{
		foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
		{
			File.SetAttributes(file, FileAttributes.Normal);
		}

		Directory.Delete(path, recursive: true);
	}

	/// <summary>Deletes a directory tree if it is there, and does not fail the test if it cannot.</summary>
	public static void DeleteTreeQuietly(string path)
	{
		try
		{
			if (Directory.Exists(path))
			{
				DeleteTree(path);
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			// A leftover temp directory is not worth failing a test over.
		}
	}

	/// <summary>Makes a repository under the shared test folder with the given files in one commit.</summary>
	public static string InitRepository(string prefix, params (string Name, string Content)[] files)
	{
		var root = NewPath(prefix);
		Directory.CreateDirectory(root);
		RunGit(root, "init", "-q");
		RunGit(root, "config", "user.email", "t@example.com");
		RunGit(root, "config", "user.name", "t");
		RunGit(root, "config", "core.autocrlf", "false");
		foreach (var (name, content) in files)
		{
			File.WriteAllText(Path.Combine(root, name), content);
		}

		RunGit(root, "add", "-A");
		RunGit(root, "commit", "-q", "-m", "init");

		return root;
	}

	/// <summary>The repository folder name the scratch clone helpers use.</summary>
	public const string ScratchRepository = "o/Sample";

	/// <summary>A new root path under the shared test folder; nothing is created.</summary>
	public static string NewRoot() => NewPath("root");

	/// <summary>A local repository service whose clones live under <paramref name="root"/>.</summary>
	public static LocalRepoService CreateLocalRepoService(string root)
		=> CreateLocalRepoService(root, out _, out _);

	private static LocalRepoService CreateLocalRepoService(
		string root, out IOptions<AppSettings> appSettings, out RuntimeSettingsService runtimeSettings)
	{
		appSettings = Options.Create(new AppSettings { LocalReposRoot = root });
		runtimeSettings = new RuntimeSettingsService(appSettings, NullLogger<RuntimeSettingsService>.Instance);

		return new LocalRepoService(runtimeSettings, NullLogger<LocalRepoService>.Instance);
	}

	/// <summary>A dashboard service whose local clones live under <paramref name="root"/>.</summary>
	public static DashboardService CreateDashboardService(string root)
	{
		var localRepo = CreateLocalRepoService(root, out var appSettings, out var runtimeSettings);
		var cache = new DashboardCacheService(NullLogger<DashboardCacheService>.Instance, Path.Combine(root, "dashboard-cache.json"));

		return DashboardTestFactory.Create(appSettings, runtimeSettings, localRepo, cache);
	}

	/// <summary>A clone with one commit whose origin is a bare repository nested inside it.</summary>
	public static void CreateClone(string root, string owner, string name)
	{
		var clone = Path.Combine(root, Path.GetFileName(owner), Path.GetFileName(name)); // nosemgrep
		var origin = Path.Combine(clone, Path.GetFileName(owner), Path.GetFileName(name)); // nosemgrep
		Directory.CreateDirectory(clone);
		RunAll(clone, ["init", "-q", "-b", "main"], ["config", "core.autocrlf", "false"], ["config", "user.name", "Test"], ["config", "user.email", "test@example.com"]);
		File.WriteAllText(Path.Combine(clone, "README.md"), "seed\n"); // nosemgrep
		RunAll(clone, ["add", "-A"], ["commit", "-q", "-m", "first"]);

		Directory.CreateDirectory(origin);
		Git(origin, "init", "-q", "--bare", "-b", "main");
		File.AppendAllText(Path.Combine(clone, ".git", "info", "exclude"), $"{owner}/\n"); // nosemgrep
		RunAll(clone, ["remote", "add", "origin", $"{owner}/{name}"], ["push", "-q", "-u", "origin", "main"]);
	}

	private static void RunAll(string workingDirectory, params string[][] commands)
	{
		foreach (var arguments in commands)
		{
			Git(workingDirectory, arguments);
		}
	}

	/// <summary>Creates the scratch repository with one committed file, tracked.txt, and returns its path.</summary>
	public static async Task<string> InitScratchRepoAsync(LocalRepoService service, CancellationToken cancellationToken)
	{
		var path = service.GetLocalPath(ScratchRepository);
		Directory.CreateDirectory(path);

		await RunAllAsync(
			path,
			cancellationToken,
			["init", "-q", "-b", "main"],
			["config", "user.email", "t@example.com"],
			["config", "user.name", "Test"],
			["config", "commit.gpgsign", "false"],
			["config", "core.autocrlf", "false"]).ConfigureAwait(false);
		await File.WriteAllTextAsync(Path.Combine(path, "tracked.txt"), "one\n", cancellationToken).ConfigureAwait(false);
		await RunAllAsync(path, cancellationToken, ["add", "-A"], ["commit", "-q", "-m", "first"]).ConfigureAwait(false);

		return path;
	}

	private static async Task RunAllAsync(string workingDirectory, CancellationToken cancellationToken, params string[][] commands)
	{
		foreach (var arguments in commands)
		{
			await LocalRepoService.RunCommandAsync(workingDirectory, "git", arguments, cancellationToken).ConfigureAwait(false);
		}
	}

	/// <summary>Edits the committed file and adds an untracked one, so the scratch tree is dirty.</summary>
	public static async Task DirtyTreeAsync(LocalRepoService service, CancellationToken cancellationToken)
	{
		var path = service.GetLocalPath(ScratchRepository);
		await File.WriteAllTextAsync(Path.Combine(path, "tracked.txt"), "changed\n", cancellationToken).ConfigureAwait(false);
		await File.WriteAllTextAsync(Path.Combine(path, "new.txt"), "new\n", cancellationToken).ConfigureAwait(false);
	}
}
