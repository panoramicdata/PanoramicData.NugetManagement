using System.Diagnostics;
using System.Runtime.InteropServices;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The tryfindexistingidewindow members of <see cref="IdeDetectionService"/>.</summary>
public partial class IdeDetectionService
{
	private static bool TryFindExistingIdeWindow(string executablePath, out nint windowHandle)
	{
		windowHandle = nint.Zero;
		var processName = Path.GetFileNameWithoutExtension(executablePath);
		if (string.IsNullOrWhiteSpace(processName))
		{
			return false;
		}

		var sw = Stopwatch.StartNew();
		while (sw.ElapsedMilliseconds < 3_000)
		{
			foreach (var candidate in Process.GetProcessesByName(processName))
			{
				try
				{
					if (!candidate.HasExited && candidate.MainWindowHandle != nint.Zero)
					{
						windowHandle = candidate.MainWindowHandle;
						return true;
					}
				}
				catch
				{
					// Ignore race conditions while enumerating processes.
				}
			}

			Thread.Sleep(100);
		}

		return false;
	}

	private IdeLaunchResult FocusMainWindow(InstalledIde ide, DetachedProcess process, nint mainWindowHandle, IdeLaunchResult result)
	{
		var (showResult, setForegroundResult, foregroundPid) = ActivateWindow(mainWindowHandle);
		var isForeground = foregroundPid == process.Id;

		_logger.LogInformation(
			"OpenInIde foreground check: IdeId={IdeId}, PID={Pid}, MainWindowHandle={MainWindowHandle}, ShowWindow={ShowWindow}, SetForeground={SetForeground}, ForegroundPid={ForegroundPid}, IsForeground={IsForeground}",
			ide.Id,
			process.Id,
			mainWindowHandle,
			showResult,
			setForegroundResult,
			foregroundPid,
			isForeground);

		return result with
		{
			MainWindowHandle = mainWindowHandle,
			ShowWindowSucceeded = showResult,
			SetForegroundSucceeded = setForegroundResult,
			ForegroundProcessId = foregroundPid,
			IsLaunchedProcessForeground = isForeground,
			DiagnosticMessage = isForeground
				? "Launched IDE window is in the foreground."
				: "Launched IDE window is not the foreground window."
		};
	}
}
