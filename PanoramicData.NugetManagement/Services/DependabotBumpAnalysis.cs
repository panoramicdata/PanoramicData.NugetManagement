using NuGet.Versioning;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;

namespace PanoramicData.NugetManagement.Services;

/// <summary>
/// The pure judgements Dependabot triage makes about a proposed bump: whether it is already
/// satisfied, how to describe it in a sentence, and what adopting it would write.
/// </summary>
internal static class DependabotBumpAnalysis
{
	/// <summary>
	/// What writing every one of these bumps would take, or null when any of them cannot be written.
	/// </summary>
	/// <remarks>
	/// All-or-nothing, deliberately. A pull request is adopted only when every outstanding bump in it
	/// can be written: adopting part of a group and closing it silently drops the rest, and adopting
	/// part without closing leaves a pull request whose content is mostly already applied — noise on
	/// every subsequent pass. "Closed" has to keep meaning "fully superseded".
	/// </remarks>
	/// <param name="bumps">The outstanding bumps to write.</param>
	/// <param name="packages">Every package declaration the repository makes.</param>
	/// <param name="actionUsages">Every action usage the repository makes.</param>
	internal static DependabotAdoptionPlan? Plan(
		IReadOnlyList<DependabotBump> bumps,
		List<PackageVersionReference> packages,
		List<ActionUsage> actionUsages)
	{
		var packageUpdates = new List<string>();
		var patterns = new List<string>();
		var replacements = new List<string>();

		foreach (var bump in bumps)
		{
			switch (bump.Dependency.Ecosystem)
			{
				case DependencyEcosystem.NuGet:
					if (!NuGetVersion.TryParse(bump.ToVersion, out _))
					{
						return null;
					}

					var declarations = packages
						.Where(p => string.Equals(
							p.PackageId, bump.Dependency.Name, StringComparison.OrdinalIgnoreCase))
						.ToList();

					// Declared nowhere the scanner reads means there is nothing to rewrite, which is not
					// the same as nothing to do — so the pull request is not adoptable rather than
					// adoptable-with-no-work.
					if (declarations.Count == 0)
					{
						return null;
					}

					// One entry per declaration site: a package pinned in two project files has to move in
					// both, or the next pass finds it still unsatisfied.
					packageUpdates.AddRange(declarations.Select(d => string.Join(
						'|',
						d.FilePath,
						d.PackageId,
						d.VersionKind,
						d.CurrentVersion,
						bump.ToVersion)));

					break;

				case DependencyEcosystem.GitHubActions:
					if (MajorOf(bump.ToVersion) is null
						|| !actionUsages.Any(u => string.Equals(
							u.Action, bump.Dependency.Name, StringComparison.OrdinalIgnoreCase)))
					{
						return null;
					}

					patterns.Add(ActionUsesPattern.Below(bump.Dependency.Name, bump.ToVersion));
					replacements.Add(ActionUsesPattern.Replacement(bump.ToVersion));

					break;

				default:
					return null;
			}
		}

		return new DependabotAdoptionPlan(packageUpdates, patterns, replacements);
	}

	/// <summary>
	/// Names bumps for a sentence a human reads: "Serilog", "Serilog and Refit", or "Serilog, Refit
	/// and 2 others".
	/// </summary>
	/// <remarks>
	/// Every reason sentence names which dependency drove the verdict. A grouped pull request reported
	/// as a gap with no indication of <em>which</em> of its three dependencies is the gap is a sentence
	/// that sends somebody back to GitHub to find out.
	/// </remarks>
	internal static string Names(IReadOnlyList<DependabotBump> bumps)
		=> bumps.Count switch
		{
			0 => "nothing",
			1 => bumps[0].Dependency.Name,
			2 => $"{bumps[0].Dependency.Name} and {bumps[1].Dependency.Name}",
			_ => string.Join(", ", bumps.Take(2).Select(b => b.Dependency.Name))
				+ $" and {bumps.Count - 2} other{(bumps.Count == 3 ? string.Empty : "s")}"
		};

	/// <summary>
	/// <see cref="Names"/> with the verb that agrees with it, for a sentence that needs one.
	/// </summary>
	internal static string Describe(IReadOnlyList<DependabotBump> bumps)
		=> $"{Names(bumps)} {(bumps.Count == 1 ? "is" : "are")}";

	/// <summary>
	/// Whether the repository already declares the target version or better, everywhere it declares
	/// the dependency at all.
	/// </summary>
	/// <remarks>
	/// Every declaration has to satisfy it, and there has to be at least one. A dependency declared
	/// nowhere is unprovable rather than satisfied: "we could not find it" must never close a pull
	/// request.
	/// </remarks>
	internal static bool IsSatisfied(
		DependabotBump bump,
		List<PackageVersionReference> packages,
		List<ActionUsage> actionUsages)
		=> bump.Dependency.Ecosystem switch
		{
			DependencyEcosystem.NuGet => IsPackageSatisfied(bump, packages),
			DependencyEcosystem.GitHubActions => IsActionSatisfied(bump, actionUsages),
			_ => false
		};

	internal static bool IsPackageSatisfied(
		DependabotBump bump,
		List<PackageVersionReference> packages)
	{
		if (!NuGetVersion.TryParse(bump.ToVersion, out var target))
		{
			return false;
		}

		var declared = packages
			.Where(p => string.Equals(p.PackageId, bump.Dependency.Name, StringComparison.OrdinalIgnoreCase))
			.Select(p => NuGetVersion.TryParse(p.CurrentVersion, out var version) ? version : null)
			.ToList();

		return declared.Count > 0
			&& declared.All(version => version is not null && version >= target);
	}

	internal static bool IsActionSatisfied(DependabotBump bump, List<ActionUsage> actionUsages)
	{
		var target = MajorOf(bump.ToVersion);
		var lowest = ActionUsageScanner.LowestMajorOf(actionUsages, bump.Dependency.Name);

		return target is not null && lowest is not null && lowest >= target;
	}

	/// <summary>
	/// The major version a Dependabot target names, or null when it is not readable as one.
	/// </summary>
	internal static int? MajorOf(string version)
		=> NuGetVersion.TryParse(version, out var parsed)
			? parsed.Major
			: int.TryParse(version, out var major) ? major : null;

	/// <summary>
	/// Whether the repository declares this dependency anywhere the scanners read.
	/// </summary>
	/// <remarks>
	/// A rule can only fail for what it can see. <c>nbgv</c> is claimed by the package rules - they
	/// claim every NuGet package - but is declared in <c>.config/dotnet-tools.json</c>, which
	/// <see cref="PackageReferenceScanner"/> does not read, so no failure of theirs can ever name it.
	/// Governed but unobserved is a gap, and a more durable one than an ungoverned dependency: the
	/// rule that claims it will never fail for it, so nothing will surface it on its own.
	/// </remarks>
	internal static bool IsObserved(
		DependencyRef dependency,
		List<PackageVersionReference> packages,
		List<ActionUsage> actionUsages)
		=> dependency.Ecosystem switch
		{
			DependencyEcosystem.NuGet => packages.Any(p => string.Equals(
				p.PackageId, dependency.Name, StringComparison.OrdinalIgnoreCase)),
			DependencyEcosystem.GitHubActions => actionUsages.Any(u => string.Equals(
				u.Action, dependency.Name, StringComparison.OrdinalIgnoreCase)),
			_ => false
		};
}
