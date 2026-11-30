namespace PanoramicData.NugetManagement.Models;

public partial class RepositoryContext
{
	/// <summary>
	/// Finds all file paths matching a pattern (case-insensitive).
	/// </summary>
	/// <param name="suffix">The suffix to match (e.g. ".csproj").</param>
	/// <returns>The matching file paths.</returns>
	public IEnumerable<string> FindFiles(string suffix)
	{
		var matching = FilePaths.Where(p => p.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
		if (!suffix.Equals(".csproj", StringComparison.OrdinalIgnoreCase))
		{
			return matching;
		}

		return matching.Where(ShouldIncludeProjectInAssessment);
	}

	/// <summary>
	/// Gets configured test projects after applying heuristics and project overrides.
	/// </summary>
	public IEnumerable<string> FindTestProjectFiles()
		=> FilePaths
			.Where(path => path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
			.Where(ShouldIncludeProjectInTesting);

	/// <summary>
	/// Gets the test projects whose tests can run unattended, so their coverage can be measured and
	/// uploaded: every test project except those declared <c>DefaultTestingLevel: None</c>.
	/// </summary>
	/// <remarks>
	/// A repository whose tests call a live service CI does not have declares them
	/// <see cref="ProjectTestingLevel.None"/>. That is deliberately not
	/// <c>TestingTreatment: Exclude</c>, which would drop the project from
	/// <see cref="FindTestProjectFiles"/> and make TST-01 report that the repository has no tests —
	/// a different and false finding. The project is still a test project; it just cannot be run
	/// here, and the declaration is the one the app already honours when it runs tests locally.
	/// </remarks>
	public IEnumerable<string> FindCoverageTestProjectFiles()
		=> FindTestProjectFiles()
			.Where(path => GetProjectConfig(path)?.DefaultTestingLevel != ProjectTestingLevel.None);

	/// <summary>
	/// Gets non-test projects after applying project overrides.
	/// </summary>
	public IEnumerable<string> FindNonTestProjectFiles()
		=> FindFiles(".csproj").Where(path => !IsTestProject(path));

	/// <summary>
	/// Returns every project this repository publishes to NuGet.
	/// </summary>
	/// <remarks>
	/// Resolved by what a project says about itself, not by what it is called. Matching a .csproj to
	/// the repository name looked reasonable and was wrong in both directions: repositories whose
	/// package project is named something else had every packaging rule silently skipped, while the
	/// same repositories had their real package reported as an ancillary project that ought to be
	/// non-packable. A repository may publish several packages, so this returns all of them.
	/// </remarks>
	public IEnumerable<string> FindPackableProjectFiles()
		=> FindNonTestProjectFiles().Where(IsPackableProject);

	/// <summary>
	/// Returns the non-test projects this repository does not publish: tools, samples, generators and
	/// the like, which should be explicitly opted out of packaging.
	/// </summary>
	public IEnumerable<string> FindNonPackableProjectFiles()
		=> FindNonTestProjectFiles().Where(path => !IsPackableProject(path));

	/// <summary>
	/// Whether a project is one the repository publishes.
	/// </summary>
	/// <param name="projectPath">The relative project path.</param>
	public bool IsPackableProject(string projectPath)
	{
		var treatment = GetProjectConfig(projectPath)?.PackagingTreatment ?? ProjectTreatment.Auto;
		if (treatment != ProjectTreatment.Auto)
		{
			return treatment == ProjectTreatment.Include;
		}

		var content = GetFileContent(projectPath);

		// An explicit opt-out settles it, whatever else the project says.
		if (MsBuildProperties.HasValue(content, "IsPackable", "false"))
		{
			return false;
		}

		return MsBuildProperties.Has(content, "PackageId")
			|| MsBuildProperties.HasValue(content, "GeneratePackageOnBuild", "true")
			|| MsBuildProperties.HasValue(content, "PackAsTool", "true")
			|| MsBuildProperties.HasValue(content, "IsPackable", "true");
	}

	/// <summary>
	/// Determines whether a project should be treated as a test project.
	/// </summary>
	public bool IsTestProject(string projectPath)
	{
		var projectConfig = GetProjectConfig(projectPath);
		return projectConfig?.TestingTreatment switch
		{
			ProjectTreatment.Include => true,
			ProjectTreatment.Exclude => false,
			_ => IsLikelyTestProject(projectPath)
		};
	}

	private bool ShouldIncludeProjectInAssessment(string projectPath)
	{
		var projectConfig = GetProjectConfig(projectPath);
		return projectConfig?.Treatment switch
		{
			ProjectTreatment.Include => true,
			ProjectTreatment.Exclude => false,
			_ => IsAutoIncludedProject(projectPath)
		};
	}

	private bool ShouldIncludeProjectInTesting(string projectPath)
	{
		var projectConfig = GetProjectConfig(projectPath);

		if (projectConfig?.TestingTreatment == ProjectTreatment.Include)
		{
			return true;
		}

		if (projectConfig?.TestingTreatment == ProjectTreatment.Exclude)
		{
			return false;
		}

		if (projectConfig?.Treatment == ProjectTreatment.Exclude)
		{
			return false;
		}

		return IsLikelyTestProject(projectPath) && IsAutoIncludedProject(projectPath);
	}

	private static bool IsLikelyTestProject(string projectPath)
	{
		var fileName = Path.GetFileName(projectPath);
		return fileName.Contains(".Test", StringComparison.OrdinalIgnoreCase)
			|| _testProjectFileSuffixes.Any(suffix => fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
	}

	private static readonly string[] _testProjectFileSuffixes = ["Tests.csproj", "Test.csproj"];

	private static readonly string[] _nonProductProjectFolders = ["/Fixtures/", "/TestData/", "/Samples/"];

	private static bool IsAutoIncludedProject(string projectPath)
		=> !_nonProductProjectFolders.Any(folder => projectPath.Contains(folder, StringComparison.OrdinalIgnoreCase));
}
