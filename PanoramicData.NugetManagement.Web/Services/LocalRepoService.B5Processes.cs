using System.Diagnostics;
namespace PanoramicData.NugetManagement.Web.Services;

public partial class LocalRepoService
{
	/// <summary>
	/// Runs the Publish.ps1 script.
	/// </summary>
	public async Task<(bool Success, string Output)> RunPublishScriptAsync(
		string repoIdentity,
		Action<string>? onOutput,
		CancellationToken cancellationToken)
	{
		var path = GetLocalPath(repoIdentity);
		var publishScript = Path.Combine(path, "Publish.ps1");
		if (!File.Exists(publishScript))
		{
			return (false, "Publish.ps1 not found.");
		}

		_logger.LogInformation("Running Publish.ps1 in {Path}", path);
		return await RunCommandWithStreamingAsync(path, "pwsh", ["-ExecutionPolicy", "Bypass", "-File", "Publish.ps1"], onOutput, cancellationToken, null).ConfigureAwait(false);
	}

	/// <summary>
	/// Builds the <see cref="ProcessStartInfo"/> shared by <see cref="RunCommandAsync"/> and
	/// <see cref="RunCommandWithStreamingAsync"/>.
	/// </summary>
	/// <remarks>
	/// Arguments travel as discrete <see cref="ProcessStartInfo.ArgumentList"/> entries rather than a
	/// pre-formatted <see cref="ProcessStartInfo.Arguments"/> string. A value built by string
	/// concatenation (a branch name, commit message, or URL) can contain a space, a quote, or a leading
	/// "-" that would otherwise be re-split into extra arguments or mistaken for a flag by the child
	/// process; ArgumentList passes each token through untouched (Codacy SEC-01: CommandInjection).
	/// </remarks>
	private static readonly string[] _inheritedSdkVariables =
	[
		"MSBUILD_EXE_PATH",
		"MSBuildExtensionsPath",
		"MSBuildSDKsPath",
		"DOTNET_HOST_PATH",
		"DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR",
		"DOTNET_MSBUILD_SDK_RESOLVER_SDKS_DIR",
		"DOTNET_MSBUILD_SDK_RESOLVER_SDKS_VER"
	];

	internal static ProcessStartInfo BuildProcessStartInfo(
		string workingDirectory,
		string fileName,
		IReadOnlyList<string> arguments,
		IReadOnlyDictionary<string, string?>? environment)
	{
		var startInfo = new ProcessStartInfo
		{
			FileName = fileName, // nosemgrep
			WorkingDirectory = workingDirectory,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			UseShellExecute = false,
			CreateNoWindow = true,
			Environment = { ["NO_COLOR"] = "1" }
		};

		foreach (var argument in arguments)
		{
			startInfo.ArgumentList.Add(argument);
		}

		// Reused MSBuild nodes outlive each build for minutes, pile up by the hundreds across concurrent clones, and hand .NET 11's out-of-process task host to the wrong build (MSB4216).
		if (string.Equals(Path.GetFileNameWithoutExtension(fileName), "dotnet", StringComparison.OrdinalIgnoreCase))
		{
			startInfo.Environment["MSBUILDDISABLENODEREUSE"] = "1";
			startInfo.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";

			// `dotnet run` exports its own SDK's MSBuild paths. A repo whose global.json selects a different SDK
			// then runs a mix of two, and fails with MSB4216/MSB4242 on a repo that builds fine from a shell.
			foreach (var inherited in _inheritedSdkVariables)
			{
				startInfo.Environment.Remove(inherited);
			}
		}

		// A null value removes the variable rather than blanking it: a credential set to the empty string
		// is still a variable a test can find and choose to use.
		foreach (var (name, value) in environment ?? new Dictionary<string, string?>())
		{
			if (value is null)
			{
				startInfo.Environment.Remove(name);
			}
			else
			{
				startInfo.Environment[name] = value;
			}
		}

		return startInfo;
	}

	/// <summary>
	/// Runs a command and returns exit code + output.
	/// </summary>
	public static async Task<(int ExitCode, string Output)> RunCommandAsync(
		string workingDirectory,
		string fileName,
		IReadOnlyList<string> arguments,
		CancellationToken cancellationToken)
	{
		using var process = new Process
		{
			StartInfo = BuildProcessStartInfo(workingDirectory, fileName, arguments, null)
		};

		process.Start();
		try
		{
			var output = StripAnsi(await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false));
			var error = StripAnsi(await process.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false));
			await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

			return (process.ExitCode, string.IsNullOrEmpty(error) ? output : $"{output}\n{error}");
		}
		catch (OperationCanceledException)
		{
			if (!process.HasExited)
			{
				process.Kill(entireProcessTree: true);
			}

			throw;
		}
	}

	/// <summary>
	/// Runs a command with streaming output via callback.
	/// </summary>
	public static async Task<(bool Success, string Output)> RunCommandWithStreamingAsync(
		string workingDirectory,
		string fileName,
		IReadOnlyList<string> arguments,
		Action<string>? onOutput,
		CancellationToken cancellationToken,
		IReadOnlyDictionary<string, string?>? environment)
	{
		using var process = new Process
		{
			StartInfo = BuildProcessStartInfo(workingDirectory, fileName, arguments, environment)
		};

		var outputLines = new List<string>();

		void Capture(object? sender, DataReceivedEventArgs e)
		{
			if (e.Data is null)
			{
				return;
			}

			var line = StripAnsi(e.Data);
			outputLines.Add(line);
			onOutput?.Invoke(line);
		}

		process.OutputDataReceived += Capture;
		process.ErrorDataReceived += Capture;

		process.Start();
		using var job = ProcessJob.TryAssign(process);
		process.BeginOutputReadLine();
		process.BeginErrorReadLine();

		await WaitForExitAsync(process, job, cancellationToken).ConfigureAwait(false);

		var fullOutput = string.Join('\n', outputLines);
		return (process.ExitCode == 0, fullOutput);
	}

	private static async Task WaitForExitAsync(Process process, IDisposable? job, CancellationToken cancellationToken)
	{
		try
		{
			// A bounded WaitForExit does not wait for the output pipes. WaitForExitAsync does, and a worker the
			// command left running holds those pipes open, so the call would not return until it died.
			await Task.Run(
				() =>
				{
					while (!process.WaitForExit(250))
					{
						cancellationToken.ThrowIfCancellationRequested();
					}
				},
				cancellationToken).ConfigureAwait(false);

			job?.Dispose();

			using var flush = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			flush.CancelAfter(TimeSpan.FromSeconds(30));
			try
			{
				await process.WaitForExitAsync(flush.Token).ConfigureAwait(false);
			}
			catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
			{
				// Something outside the job still holds the pipes; what was read so far is the output.
			}
		}
		catch (OperationCanceledException)
		{
			if (!process.HasExited)
			{
				process.Kill(entireProcessTree: true);
			}

			throw;
		}
	}
}
