# PanoramicData.NugetManagement

[![Codacy Badge](https://app.codacy.com/project/badge/Grade/896c2da514fe4bcfbf271f54cbec908b)](https://app.codacy.com/gh/panoramicdata/PanoramicData.NugetManagement/dashboard)
[![NuGet](https://img.shields.io/nuget/v/PanoramicData.NugetManagement)](https://www.nuget.org/packages/PanoramicData.NugetManagement)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://opensource.org/licenses/MIT)

> **Need help with APIs or .NET?** Panoramic Data are experts in APIs and .NET, and we can help with your development. [Contact us](https://www.panoramicdata.com/contact-us) or see our [software services](https://www.panoramicdata.com/services/software).

Opinionated assessment of NuGet packages in a GitHub organization for best practices compliance.

Supports .NET 11.0.

## Overview

PanoramicData.NugetManagement connects to a GitHub organization, examines each repository, and evaluates it against a comprehensive set of opinionated best practice rules covering:

- **CI/CD** — CI workflow structure, checkout depth, action versions
- **Versioning** — Nerdbank.GitVersioning, global.json SDK pinning
- **Central Package Management** — CPM enabled, no inline versions
- **NuGet Hygiene** — snupkg symbols, GeneratePackageOnBuild, PackageReadmeFile, no deprecated dependencies, deprecated packages' repositories archived
- **Target Framework** — Latest .NET version
- **Build Quality** — TreatWarningsAsErrors, Nullable, ImplicitUsings
- **Code Quality** — .editorconfig, file-scoped namespaces, Codacy, CodeQL
- **Testing** — Test project existence, xUnit v3, Microsoft.Testing.Platform test runner, code coverage
- **Serialization** — System.Text.Json preferred over Newtonsoft
- **HTTP Clients** — Refit preferred for REST APIs (not required of GraphQL clients)
- **Licensing** — MIT LICENSE, PackageLicenseExpression, Copyright (including no per-project Copyright override, LIC-05)
- **README & Badges** — Codacy, NuGet, License badges
- **Repository Hygiene** — .gitignore, NeutralResourcesLanguage
- **Project Metadata** — PackageId, RepositoryUrl, Authors, PackageProjectUrl, PackageIcon
- **Community Health** — SECURITY.md, CONTRIBUTING.md
- **Dependency Automation** — Dependabot or Renovate

## Installation

```shell
dotnet add package PanoramicData.NugetManagement
```

## Quick Start

```csharp
using Octokit;
using Microsoft.Extensions.Logging;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;

// Create an authenticated GitHub client
var github = new GitHubClient(new ProductHeaderValue("MyApp"))
{
    Credentials = new Credentials("your-github-token")
};

// Configure assessment options
var options = new AssessmentOptions
{
    OrganizationName = "your-org",
    RepositoryOptions = new Dictionary<string, RepoOptions>
    {
        ["legacy-repo"] = new() { Exclude = true },
        ["web-app"] = new() { IsPackable = false }
    }
};

// Run the assessment
using var loggerFactory = LoggerFactory.Create(b => b.AddConsole());
var assessor = new OrganizationAssessor(
    github,
    loggerFactory.CreateLogger<OrganizationAssessor>(),
    loggerFactory.CreateLogger<RepositoryContextBuilder>());

var result = await assessor.AssessAsync(options);

// Report results
Console.WriteLine($"Organization: {result.OrganizationName}");
Console.WriteLine($"Repositories: {result.RepositoryCount}");
Console.WriteLine($"Compliant: {result.CompliantCount}");
Console.WriteLine($"Non-compliant: {result.NonCompliantCount}");

foreach (var repo in result.RepositoryAssessments)
{
    Console.WriteLine($"\n{repo.RepositoryFullName}: {repo.PassedCount}/{repo.RuleResults.Count} passed");
    foreach (var failure in repo.RuleResults.Where(r => !r.Passed))
    {
        Console.WriteLine($"  [{failure.Severity}] {failure.RuleId}: {failure.Message}");
        if (failure.Remediation is not null)
        {
            Console.WriteLine($"    Fix: {failure.Remediation}");
        }
    }
}
```

## Running the web dashboard locally

The repository also contains `PanoramicData.NugetManagement.Web`, a Blazor dashboard for
assessing and remediating an organisation's repositories. It needs configuration before it will
start usefully: `appsettings.json` ships with empty values, and nothing below has a default that
works out of the box.

Settings are read from configuration, so supply them however you prefer. For local development
use [user secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets) — they live
outside the repository, so they cannot be committed by accident. All commands below are run from
the repository root:

```shell
dotnet user-secrets set "AppSettings:GitHubOrganization" "your-github-org" --project PanoramicData.NugetManagement.Web
dotnet user-secrets set "AppSettings:NuGetOrganization" "your-nuget-org" --project PanoramicData.NugetManagement.Web
```

### Signing in

The dashboard authenticates with GitHub OAuth, so it needs an OAuth app. Register one at
**Settings → Developer settings → OAuth Apps** on GitHub. The default launch profile serves
`http://localhost:5023`, so the callback URL is `http://localhost:5023/signin-github`. Sign-in
requests the `repo` and `read:org` scopes. Then:

```shell
dotnet user-secrets set "AppSettings:GitHubClientId" "..." --project PanoramicData.NugetManagement.Web
dotnet user-secrets set "AppSettings:GitHubClientSecret" "..." --project PanoramicData.NugetManagement.Web
```

If you would rather not register an OAuth app, development can bypass sign-in entirely. This is
double-gated — it only takes effect when the environment is `Development` **and** the setting is
on, so it can never apply in production:

```shell
dotnet user-secrets set "AppSettings:DevAuthBypass" "true" --project PanoramicData.NugetManagement.Web
# optional, defaults to "dev"
dotnet user-secrets set "AppSettings:DevAuthUser" "your-github-username" --project PanoramicData.NugetManagement.Web
```

### Running the background work as a GitHub App

GitHub applies its 5,000-an-hour REST limit **per user**, so everything one person runs shares a single
quota. One organisation-wide refresh on your own token can spend all of it and stop everything else you
run. A GitHub App's installation token has a quota of its own, so the background work (refreshes,
assessments, filing issues) can run as an App instead. Create the App with read access to contents, checks,
actions and commit statuses, write access to issues, and install it on the organisation, then:

```shell
dotnet user-secrets set "AppSettings:GitHubAppId" "<app id>" --project PanoramicData.NugetManagement.Web
dotnet user-secrets set "AppSettings:GitHubAppPrivateKeyFile" "<path to the .pem>" --project PanoramicData.NugetManagement.Web
# optional: found automatically when the App has a single installation on your organisation
dotnet user-secrets set "AppSettings:GitHubAppInstallationId" "<installation id>" --project PanoramicData.NugetManagement.Web
```

The key may instead be supplied as `AppSettings__GitHubAppPrivateKey`, where `\n` may stand for a newline.
Never commit it. Only background work uses the App; actions you start yourself keep using your own token.
Once an App id is set, a problem with the App (no key, a refused exchange, no installation) is an error: the
runner never falls back to your token, because that would silently put the load back on the shared quota.
Without the App's administration and secrets permissions, the private-vulnerability-reporting and
Actions-secret-name checks report "unknown" instead of a value.
CQ-09 reads the same secret metadata (names and last-updated dates, never values) and warns, as a warning, once the
`CODACY_PROJECT_TOKEN` secret is older than `Codacy.TokenWarnAfterDays` (335 by default, about eleven months of the token's
one-year life). It never replaces the token: mint one with the codacy skill's `create-repo-token --set-github-secret`.

### Recommended settings

| Setting | Why you want it |
|---|---|
| `AppSettings:GitHubPat` | A personal access token covering the same ground as the OAuth scopes above (`repo`, `read:org`). Without one, assessing more than a handful of repositories exhausts GitHub's unauthenticated rate limit. When `DevAuthBypass` is on, this is also used as the access token, so the dashboard can reach GitHub without signing in. |
| `AppSettings:LocalReposRoot` | The folder your repositories are cloned into. Required before the dashboard can clone, build, test, auto-fix or publish anything — without it only read-only assessment works. This one can also be set from the dashboard's own settings page, which overrides the configured value. |
| `AppSettings:CodacyApiToken` | Enables the Codacy rules: is the repository set up and analysed (CQ-03), its open issues (CQ-05), its per-file grades (CQ-06, informational), and its repository grade on the default branch (CQ-08, an error below `MinimumLevel`, A by default). Without it those rules report as not applicable. |

Then run it:

```shell
dotnet run --project PanoramicData.NugetManagement.Web
```

### Running the tests

Most tests need nothing, but the live GitHub integration tests need a token. Without one they skip
with an explanatory message — and because this project sets `failSkips: true` (skipped tests are
treated as failures, so nothing can hide behind a `Skip`), **a token is required for a green
suite**:

```shell
dotnet user-secrets set "GitHub:Token" (Read-Host) --project PanoramicData.NugetManagement.Test
```

That is PowerShell: typing the value at the `Read-Host` prompt keeps it out of your shell history,
which is worth doing since history files are stored in plain text. In other shells, pass the token
as the final argument instead.

Alternatively set the `GitHub__Token` environment variable, which takes precedence over user
secrets. That is how to supply it in CI, since build agents have no user secrets.

#### These tests spend your GitHub API budget

The integration tests call the live GitHub API, so they draw on the same hourly rate limit
(5,000 requests for an authenticated user) as everything else that token does. Two consequences are
worth knowing before they catch you out:

- **Reusing one token for the dashboard and the tests makes them compete.** The limit is per token,
  not per application, so assessing the organisation in the dashboard and running the suite eat from
  the same allowance. Repeated full runs of both in one hour can exhaust it. Giving the tests their
  own token keeps the two budgets separate.
- **Exhausting it looks like broken tests, not a spent budget.** The failure surfaces as
  `Octokit.RateLimitExceededException`, and because `failSkips: true` treats skips as failures, there
  is no gentle degradation — the suite simply goes red. If integration tests fail while everything
  else passes, check the exception before hunting for a regression: it resolves itself when the
  window resets, on the hour from your first request.

The dashboard shows the remaining budget in its breadcrumb bar and warns before an action that would
consume a large share of it, but that reflects the token the application uses — the test token's
budget is separate and not shown there.

For scale: assessing one repository costs about two API requests. File contents are fetched from
`raw.githubusercontent.com`, which is a CDN and does not count against the limit, and repositories
already cloned locally are assessed from disk at no API cost at all.

## Per-Repository Options

A library consumer supplies these directly:

```csharp
var repoOptions = new RepoOptions
{
    Exclude = false,                     // Set true to skip entirely
    IsPackable = true,                   // Set false for apps/tools (skips NuGet rules)
    EnforceRequiredProperties = true,    // Configurable 'required' keyword enforcement
    Waivers =                            // Rules this repository is not held to, and why
    [
        new RuleWaiver { RuleId = "HTTP-01", Reason = "Talks to one GraphQL endpoint." }
    ]
};
```

The dashboard builds its own options from configuration, so only waivers are per-repository
there — everything else is estate-wide. Exclusion has its own control on the dashboard.

## Waiving a rule

A waiver says a repository is deliberately not held to a rule. Record one in `rule-waivers.json`
at the root of this repository, keyed by repository full name:

```json
{
  "panoramicdata/LanSweeper.Api": [
    {
      "ruleId": "HTTP-01",
      "reason": "Talks to one GraphQL endpoint, so there are no routes for Refit to declare.",
      "waivedBy": "someone@panoramicdata.com",
      "waivedOnUtc": "2026-09-13T00:00:00Z"
    }
  ]
}
```

The file lives here rather than in the governed repository, and is edited by hand rather than
from the dashboard, because a waiver is a governance decision: it should arrive as a pull request
someone reviewed, not as a click nobody can trace. **A waiver with no `reason` is refused** — it
is exactly the silent suppression this file exists to replace.

A waived rule is still evaluated. Its result appears under Waived in the category view with the
reason, and never counts against the repository. Because the rule still runs, the dashboard can
also tell you when a waiver has outlived its problem: one whose rule now passes on its own is
marked **No longer needed**, and can be deleted.

## Gating pull requests on Codacy

Codacy reports through its own GitHub App, so a pull request that adds new Codacy issues still
shows a green CI run. The `codacy-gate` job in `.github/workflows/ci.yml` closes that gap: on a
pull request it waits for the `Codacy Static Code Analysis` check of the head commit and fails
unless that check finishes with `success`. A neutral, skipped, cancelled or failed result fails the
job, and so does Codacy never reporting within about 25 minutes.

**Require this check in branch protection (or a ruleset): `codacy-gate`.** GitHub displays it as
`CI / codacy-gate (pull_request)`, but a required status check matches the job name, `codacy-gate`,
which is the check run name the API reports. Requiring it is a repository setting, not a file, so
the app cannot make it for you. The job is skipped on pushes and tags, which branch protection
counts as passing, and the `publish` job does not depend on it.

Only Static Code Analysis is gated. `Codacy Diff Coverage` and `Codacy Coverage Variation` exist
only where coverage is uploaded, are posted after the tests finish, and can fail on a rounding
change in a one-line pull request; coverage is held by TST-10 and CQ-07 instead. The job needs no
new secret: it uses the built-in `GITHUB_TOKEN` with `checks: read`.

Rule **CI-19** (warning) fails a repository that uses Codacy (a workflow naming
`CODACY_PROJECT_TOKEN`, or a `.codacy.yml` or `.codacy/` directory) when no workflow defines the
job. Its fix appends the job to `ci.yml`, reusing the runner the workflow already uses, and
declines any file it cannot append to with certainty. CI-08's whole-file template carries the job
for the same repositories.
## Available Rules

Use `RuleRegistry.Rules` to enumerate all discovered rules at runtime.

## Breaking changes

These changes to the `PanoramicData.NugetManagement` library API come from removing optional
parameters and `out` parameters, which Codacy reports as defects (S2360 and S3874).

- Methods that had optional parameters now have overloads instead, so calls compile unchanged but
  code built against the old signatures must be recompiled: `IssueCentricViewBuilder.Build`,
  `IssuePathScreen.Screen` and `CombinedRemediationPromptBuilder.ForCategory`.
- `NuGetVersionChecker.GetLatestStableVersionAsync`, `NuGetVersionChecker.IsLatestVersionAsync` and
  the obsolete `RuleBase.Fail(string, string?)` no longer default their last parameter, so callers
  must pass it.
- `GitHubActionVersion.UsesAtLeast` returns a tuple of whether the floor is met and the highest major
  version found, instead of using an `out` parameter.
- `RuleBase.PackagingCheckApplies` returns a tuple of the result to return and the packable projects,
  instead of using an `out` parameter.

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md).

## License

MIT — see [LICENSE](LICENSE).
