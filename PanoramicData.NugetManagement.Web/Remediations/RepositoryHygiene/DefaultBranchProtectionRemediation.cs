using System.Text.RegularExpressions;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Remediations.CommunityHealth;

namespace PanoramicData.NugetManagement.Web.Remediations.RepositoryHygiene;

/// <summary>
/// Puts a repository's default branch under the organisation rulesets by setting its
/// <c>main_protection</c> custom property to <c>org_ruleset</c>, and switches on auto-merge and
/// branch deletion on merge, as on every other protected repository.
/// </summary>
/// <remarks>
/// The repository becomes PR-only at once: anything that pushes straight to main is refused from then on.
/// <para>
/// <c>required_check</c> is set only to a check GitHub Actions already reports on a recent pull request.
/// A required check that never reports on pull requests would block every merge, so when none is seen
/// the property is left unset and the output says so.
/// </para>
/// <para>
/// Settings rather than files, so nothing is committed. Success is recorded only when GitHub, read back,
/// shows the property set: <c>main_protection</c> is editable by organisation actors only, and a token
/// without that right is refused.
/// </para>
/// </remarks>
public sealed partial class DefaultBranchProtectionRemediation : IRemediation
{
	private const string Tag = "[REPO-07]";
	private const string ProtectedValue = "org_ruleset";
	private const string RequiredCheckPropertyName = "required_check";
	private const int GitHubActionsAppId = 15368;
	private const int PullRequestsInspected = 5;

	/// <summary>The checks the organisation's required-check rulesets know, in the order they are preferred.</summary>
	private static readonly string[] _allowedRequiredChecks = ["build", "unit", "scan", "Static guards"];

	private readonly Func<string, IReadOnlyList<string>, (int ExitCode, string Output)> _runGh;

	/// <summary>
	/// Initializes a new instance of the <see cref="DefaultBranchProtectionRemediation"/> class.
	/// </summary>
	public DefaultBranchProtectionRemediation()
		: this(CommunityHealthRepositoryAdvisory.RunGh)
	{
	}

	/// <summary>
	/// Initializes a new instance with an explicit <c>gh</c> runner (for testing).
	/// </summary>
	/// <param name="runGh">Runs <c>gh</c> in a working directory with the given arguments.</param>
	internal DefaultBranchProtectionRemediation(Func<string, IReadOnlyList<string>, (int ExitCode, string Output)> runGh)
		=> _runGh = runGh;

	/// <inheritdoc />
	public string RuleId => "REPO-07";

	/// <inheritdoc />
	public bool CanRemediate(RuleResult result)
		=> CommunityHealthRepositoryAdvisory.CanRemediate(result);

	/// <inheritdoc />
	public void Apply(string localPath, RuleResult result, List<string> applied, Action<string>? onOutput)
	{
		var repository = CommunityHealthRepositoryAdvisory.RequireRepository(result, onOutput, $"❌ {Tag} The advisory names no valid owner/name repository, so nothing was protected.");
		if (repository is null)
		{
			return;
		}

		onOutput?.Invoke($"⚠️ {Tag} {repository} becomes PR-only now: main will take changes only through a pull request, and anything that pushes straight to main (bots, release scripts) will be refused.");

		EnableMergeSettings(localPath, repository, onOutput);
		SetRequiredCheckIfReported(localPath, repository, onOutput);

		// The read-back, not the write's exit code, decides success: a refused write leaves it unset.
		SetProperty(localPath, repository, RepositoryContextBuilder.MainProtectionPropertyName, ProtectedValue, onOutput);
		if (IsProtected(localPath, repository, onOutput))
		{
			applied.Add($"(main_protection:{repository})");
			onOutput?.Invoke($"✅ {Tag} Set main_protection={ProtectedValue} for {repository}; the organisation rulesets now protect its default branch.");
		}
	}

	/// <summary>
	/// The check to require, chosen from <paramref name="reportedNames"/>: the first of the organisation's
	/// allowed checks, in their preferred order, that was reported under exactly that name; or null.
	/// </summary>
	internal static string? ChooseRequiredCheck(IEnumerable<string> reportedNames)
	{
		var reported = reportedNames.ToHashSet(StringComparer.Ordinal);
		return _allowedRequiredChecks.FirstOrDefault(reported.Contains);
	}

