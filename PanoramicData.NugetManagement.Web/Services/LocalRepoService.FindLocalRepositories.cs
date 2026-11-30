using System.Text.RegularExpressions;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The findlocalrepositories members of <see cref="LocalRepoService"/>.</summary>
public partial class LocalRepoService
{
	/// <summary>
	/// Finds git checkouts directly inside the user's code directory, paired with the <c>owner/name</c>
	/// their <c>origin</c> remote actually points at.
	/// </summary>
	/// <remarks>
	/// Keyed on the remote rather than the folder name, because a folder can be named anything and the
	/// caller is about to decide which organisation a checkout belongs to. Folders with no readable
	/// origin are left out: there is nothing to match them against, and guessing from the name is how
	/// the wrong repository gets written to. The app's own clone root is skipped so its copies are never
	/// offered back to it as sources.
	/// </remarks>
	public async Task<IReadOnlyList<(string Path, string RepoIdentity)>> FindLocalRepositoriesAsync(
		CancellationToken cancellationToken)
	{
		var codeRoot = GetUserCodeRoot();
		if (codeRoot is null || !Directory.Exists(codeRoot))
		{
			return [];
		}

		var appReposRoot = GetReposRoot();
		var found = new List<(string Path, string RepoIdentity)>();

		foreach (var path in Directory.EnumerateDirectories(codeRoot))
		{
			cancellationToken.ThrowIfCancellationRequested();

			if (!Directory.Exists(Path.Combine(path, ".git"))
				|| path.StartsWith(appReposRoot, StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}

			var (exitCode, output) = await RunCommandAsync(path, "git", ["remote", "get-url", "origin"], cancellationToken)
				.ConfigureAwait(false);
			if (exitCode != 0 || string.IsNullOrWhiteSpace(output))
			{
				continue;
			}

			var identity = ParseRepoIdentity(output.Trim());
			if (identity is null)
			{
				_logger.LogDebug("Skipping {Path}: origin {Origin} is not a GitHub repository", path, output.Trim());
				continue;
			}

			found.Add((path, identity));
		}

		_logger.LogInformation(
			"Found {Count} GitHub checkout(s) in {Root}: {Identities}",
			found.Count,
			codeRoot,
			string.Join(", ", found.Select(f => f.RepoIdentity)));

		return found;
	}

	/// <summary>
	/// Reduces a GitHub remote URL to <c>owner/name</c>, or null if it is not one. Handles the https and
	/// ssh forms, with or without a trailing <c>.git</c>.
	/// </summary>
	/// <remarks>
	/// The host has to be github.com, and that is the point rather than a detail. Without the check, an
	/// <c>owner/name</c> is happily extracted from remotes that have nothing to do with GitHub — a
	/// bitbucket.org URL under the same organisation name yields exactly the identity a GitHub repository
	/// of that name would, and an Azure DevOps path yields a plausible-looking pair of its last two
	/// segments. Both are present in real code directories. Since callers use the result to decide which
	/// repository a directory holds, and then write to it, a confident wrong answer is the worst outcome.
	/// </remarks>
	public static string? ParseRepoIdentity(string remoteUrl)
	{
		var value = remoteUrl.Trim();
		var colon = value.IndexOf(':');

		var path = value.Contains("://", StringComparison.Ordinal)
			? PathFromUrlRemote(value)
			: colon > 0 ? PathFromScpRemote(value, colon) : null;
		if (path is null)
		{
			return null;
		}

		if (path.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
		{
			path = path[..^4];
		}

		// Exactly owner/name: a longer path is not a GitHub repository URL, and silently taking its last
		// two segments is how an Azure DevOps project path turns into a convincing identity.
		var segments = path.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
		return segments.Length == 2 ? $"{segments[0]}/{segments[1]}" : null;
	}
}
