using System.Security.Cryptography;
using System.Text;
using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Test;

public class Net11PrunedPackagesTests(ITestOutputHelper output) : TestWithOutput(output)
{
	// The list is data copied from the targeting pack, so what it holds is pinned: any change to a
	// package or a version has to be made on purpose, here as well as in the list.
	private const string ExpectedDigest = "c8cbb478beff3d113331a738ec9f6029e98e2deb7d0a3e19aeeb22a843bfa198";

	[Fact]
	public void Versions_ShouldHoldEveryPackageTheTargetingPackSupplies()
		=> Net11PrunedPackages.Versions.Should().HaveCount(153);

	[Fact]
	public void Versions_ShouldHoldTheExpectedPackagesAtTheExpectedVersions()
	{
		var text = string.Join(
			"\n",
			Net11PrunedPackages.Versions
				.OrderBy(entry => entry.Key, StringComparer.Ordinal)
				.Select(entry => $"{entry.Key}={entry.Value}"));

		Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))).Should().Be(ExpectedDigest);
	}

	[Fact]
	public void Versions_ShouldMatchPackageIdsWithoutRegardToCase()
		=> Net11PrunedPackages.Versions.ContainsKey("system.text.json").Should().BeTrue();
}