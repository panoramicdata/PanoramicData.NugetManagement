using System.Diagnostics;
using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// Runs the standard Publish.ps1 release-run watch in pwsh against a stand-in <c>gh</c>, so a lost connection to
/// GitHub is not reported as a failed release (Intruder.Api 1.0.8: a 502 during the watch printed "no package was
/// published" while the run was healthy and waiting for approval).
/// </summary>
public class PublishScriptReleaseWatchTests : TestWithOutput, IDisposable
{
	private readonly string _root = Path.Combine(Path.GetTempPath(), "nugetmanagement-tests", $"publish-watch-{Guid.NewGuid():n}");

	public PublishScriptReleaseWatchTests(ITestOutputHelper output) : base(output)
		=> Directory.CreateDirectory(_root);

	public void Dispose()
	{
		B3ScratchDirectory.Delete(_root);
		GC.SuppressFinalize(this);
	}

	[Fact]
	public void Watch_ReportsPublished_WhenTheWatchLosesGitHubButTheRunSucceeds()
	{
		var (exitCode, output) = RunWatch(watchExitCodes: [1], runStates: ["completed:success"]);

		exitCode.Should().Be(0, output);
		output.Should().Contain("Package 1.0.8 published.");
		output.Should().NotContain("no package was published");
	}

	[Fact]
	public void Watch_WatchesAgain_WhileTheRunIsStillWaiting()
	{
		var (exitCode, output) = RunWatch(watchExitCodes: [1, 0], runStates: ["waiting:", "completed:success"]);

		exitCode.Should().Be(0, output);
		output.Should().Contain("Package 1.0.8 published.");
	}

	[Fact]
	public void Watch_ReportsFailure_WhenTheRunFailed()
	{
		var (exitCode, output) = RunWatch(watchExitCodes: [1], runStates: ["completed:failure"]);

		exitCode.Should().Be(1, output);
		output.Should().Contain("no package was published");
		output.Should().Contain("gh run rerun 42");
	}

	[Fact]
	public void Watch_DoesNotSuggestARerun_WhenTheResultCannotBeRead()
	{
		var (exitCode, output) = RunWatch(watchExitCodes: [1], runStates: []);

		exitCode.Should().Be(1, output);
		output.Should().NotContain("gh run rerun");
		output.Should().Contain("Could not read the result of the release run");
	}

	private (int ExitCode, string Output) RunWatch(int[] watchExitCodes, string[] runStates)
	{
		var template = Standards.PublishPs1Content;
		var start = template.IndexOf("Write-Information \"Run: ", StringComparison.Ordinal);
		var published = "Write-Information \"Package $version published.\"";
		var end = template.IndexOf(published, StringComparison.Ordinal) + published.Length;
		start.Should().BePositive();
		end.Should().BeGreaterThan(start);

		// The stand-in gh replays the given watch exit codes and run states in order; an empty or exhausted
		// state list behaves like GitHub being unreachable.
		var stub = $$"""
			$InformationPreference = 'Continue'
			$version = '1.0.8'
			$repoFullName = 'panoramicdata/Example.Api'
			$runId = 42
			$script:watchExitCodes = @({{string.Join(", ", watchExitCodes)}})
			$script:runStates = @({{string.Join(", ", runStates.Select(s => $"'{s}'"))}})
			$script:watchCalls = 0
			$script:viewCalls = 0
			function Start-Sleep { }
			function gh {
				if ($args[0] -eq 'run' -and $args[1] -eq 'watch') {
					$code = if ($script:watchCalls -lt $script:watchExitCodes.Count) { $script:watchExitCodes[$script:watchCalls] } else { 1 }
					$script:watchCalls++
					$global:LASTEXITCODE = $code
					return
				}
				if ($args[0] -eq 'run' -and $args[1] -eq 'view') {
					if ($script:viewCalls -ge $script:runStates.Count) { $global:LASTEXITCODE = 1; return }
					$status, $conclusion = $script:runStates[$script:viewCalls] -split ':'
					$script:viewCalls++
					$global:LASTEXITCODE = 0
					return (@{ status = $status; conclusion = $conclusion } | ConvertTo-Json -Compress)
				}
				$global:LASTEXITCODE = 1
			}

			""";
		File.WriteAllText(Path.Combine(_root, "watch.ps1"), stub + template[start..end] + "\n");

		var info = new ProcessStartInfo("pwsh") { WorkingDirectory = _root, RedirectStandardOutput = true, RedirectStandardError = true };
		foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-File", "watch.ps1" })
		{
			info.ArgumentList.Add(arg);
		}

		using var process = Process.Start(info)!; // nosemgrep
		var standardOutput = process.StandardOutput.ReadToEnd();
		var standardError = process.StandardError.ReadToEnd();
		process.WaitForExit();
		var output = standardOutput + standardError;
		Output.WriteLine(output);
		return (process.ExitCode, output);
	}
}
