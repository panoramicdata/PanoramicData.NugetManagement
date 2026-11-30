using Microsoft.Extensions.Options;
using PanoramicData.NugetManagement.Web.Models;
using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>
/// Mints and caches the installation token of the GitHub App the work runner acts as, so background
/// work spends the App's own rate limit and not the signed-in user's.
/// </summary>
/// <remarks>
/// GitHub applies the 5,000-an-hour REST limit per user, so every token a person owns shares one quota,
/// and one organisation-wide refresh can spend all of it and stop everything else that person runs.
/// An App installation token has a quota of its own.
/// <para>
/// Fails closed. Once an App id is configured, anything wrong (no key, an unreadable key, GitHub refusing
/// the exchange, no or several installations) throws. It never falls back to the user's token, because
/// that would put the load back on the shared quota without anyone noticing.
/// </para>
/// <para>
/// Neither the private key, the signed JWT nor the installation token is logged or placed in an
/// exception message.
/// </para>
/// </remarks>
public sealed partial class GitHubAppTokenSource(
	IOptions<AppSettings> settings,
	IHttpClientFactory httpClientFactory,
	TimeProvider timeProvider,
	ILogger<GitHubAppTokenSource> logger)
{
	/// <summary>The name of the pooled HTTP client used to talk to the GitHub API.</summary>
	public static readonly string HttpClientName = "GitHubApp";

	private const string _apiRoot = "https://api.github.com/";
	private const int _installationsPageSize = 100;
	private const int _maximumInstallationPages = 50;

	// GitHub rejects a JWT that expires more than ten minutes ahead, and asks for the issued-at time to
	// be backdated to allow for clock skew.
	private static readonly TimeSpan _jwtLifetime = TimeSpan.FromMinutes(9);
	private static readonly TimeSpan _jwtBackdate = TimeSpan.FromSeconds(60);

	// Installation tokens last an hour; renewing early means no request is ever sent with one about to lapse.
	private static readonly TimeSpan _renewBefore = TimeSpan.FromMinutes(5);

	private readonly SemaphoreSlim _gate = new(1, 1);
	private volatile CachedToken? _cached;
	private long? _discoveredInstallationId;

	private sealed record CachedToken(string Token, DateTimeOffset RenewAt);

	/// <summary>
	/// True when an App id is set. Deliberately true on a partial configuration (an id with no key), so
	/// that a half-configured App fails loudly instead of quietly using the user's token.
	/// </summary>
	public bool IsConfigured => !string.IsNullOrWhiteSpace(settings.Value.GitHubAppId);

	/// <summary>
	/// The current installation token, minted or renewed as needed. Safe to call from many runner threads:
	/// only one of them mints.
	/// </summary>
	/// <param name="cancellationToken">Cancels a mint in progress.</param>
	/// <returns>A token that is valid for at least five more minutes.</returns>
	/// <exception cref="InvalidOperationException">No App is configured, or the App cannot be used.</exception>
	public async Task<string> GetTokenAsync(CancellationToken cancellationToken)
	{
		if (!IsConfigured)
		{
			throw new InvalidOperationException("No GitHub App is configured: AppSettings:GitHubAppId is empty.");
		}

		if (_cached is { } fresh && timeProvider.GetUtcNow() < fresh.RenewAt)
		{
			return fresh.Token;
		}

		await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			if (_cached is { } again && timeProvider.GetUtcNow() < again.RenewAt)
			{
				return again.Token;
			}

			var minted = await MintAsync(cancellationToken).ConfigureAwait(false);
			_cached = minted;
			return minted.Token;
		}
		finally
		{
			_gate.Release();
		}
	}

	private async Task<CachedToken> MintAsync(CancellationToken cancellationToken)
	{
		var options = settings.Value;
		var now = timeProvider.GetUtcNow();
		var jwt = CreateJwt(options.GitHubAppId!, LoadPrivateKey(options), now);

		using var client = httpClientFactory.CreateClient(HttpClientName);

		var installationId = await ResolveInstallationIdAsync(client, jwt, options, cancellationToken).ConfigureAwait(false);

		using var request = NewRequest(HttpMethod.Post, $"app/installations/{installationId}/access_tokens", jwt);
		using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
		if (!response.IsSuccessStatusCode)
		{
			throw new InvalidOperationException(
				$"GitHub refused the installation token request for installation {installationId}: "
				+ $"{(int)response.StatusCode} {response.ReasonPhrase}. Check the App id, the private key, "
				+ "and that the App is still installed on the organisation.");
		}

		var (token, expiresAt) = await ReadTokenAsync(response, installationId, cancellationToken).ConfigureAwait(false);

		var renewAt = expiresAt - _renewBefore;
		if (renewAt <= now)
		{
			renewAt = now.AddMinutes(1);
		}

		logger.LogInformation(
			"GitHub App installation token minted for installation {InstallationId}; renews at {RenewAt:O}.",
			installationId,
			renewAt);
		return new CachedToken(token, renewAt);
	}

	private static async Task<(string Token, DateTimeOffset ExpiresAt)> ReadTokenAsync(
		HttpResponseMessage response,
		long installationId,
		CancellationToken cancellationToken)
	{
		using var json = await ReadJsonAsync(
			response,
			$"installation token response for installation {installationId}",
			cancellationToken).ConfigureAwait(false);

		var root = json.RootElement;
		var token = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("token", out var tokenElement) ? tokenElement.GetString() : null;
		var expiry = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("expires_at", out var expiresElement)
			? expiresElement.GetString()
			: null;
		if (string.IsNullOrEmpty(token)
			|| !DateTimeOffset.TryParse(expiry, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var expiresAt))
		{
			throw new InvalidOperationException(
				$"GitHub's installation token response for installation {installationId} had no usable token or expiry.");
		}

		return (token, expiresAt);
	}
}
