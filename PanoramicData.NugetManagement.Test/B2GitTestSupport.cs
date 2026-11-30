using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// Real-git plumbing shared by the tests that build throwaway repositories in a temporary folder.
/// </summary>
internal static class B2GitTestSupport
{
	public static string NewRoot() => Path.Combine(Path.GetTempPath(), "nugetmanagement-tests", Guid.NewGuid().ToString("n"));

	public static LocalRepoService CreateLocalRepoService(string root)
	{
		var appSettings = Options.Create(new AppSettings { LocalReposRoot = root });
		var runtimeSettings = new RuntimeSettingsService(appSettings, NullLogger<RuntimeSettingsService>.Instance);
		return new LocalRepoService(runtimeSettings, NullLogger<LocalRepoService>.Instance);
	}

	/// <summary>
	/// A dashboard service over a local repository root, with its cache held in the same folder.
	/// </summary>
	public static DashboardService CreateDashboardService(string root)
	{
		var appSettings = Options.Create(new AppSettings { LocalReposRoot = root });
		var runtimeSettings = new RuntimeSettingsService(appSettings, NullLogger<RuntimeSettingsService>.Instance);
		var localRepo = new LocalRepoService(runtimeSettings, NullLogger<LocalRepoService>.Instance);
		var cache = new DashboardCacheService(
			NullLogger<DashboardCacheService>.Instance,
			Path.Combine(root, "dashboard-cache.json"));

		return DashboardTestFactory.Create(appSettings, runtimeSettings, localRepo, cache);
	}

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

	/// <summary>
	/// A clone with one commit whose origin is a bare repository nested inside it.
	/// </summary>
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

	public static void DeleteTree(string root)
	{
		try
		{
			if (Directory.Exists(root))
			{
				// Git marks its object files read-only, which Directory.Delete will not remove.
				foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
				{
					File.SetAttributes(file, FileAttributes.Normal);
				}

				Directory.Delete(root, recursive: true);
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			// A leftover temp directory is not worth failing a test over.
		}
	}
}
