using System.Text.RegularExpressions;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>
/// Service for executing git and dotnet CLI commands on local repositories.
/// </summary>
public partial class LocalRepoService
{
	/// <summary>
	/// Matches ANSI/VT escape sequences (e.g. colour codes like <c>ESC[31;1m</c>) that
	/// console tools such as pwsh emit. These render as gibberish in the dashboard's
	/// plain-text console, so they are stripped from captured output.
	/// </summary>
	[GeneratedRegex(@"\x1B(?:[@-Z\\-_]|\[[0-?]*[ -/]*[@-~])")]
	private static partial Regex AnsiEscapeRegex();

	/// <summary>
	/// Removes ANSI/VT escape sequences from a line of captured process output.
	/// </summary>
	private static string StripAnsi(string line) => AnsiEscapeRegex().Replace(line, string.Empty);

	private readonly RuntimeSettingsService _runtimeSettings;
	private readonly ILogger<LocalRepoService> _logger;

	/// <summary>
	/// Initializes a new instance of the <see cref="LocalRepoService"/> class.
	/// </summary>
	/// <remarks>
	/// Takes <see cref="RuntimeSettingsService"/> rather than <see cref="AppSettings"/> so the clone root
	/// is read from the one place that knows the answer. Reading AppSettings directly worked only because
	/// the settings service copies any persisted override into it on construction — which made the root
	/// depend on whether that had happened yet, and it had not when the root was first needed at start-up.
	/// </remarks>
	public LocalRepoService(RuntimeSettingsService runtimeSettings, ILogger<LocalRepoService> logger)
	{
		_runtimeSettings = runtimeSettings;
		_logger = logger;
	}

	/// <summary>
	/// The app-owned clone directory, created alongside this application's own repository.
	/// </summary>
	private const string DefaultReposFolderName = ".nugetmanagement-repos";

	/// <summary>
	/// Gets the root directory the app clones repositories into.
	/// </summary>
	/// <remarks>
	/// This is deliberately a directory of the app's own, and not the directory that holds the user's
	/// working copies. It used to be the latter: the walk below found this application's repository and
	/// returned its <em>parent</em>, so every clone, sync, commit and push the app performed happened
	/// inside whatever the user had checked out there. Since <see cref="CommitToPullRequestBranchAsync"/> stages with
	/// <c>git add -A</c>, a bulk fix could commit and push the user's uncommitted work along with its own
	/// changes, on whatever branch they happened to be on. Cloning into the app's own root keeps the two
	/// apart, and lets clones be qualified by owner (see <see cref="GetLocalPath"/>) without dictating how
	/// the user arranges their own repositories.
	/// </remarks>
	public string GetReposRoot() => _runtimeSettings.LocalReposRoot ?? GetDefaultReposRoot();

	/// <summary>
	/// Creates the clone root if it is not there, and returns it.
	/// </summary>
	/// <remarks>
	/// Called at start-up and whenever the root changes, so a configured root that does not exist is not a
	/// state the app can be in. It used to be: the root was only created as a side effect of the first
	/// clone, so until then — or if the folder was deleted afterwards — the settings page named a location
	/// that was not there and offered a dead Open button for it. The folder belongs to the app, so its
	/// existence is not something to wait for permission on.
	/// </remarks>
	public string EnsureReposRootExists()
	{
		var root = GetReposRoot();

		try
		{
			Directory.CreateDirectory(root);
		}
		catch (Exception ex)
		{
			// A root that cannot be created is worth a line in the log, but not worth refusing to start:
			// everything that writes to it reports its own failure, and the path is on the settings page.
			_logger.LogWarning(ex, "Could not create the clone root {Root}", root);
		}

		return root;
	}

	/// <summary>
	/// The clone root used when nothing has been configured, which is also what the settings page names so
	/// that choosing it again is how you go back to it.
	/// </summary>
	public static string GetDefaultReposRoot()
	{
		// Walk up from the current working directory to find a .git folder: the directory containing it
		// is this application's own repository, and the app's clone root sits beside it — near the user's
		// code (so paths stay short and on the same volume) but plainly not one of their repositories.
		var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
		while (dir is not null)
		{
			if (Directory.Exists(Path.Combine(dir.FullName, ".git")))
			{
				return Path.Combine(dir.Parent?.FullName ?? dir.FullName, DefaultReposFolderName);
			}

			dir = dir.Parent;
		}

		// Published or installed, with no repository above us: fall back to per-user application data.
		return Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
			"PanoramicData.NugetManagement",
			"repos");
	}

	/// <summary>
	/// Gets the directory the user keeps their own clones in — the one this application's repository
	/// sits in alongside them — or null when that cannot be established.
	/// </summary>
	/// <remarks>
	/// The app never writes here. It is read to offer a shortcut: a repository already on this machine
	/// can be copied into the app's own root instead of fetched again. See
	/// <see cref="FindLocalRepositoriesAsync"/>.
	/// </remarks>
	public static string? GetUserCodeRoot()
	{
		var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
		while (dir is not null)
		{
			if (Directory.Exists(Path.Combine(dir.FullName, ".git")))
			{
				return dir.Parent?.FullName;
			}

			dir = dir.Parent;
		}

		return null;
	}
}
