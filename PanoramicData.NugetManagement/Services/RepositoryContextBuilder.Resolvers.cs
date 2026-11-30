using System.Text.Json;
using Microsoft.Extensions.Logging;
using Octokit;

namespace PanoramicData.NugetManagement.Services;

/// <summary>
/// Builds a <see cref="Models.RepositoryContext"/> by fetching file metadata and content from GitHub.
/// </summary>
public partial class RepositoryContextBuilder
{
	/// <summary>
	/// Whether the repository's Sponsorships setting is on, or null when GitHub would not say.
	/// </summary>
	/// <remarks>Only GraphQL exposes this setting; the REST repository resource does not.</remarks>
	public static async Task<bool?> ResolveSponsorshipsEnabledAsync(
		IGitHubClient github,
		string owner,
		string repositoryName)
	{
		var body = JsonSerializer.Serialize(new
		{
			query = "query($owner:String!,$name:String!){repository(owner:$owner,name:$name){hasSponsorshipsEnabled}}",
			variables = new { owner, name = repositoryName }
		});

		try
		{
			var response = await github.Connection
				.Post<string>(new Uri("graphql", UriKind.Relative), body, "application/json", "application/json")
				.ConfigureAwait(false);

			// Octokit leaves the typed Body empty for this response; only the raw body holds the JSON.
			return ParseSponsorshipsEnabled(response.HttpResponse.Body as string);
		}
		catch (Exception ex) when (ex is ApiException or HttpRequestException)
		{
			return null;
		}
	}

	/// <summary>
	/// The <c>hasSponsorshipsEnabled</c> value from a GraphQL repository response, or null when the
	/// response does not state one.
	/// </summary>
	public static bool? ParseSponsorshipsEnabled(string? json)
		=> ReadJsonBoolean(json, "data", "repository", "hasSponsorshipsEnabled");

	/// <summary>The organisation custom property that puts a repository's default branch under the PR-only rulesets.</summary>
	public static string MainProtectionPropertyName { get; } = "main_protection";

	/// <summary>
	/// The repository's <c>main_protection</c> custom property value: the empty string when it has none,
	/// or null when GitHub would not say.
	/// </summary>
	/// <remarks>
	/// Any failure becomes null rather than empty: an unreadable property reported as "unset" would tell
	/// the fixer to make a repository PR-only that may already be protected.
	/// </remarks>
	public static async Task<string?> ResolveMainProtectionAsync(
		IGitHubClient github,
		string owner,
		string repositoryName)
	{
		try
		{
			var values = await github.Repository.CustomProperty
				.GetAll(owner, repositoryName)
				.ConfigureAwait(false);

			return values
				.FirstOrDefault(value => value.PropertyName == MainProtectionPropertyName)?
				.Value ?? string.Empty;
		}
		catch (Exception ex) when (ex is ApiException or HttpRequestException)
		{
			return null;
		}
	}

	/// <summary>
	/// A custom property's value from the <c>[{property_name, value}]</c> array GitHub returns for a
	/// repository: the empty string when the property is absent or has no value, or null when the
	/// document is not that array.
	/// </summary>
	public static string? ParseCustomPropertyValue(string? json, string propertyName)
	{
		if (string.IsNullOrWhiteSpace(json))
		{
			return null;
		}

		try
		{
			using var document = JsonDocument.Parse(json);
			return document.RootElement.ValueKind == JsonValueKind.Array
				? FindCustomPropertyValue(document.RootElement, propertyName)
				: null;
		}
		catch (JsonException)
		{
			return null;
		}
	}

	private static string FindCustomPropertyValue(JsonElement values, string propertyName)
	{
		var entry = values.EnumerateArray().FirstOrDefault(candidate => IsCustomProperty(candidate, propertyName));
		return entry.ValueKind == JsonValueKind.Object
			&& entry.TryGetProperty("value", out var value)
			&& value.ValueKind == JsonValueKind.String
				? value.GetString()!
				: string.Empty;
	}

