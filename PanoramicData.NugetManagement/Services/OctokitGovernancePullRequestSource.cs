using System.Text.Json;
using Octokit;

namespace PanoramicData.NugetManagement.Services;

/// <summary>
/// The Octokit-backed <see cref="IGovernancePullRequestSource"/>: one GraphQL query per repository.
/// </summary>
/// <remarks>
/// GraphQL rather than the REST pull request list, because a sweep asks this of every repository it
/// fixes, and REST's secondary rate limit is the one sweeps hit.
/// </remarks>
public class OctokitGovernancePullRequestSource(IGitHubClient github) : IGovernancePullRequestSource
{
	private const string BranchPrefix = "gov/";

	private const string Query =
		"query($owner:String!,$name:String!){repository(owner:$owner,name:$name){pullRequests(states:OPEN,baseRefName:\"main\",first:100,orderBy:{field:CREATED_AT,direction:DESC}){nodes{number url headRefName body}}}}";

	private readonly IGitHubClient _github = github;

	/// <inheritdoc />
	public async Task<IReadOnlyList<GovernancePullRequest>> GetOpenAsync(
		string owner,
		string name,
		CancellationToken cancellationToken)
	{
		// GitHub answers GraphQL only when signed in, so an anonymous client is refused here, not on the wire.
		if (_github.Connection.Credentials is null or { AuthenticationType: AuthenticationType.Anonymous })
		{
			throw new InvalidOperationException("GitHub's GraphQL API needs a signed-in token, and there is none.");
		}

		var body = JsonSerializer.Serialize(new { query = Query, variables = new { owner, name } });

		var response = await _github.Connection
			.Post<string>(new Uri("graphql", UriKind.Relative), body, "application/json", "application/json")
			.ConfigureAwait(false);

		// Octokit leaves the typed Body empty for this response; only the raw body holds the JSON.
		return Parse(response.HttpResponse.Body as string);
	}

	/// <summary>Reads the governance pull requests out of GitHub's answer to the query.</summary>
	/// <param name="json">The raw response body.</param>
	/// <returns>The open pull requests from a <c>gov/</c> branch whose body names a rule.</returns>
	/// <exception cref="InvalidOperationException">The answer is an error, or holds no pull request list.</exception>
	public static IReadOnlyList<GovernancePullRequest> Parse(string? json)
	{
		if (string.IsNullOrWhiteSpace(json))
		{
			throw new InvalidOperationException("GitHub returned nothing.");
		}

		try
		{
			using var document = JsonDocument.Parse(json);
			return [.. Nodes(document.RootElement).Select(Read).OfType<GovernancePullRequest>()];
		}
		catch (JsonException ex)
		{
			throw new InvalidOperationException("GitHub's answer was not JSON.", ex);
		}
	}

	private static List<JsonElement> Nodes(JsonElement root)
	{
		if (root.ValueKind == JsonValueKind.Object
			&& root.TryGetProperty("errors", out var errors)
			&& errors.ValueKind == JsonValueKind.Array
			&& errors.GetArrayLength() > 0)
		{
			throw new InvalidOperationException(errors[0].TryGetProperty("message", out var message) ? message.GetString() : "GitHub refused the query.");
		}

		return Descend(root, "data", "repository", "pullRequests", "nodes") is { ValueKind: JsonValueKind.Array } nodes
			? [.. nodes.EnumerateArray()]
			: throw new InvalidOperationException("GitHub's answer held no pull request list.");
	}

	private static JsonElement? Descend(JsonElement element, params string[] names)
	{
		foreach (var name in names)
		{
			if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out element))
			{
				return null;
			}
		}

		return element;
	}

	private static GovernancePullRequest? Read(JsonElement node)
	{
		var head = Text(node, "headRefName");
		if (!head.StartsWith(BranchPrefix, StringComparison.Ordinal))
		{
			return null;
		}

		var rules = GovernanceCommitMessage.ReadTrailerRuleIds(Text(node, "body"));
		return rules.Count == 0 || !node.TryGetProperty("number", out var number)
			? null
			: new GovernancePullRequest(number.GetInt32(), Text(node, "url"), head, rules);
	}

	private static string Text(JsonElement node, string name)
		=> node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
			? value.GetString() ?? string.Empty
			: string.Empty;
}
