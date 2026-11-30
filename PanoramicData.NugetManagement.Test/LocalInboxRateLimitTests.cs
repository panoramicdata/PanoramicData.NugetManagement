using System.Net;
using Octokit;
using Octokit.Internal;
using PanoramicData.NugetManagement.Web.Models;
using PanoramicData.NugetManagement.Web.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// A rate limit while reading the inbox must not turn a local assessment into a failure.
/// </summary>
public sealed class LocalInboxRateLimitTests(ITestOutputHelper output) : TestWithOutput(output), IDisposable
{
	private readonly string _root = Directory.CreateTempSubdirectory("nugetmgmt-inbox-limit-").FullName;

	private static GitHubClient ClientAnswering(HttpStatusCode status, string message, bool exhausted)
	{
		var handler = new StubHttpMessageHandler(() =>
		{
			var response = new HttpResponseMessage(status)
			{
				Content = new StringContent($"{{\"message\":\"{message}\"}}", System.Text.Encoding.UTF8, "application/json")
			};
			if (exhausted)
			{
				response.Headers.Add("X-RateLimit-Limit", "60");
				response.Headers.Add("X-RateLimit-Remaining", "0");
				response.Headers.Add("X-RateLimit-Reset", "4102444800");
			}

			return response;
		});

		var connection = new Connection(
			new ProductHeaderValue("nm-test"),
			new Uri("https://api.github.com"),
			new InMemoryCredentialStore(Credentials.Anonymous),
			new HttpClientAdapter(() => handler),
			new SimpleJsonSerializer());

		return new GitHubClient(connection);
	}

	[Fact]
	public async Task RateLimitedInboxFetch_ReturnsWarningInsteadOfThrowing()
	{
		var row = new RepositoryDashboardRow
		{
			RepositoryFullName = "panoramicdata/Sample",
			OpenIssuesKnown = true
		};

		var warning = await CreateDashboardService().RefreshInboxIfPossibleAsync(
			row,
			ClientAnswering(HttpStatusCode.Forbidden, "API rate limit exceeded", exhausted: true),
			TestContext.Current.CancellationToken);

		warning.Should().Contain("rate limit");
		row.OpenIssuesKnown.Should().BeFalse("a stale inbox must not be drawn as a known-good one");
	}

	private DashboardService CreateDashboardService() => B2GitTestSupport.CreateDashboardService(_root);

	/// <inheritdoc />
	public void Dispose()
	{
		B2GitTestSupport.DeleteTree(_root);
		GC.SuppressFinalize(this);
	}
}
