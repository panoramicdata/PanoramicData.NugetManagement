using System.Runtime.InteropServices;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>
/// Finds the IDEs installed on this machine.
/// </summary>
internal static class B5IdeInstallDetector
{
	internal static List<InstalledIde> Detect()
	{
		var ides = new List<InstalledIde>();

		if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
		{
			return ides;
		}

		DetectVsCodeInsiders(ides);
		DetectVsCode(ides);
		DetectVisualStudio2026(ides);
		DetectRider(ides);

		return ides;
	}

	private static void DetectVisualStudio2026(List<InstalledIde> ides)
	{
		var basePath = @"C:\Program Files\Microsoft Visual Studio\18";

		(string folder, string id, string displayName)[] editions =
		[
			("Enterprise", "vs2026-enterprise", "Visual Studio 2026 Enterprise"),
			("Professional", "vs2026-professional", "Visual Studio 2026 Professional"),
			("Community", "vs2026-community", "Visual Studio 2026 Community"),
			("Insiders", "vs2026-insiders", "Visual Studio 2026 Insiders"),
		];

		foreach (var (folder, id, displayName) in editions)
		{
			var exePath = Path.Combine(basePath, folder, "Common7", "IDE", "devenv.exe");
			if (File.Exists(exePath))
			{
				ides.Add(new InstalledIde
				{
					Id = id,
					DisplayName = displayName,
					ExecutablePath = exePath,
					IconCss = "fa-brands fa-microsoft",
					OpensSolutionFiles = true
				});
			}
		}
	}

	private static void DetectVsCode(List<InstalledIde> ides)
	{
		var candidates = new List<string>();

		// User install
		var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
		candidates.Add(Path.Combine(localAppData, "Programs", "Microsoft VS Code", "Code.exe"));

		// System install
		candidates.Add(@"C:\Program Files\Microsoft VS Code\Code.exe");

		foreach (var path in candidates)
		{
			if (File.Exists(path))
			{
				ides.Add(new InstalledIde
				{
					Id = "vscode",
					DisplayName = "Visual Studio Code",
					ExecutablePath = path,
					IconCss = "fa-solid fa-code",
					OpensSolutionFiles = false
				});
				return; // Only add once
			}
		}
	}

	private static void DetectVsCodeInsiders(List<InstalledIde> ides)
	{
		var candidates = new List<string>();

		// User install
		var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
		candidates.Add(Path.Combine(localAppData, "Programs", "Microsoft VS Code Insiders", "Code - Insiders.exe"));

		// System install
		candidates.Add(@"C:\Program Files\Microsoft VS Code Insiders\Code - Insiders.exe");

		foreach (var path in candidates)
		{
			if (File.Exists(path))
			{
				ides.Add(new InstalledIde
				{
					Id = "vscode-insiders",
					DisplayName = "VS Code Insiders",
					ExecutablePath = path,
					IconCss = "fa-solid fa-code",
					OpensSolutionFiles = false
				});
				return; // Only add once
			}
		}
	}

	private static void DetectRider(List<InstalledIde> ides)
	{
		// JetBrains Toolbox install
		var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
		var toolboxApps = Path.Combine(localAppData, "JetBrains", "Toolbox", "apps", "rider");
		if (Directory.Exists(toolboxApps))
		{
			var riderExe = Directory.EnumerateFiles(toolboxApps, "rider64.exe", SearchOption.AllDirectories)
				.FirstOrDefault();
			if (riderExe is not null)
			{
				ides.Add(new InstalledIde
				{
					Id = "rider",
					DisplayName = "JetBrains Rider",
					ExecutablePath = riderExe,
					IconCss = "fa-solid fa-horse",
					OpensSolutionFiles = true
				});
				return;
			}
		}

		// Standalone install
		var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
		var jetBrainsDir = Path.Combine(programFiles, "JetBrains");
		if (Directory.Exists(jetBrainsDir))
		{
			var riderDirs = Directory.EnumerateDirectories(jetBrainsDir, "JetBrains Rider*");
			foreach (var dir in riderDirs)
			{
				var exePath = Path.Combine(dir, "bin", "rider64.exe");
				if (File.Exists(exePath))
				{
					ides.Add(new InstalledIde
					{
						Id = "rider",
						DisplayName = "JetBrains Rider",
						ExecutablePath = exePath,
						IconCss = "fa-solid fa-horse",
						OpensSolutionFiles = true
					});
					return;
				}
			}
		}
	}
}
