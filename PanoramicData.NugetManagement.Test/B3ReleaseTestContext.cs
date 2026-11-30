using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Test;

/// <summary>Builds the packable repository the release-tag rule tests assess.</summary>
internal static class B3ReleaseTestContext
{
	private const string ProjectPath = "Acme.Widget/Acme.Widget.csproj";

	public static RepositoryContext Create(
		string? latestTag,
		string? latestPublishedVersion = null,
		RepoOptions? options = null,
		ReleaseRun? releaseRun = null) => new()
		{
			FullName = "test-org/Acme.Widget",
			Name = "Acme.Widget",
			DefaultBranch = "main",
			CurrentBranch = "main",
			Options = options ?? new RepoOptions(),
			FilePaths = [ProjectPath],
			FileContents = new()
			{
				[ProjectPath] =
					"<Project><PropertyGroup><GeneratePackageOnBuild>true</GeneratePackageOnBuild></PropertyGroup></Project>"
			},
			LatestTag = latestTag,
			LatestPublishedVersion = latestPublishedVersion,
			ReleaseRun = releaseRun
		};
}
