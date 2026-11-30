using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The usestestingplatform members of <see cref="CoverageMeasurement"/>.</summary>
public static partial class CoverageMeasurement
{
	/// <summary>
	/// Whether the project runs under Microsoft.Testing.Platform rather than VSTest, which decides the
	/// flags that make it write coverage.
	/// </summary>
	/// <param name="projectText">The project file's text.</param>
	/// <param name="packagesText">The central package file's text, where there is one.</param>
	public static bool UsesTestingPlatform(string projectText, string packagesText)
		=> projectText.Contains("xunit.v3", StringComparison.OrdinalIgnoreCase)
			|| packagesText.Contains("xunit.v3", StringComparison.OrdinalIgnoreCase)
			|| projectText.Contains("UseMicrosoftTestingPlatformRunner", StringComparison.OrdinalIgnoreCase)
			|| projectText.Contains("TestingPlatformDotnetTestSupport", StringComparison.OrdinalIgnoreCase);

	/// <summary>
	/// Runs every test project under coverage and merges what they report.
	/// </summary>
	/// <param name="cloneRoot">The repository root.</param>
	/// <param name="onOutput">Where the test output is echoed, or null.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	public static async Task<CoverageRun> MeasureAsync(
		string cloneRoot,
		Action<string>? onOutput,
		CancellationToken cancellationToken)
	{
		var projects = FindTestProjects(cloneRoot);

		if (projects.Count == 0)
		{
			return new CoverageRun(false, null, "This repository has no test project.", string.Empty);
		}

		var packages = Path.Combine(cloneRoot, "Directory.Packages.props");
		var packagesText = File.Exists(packages) ? await File.ReadAllTextAsync(packages, cancellationToken).ConfigureAwait(false) : string.Empty; // nosemgrep

		var results = Path.Combine(Path.GetTempPath(), "nugetmanagement-coverage", Guid.NewGuid().ToString("n"));
		Directory.CreateDirectory(results);

		var measurement = new Measurement();

		try
		{
			var testFolders = projects.Select(project => (Path.GetDirectoryName(project) ?? string.Empty).Replace('\\', '/')).ToList();

			foreach (var project in projects)
			{
				var output = Path.Combine(results, Path.GetFileNameWithoutExtension(project));
				Directory.CreateDirectory(output);

				var run = new ProjectRun(cloneRoot, project, packagesText, testFolders, onOutput);
				await MeasureProjectAsync(run, output, measurement, cancellationToken).ConfigureAwait(false);
			}
		}
		finally
		{
			DeleteQuietly(results);
		}

		return measurement.ToRun();
	}
}
