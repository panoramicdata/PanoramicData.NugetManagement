using System.Globalization;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The testclassesaffectedby members of <see cref="WorkExecutors"/>.</summary>
public partial class WorkExecutors
{
	/// <summary>
	/// The success criterion for a rule that cannot be asked about the working tree: something was
	/// written, and the repository still builds.
	/// </summary>
	/// <remarks>
	/// A weaker claim than "the rule passes", and honestly so — nothing here can know whether Codacy
	/// will like the change. It is, though, the whole of what is knowable locally, and it separates the
	/// two failures that matter: a model that narrated for twelve turns and changed nothing, and one
	/// that changed something and broke the build. Both are caught; a plausible edit is kept and left
	/// for a person to read.
	/// <para>
	/// Tests are not run. A repository whose tests take ten minutes would spend them on every file of
	/// every Codacy fix, and a change that compiles is the bar this criterion is honest about clearing.
	/// </para>
	/// </remarks>
	/// <summary>
	/// The test classes that can have changed behaviour, when every file written is C# inside a test
	/// project; otherwise null, meaning run everything.
	/// </summary>
	/// <param name="cloneRoot">The repository clone.</param>
	/// <param name="written">The files written, relative to the clone.</param>
	internal static IReadOnlyList<string>? TestClassesAffectedBy(string cloneRoot, IReadOnlyCollection<string> written)
	{
		if (written.Count == 0 || written.Any(file => !file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)))
		{
			return null;
		}

		var folders = CoverageMeasurement.FindTestProjects(cloneRoot)
			.Select(project => (Path.GetDirectoryName(project) ?? string.Empty).Replace('\\', '/'))
			.Where(folder => folder.Length > 0)
			.ToList();

		if (written.Any(file => !folders.Any(folder => file.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase))))
		{
			return null;
		}

		var classes = written
			.Select(file => Path.Combine(cloneRoot, file))
			.Where(File.Exists)
			.SelectMany(path => CoverageMeasurement.ClassesDeclaredIn(File.ReadAllText(path)))
			.Distinct(StringComparer.Ordinal)
			.ToList();

		return classes.Count == 0 ? null : classes;
	}

	internal static string DescribeFix(string ruleId, int appliedCount)
		=> appliedCount > 0 ? $"✅ Fixed {ruleId}" : $"⚠️ Could not fix {ruleId}";

	/// <summary>
	/// Applies the auto-remediation of one rule to a repository, then re-assesses it.
	/// </summary>
	/// <remarks>
	/// The rule is looked up on the row's current assessment rather than trusted from when it was
	/// queued: the queue can take minutes to reach an item, by which time the rule may already have
	/// been fixed by something else, in which case the item is skipped rather than re-applied.
	/// </remarks>
	/// <param name="item">The item naming the repository and, via <c>ruleId</c>, which rule to fix.</param>
	/// <param name="cancellationToken">Signalled when the user stops the item.</param>
	private async Task FixRuleAsync(WorkItem item, CancellationToken cancellationToken)
	{
		var row = RowFor(item);
		if (row is null)
		{
			SayRepositoryGone(item);
			return;
		}

		var ruleId = item.Descriptor.Parameter("ruleId")!;
		var result = FindRule(row, ruleId);

		if (result is null || result.Passed)
		{
			logger.LogWarning(
				"Skipping {RuleId} on {Repository}: it is no longer failing.",
				ruleId,
				row.RepositoryFullName);
			return;
		}

		if (row.LocalPath is null)
		{
			Say($"⏭️ {row.RepositoryFullName} is no longer cloned locally — skipping {result.RuleId}.");
			return;
		}

		if (await IsPendingOnPullRequestAsync(row, result.RuleId, cancellationToken).ConfigureAwait(false))
		{
			return;
		}

		Say($"▶ Fixing {result.RuleId}...");

		await RunStoppableFixAsync(
			item,
			row,
			result.RuleId,
			() => dashboard.ApplyRuleRemediationAsync(row, result, Say, cancellationToken),
			count => DescribeFix(result.RuleId, count),
			null,
			cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// Undoes a stopped fix, but only when the remediation itself did not finish.
	/// </summary>
	/// <remarks>
	/// The atomicity a stopped fix owes the user is over the write phase, not over the whole executor.
	/// Remediation writes to the clone; the git-status refresh and the re-assessment that follow it
	/// only read. Reverting after the remediation has landed would discard a fix the user explicitly
	/// asked for because a subsequent read was interrupted — destroying work they never asked to undo,
	/// on a path they reached by pressing Stop to save time.
	/// <para>
	/// The stop is still reported either way, so the console never goes quiet on a Stop; only the
	/// discard is conditional.
	/// </para>
	/// </remarks>
	/// <param name="row">The repository that was being fixed.</param>
	/// <param name="remediationCompleted">
	/// Whether the write phase ran to completion. False means the clone may hold a partly-written fix.
	/// </param>
	private async Task RevertIfRemediationIncompleteAsync(RepositoryDashboardRow row, bool remediationCompleted)
	{
		if (remediationCompleted)
		{
			Say("⏹️ Stopped after the remediation had been applied — the applied changes are kept.");
			return;
		}

		await RevertPartAppliedFixAsync(row).ConfigureAwait(false);
	}
}
