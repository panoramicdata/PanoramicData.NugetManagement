using System.Text.RegularExpressions;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Models;

/// <summary>
/// Standard build and CI configuration files: global.json, version.json, CodeQL and the CI workflows.
/// </summary>
public static partial class Standards
{
	/// <summary>
	/// The standard global.json content pinning the SDK version, and opting <c>dotnet test</c> into
	/// the Microsoft.Testing.Platform runner when, and only when, the repository can run on it.
	/// </summary>
	/// <param name="includeTestRunner">
	/// True for a repository on xunit.v3, which needs the opt-in to run its tests at all on the .NET
	/// 10 SDK. False otherwise: a repository still on xunit v2 and VSTest cannot satisfy the opt-in,
	/// and handing it one leaves `dotnet test` unable to run anything.
	/// </param>
	public static string GetGlobalJsonContent(bool includeTestRunner)
		=> includeTestRunner
			? $$"""
				{
				  "sdk": {
					"version": "{{DotNetSdkPinVersion}}",
					"rollForward": "{{SdkRollForward}}"
				  },
				  "test": {
					"runner": "{{MtpTestRunnerName}}"
				  }
				}
				"""
			: $$"""
				{
				  "sdk": {
					"version": "{{DotNetSdkPinVersion}}",
					"rollForward": "{{SdkRollForward}}"
				  }
				}
				""";

	/// <summary>
	/// The standard version.json content for Nerdbank.GitVersioning.
	/// </summary>
	public static string VersionJsonContent { get; } = """
		{
		  "$schema": "https://raw.githubusercontent.com/dotnet/Nerdbank.GitVersioning/main/src/NerdBank.GitVersioning/version.schema.json",
		  "version": "1.0",
		  "publicReleaseRefSpec": [
			"^refs/heads/main$"
		  ]
		}
		""";

	/// <summary>
	/// The standard CodeQL workflow content for GitHub Actions.
	/// </summary>
	public static string CodeQlWorkflowContent { get; } = """
		name: "CodeQL"

		on:
		  push:
		    branches: [ "main" ]
		  pull_request:
		    branches: [ "main" ]
		  schedule:
		    - cron: '0 6 * * 1'

		jobs:
		  analyze:
		    name: Analyze
		    runs-on: ubuntu-latest
		    permissions:
		      actions: read
		      contents: read
		      security-events: write

		    strategy:
		      fail-fast: false
		      matrix:
		        language: [ 'csharp' ]

		    steps:
		    - name: Checkout repository
		      uses: actions/checkout@v7
		      with:
		        # nbgv derives the version from commit height and cannot on a shallow clone.
		        fetch-depth: 0

		    - name: Initialize CodeQL
		      uses: github/codeql-action/init@v4
		      with:
		        languages: ${{ matrix.language }}

		    - name: Autobuild
		      uses: github/codeql-action/autobuild@v4

		    - name: Perform CodeQL Analysis
		      uses: github/codeql-action/analyze@v4
		      with:
		        category: "/language:${{ matrix.language }}"
		""";

	/// <summary>
	/// The standard .editorconfig content for .NET repositories.
	/// </summary>
	public static string EditorConfigContent { get; } = """
		root = true

		[*]
		indent_style = tab
		indent_size = 4
		end_of_line = crlf
		charset = utf-8
		trim_trailing_whitespace = true
		insert_final_newline = true

		[*.cs]
		csharp_style_namespace_declarations = file_scoped:error
		csharp_using_directive_placement = outside_namespace:error

		[*.{xml,csproj,props,targets}]
		indent_style = tab
		""";

	/// <summary>
	/// The standard ci.yml workflow content for GitHub Actions.
	/// </summary>
	public static string CiWorkflowContent => CiWorkflowTemplate.Replace(DotNetVersionToken, LatestDotNetVersionSpecifier, StringComparison.Ordinal);

	private const string DotNetVersionToken = "{{DOTNET_VERSION}}";

