using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Remediations;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// The working copy and helpers the auto-fix round-trip tests share: write a repository to disk, assess
/// it, apply the remediation the rule emitted, then read it back.
/// </summary>
public abstract class AutoFixRoundTripFixture(ITestOutputHelper output) : TestWithOutput(output), IDisposable
{
	/// <summary>The path of the CI workflow in every fixture repository.</summary>
	protected const string CiPath = ".github/workflows/ci.yml";

	// An in-memory catalog (null path) so assessing these fixtures never writes action-versions.json.
	static AutoFixRoundTripFixture() => ActionVersionCatalog.Default = new ActionVersionCatalog(null);

	/// <summary>The working copy every fixture is written into.</summary>
	protected string Root { get; } = Directory.CreateTempSubdirectory("nugetmgmt-autofix-").FullName;

	/// <inheritdoc />
	public void Dispose()
	{
		try
		{
			Directory.Delete(Root, recursive: true);
		}
		catch (IOException)
		{
			// A locked temp file must not fail the test that produced it.
		}

		GC.SuppressFinalize(this);
	}
	protected RepositoryContext WorkflowRepoFromDisk(Dictionary<string, string> files)
	{
		foreach (var (path, content) in files)
		{
			WriteFile(path, content);
		}

		return new RepositoryContext
		{
			FullName = "panoramicdata/Sample",
			Name = "Sample",
			DefaultBranch = "main",
			CurrentBranch = "main",
			Options = new RepoOptions(),
			FilePaths = [.. files.Keys],
			FileContents = files.Keys.ToDictionary(path => path, path => File.ReadAllText(Path.Combine(Root, path)))
		};
	}

	protected static string Csproj(string frameworks)
		=> $"<Project Sdk=\"Microsoft.NET.Sdk\">\r\n\t<PropertyGroup>\r\n\t\t<TargetFrameworks>{frameworks}</TargetFrameworks>\r\n\t</PropertyGroup>\r\n</Project>\r\n";

	/// <summary>
	/// Reads a file back out of the working copy after a remediation has edited it.
	/// </summary>
	protected async Task<string> ReadFixedAsync(string relativePath)
	{
		var content = await File.ReadAllTextAsync(
			Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar)),
			TestContext.Current.CancellationToken).ConfigureAwait(false);

		Output.WriteLine(content);
		return content;
	}

	/// <summary>
	/// Builds a context from an explicit set of files, writing them to the working copy unless the
	/// caller is re-assessing content it has just read back out of it.
	/// </summary>
	protected RepositoryContext FilesContext(Dictionary<string, string> files)
		=> FilesContext(files, true);

	/// <summary>
	/// Builds a context from an explicit set of files, writing them to the working copy only when asked to.
	/// </summary>
	protected RepositoryContext FilesContext(Dictionary<string, string> files, bool write)
	{
		if (write)
		{
			foreach (var file in files)
			{
				WriteFile(file.Key, file.Value);
			}
		}

		return new RepositoryContext
		{
			FullName = "panoramicdata/Sample",
			Name = "Sample",
			DefaultBranch = "main",
			CurrentBranch = "main",
			Options = new RepoOptions(),
			FilePaths = [.. files.Keys],
			FileContents = files
		};
	}

	/// <summary>
	/// Writes the workflow to disk, assesses it, applies the remediation, and re-assesses — returning
	/// the fixed workflow only once the rule it was meant to satisfy actually passes.
	/// </summary>
	protected async Task<string> FixAsync(string ruleId, string workflow)
	{
		var context = Context(workflow);
		var result = await Rule(ruleId).EvaluateAsync(context, TestContext.Current.CancellationToken).ConfigureAwait(false);

		result.Passed.Should().BeFalse("the fixture is meant to violate the rule");
		Apply(result);

		var fixedWorkflow = await File.ReadAllTextAsync(
			Path.Combine(Root, CiPath),
			TestContext.Current.CancellationToken).ConfigureAwait(false);

		Output.WriteLine(fixedWorkflow);

		var reassessed = await Rule(ruleId)
			.EvaluateAsync(Context(fixedWorkflow, write: false), TestContext.Current.CancellationToken)
			.ConfigureAwait(false);
		reassessed.Passed.Should().BeTrue("the remediation is supposed to satisfy the rule it came from");

		return fixedWorkflow.Replace("\r\n", "\n", StringComparison.Ordinal);
	}

	/// <summary>
	/// Applies the registered remediation for a failed result, requiring that one exists and that it
	/// reports having changed at least one file.
	/// </summary>
	protected void Apply(RuleResult result)
	{
		var registry = new RemediationRegistry();
		registry.CanRemediate(result).Should().BeTrue($"{result.RuleId} should offer an auto-fix here");

		var applied = new List<string>();
		registry.Get(result.RuleId)!.Apply(Root, result, applied, Output.WriteLine);

		applied.Should().NotBeEmpty("a remediation that changes nothing is not a fix");
	}

	protected static IRule Rule(string ruleId) => RuleRegistry.Rules.First(rule => rule.RuleId == ruleId);

	/// <summary>
	/// Builds a context for a repository whose only interesting file is the CI workflow.
	/// </summary>
	protected RepositoryContext Context(string workflow)
		=> Context(workflow, true);

	/// <summary>
	/// Builds a context holding one workflow, writing it to the working copy only when asked to.
	/// </summary>
	protected RepositoryContext Context(string workflow, bool write)
	{
		if (write)
		{
			WriteFile(CiPath, workflow);
		}

		return new RepositoryContext
		{
			FullName = "panoramicdata/Sample",
			Name = "Sample",
			DefaultBranch = "main",
			CurrentBranch = "main",
			Options = new RepoOptions(),
			FilePaths = [CiPath],
			FileContents = new() { [CiPath] = workflow }
		};
	}

	/// <summary>
	/// Builds a context for a repository with two test projects and the given runner configs.
	/// </summary>
	protected RepositoryContext TestProjectContext(Dictionary<string, string> runnerConfigs)
	{
		const string project = "<Project><ItemGroup><PackageReference Include=\"xunit.v3\" /></ItemGroup></Project>";

		var files = new Dictionary<string, string>
		{
			["Acme.Widget.Test/Acme.Widget.Test.csproj"] = project,
			["Acme.Widget.Integration.Tests/Acme.Widget.Integration.Tests.csproj"] = project
		};

		foreach (var config in runnerConfigs)
		{
			files[config.Key] = config.Value;
		}

		foreach (var file in files)
		{
			WriteFile(file.Key, file.Value);
		}

		return new RepositoryContext
		{
			FullName = "panoramicdata/Sample",
			Name = "Sample",
			DefaultBranch = "main",
			CurrentBranch = "main",
			Options = new RepoOptions(),
			FilePaths = [.. files.Keys],
			FileContents = files
		};
	}

	protected void WriteFile(string relativePath, string content)
	{
		var fullPath = Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));
		Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
		File.WriteAllText(fullPath, content);
	}
}
