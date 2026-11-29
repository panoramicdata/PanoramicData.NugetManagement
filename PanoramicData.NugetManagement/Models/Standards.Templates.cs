using System.Text.RegularExpressions;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Models;

/// <summary>
/// Standard repository file templates: security, contributing and dependabot.
/// </summary>
public static partial class Standards
{
	/// <summary>
	/// The SECURITY.md this tool wrote while it still published a mailbox address. Replaceable when a
	/// file holds exactly this, because it was generated; Codacy flags the address as PII.
	/// </summary>
	public static string LegacySecurityMdContent { get; } = """
		# Security Policy

		## Supported Versions

		Only the latest released version is supported with security updates.

		## Reporting a Vulnerability

		If you discover a security vulnerability, please report it responsibly.

		**Do NOT open a public GitHub issue.**

		Instead, please email security@panoramicdata.com with:

		- A description of the vulnerability
		- Steps to reproduce the issue
		- Any relevant logs or screenshots

		We will acknowledge receipt within 48 hours and aim to provide a fix or mitigation within 7 business days.

		## Disclosure Policy

		We follow a coordinated disclosure process. We ask that you:

		1. Allow us reasonable time to investigate and address the issue
		2. Avoid exploiting the vulnerability beyond what is necessary to demonstrate it
		3. Do not disclose the issue publicly until we have released a fix

		Thank you for helping keep our software and users safe.
		""";

	/// <summary>
	/// The standard SECURITY.md content for a repository.
	/// </summary>
	/// <remarks>
	/// Points at GitHub's private vulnerability reporting rather than a mailbox: reports stay private
	/// and tracked per repository, there is no inbox to watch, and no address sits in the file for
	/// Codacy to flag as PII. COM-05 checks the setting is actually switched on.
	/// </remarks>
	/// <param name="repositoryFullName">The repository, as "owner/name".</param>
	public static string GetSecurityMdContent(string repositoryFullName) => $"""
		# Security Policy

		## Supported Versions

		Only the latest released version is supported with security updates.

		## Reporting a Vulnerability

		If you discover a security vulnerability, please report it responsibly.

		**Do not open a public GitHub issue.**

		Instead, use GitHub's private vulnerability reporting: open this repository's **Security** tab
		and choose **Report a vulnerability**, or go straight to
		https://github.com/{repositoryFullName}/security/advisories/new

		Please include:

		- A description of the vulnerability
		- Steps to reproduce the issue
		- Any relevant logs or screenshots

		We will acknowledge receipt within 48 hours and aim to provide a fix or mitigation within 7 business days.

		## Disclosure Policy

		We follow a coordinated disclosure process. We ask that you:

		1. Allow us reasonable time to investigate and address the issue
		2. Avoid exploiting the vulnerability beyond what is necessary to demonstrate it
		3. Do not disclose the issue publicly until we have released a fix

		Thank you for helping keep our software and users safe.
		""";

	/// <summary>
	/// The standard CONTRIBUTING.md content for all repositories.
	/// </summary>
	public static string ContributingMdContent { get; } = """
		# Contributing

		Thank you for your interest in contributing to this project!

		## How to Contribute

		1. **Fork** the repository
		2. **Create a branch** for your feature or fix (`git checkout -b feature/my-feature`)
		3. **Make your changes** following the coding standards below
		4. **Write or update tests** as appropriate
		5. **Ensure the build passes** with zero errors, zero warnings, and zero messages
		6. **Submit a Pull Request** against the `main` branch

		## Coding Standards

		- All public members must have XML documentation comments
		- Use `System.Text.Json`; do not introduce `Newtonsoft.Json`
		- Use Refit for HTTP client interfaces
		- Use file-scoped namespaces
		- Use the `required` keyword for DTO properties where appropriate
		- Ensure `TreatWarningsAsErrors` remains enabled
		- All code must compile with zero diagnostics

		## Testing

		- Use xUnit v3 for all tests
		- Use AwesomeAssertions for fluent assertions
		- Ensure all existing tests pass before submitting a PR

		## License

		By contributing, you agree that your contributions will be licensed under the MIT License.
		""";

	/// <summary>
	/// The heading of the last section of <see cref="ContributingMdContent"/>, the only one a repository may extend.
	/// </summary>
	public static string ContributingLicenseHeading { get; } = "## License";

	/// <summary>
	/// The standard CONTRIBUTING.md for a repository under <paramref name="license"/>: the standard text
	/// for the default licence, otherwise the same guide with a licence sentence that names no licence it is not.
	/// </summary>
	/// <param name="license">The repository's SPDX licence expression.</param>
	public static string ContributingMdContentFor(string license)
		=> LicenseExpressions.IsDefault(license)
			? ContributingMdContent
			: WithContributingLineEndings($"{ContributingMdPreamble()}{ContributingLicenseHeading}\n\nBy contributing, you agree that your contributions will be licensed under the terms in [LICENSE](LICENSE) (SPDX: `{license}`).");

	/// <summary>
	/// Gives \n-separated text the line endings <see cref="ContributingMdContent"/> has, so a generated variant writes like the standard.
	/// </summary>
	/// <param name="text">Text with \n line endings.</param>
	public static string WithContributingLineEndings(string text)
		=> ContributingMdContent.Contains("\r\n", StringComparison.Ordinal)
			? text.Replace("\n", "\r\n", StringComparison.Ordinal)
			: text;

	/// <summary>
	/// Everything in <see cref="ContributingMdContent"/> before its licence section, with \n line endings.
	/// </summary>
	public static string ContributingMdPreamble()
	{
		var standard = ContributingMdContent.Replace("\r\n", "\n", StringComparison.Ordinal);
		return standard[..standard.IndexOf(ContributingLicenseHeading, StringComparison.Ordinal)];
	}

	/// <summary>
	/// The standard dependabot.yml content for all repositories.
	/// </summary>
	public static string DependabotYmlContent { get; } = """
		version: 2
		updates:
		  - package-ecosystem: "nuget"
		    directory: "/"
		    schedule:
		      interval: "weekly"
		    open-pull-requests-limit: 10
		  - package-ecosystem: "github-actions"
		    directory: "/"
		    schedule:
		      interval: "weekly"
		    open-pull-requests-limit: 5
		""";
}
