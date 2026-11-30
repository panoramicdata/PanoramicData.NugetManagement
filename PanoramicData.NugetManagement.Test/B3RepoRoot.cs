namespace PanoramicData.NugetManagement.Test;

/// <summary>Locates this repository's root from the test assembly's output directory.</summary>
internal static class B3RepoRoot
{
	public static string? Find(string startDir)
	{
		var dir = startDir;
		while (dir is not null)
		{
			if (File.Exists(Path.Combine(dir, "PanoramicData.NugetManagement.slnx")))
			{
				return dir;
			}

			dir = Directory.GetParent(dir)?.FullName;
		}

		return null;
	}
}
