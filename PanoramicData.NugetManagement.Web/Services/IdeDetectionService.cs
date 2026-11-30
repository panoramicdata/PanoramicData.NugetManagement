using System.Diagnostics;
using System.Runtime.InteropServices;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>
/// Detects installed IDEs on the local machine and provides default selection logic.
/// </summary>
public partial class IdeDetectionService
{
	private const int SW_SHOWMAXIMIZED = 3;

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SetForegroundWindow(nint hWnd);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool ShowWindow(nint hWnd, int nCmdShow);

	[DllImport("user32.dll")]
	private static extern nint GetForegroundWindow();

	[DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(nint hWnd, out uint processId);

	private readonly ILogger<IdeDetectionService> _logger;
	private List<InstalledIde>? _detectedIdes;

	/// <summary>
	/// Initializes a new instance of the <see cref="IdeDetectionService"/> class.
	/// </summary>
	/// <param name="logger">Logger used for IDE launch diagnostics.</param>
	public IdeDetectionService(ILogger<IdeDetectionService> logger)
	{
		_logger = logger;
	}

	/// <summary>
	/// Gets the list of detected IDE installations on the local machine.
	/// </summary>
	public IReadOnlyList<InstalledIde> DetectedIdes => _detectedIdes ??= B5IdeInstallDetector.Detect();

	/// <summary>
	/// Returns the IDE id that should be used as the default when the user has not yet chosen.
	/// Priority order: VS Code Insiders, VS 2026 Insiders, VS Code, VS 2026 (any edition), Rider.
	/// Returns null if no IDE is detected.
	/// </summary>
	public string? GetDefaultIdeId()
	{
		var ides = DetectedIdes;
		if (ides.Count == 0)
		{
			return null;
		}

		string[] priorityOrder =
		[
			"vscode-insiders",
			"vs2026-insiders",
			"vscode",
			"vs2026-enterprise",
			"vs2026-professional",
			"vs2026-community",
			"rider"
		];

		foreach (var id in priorityOrder)
		{
			if (ides.Any(i => i.Id == id))
			{
				return id;
			}
		}

		// Fallback to first detected
		return ides[0].Id;
	}

	/// <summary>
	/// Clears the cached IDE list so the next access to <see cref="DetectedIdes"/> re-detects.
	/// </summary>
	public void Refresh() => _detectedIdes = null;

	/// <summary>
	/// Opens the specified local path in the given IDE.
	/// </summary>
	/// <param name="ide">The IDE to open.</param>
	/// <param name="localPath">The local repository path to open.</param>
	internal IdeLaunchResult OpenInIde(InstalledIde ide, string localPath)
	{
		var targetPath = FindTargetPath(ide, localPath);

		_logger.LogInformation("OpenInIde requested: IdeId={IdeId}, DisplayName={DisplayName}, ExecutablePath={ExecutablePath}, LocalPath={LocalPath}, TargetPath={TargetPath}",
			ide.Id,
			ide.DisplayName,
			ide.ExecutablePath,
			localPath,
			targetPath);

		var (process, failure) = StartProcess(ide, localPath, targetPath);
		if (process is null)
		{
			return failure!;
		}

		_logger.LogInformation("OpenInIde process launched: IdeId={IdeId}, PID={Pid}", ide.Id, process.Id);

		var result = IdeLaunchResult.Launched(
			ide.Id,
			ide.DisplayName,
			ide.ExecutablePath,
			targetPath,
			process.Id);

		if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
		{
			result = BringToForeground(ide, process, result);
		}

		// Releases this app's handle on the IDE; it does not terminate it.
		process.Dispose();

		return result;
	}

	/// <summary>
	/// The solution file to open when the IDE opens them, else the folder itself.
	/// </summary>
	private static string FindTargetPath(InstalledIde ide, string localPath)
	{
		// Find a .slnx or .sln file in the local path
		string? targetPath = null;

		if (ide.OpensSolutionFiles)
		{
			targetPath = Directory.EnumerateFiles(localPath, "*.slnx").FirstOrDefault()
				?? Directory.EnumerateFiles(localPath, "*.sln").FirstOrDefault();
		}

		return targetPath ?? localPath;
	}

	/// <summary>
	/// Starts the IDE. The process is null when it could not be started, and the failure says why.
	/// </summary>
	private (DetachedProcess? Process, IdeLaunchResult? Failure) StartProcess(InstalledIde ide, string localPath, string targetPath)
	{
		DetachedProcess? process;
		try
		{
			// Detached, so the IDE - and any AI session running inside it - survives this app stopping or crashing.
			process = DetachedProcessLauncher.Start(ide.ExecutablePath, targetPath, localPath, _logger);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "OpenInIde failed to start process for IdeId={IdeId} at {ExecutablePath}", ide.Id, ide.ExecutablePath);
			return (null, IdeLaunchResult.Failed(
				ide.Id,
				ide.DisplayName,
				ide.ExecutablePath,
				targetPath,
				$"Failed to start process: {ex.Message}"));
		}

		if (process is null)
		{
			_logger.LogWarning("OpenInIde could not start a process for IdeId={IdeId} at {ExecutablePath}", ide.Id, ide.ExecutablePath);
			return (null, IdeLaunchResult.Failed(
				ide.Id,
				ide.DisplayName,
				ide.ExecutablePath,
				targetPath,
				"The IDE process could not be started."));
		}

		return (process, null);
	}

	internal sealed record IdeLaunchResult(
		bool Started,
		string IdeId,
		string IdeDisplayName,
		string ExecutablePath,
		string TargetPath,
		int? ProcessId,
		bool ExitedQuickly,
		int? ExitCode,
		string? ErrorOutput,
		nint MainWindowHandle,
		bool? ShowWindowSucceeded,
		bool? SetForegroundSucceeded,
		uint? ForegroundProcessId,
		bool? IsLaunchedProcessForeground,
		string? DiagnosticMessage)
	{
		public static IdeLaunchResult Failed(string ideId, string ideDisplayName, string executablePath, string targetPath, string message)
			=> new(
				Started: false,
				IdeId: ideId,
				IdeDisplayName: ideDisplayName,
				ExecutablePath: executablePath,
				TargetPath: targetPath,
				ProcessId: null,
				ExitedQuickly: false,
				ExitCode: null,
				ErrorOutput: null,
				MainWindowHandle: nint.Zero,
				ShowWindowSucceeded: null,
				SetForegroundSucceeded: null,
				ForegroundProcessId: null,
				IsLaunchedProcessForeground: null,
				DiagnosticMessage: message);

		public static IdeLaunchResult Launched(string ideId, string ideDisplayName, string executablePath, string targetPath, int processId)
			=> new(
				Started: true,
				IdeId: ideId,
				IdeDisplayName: ideDisplayName,
				ExecutablePath: executablePath,
				TargetPath: targetPath,
				ProcessId: processId,
				ExitedQuickly: false,
				ExitCode: null,
				ErrorOutput: null,
				MainWindowHandle: nint.Zero,
				ShowWindowSucceeded: null,
				SetForegroundSucceeded: null,
				ForegroundProcessId: null,
				IsLaunchedProcessForeground: null,
				DiagnosticMessage: null);
	}
}
