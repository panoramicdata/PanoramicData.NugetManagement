using System.Net;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// The checker lives as long as the app, so any answer it caches is the answer for every later
/// assessment. Only "published" is permanent; "not found" and "unknown" must be asked again.
/// </summary>
public class NuGetPackageExistenceCheckerTests(ITestOutputHelper output) : TestWithOutput(output)
{
	[Fact]
	public async Task IsPublished_ShouldAskAgain_WhenThePackageWasNotFoundBefore()
	{
		using var handler = new StubHttpMessageHandler(
			StubHttpMessageHandler.Status(HttpStatusCode.NotFound),
			StubHttpMessageHandler.Status(HttpStatusCode.OK));
		using var httpClient = new HttpClient(handler);
		var checker = new NuGetPackageExistenceChecker(httpClient);

		(await checker.IsPublishedAsync("Acme.Lib", TestContext.Current.CancellationToken)).Should().BeFalse();
		(await checker.IsPublishedAsync("Acme.Lib", TestContext.Current.CancellationToken))
			.Should().BeTrue("a package published after the first check must not stay unpublished");
	}

	[Fact]
	public async Task IsPublished_ShouldAskAgain_WhenNuGetCouldNotAnswerBefore()
	{
		using var handler = new StubHttpMessageHandler(
			StubHttpMessageHandler.Status(HttpStatusCode.ServiceUnavailable),
			StubHttpMessageHandler.Status(HttpStatusCode.OK));
		using var httpClient = new HttpClient(handler);
		var checker = new NuGetPackageExistenceChecker(httpClient);

		(await checker.IsPublishedAsync("Acme.Lib", TestContext.Current.CancellationToken)).Should().BeNull();
		(await checker.IsPublishedAsync("Acme.Lib", TestContext.Current.CancellationToken)).Should().BeTrue();
	}

	[Fact]
	public async Task IsPublished_ShouldNotAskAgain_OnceThePackageIsPublished()
	{
		using var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Status(HttpStatusCode.OK));
		using var httpClient = new HttpClient(handler);
		var checker = new NuGetPackageExistenceChecker(httpClient);

		(await checker.IsPublishedAsync("Acme.Lib", TestContext.Current.CancellationToken)).Should().BeTrue();
		(await checker.IsPublishedAsync("acme.lib", TestContext.Current.CancellationToken)).Should().BeTrue();

		handler.CallCount.Should().Be(1);
	}
}
