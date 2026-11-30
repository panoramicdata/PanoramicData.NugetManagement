namespace PanoramicData.NugetManagement.Test;

/// <summary>Removes a scratch directory, including read-only files such as git objects.</summary>
internal static class B3ScratchDirectory
{
	public static void Delete(string root)
	{
		foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
		{
			File.SetAttributes(file, FileAttributes.Normal);
		}

		Directory.Delete(root, recursive: true);
	}
}
