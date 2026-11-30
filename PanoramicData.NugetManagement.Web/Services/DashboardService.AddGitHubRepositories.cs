using System.Globalization;
using Microsoft.Extensions.Options;
using Octokit;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Remediations;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The addgithubrepositories members of <see cref="DashboardService"/>.</summary>
public partial class DashboardService
{
	/// <summary>
	/// Completes the rows with the repositories GitHub lists whose project files declare a package id,
	/// merged by full name so a repository that publishes packages keeps them and appears once. A
	/// repository that declares no package id is not ours to govern and gets no row.
	/// </summary>
	private static void AddGitHubRepositories(
		Dictionary<string, RepositoryDashboardRow> rows,
		IReadOnlyList<RepositoryDashboardRow> previousRows,
		IReadOnlyList<string> organizations,
		IReadOnlyDictionary<string, IReadOnlyList<GitHubRepositoryInfo>?>? gitHubRepositories)
	{
		if (gitHubRepositories is null)
		{
			return;
		}

		// Only rows that came from a declared package id are carried forward: a row left in the cache
		// by the time every GitHub repository was shown declares none, and is dropped here.
		var previousDeclared = previousRows
			.Where(row => row.IsUnpackaged && row.DeclaredPackageIds.Count > 0)
			.ToDictionary(row => row.RepositoryFullName, StringComparer.OrdinalIgnoreCase);

		foreach (var (organization, listed) in gitHubRepositories)
		{
			if (listed is null)
			{
				CarryForwardUnanswered(rows, previousDeclared, organization, organizations);
				continue;
			}

			foreach (var repository in listed)
			{
				MergeListed(rows, previousDeclared, repository, organization, organizations);
			}
		}
	}

	private static void CarryForwardUnanswered(
		Dictionary<string, RepositoryDashboardRow> rows,
		Dictionary<string, RepositoryDashboardRow> previousDeclared,
		string organization,
		IReadOnlyList<string> organizations)
	{
		// Asked and unanswered: keep what we already showed for this organisation, so a flaky
		// GitHub call cannot make unpublished package repositories vanish from the tree.
		foreach (var previous in previousDeclared.Values.Where(row =>
			string.Equals(OwnerOf(row.RepositoryFullName), organization, StringComparison.OrdinalIgnoreCase)
			&& !rows.ContainsKey(row.RepositoryFullName)
			&& GovernanceScope.ReasonNotGoverned(row.RepositoryFullName, organizations) is null))
		{
			rows[previous.RepositoryFullName] = CarryForward(previous);
		}
	}

	private static void MergeListed(
		Dictionary<string, RepositoryDashboardRow> rows,
		Dictionary<string, RepositoryDashboardRow> previousDeclared,
		GitHubRepositoryInfo repository,
		string organization,
		IReadOnlyList<string> organizations)
	{
		if (GovernanceScope.ReasonNotGoverned(repository.FullName, organizations) is not null)
		{
			return;
		}

		if (rows.TryGetValue(repository.FullName, out var published))
		{
			published.IsArchived = repository.IsArchived;
			published.IsFork = repository.IsFork;
			return;
		}

		if (repository.DeclaredPackageIds is { Count: > 0 } declared)
		{
			rows[repository.FullName] = new RepositoryDashboardRow
			{
				RepositoryFullName = repository.FullName,
				Organization = organization,
				RepositoryUrl = repository.Url ?? $"https://github.com/{repository.FullName}",
				DeclaredPackageIds = [.. declared],
				IsArchived = repository.IsArchived,
				IsFork = repository.IsFork
			};
		}
		else if (repository.DeclaredPackageIds is null
			&& previousDeclared.TryGetValue(repository.FullName, out var previous))
		{
			// Its project files could not be read this time: keep what they said last time.
			var row = CarryForward(previous);
			row.IsArchived = repository.IsArchived;
			row.IsFork = repository.IsFork;
			rows[repository.FullName] = row;
		}
	}

	private static RepositoryDashboardRow CarryForward(RepositoryDashboardRow previous) => new()
	{
		RepositoryFullName = previous.RepositoryFullName,
		Organization = previous.Organization,
		RepositoryUrl = previous.RepositoryUrl,
		DeclaredPackageIds = [.. previous.DeclaredPackageIds],
		IsArchived = previous.IsArchived,
		IsFork = previous.IsFork
	};

	private static string? OwnerOf(string repositoryFullName)
	{
		var segments = repositoryFullName.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		return segments.Length < 2 ? null : segments[^2];
	}

	/// <summary>
	/// Checks if a specific failed rule can be auto-remediated via the registry.
	/// </summary>
	/// <remarks>
	/// A synthesised Dependabot finding is always actionable: its fix is a triage pass, which is always
	/// available and needs neither a clone nor an advisory. It has no <see cref="Remediations.IRemediation"/>
	/// and never will — that interface is synchronous and writes to the filesystem, and closing a pull
	/// request is neither — so asking the registry about it would answer "no" and hide the action.
	/// </remarks>
	public bool IsAutoRemediable(RuleResult result)
		=> DependabotIssueSynthesizer.IsSynthetic(result.RuleId)
			|| RemediationRegistry.CanRemediate(result);
}
