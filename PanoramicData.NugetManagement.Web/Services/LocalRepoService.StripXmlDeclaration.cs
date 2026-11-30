using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The stripxmldeclaration members of <see cref="LocalRepoService"/>.</summary>
public partial class LocalRepoService
{
	private static string StripXmlDeclaration(string xml)
	{
		var trimmed = xml.TrimStart('﻿', ' ', '\r', '\n', '\t');

		if (!trimmed.StartsWith("<?xml", StringComparison.Ordinal))
		{
			return trimmed;
		}

		var end = trimmed.IndexOf("?>", StringComparison.Ordinal);

		return end < 0 ? trimmed : trimmed[(end + 2)..];
	}

	internal static List<(string ProjectPath, NugetManagementProjectConfig? Config)> GetConfiguredTestProjects(string localPath)
	{
		var configPath = Path.Combine(localPath, NugetManagementRepositoryConfig.FileName);
		var rawConfig = File.Exists(configPath) ? File.ReadAllText(configPath) : null;
		var repositoryConfig = NugetManagementRepositoryConfigParser.Parse(rawConfig);

		var projects = Directory
			.EnumerateFiles(localPath, "*.csproj", SearchOption.AllDirectories)
			.Select(fullPath => Path.GetRelativePath(localPath, fullPath).Replace('\\', '/'))
			.Where(relativePath => !relativePath.Contains("/bin/", StringComparison.OrdinalIgnoreCase))
			.Where(relativePath => !relativePath.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
			.ToList();

		var selected = new List<(string ProjectPath, NugetManagementProjectConfig? Config)>();
		foreach (var project in projects)
		{
			var projectConfig = repositoryConfig?.GetProjectConfig(project);
			if (IsSelectedForTesting(project, projectConfig))
			{
				selected.Add((project, projectConfig));
			}
		}

		return selected;
	}

	private static bool IsSelectedForTesting(string project, NugetManagementProjectConfig? projectConfig)
	{
		var testing = projectConfig?.TestingTreatment;
		if (testing is ProjectTreatment.Exclude or ProjectTreatment.Include)
		{
			return testing == ProjectTreatment.Include;
		}

		return projectConfig?.Treatment != ProjectTreatment.Exclude
			&& IsLikelyTestProject(project)
			&& IsAutoIncludedProject(project);
	}

	private static string BuildTestFilter(NugetManagementProjectConfig? config)
	{
		if (config is null)
		{
			return string.Empty;
		}

		var baseExpression = string.Join('&', CategoryClauses(config));

		var includeTests = TestRuleExpressions(config, ProjectTreatment.Include, "FullyQualifiedName~");
		var excludeTests = TestRuleExpressions(config, ProjectTreatment.Exclude, "FullyQualifiedName!~");

		var combined = baseExpression;
		if (includeTests.Length > 0)
		{
			var explicitTestIncludeExpression = "(" + string.Join('|', includeTests) + ")";
			combined = string.IsNullOrWhiteSpace(baseExpression)
				? explicitTestIncludeExpression
				: $"(({baseExpression})|{explicitTestIncludeExpression})";
		}

		foreach (var exclusion in excludeTests)
		{
			combined = string.IsNullOrWhiteSpace(combined)
				? exclusion
				: $"({combined})&({exclusion})";
		}

		return combined;
	}

	/// <summary>
	/// Checks if a repository is cloned locally.
	/// </summary>
	public bool IsClonedLocally(string repoIdentity)
	{
		var path = GetLocalPath(repoIdentity);
		return Directory.Exists(Path.Combine(path, ".git"));
	}
}