	private static bool IsCustomProperty(JsonElement entry, string propertyName)
		=> entry.ValueKind == JsonValueKind.Object
			&& entry.TryGetProperty("property_name", out var name)
			&& name.ValueKind == JsonValueKind.String
			&& name.GetString() == propertyName;

	/// <summary>
	/// The boolean at a path of object properties in a JSON document, or null when the document is not
	/// JSON or any step is missing or of another kind.
	/// </summary>
	public static bool? ReadJsonBoolean(string? json, params string[] path)
	{
		if (string.IsNullOrWhiteSpace(json))
		{
			return null;
		}

		try
		{
			using var document = JsonDocument.Parse(json);
			var element = document.RootElement;
			foreach (var name in path)
			{
				if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out element))
				{
					return null;
				}
			}

			return element.ValueKind is JsonValueKind.True or JsonValueKind.False ? element.GetBoolean() : null;
		}
		catch (JsonException)
		{
			return null;
		}
	}

	/// <summary>
	/// The JSON GitHub returns from the private vulnerability reporting endpoint.
	/// </summary>
	public sealed class PrivateVulnerabilityReportingStatus
	{
		/// <summary>Whether the setting is on.</summary>
		public bool Enabled { get; set; }
	}

	/// <summary>
	/// Whether private vulnerability reporting is enabled, or null when GitHub would not say.
	/// </summary>
	/// <remarks>
	/// Any failure becomes null rather than false: an unreadable setting reported as "off" would tell
	/// the fixer to switch on something that may already be on.
	/// </remarks>
	public static async Task<bool?> ResolvePrivateVulnerabilityReportingAsync(
		IGitHubClient github,
		string owner,
		string repositoryName)
	{
		try
		{
			var response = await github.Connection
				.Get<PrivateVulnerabilityReportingStatus>(
					new Uri($"repos/{owner}/{repositoryName}/private-vulnerability-reporting", UriKind.Relative),
					null)
				.ConfigureAwait(false);

			return response.Body?.Enabled;
		}
		catch (Exception ex) when (ex is ApiException or HttpRequestException)
		{
			return null;
		}
	}

	/// <summary>
	/// The repository's Actions secrets (name and dates only), or null when they cannot be read.
	/// </summary>
	/// <remarks>
	/// Names only; the API does not return values. Reading them needs admin rights on the repository,
	/// which the assessing token may not have, so a failure here is an unanswered question rather
	/// than an answer — CQ-07 renders null as "unknown" and never as "no token configured".
	/// </remarks>
	private async Task<IReadOnlyList<RepositorySecret>?> ResolveActionsSecretsAsync(
		string owner,
		string repositoryName)
	{
		try
		{
			var secrets = await _github.Repository.Actions.Secrets
				.GetAll(owner, repositoryName)
				.ConfigureAwait(false);

			return [.. secrets.Secrets];
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			_logger.LogDebug(
				"Could not read Actions secrets for {Owner}/{Repository}: {Message}",
				owner, repositoryName, ex.Message);

			return null;
		}
	}

	/// <summary>
	/// The repository's line coverage according to Codacy, or null when it cannot be established.
	/// </summary>
	/// <remarks>
	/// Swallowing the failure here is deliberate, and is the one place it is correct to do so.
	/// <see cref="CodacyCoverageService"/> distinguishes a 404 from an outage precisely so that
	/// distinction survives; but an assessment that aborted because Codacy was unreachable would lose
	/// every other finding for that repository. An unread figure becomes RED, which claims only that
	/// nothing was shown.
	/// </remarks>
	public static async Task<double?> ResolveCoverageAsync(
		ICodacyCoverageService coverage,
		string? apiToken,
		string organizationName,
		string repositoryName,
		string? branch,
		CancellationToken cancellationToken)
	{
		if (string.IsNullOrWhiteSpace(apiToken))
		{
			return null;
		}

		try
		{
			return await coverage
				.GetLineCoveragePercentAsync(apiToken, organizationName, repositoryName, branch, cancellationToken)
				.ConfigureAwait(false);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			return null;
		}
	}
}