	private const string CiWorkflowTemplate = """
		name: CI

		on:
		  push:
		    branches: [main]
		  pull_request:
		    branches: [main]
		  release:
		    types: [published]

		jobs:
		  build:
		    runs-on: ubuntu-latest
		    steps:
		    - name: Checkout
		      uses: actions/checkout@v7
		      with:
		        fetch-depth: 0

		    - name: Setup .NET
		      uses: actions/setup-dotnet@v6
		      with:
		        dotnet-version: {{DOTNET_VERSION}}

		    - name: Restore
		      run: dotnet restore

		    - name: Build
		      run: dotnet build --configuration Release --no-restore

		    - name: Pack
		      run: dotnet pack --configuration Release --no-build --output ./artifacts

		    - name: Upload artifacts
		      uses: actions/upload-artifact@v7
		      with:
		        name: packages
		        path: ./artifacts/*.nupkg
		""";

	/// <summary>
	/// The standard CI workflow content for GitHub Actions with Trusted Publishing, without the Codacy gate.
	/// </summary>
	public static string GetTrustedPublishingCiWorkflowContent(string nuGetUser) => GetTrustedPublishingCiWorkflowContent(nuGetUser, includeCodacyGate: false);

	/// <summary>
	/// The standard CI workflow content for GitHub Actions with Trusted Publishing.
	/// Used by CI-08 when the existing workflow is missing required snippets.
	/// With <paramref name="includeCodacyGate"/> it also carries the <c>codacy-gate</c> job (CI-19), which CI-08 asks for exactly when the repository uses Codacy.
	/// </summary>
	public static string GetTrustedPublishingCiWorkflowContent(string nuGetUser, bool includeCodacyGate)
		=> string.Join("\n",
		new[]
		{
				"name: CI",
				string.Empty,
				"on:",
				"  push:",
				"    branches: [main]",
				"    tags: ['[0-9]*.[0-9]*.[0-9]*']",
				"  pull_request:",
				"    branches: [main]",
				string.Empty,
				"jobs:",
				"  build:",
				"    runs-on: ubuntu-latest",
				"    steps:",
				"    - name: Checkout",
				"      uses: actions/checkout@v7",
				"      with:",
				"        fetch-depth: 0",
				string.Empty,
				"    - name: Setup .NET",
				"      uses: actions/setup-dotnet@v6",
				"      with:",
				$"        dotnet-version: {LatestDotNetVersionSpecifier}",
				string.Empty,
				"    - name: Restore",
				"      run: dotnet restore",
				string.Empty,
				"    - name: Build",
				"      run: dotnet build --configuration Release --no-restore",
				string.Empty,
				"    - name: Pack",
				"      run: dotnet pack --configuration Release --no-build --output ./artifacts",
				string.Empty,
				"    - name: Upload artifacts",
				"      uses: actions/upload-artifact@v7",
				"      with:",
				"        name: packages",
				"        path: ./artifacts/*.nupkg",
				string.Empty,
				"  publish:",
				"    needs: build",
				"    runs-on: ubuntu-latest",
				"    if: startsWith(github.ref, 'refs/tags/')",
				"    permissions:",
				"      id-token: write",
				"    steps:",
				"    - name: Download artifacts",
				"      uses: actions/download-artifact@v8",
				"      with:",
				"        name: packages",
				"        path: ./artifacts",
				string.Empty,
				"    - name: Setup .NET",
				"      uses: actions/setup-dotnet@v6",
				"      with:",
				$"        dotnet-version: {LatestDotNetVersionSpecifier}",
				string.Empty,
				"    - name: Login to NuGet",
				"      id: login",
				"      uses: NuGet/login@v1",
				"      with:",
				$"        user: {nuGetUser}",
				string.Empty,
				"    - name: Push to NuGet",
			 "      run: dotnet nuget push ./artifacts/*.nupkg --api-key ${{ steps.login.outputs.NUGET_API_KEY }} --source https://api.nuget.org/v3/index.json"
		}.Concat(includeCodacyGate ? [string.Empty, ..CodacyGateWorkflow.JobLines("ubuntu-latest")] : []));
}
