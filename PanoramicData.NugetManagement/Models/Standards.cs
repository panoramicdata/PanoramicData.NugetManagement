using System.Text.RegularExpressions;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Models;

/// <summary>
/// Standard file contents and values that all repositories should conform to.
/// These are the opinionated constants maintained in this package.
/// </summary>
public static partial class Standards
{
	/// <summary>
	/// The .NET channel every version constant below is derived from: the newest channel Microsoft
	/// still supports, fetched from the published release index.
	/// </summary>
	private static DotNetChannelStandard Channel => DotNetReleaseCatalog.Default.Current;

	/// <summary>
	/// The latest .NET target framework moniker, for example <c>net10.0</c>.
	/// </summary>
	public static string LatestTargetFramework => Channel.TargetFramework;

	/// <summary>
	/// The SDK version to pin in <c>global.json</c>: the feature-band floor for the supported
	/// channel, for example <c>10.0.100</c>.
	/// </summary>
	/// <remarks>
	/// Deliberately the floor rather than the channel's newest SDK. <c>rollForward</c> never rolls
	/// down, so pinning <c>10.0.400</c> makes a 4xx install a build requirement for everyone: a
	/// machine whose newest band is 3xx cannot run any dotnet command. Nor is security a reason to
	/// pin higher: Microsoft services every live feature band in the same release, so <c>10.0.111</c>
	/// carries the same fixes as <c>10.0.400</c>. What the pin needs alongside it is a band-crossing
	/// <c>rollForward</c>, which is what VER-03 checks.
	/// </remarks>
	public static string DotNetSdkPinVersion => Channel.SdkPinVersion;

	/// <summary>
	/// The latest .NET version specifier for CI workflows, for example <c>10.0.x</c>.
	/// </summary>
	public static string LatestDotNetVersionSpecifier => Channel.VersionSpecifier;

	/// <summary>
	/// The <c>rollForward</c> value the standard global.json uses. Band-crossing, so the pinned
	/// version acts as a floor meaning "a .NET N SDK" rather than tying the build to one feature band.
	/// </summary>
	public static string SdkRollForward { get; } = "latestMinor";

	/// <summary>
	/// The <c>test.runner</c> value that opts <c>dotnet test</c> into the Microsoft.Testing.Platform
	/// experience. Must be spelled exactly like this: the internal identifier
	/// <c>MicrosoftTestingPlatform</c> parses but is rejected at runtime.
	/// </summary>
	public static string MtpTestRunnerName { get; } = "Microsoft.Testing.Platform";

	/// <summary>
	/// The expected xunit.v3 package version.
	/// </summary>
	public static string XunitV3Version { get; } = "4.0.0";

	/// <summary>
	/// The expected Microsoft.NET.Test.Sdk package version.
	/// </summary>
	public static string MicrosoftNetTestSdkVersion { get; } = "18.9.0";

	/// <summary>
	/// The expected code coverage collector package. The Microsoft.Testing.Platform replacement for
	/// coverlet, which only functions as a VSTest data collector.
	/// </summary>
	public static string CodeCoveragePackage { get; } = "Microsoft.Testing.Extensions.CodeCoverage";

	/// <summary>
	/// The expected <see cref="CodeCoveragePackage"/> version. Shares a version line with
	/// <see cref="MicrosoftNetTestSdkVersion"/>, though the two can be a release apart.
	/// </summary>
	public static string CodeCoverageVersion { get; } = "18.10.0";

	/// <summary>
	/// The code coverage collector for a repository still on VSTest, where
	/// <see cref="CodeCoveragePackage"/> cannot be used at all: it depends on
	/// Microsoft.Testing.Platform, so referencing it selects a platform xunit v2 cannot serve.
	/// </summary>
	public static string VsTestCodeCoveragePackage { get; } = "coverlet.collector";

	/// <summary>
	/// The expected <see cref="VsTestCodeCoveragePackage"/> version, matching its nuget-floors.json
	/// floor.
	/// </summary>
	public static string VsTestCodeCoverageVersion { get; } = "10.0.1";

	/// <summary>
	/// Coverlet packages that are inert under Microsoft.Testing.Platform: both hook the VSTest
	/// target that no longer runs on the .NET 10 SDK, so their presence signals coverage config
	/// that looks alive but collects nothing. Dead only there: on a repository still on VSTest,
	/// coverlet is the collector that works, which is why TST-04 reports these only once xunit.v3
	/// is in use.
	/// </summary>
	public static readonly string[] DeadCoverletPackages = [VsTestCodeCoveragePackage, "coverlet.msbuild"];

	/// <summary>
	/// The VSTest adapter for xUnit, unnecessary under Microsoft.Testing.Platform.
	/// </summary>
	public static string VsTestAdapterPackage { get; } = "xunit.runner.visualstudio";

	/// <summary>
	/// The expected AwesomeAssertions version. AwesomeAssertions is the API-compatible fork of
	/// FluentAssertions, which from version 8 requires a paid Xceed licence for commercial use.
	/// </summary>
	public static string AwesomeAssertionsVersion { get; } = "9.6.0";

	/// <summary>
	/// The expected AwesomeAssertions.Analyzers version.
	/// </summary>
	public static string AwesomeAssertionsAnalyzersVersion { get; } = "9.0.8";

	/// <summary>
	/// The minimum acceptable actions/checkout major version. Repositories at or above this pass;
	/// the value is derived from the highest version in use across the organization's repositories.
	/// </summary>
	public static string LatestActionsCheckoutVersion { get; } = "v7";

	/// <summary>
	/// The minimum acceptable actions/setup-dotnet major version (repositories at or above this pass).
	/// </summary>
	public static string LatestActionsSetupDotnetVersion { get; } = "v6";

	/// <summary>
	/// The minimum acceptable actions/upload-artifact major version.
	/// </summary>
	public static string LatestActionsUploadArtifactVersion { get; } = "v7";

	/// <summary>
	/// The minimum acceptable actions/download-artifact major version.
	/// </summary>
	public static string LatestActionsDownloadArtifactVersion { get; } = "v8";

	/// <summary>
	/// The expected copyright holder name.
	/// </summary>
	public static string CopyrightHolder { get; } = "Panoramic Data Limited";

	/// <summary>
	/// The default expertise statement README-05 puts at the top of every package README, as one
	/// Markdown line. <c>{PackageName}</c> is replaced with the repository name.
	/// </summary>
	public static string ExpertiseBannerTemplate { get; } =
		"> **Need help with APIs or .NET?** Panoramic Data are experts in APIs and .NET, and we can help with your development. "
		+ "[Contact us](https://www.panoramicdata.com/contact-us) or see our [software services](https://www.panoramicdata.com/services/software).";

	/// <summary>
	/// The expected license type.
	/// </summary>
	public static string LicenseType { get; } = "MIT";

	/// <summary>
	/// The expected HTTP client package name.
	/// </summary>
	public static string ExpectedHttpClientPackage { get; } = "Refit";

	/// <summary>
	/// The standard NuGet user for Trusted Publishing login.
	/// </summary>
	public static string NuGetUser { get; } = "david_n_m_bond";
}
