using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// Builders for the repository contexts and Dependabot pull requests that rule and triage tests hand to
/// the code under test.
/// </summary>
internal static class B1RuleFixtures
{
	/// <summary>Evaluates LIC-05 against a repository holding exactly <paramref name="files"/>.</summary>
	public static async Task<RuleResult> EvaluateCopyrightOverrideAsync(Dictionary<string, string> files)
	{
		var context = Context("test-org/Acme.Lib", files);

		return await new CopyrightOverrideRule().EvaluateAsync(context, CancellationToken.None).ConfigureAwait(false);
	}

	/// <summary>A context for <paramref name="fullName"/> whose files are exactly <paramref name="files"/>.</summary>
	public static RepositoryContext Context(string fullName, Dictionary<string, string> files)
		=> Context(fullName, [.. files.Keys], files);

	/// <summary>A context for <paramref name="fullName"/> holding the given (path, content) pairs.</summary>
	public static RepositoryContext Context(string fullName, params (string Path, string Content)[] files)
		=> Context(
			fullName,
			[.. files.Select(f => f.Path)],
			files.ToDictionary(f => f.Path, f => f.Content, StringComparer.OrdinalIgnoreCase));

	/// <summary>A context for <paramref name="fullName"/> that lists <paramref name="unreadPath"/> without having read it.</summary>
	public static RepositoryContext ContextWithUnreadPath(
		string fullName,
		string unreadPath,
		params (string Path, string Content)[] files)
		=> Context(
			fullName,
			[.. files.Select(f => f.Path), unreadPath],
			files.ToDictionary(f => f.Path, f => f.Content, StringComparer.OrdinalIgnoreCase));

	/// <summary>A workflow file that uses each of the given actions.</summary>
	public static (string, string) Workflow(string path, params string[] uses)
		=> (path, "jobs:\n  build:\n    steps:\n" + string.Concat(uses.Select(u => $"    - uses: {u}\n")));

	/// <summary>A central package props file declaring each of the given packages.</summary>
	public static (string, string) PackageVersions(string path, params (string Id, string Version)[] packages)
		=> (path,
			"<Project><ItemGroup>"
				+ string.Concat(packages.Select(p =>
					$"""<PackageVersion Include="{p.Id}" Version="{p.Version}" />"""))
				+ "</ItemGroup></Project>");

	/// <summary>An open pull request in <paramref name="repository"/>.</summary>
	public static RepositoryIssue PullRequest(
		string repository,
		int number,
		string title,
		DateTimeOffset createdAt,
		string author = "dependabot[bot]",
		string? body = null)
		=> new()
		{
			Number = number,
			Title = title,
			IsPullRequest = true,
			HtmlUrl = $"https://github.com/{repository}/pull/{number}",
			AuthorLogin = author,
			CreatedAtUtc = createdAt,
			Body = body
		};

	/// <summary>The body Dependabot writes for a pull request moving each of the given dependencies.</summary>
	public static string BumpBody(params (string Name, string From, string To)[] bumps)
		=> string.Join(
			"\n",
			bumps.Select(b => $"Updated [{b.Name}](https://github.com/example/{b.Name}) from {b.From} to {b.To}."));

	private static RepositoryContext Context(
		string fullName,
		List<string> filePaths,
		Dictionary<string, string> fileContents)
		=> new()
		{
			FullName = fullName,
			Name = fullName[(fullName.IndexOf('/') + 1)..],
			DefaultBranch = "main",
			CurrentBranch = "main",
			Options = new RepoOptions(),
			FilePaths = filePaths,
			FileContents = fileContents
		};
}
