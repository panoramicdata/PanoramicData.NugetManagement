using System.Diagnostics;
using System.Runtime.InteropServices;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The bringtoforeground members of <see cref="IdeDetectionService"/>.</summary>
public partial class IdeDetectionService
{
	private IdeLaunchResult BringToForeground(InstalledIde ide, DetachedProcess process, IdeLaunchResult result)
	{
		try
		{
			var (waited, mainWindowHandle) = WaitForMainWindow(ide, process, result);

			if (mainWindowHandle != nint.Zero)
			{
				return FocusMainWindow(ide, process, mainWindowHandle, waited);
			}

			if (waited.ExitedQuickly)
			{
				return waited;
			}

			_logger.LogWarning("OpenInIde could not resolve main window handle: IdeId={IdeId}, PID={Pid}", ide.Id, process.Id);
			return waited with { DiagnosticMessage = "Could not find a main window handle for the launched process within timeout." };
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "OpenInIde foreground handling failed: IdeId={IdeId}, PID={Pid}", ide.Id, process.Id);
			return result with { DiagnosticMessage = $"Foreground check failed: {ex.Message}" };
		}
	}

	/// <summary>
	/// Waits briefly for the main window to appear. The handle is zero when none did, either because the
	/// process exited first or because the wait ran out.
	/// </summary>
	private (IdeLaunchResult Result, nint Handle) WaitForMainWindow(InstalledIde ide, DetachedProcess process, IdeLaunchResult result)
	{
		var sw = Stopwatch.StartNew();
		nint mainWindowHandle = nint.Zero;

		while (sw.ElapsedMilliseconds < 5_000)
		{
			process.Refresh();
			if (process.HasExited)
			{
				return (DescribeEarlyExit(ide, process, result, sw), nint.Zero);
			}

			mainWindowHandle = process.MainWindowHandle;
			if (mainWindowHandle != nint.Zero)
			{
				break;
			}

			Thread.Sleep(100);
		}

		return (result, mainWindowHandle);
	}

	private IdeLaunchResult DescribeEarlyExit(InstalledIde ide, DetachedProcess process, IdeLaunchResult result, Stopwatch sw)
	{
		process.WaitForExit(250);
		var exitCode = process.ExitCode;
		string? errorOutput = null;

		if (exitCode == 0 && IsSingleInstanceLauncherIde(ide.Id))
		{
			return ReuseExistingWindow(ide, result);
		}

		var diagnosticMessage = $"Process exited before creating a visible main window. Exit code: {exitCode}."
			+ (string.IsNullOrWhiteSpace(errorOutput)
				? " No error output was captured."
				: $" Error: {errorOutput}");

		_logger.LogWarning("OpenInIde launched process exited quickly: IdeId={IdeId}, PID={Pid}, ElapsedMs={ElapsedMs}", ide.Id, process.Id, sw.ElapsedMilliseconds);
		return result with
		{
			ExitedQuickly = true,
			ExitCode = exitCode,
			ErrorOutput = errorOutput,
			DiagnosticMessage = diagnosticMessage
		};
	}

	/// <summary>
	/// A single-instance launcher hands its folder to the window that is already open and exits, so the
	/// window to bring forward is the existing one.
	/// </summary>
	private static IdeLaunchResult ReuseExistingWindow(InstalledIde ide, IdeLaunchResult result)
	{
		if (!TryFindExistingIdeWindow(ide.ExecutablePath, out var existingWindowHandle))
		{
			return result with
			{
				DiagnosticMessage = "Launcher process exited with code 0 before window detection. This can be normal for VS Code when it reuses an existing instance."
			};
		}

		var (showResult, setForegroundResult, foregroundPid) = ActivateWindow(existingWindowHandle);

		return result with
		{
			MainWindowHandle = existingWindowHandle,
			ShowWindowSucceeded = showResult,
			SetForegroundSucceeded = setForegroundResult,
			ForegroundProcessId = foregroundPid,
			IsLaunchedProcessForeground = setForegroundResult,
			DiagnosticMessage = "Launcher process exited with code 0; reused existing IDE window."
		};
	}

	/// <summary>
	/// Maximises a window and asks for it to be brought to the front, then reports what the system did
	/// and which process owns the foreground afterwards.
	/// </summary>
	private static (bool Shown, bool SetForeground, uint ForegroundProcessId) ActivateWindow(nint handle)
	{
		var showResult = ShowWindow(handle, SW_SHOWMAXIMIZED);
		var setForegroundResult = SetForegroundWindow(handle);

		Thread.Sleep(150);

		var foregroundWindow = GetForegroundWindow();
		uint foregroundPid = 0;
		if (foregroundWindow != nint.Zero)
		{
			_ = GetWindowThreadProcessId(foregroundWindow, out foregroundPid);
		}

		return (showResult, setForegroundResult, foregroundPid);
	}

	private static bool IsSingleInstanceLauncherIde(string ideId)
		=> ideId is "vscode" or "vscode-insiders";
}
