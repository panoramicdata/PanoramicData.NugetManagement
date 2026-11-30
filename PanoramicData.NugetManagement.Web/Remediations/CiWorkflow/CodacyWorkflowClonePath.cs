namespace PanoramicData.NugetManagement.Web.Remediations.CiWorkflow;

/// <summary>
/// Locates a workflow file named by advisory data, which must never be allowed to leave the clone.
/// </summary>
internal static class CodacyWorkflowClonePath
{
	/// <summary>
	/// The full path of a repository-relative file, or null when it would leave the clone.
	/// </summary>
	public static string? PathInsideClone(string localPath, string relativePath)
	{
		var root = Path.GetFullPath(localPath);
		var fullPath = Path.GetFullPath(Path.Combine(root, relativePath));

		return fullPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? fullPath : null;
	}

	/// <summary>
	/// The file's full path when it is an existing file inside the clone, otherwise null.
	/// </summary>
	public static string? ExistingInsideClone(string localPath, string relativePath)
		=> PathInsideClone(localPath, relativePath) is { } fullPath && File.Exists(fullPath) ? fullPath : null;
}