	private void EnableMergeSettings(string localPath, string repository, Action<string>? onOutput)
	{
		var (exitCode, output) = _runGh(localPath,
			["api", "-X", "PATCH", $"repos/{repository}", "-F", "allow_auto_merge=true", "-F", "delete_branch_on_merge=true"]);

		if (exitCode == 0
			&& RepositoryContextBuilder.ReadJsonBoolean(output, "allow_auto_merge") == true
			&& RepositoryContextBuilder.ReadJsonBoolean(output, "delete_branch_on_merge") == true)
		{
			onOutput?.Invoke($"✅ {Tag} Switched on allow_auto_merge and delete_branch_on_merge for {repository}.");
			return;
		}

		onOutput?.Invoke($"⚠️ {Tag} GitHub did not switch on allow_auto_merge and delete_branch_on_merge for {repository}: {CommunityHealthRepositoryAdvisory.Describe(output)}");
	}

	private void SetRequiredCheckIfReported(string localPath, string repository, Action<string>? onOutput)
	{
		var existing = RepositoryContextBuilder.ParseCustomPropertyValue(ReadProperties(localPath, repository), RequiredCheckPropertyName);
		if (!string.IsNullOrEmpty(existing))
		{
			onOutput?.Invoke($"ℹ️ {Tag} required_check is already '{existing}' for {repository}; left as it is.");
			return;
		}

		var check = ChooseRequiredCheck(ReadPullRequestCheckNames(localPath, repository));
		if (check is null)
		{
			onOutput?.Invoke($"ℹ️ {Tag} required_check left unset for {repository}: no recent pull request has a GitHub Actions check named {string.Join(", ", _allowedRequiredChecks)}. Set it once one reports on pull requests.");
			return;
		}

		SetProperty(localPath, repository, RequiredCheckPropertyName, check, onOutput);
	}

	/// <summary>The names of the GitHub Actions check runs on the head commits of recent pull requests.</summary>
	private List<string> ReadPullRequestCheckNames(string localPath, string repository)
	{
		var (exitCode, output) = _runGh(localPath,
			["api", $"repos/{repository}/pulls?state=all&sort=updated&direction=desc&per_page={PullRequestsInspected}", "--jq", ".[].head.sha"]);

		return exitCode != 0
			? []
			: [.. SplitLines(output)
				.Where(sha => ShaPattern().IsMatch(sha))
				.Take(PullRequestsInspected)
				.SelectMany(sha => ReadCheckRunNames(localPath, repository, sha))];
	}

	private IEnumerable<string> ReadCheckRunNames(string localPath, string repository, string sha)
	{
		var (exitCode, output) = _runGh(localPath,
			["api", $"repos/{repository}/commits/{sha}/check-runs?app_id={GitHubActionsAppId}&per_page=100", "--jq", ".check_runs[].name"]);

		return exitCode == 0 ? SplitLines(output) : [];
	}

	private void SetProperty(string localPath, string repository, string propertyName, string value, Action<string>? onOutput)
	{
		var (exitCode, output) = _runGh(localPath,
		[
			"api", "-X", "PATCH", $"repos/{repository}/properties/values",
			"-f", $"properties[][property_name]={propertyName}",
			"-f", $"properties[][value]={value}"
		]);

		onOutput?.Invoke(exitCode == 0
			? $"✅ {Tag} Set {propertyName}={value} for {repository}."
			: $"❌ {Tag} GitHub refused to set {propertyName} for {repository} (an organisation owner is needed): {CommunityHealthRepositoryAdvisory.Describe(output)}");
	}

	/// <summary>Whether GitHub, read back, shows main_protection set: the write answers 204 with no body, so its exit code proves nothing.</summary>
	private bool IsProtected(string localPath, string repository, Action<string>? onOutput)
	{
		var value = RepositoryContextBuilder.ParseCustomPropertyValue(
			ReadProperties(localPath, repository),
			RepositoryContextBuilder.MainProtectionPropertyName);

		if (value == ProtectedValue)
		{
			return true;
		}

		onOutput?.Invoke($"❌ {Tag} After the write, GitHub shows main_protection as '{value ?? "unreadable"}' for {repository}, so REPO-07 still fails.");
		return false;
	}

	private string ReadProperties(string localPath, string repository)
	{
		var (exitCode, output) = _runGh(localPath, ["api", $"repos/{repository}/properties/values"]);
		return exitCode == 0 ? output : string.Empty;
	}

	private static IEnumerable<string> SplitLines(string output)
		=> output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

	[GeneratedRegex("^[0-9a-f]{40}$")]
	private static partial Regex ShaPattern();
}
