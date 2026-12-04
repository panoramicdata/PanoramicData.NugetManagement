using AwesomeAssertions;
using PanoramicData.NugetManagement.Services;
using Refit;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// Refit ships as several packages that must move together. Refit.Reflection arrives transitively, so a bump of
/// Refit alone compiles cleanly and then crashes the app at startup with a MissingMethodException.
/// </summary>
public class RefitPackageFamilyTests
{
	[Fact]
	public void TheStartupReflectionClientShouldResolve()
	{
		using var client = new HttpClient { BaseAddress = DotNetReleaseCatalog.BaseAddress };

		var api = RestService.For<IDotNetReleaseIndexApi>(client);

		api.Should().NotBeNull();
	}
}
