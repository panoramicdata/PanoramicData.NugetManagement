using Microsoft.Extensions.Options;
using PanoramicData.NugetManagement.Web.Models;
using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The discoverinstallation members of <see cref="GitHubAppTokenSource"/>.</summary>
public partial class GitHubAppTokenSource
{
	private static async Task<long> DiscoverInstallationAsync(
		HttpClient client,
		string jwt,
		string organisation,
		CancellationToken cancellationToken)
	{
		var installations = new List<(long Id, string Account)>();
		for (var page = 1; page <= _maximumInstallationPages; page++)
		{
			var batch = await ListInstallationsAsync(client, jwt, page, cancellationToken).ConfigureAwait(false);
			installations.AddRange(batch);
			if (batch.Count < _installationsPageSize)
			{
				break;
			}
		}

		var candidates = string.IsNullOrWhiteSpace(organisation)
			? installations
			: installations.Where(i => string.Equals(i.Account, organisation, StringComparison.OrdinalIgnoreCase)).ToList();

		if (candidates.Count == 1)
		{
			return candidates[0].Id;
		}

		if (candidates.Count == 0)
		{
			throw new InvalidOperationException(
				$"The GitHub App has no installation on '{organisation}' ({installations.Count} installation(s) in total). "
				+ "Install it on the organisation, or set AppSettings:GitHubAppInstallationId.");
		}

		throw new InvalidOperationException(
			$"The GitHub App has {candidates.Count} installations to choose from. "
			+ "Set AppSettings:GitHubAppInstallationId to pick one.");
	}

	private static async Task<List<(long Id, string Account)>> ListInstallationsAsync(
		HttpClient client,
		string jwt,
		int page,
		CancellationToken cancellationToken)
	{
		using var request = NewRequest(HttpMethod.Get, $"app/installations?per_page={_installationsPageSize}&page={page}", jwt);
		using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
		if (!response.IsSuccessStatusCode)
		{
			throw new InvalidOperationException(
				$"GitHub refused the request to list the App's installations: {(int)response.StatusCode} {response.ReasonPhrase}. "
				+ "Check the App id and the private key, or set AppSettings:GitHubAppInstallationId.");
		}

		using var json = await ReadJsonAsync(response, "list of the App's installations", cancellationToken).ConfigureAwait(false);
		if (json.RootElement.ValueKind != JsonValueKind.Array)
		{
			throw new InvalidOperationException("GitHub's list of the App's installations was not a list.");
		}

		return [.. json.RootElement.EnumerateArray().Select(ReadInstallation)];
	}

	private static (long Id, string Account) ReadInstallation(JsonElement element)
	{
		if (element.ValueKind != JsonValueKind.Object
			|| !element.TryGetProperty("id", out var idElement)
			|| !idElement.TryGetInt64(out var id))
		{
			throw new InvalidOperationException("GitHub's list of the App's installations held an entry without an id.");
		}

		var login = element.TryGetProperty("account", out var account)
			&& account.ValueKind == JsonValueKind.Object
			&& account.TryGetProperty("login", out var loginElement)
				? loginElement.GetString()
				: null;
		return (id, login ?? string.Empty);
	}

	private static async Task<JsonDocument> ReadJsonAsync(
		HttpResponseMessage response,
		string description,
		CancellationToken cancellationToken)
	{
		try
		{
			return await JsonDocument.ParseAsync(
				await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false),
				cancellationToken: cancellationToken).ConfigureAwait(false);
		}
		catch (JsonException)
		{
			throw new InvalidOperationException($"GitHub's {description} was not valid JSON.");
		}
	}

	private static HttpRequestMessage NewRequest(HttpMethod method, string path, string jwt)
	{
		var request = new HttpRequestMessage(method, new Uri(new Uri(_apiRoot), path));
		request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
		request.Headers.Accept.ParseAdd("application/vnd.github+json");
		request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
		return request;
	}

	private static string LoadPrivateKey(AppSettings options)
	{
		var pem = options.GitHubAppPrivateKey;
		if (string.IsNullOrWhiteSpace(pem) && !string.IsNullOrWhiteSpace(options.GitHubAppPrivateKeyFile))
		{
			pem = File.ReadAllText(options.GitHubAppPrivateKeyFile);
		}

		if (string.IsNullOrWhiteSpace(pem))
		{
			throw new InvalidOperationException(
				"AppSettings:GitHubAppId is set but there is no private key. "
				+ "Set AppSettings:GitHubAppPrivateKey or AppSettings:GitHubAppPrivateKeyFile.");
		}

		// An environment variable cannot always carry real newlines, so accept the escaped form too.
		return pem.Replace("\\n", "\n", StringComparison.Ordinal).Trim();
	}

	private static string CreateJwt(string appId, string privateKeyPem, DateTimeOffset now)
	{
		using var rsa = RSA.Create();
		try
		{
			rsa.ImportFromPem(privateKeyPem);
		}
		catch (Exception ex) when (ex is ArgumentException or CryptographicException)
		{
			// The inner exception is left out on purpose: nothing derived from the key goes in a message.
			throw new InvalidOperationException("The GitHub App private key is not a valid PEM-encoded RSA key.");
		}

		var header = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new { alg = "RS256", typ = "JWT" }));
		var payload = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new
		{
			iat = (now - _jwtBackdate).ToUnixTimeSeconds(),
			exp = (now + _jwtLifetime).ToUnixTimeSeconds(),
			iss = appId
		}));
		var signature = rsa.SignData(
			Encoding.ASCII.GetBytes($"{header}.{payload}"),
			HashAlgorithmName.SHA256,
			RSASignaturePadding.Pkcs1);
		return $"{header}.{payload}.{Base64Url(signature)}";
	}

	private static string Base64Url(byte[] bytes)
		=> Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

	private async Task<long> ResolveInstallationIdAsync(
		HttpClient client,
		string jwt,
		AppSettings options,
		CancellationToken cancellationToken)
	{
		if (options.GitHubAppInstallationId is { } configured)
		{
			return configured;
		}

		if (_discoveredInstallationId is { } known)
		{
			return known;
		}

		var discovered = await DiscoverInstallationAsync(client, jwt, options.GitHubOrganization, cancellationToken)
			.ConfigureAwait(false);
		_discoveredInstallationId = discovered;
		return discovered;
	}
}
