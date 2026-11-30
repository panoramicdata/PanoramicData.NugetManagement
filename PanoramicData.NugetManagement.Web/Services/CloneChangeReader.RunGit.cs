using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The rungit members of <see cref="CloneChangeReader"/>.</summary>
public partial class CloneChangeReader
{
	private string? RunGit(string directory, params string[] args)
	{
		var bytes = RunGitBytes(directory, args);
		return bytes is null ? null : Encoding.UTF8.GetString(bytes);
	}

	private byte[]? RunGitBytes(string directory, params string[] args)
	{
		var info = new ProcessStartInfo(_gitExecutable)
		{
			WorkingDirectory = directory,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			UseShellExecute = false,
			CreateNoWindow = true
		};

		// The Changes tab polls while the app itself runs add/commit/checkout/reset on the same clone.
		// A plain `git status` refreshes the index and takes index.lock to do it, which would make the
		// app's own command fail. Never take optional locks: said twice, as the variable and the option.
		info.Environment["GIT_OPTIONAL_LOCKS"] = "0";
		info.ArgumentList.Add("--no-optional-locks");
		info.ArgumentList.Add("-c");
		info.ArgumentList.Add("core.quotepath=off");
		foreach (var arg in args)
		{
			info.ArgumentList.Add(arg);
		}

		using var process = Process.Start(info) ?? throw new InvalidOperationException("git did not start."); // nosemgrep
		using var stdout = new MemoryStream();
		var copying = process.StandardOutput.BaseStream.CopyToAsync(stdout);
		var errors = process.StandardError.ReadToEndAsync();

		bool finished;
		try
		{
			finished = process.WaitForExit(_gitTimeout) && Task.WaitAll([copying, errors], _gitTimeout);
		}
		catch (AggregateException)
		{
			finished = false;
		}

		if (!finished)
		{
			// Hung (a file system monitor, antivirus, a network share): never wait on it indefinitely.
			try
			{
				process.Kill(entireProcessTree: true);
			}
			catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
			{
				// It exited in the meantime.
			}

			return null;
		}

		return process.ExitCode == 0 ? stdout.ToArray() : null;
	}
}
