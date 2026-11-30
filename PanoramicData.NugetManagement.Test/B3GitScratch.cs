using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>Builds a real one-commit git clone under a scratch root for the clone-handling tests.</summary>
internal static class B3GitScratch
{
	public const string Repository = "o/Sample";

	public static LocalRepoService CreateService(string root)
	{
		var appSettings = Options.Create(new AppSettings { LocalReposRoot = root });
		var runtimeSettings = new RuntimeSettingsService(appSettings, NullLogger<RuntimeSettingsService>.Instance);
		return new LocalRepoService(runtimeSettings, NullLogger<LocalRepoService>.Instance);
	}

	/// <summary>Creates the repository with one committed file, tracked.txt, and returns its path.</summary>
	public static async Task<string> InitRepoAsync(LocalRepoService service, CancellationToken cancellationToken)
	{
		var path = service.GetLocalPath(Repository);
		Directory.CreateDirectory(path);

		foreach (var arguments in new[]
		{
			new[] { "init", "-q", "-b", "main" },
			["config", "user.email", "t@example.com"],
			["config", "user.name", "Test"],
			["config", "commit.gpgsign", "false"],
			["config", "core.autocrlf", "false"]
		})
		{
			await LocalRepoService.RunCommandAsync(path, "git", arguments, cancellationToken).ConfigureAwait(false);
		}

		await File.WriteAllTextAsync(Path.Combine(path, "tracked.txt"), "one\n", cancellationToken).ConfigureAwait(false);
		await LocalRepoService.RunCommandAsync(path, "git", ["add", "-A"], cancellationToken).ConfigureAwait(false);
		await LocalRepoService.RunCommandAsync(path, "git", ["commit", "-q", "-m", "first"], cancellationToken).ConfigureAwait(false);

		return path;
	}

	/// <summary>Edits the committed file and adds an untracked one, so the tree is dirty.</summary>
	public static async Task DirtyTreeAsync(LocalRepoService service, CancellationToken cancellationToken)
	{
		var path = service.GetLocalPath(Repository);
		await File.WriteAllTextAsync(Path.Combine(path, "tracked.txt"), "changed\n", cancellationToken).ConfigureAwait(false);
		await File.WriteAllTextAsync(Path.Combine(path, "new.txt"), "new\n", cancellationToken).ConfigureAwait(false);
	}
}
