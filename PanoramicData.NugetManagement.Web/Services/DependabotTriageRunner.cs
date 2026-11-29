using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>
/// What one repository's triage pass did.
/// </summary>
/// <param name="Closed">Pull requests closed as already satisfied.</param>
/// <param name="Covered">Still-valid pull requests a remediation will handle.</param>
/// <param name="Uncovered">Still-valid pull requests that exposed a gap, and so raised issues.</param>
/// <param name="Idle">
/// Still-valid pull requests whose dependency is governed by a rule that is not failing for it now.
/// Nothing is queued to move them, and nothing is wrong with the rule set either, so they are
/// reported and left alone.
/// </param>
/// <param name="Unrecognised">Pull requests left alone.</param>
/// <param name="Adopted">
/// Pull requests whose bumps were written to the local clone and which were then closed. Counts what
/// was actually written, not what was found adoptable: a plan that matched nothing closes nothing and
/// is reported as idle instead.
/// </param>
/// <param name="Obsolete">
/// Pull requests closed because the repository no longer references what they propose to move.
/// Counted apart from <paramref name="Closed"/> because the two claims are different: one says the
/// repository has already gone further, the other says it has dropped the dependency entirely.
/// </param>
public sealed record DependabotTriageOutcome(
	int Closed,
	int Covered,
	int Uncovered,
	int Idle,
	int Unrecognised,
	int Adopted = 0,
	int Obsolete = 0);

/// <summary>
/// Carries out what triage decided: closes the redundant pull requests and raises an issue for each
/// dependency nothing here can fix.
/// </summary>
/// <remarks>
/// Separate from the work executor so the writes can be tested without a dashboard, a clone or a
/// network. The executor's job is to gather the inputs; this decides nothing, and the verdicts it
/// acts on come from <see cref="DependabotTriageService"/>.
/// </remarks>
/// <param name="uncoveredIssues">Raises the issue for a dependency nothing governs.</param>
/// <remarks>
/// A singleton, and the GitHub ports arrive per call: a client is built from the signed-in token when
/// a work item runs, so there is none to inject. Being a singleton is what lets
/// <see cref="_commented"/> mean "this process", across every lane.
/// </remarks>
public sealed class DependabotTriageRunner(UncoveredDependencyIssueService uncoveredIssues)
{
	/// <summary>
	/// The hidden marker on a closing comment, identifying it as this application's.
	/// </summary>
	public static string ClosedMarker { get; } = "<!-- nugetmgmt:closed:already-satisfied -->";

	/// <summary>
	/// The hidden marker on a comment closing a pull request whose bumps this application has adopted
	/// into the local clone.
	/// </summary>
	/// <remarks>
	/// Separate from <see cref="ClosedMarker"/> because the two are different claims: one says the
	/// repository had already outgrown the pull request, the other says this application has just
	/// written what the pull request proposed. Somebody reading the history needs to tell them apart —
	/// and the second is the one that leaves an uncommitted change behind.
	/// </remarks>
	public static string AdoptedMarker { get; } = "<!-- nugetmgmt:closed:adopted -->";

	/// <summary>
	/// The hidden marker on a comment closing a pull request for a dependency the repository no longer
	/// references anywhere it could be declaring one.
	/// </summary>
	/// <remarks>
	/// The third and last reason a close happens, and the only one made on the strength of not finding
	/// something. Kept distinct from the other two so that a close made in error — the one failure mode
	/// this verdict has — can be found by searching for its marker rather than read out of prose.
	/// </remarks>
	public static string ObsoleteMarker { get; } = "<!-- nugetmgmt:closed:no-longer-referenced -->";

	/// <summary>
	/// The pull requests this process has already commented on, as "owner/name#number".
	/// </summary>
	/// <remarks>
	/// Closing removes a pull request from the open list, so a later pass should not see it again at
	/// all. This covers the case where the close failed after the comment landed: the explanation is
	/// already there, and repeating it would only add noise to somebody's pull request.
	/// </remarks>
	private readonly HashSet<string> _commented = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>
	/// Acts on one repository's verdicts, without adopting anything into a local clone.
	/// </summary>
	/// <param name="readApi">For finding an already-raised gap issue.</param>
	/// <param name="writeApi">For commenting, closing and raising.</param>
	/// <param name="repositoryFullName">The repository, as "owner/name".</param>
	/// <param name="triages">The verdicts, as triage reached them.</param>
	/// <param name="onOutput">Where each intended action is announced.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	public Task<DependabotTriageOutcome> RunAsync(
		IGitHubIssueApi readApi,
		IGitHubWriteApi writeApi,
		string repositoryFullName,
		IReadOnlyList<DependabotTriage> triages,
		Action<string> onOutput,
		CancellationToken cancellationToken)
		=> RunAsync(readApi, writeApi, repositoryFullName, triages, onOutput, cancellationToken, null);

	/// <summary>
	/// Acts on one repository's verdicts.
	/// </summary>
	/// <param name="readApi">For finding an already-raised gap issue.</param>
	/// <param name="writeApi">For commenting, closing and raising.</param>
	/// <param name="repositoryFullName">The repository, as "owner/name".</param>
	/// <param name="triages">The verdicts, as triage reached them.</param>
	/// <param name="onOutput">
	/// Where each intended action is announced. Every GitHub mutation is announced before it is made,
	/// so the work item's output is the audit trail for it.
	/// </param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <param name="adopter">
	/// Writes an adoption plan to the local clone, or null when there is no clone to write to — in
	/// which case nothing is adopted and no pull request is closed on that basis.
	/// </param>
	public async Task<DependabotTriageOutcome> RunAsync(
		IGitHubIssueApi readApi,
		IGitHubWriteApi writeApi,
		string repositoryFullName,
		IReadOnlyList<DependabotTriage> triages,
		Action<string> onOutput,
		CancellationToken cancellationToken,
		IBumpAdopter? adopter)
	{
		var (owner, name) = Split(repositoryFullName);
		var pass = new TriagePass(writeApi, owner, name, repositoryFullName, onOutput, adopter, cancellationToken);

		foreach (var triage in triages)
		{
			cancellationToken.ThrowIfCancellationRequested();

			await ApplyAsync(pass, triage).ConfigureAwait(false);
		}

		await ReportGapsAsync(readApi, pass).ConfigureAwait(false);
		await RetractResolvedAsync(readApi, pass).ConfigureAwait(false);

		return pass.ToOutcome();
	}

	private async Task ApplyAsync(TriagePass pass, DependabotTriage triage)
	{
		switch (triage.Verdict)
		{
			case DependabotVerdict.AlreadySatisfied:
				await CloseAsync(pass, triage, ClosedMarker).ConfigureAwait(false);
				pass.Closed++;
				pass.Resolve(triage, $"{pass.RepositoryFullName} now declares it at or above the proposed version");
				break;

			// The repository has dropped the dependency, so there is nothing here for the pull request
			// to move and nothing missing that somebody should write.
			case DependabotVerdict.Obsolete:
				await CloseAsync(pass, triage, ObsoleteMarker).ConfigureAwait(false);
				pass.Obsolete++;
				pass.Resolve(triage, $"{pass.RepositoryFullName} no longer references it anywhere it could be declared");
				break;

			case DependabotVerdict.ValidCovered:
				pass.Covered++;
				pass.OnOutput($"↺ #{triage.Issue.Number} left open: {triage.Reason}");

				if (triage.CoveringRuleId is { } coveringRuleId)
				{
					pass.Resolve(triage, $"{coveringRuleId} governs it and its remediation will move it");
				}

				break;

			// Old enough that no grace period is still protecting anything, and every outstanding
			// bump can be written. Write first, and close only if the write actually landed.
			case DependabotVerdict.Adoptable when triage.Adoption is { } plan:
				await AdoptAsync(pass, triage, plan).ConfigureAwait(false);
				break;

			// Governed, but no failure of that rule is queued to move it today. Said out loud and
			// otherwise left alone: it is not a gap, and an issue for it would be noise.
			case DependabotVerdict.ValidUncovered when !triage.IsRuleSetGap:
				pass.Idle++;
				pass.OnOutput($"↺ #{triage.Issue.Number} left open: {triage.Reason}");
				break;

			// One sighting per bump that is nobody's job, not per pull request. A grouped pull request
			// that is part covered and part gap raises an issue only for the gap half.
			case DependabotVerdict.ValidUncovered when triage.Proposal is { } proposal:
				pass.RecordGaps(triage, proposal);
				break;

			default:
				pass.Unrecognised++;
				break;
		}
	}

	private async Task AdoptAsync(TriagePass pass, DependabotTriage triage, DependabotAdoptionPlan plan)
	{
		if (pass.Adopter is null)
		{
			pass.Idle++;
			pass.OnOutput(
				$"↺ #{triage.Issue.Number} left open: adoptable, but there is no local clone to "
				+ "write the bump to.");
			return;
		}

		pass.OnOutput($"🔧 #{triage.Issue.Number}: {triage.Reason}");

		var written = pass.Adopter.Adopt(plan, pass.OnOutput);

		// A writer that matched nothing is indistinguishable from one that succeeded, so the
		// close has to be conditional on there being something to show for it. This is also the
		// ordinary case when two pull requests in one pass propose the same package.
		if (written.Count == 0)
		{
			pass.Idle++;
			pass.OnOutput(
				$"↺ #{triage.Issue.Number} left open: adoption wrote nothing, so closing it "
				+ "would close it against no change at all.");
			return;
		}

		pass.OnOutput($"✏️ Wrote {string.Join(", ", written)} in the local clone.");

		await CloseAsync(pass, triage, AdoptedMarker).ConfigureAwait(false);
		pass.Adopted++;
		pass.Resolve(triage, $"{pass.RepositoryFullName} has adopted the proposed version locally");
	}

	private async Task ReportGapsAsync(IGitHubIssueApi readApi, TriagePass pass)
	{
		foreach (var (dependency, sightings) in pass.Uncovered)
		{
			pass.CancellationToken.ThrowIfCancellationRequested();

			pass.OnOutput(
				$"🐛 Nothing here can ever move {dependency.Name} — raising or updating the gap issue "
				+ $"for it ({sightings.Count} pull request(s)).");

			await uncoveredIssues
				.ReportAsync(readApi, pass.WriteApi, dependency, sightings, pass.CancellationToken)
				.ConfigureAwait(false);
		}
	}

	private async Task RetractResolvedAsync(IGitHubIssueApi readApi, TriagePass pass)
	{
		foreach (var (dependency, reason) in pass.Resolved)
		{
			pass.CancellationToken.ThrowIfCancellationRequested();

			var retracted = await uncoveredIssues
				.RetractAsync(readApi, pass.WriteApi, dependency, reason, pass.CancellationToken)
				.ConfigureAwait(false);

			if (retracted is { } number)
			{
				pass.OnOutput($"✅ Closing gap issue #{number} for {dependency.Name}: {reason}.");
			}
		}
	}

	/// <summary>
	/// What one pass is carrying: the ports it writes through, the counts so far, and the dependencies
	/// it has found a fix for or a gap in.
	/// </summary>
	private sealed class TriagePass(
		IGitHubWriteApi writeApi,
		string owner,
		string name,
		string repositoryFullName,
		Action<string> onOutput,
		IBumpAdopter? adopter,
		CancellationToken cancellationToken)
	{
		public IGitHubWriteApi WriteApi { get; } = writeApi;

		public string Owner { get; } = owner;

		public string Name { get; } = name;

		public string RepositoryFullName { get; } = repositoryFullName;

		public Action<string> OnOutput { get; } = onOutput;

		public IBumpAdopter? Adopter { get; } = adopter;

		public CancellationToken CancellationToken { get; } = cancellationToken;

		public int Closed { get; set; }

		public int Covered { get; set; }

		public int Idle { get; set; }

		public int Unrecognised { get; set; }

		public int Adopted { get; set; }

		public int Obsolete { get; set; }

		public Dictionary<DependencyRef, List<UncoveredDependencySighting>> Uncovered { get; } = [];

		/// <summary>
		/// Dependencies this pass found a fix for, or found already done. Any gap issue standing against
		/// one of them is answering a question that is no longer open, so it is retracted.
		/// </summary>
		public Dictionary<DependencyRef, string> Resolved { get; } = [];

		public void Resolve(DependabotTriage triage, string reason)
		{
			foreach (var bump in triage.Proposal?.Bumps ?? [])
			{
				Resolved[bump.Dependency] = reason;
			}
		}

		public void RecordGaps(DependabotTriage triage, DependabotProposal proposal)
		{
			foreach (var bump in triage.GapBumps)
			{
				if (!Uncovered.TryGetValue(bump.Dependency, out var sightings))
				{
					sightings = [];
					Uncovered[bump.Dependency] = sightings;
				}

				sightings.Add(new UncoveredDependencySighting(
					RepositoryFullName,
					proposal.Number,
					bump.FromVersion,
					bump.ToVersion,
					proposal.HtmlUrl));
			}
		}

		public DependabotTriageOutcome ToOutcome()
			=> new(
				Closed,
				Covered,
				Uncovered.Sum(entry => entry.Value.Count),
				Idle,
				Unrecognised,
				Adopted,
				Obsolete);
	}

	/// <summary>
	/// The open items as they stand after a triage pass: each judged item carrying its verdict, and the
	/// closed ones gone.
	/// </summary>
	/// <param name="issues">The repository's open items as they were before the pass.</param>
	/// <param name="triages">The verdicts reached.</param>
	/// <remarks>
	/// The closed ones are dropped here rather than waiting for the next refresh to notice, because the
	/// tree would otherwise go on showing pull requests this application has just closed — and the
	/// staleness clock on them would keep running.
	/// </remarks>
	public static IReadOnlyList<RepositoryIssue> Restamp(
		IReadOnlyList<RepositoryIssue> issues,
		IReadOnlyList<DependabotTriage> triages)
	{
		var byNumber = triages.ToDictionary(t => t.Issue.Number);
		var remaining = new List<RepositoryIssue>();

		foreach (var issue in issues)
		{
			if (!byNumber.TryGetValue(issue.Number, out var triage))
			{
				remaining.Add(issue);
				continue;
			}

			// Both of these close unconditionally, so neither is open any more.
			if (triage.Verdict is DependabotVerdict.AlreadySatisfied or DependabotVerdict.Obsolete)
			{
				continue;
			}

			Stamp(issue, triage);
			remaining.Add(issue);
		}

		return remaining;
	}

	/// <summary>
	/// Records what a triage pass <em>would</em> conclude about each open item, without acting on any
	/// of it.
	/// </summary>
	/// <param name="issues">The repository's open items.</param>
	/// <param name="triages">The verdicts reached.</param>
	/// <remarks>
	/// The read-only half of <see cref="Restamp"/>, and the reason the tree can answer "is anything
	/// going to fix this?" before somebody commits to the action. Every verdict was previously written
	/// only from inside <see cref="RunAsync(IGitHubIssueApi, IGitHubWriteApi, string, IReadOnlyList{DependabotTriage}, Action{string}, CancellationToken, IBumpAdopter?)"/>, which comments on and closes pull requests as it goes —
	/// so the only way to learn that a pull request was already covered was to run the thing that
	/// mutates GitHub, and until then every row read "Not triaged".
	/// <para>
	/// Unlike <see cref="Restamp"/>, this drops nothing. Restamp removes what the pass has just closed
	/// because those pull requests really have left the open list; here nothing has been closed, so a
	/// pull request Fix would close is still open, and hiding it would report an action that has not
	/// happened.
	/// </para>
	/// </remarks>
	public static void Preview(
		IReadOnlyList<RepositoryIssue> issues,
		IReadOnlyList<DependabotTriage> triages)
	{
		var byNumber = triages.ToDictionary(t => t.Issue.Number);

		foreach (var issue in issues)
		{
			if (byNumber.TryGetValue(issue.Number, out var triage))
			{
				Stamp(issue, triage);
			}
		}
	}

	/// <summary>
	/// Writes one verdict onto the item it was reached about.
	/// </summary>
	/// <remarks>
	/// Shared by <see cref="Restamp"/> and <see cref="Preview"/> so the two cannot come to disagree
	/// about what a stamped item looks like.
	/// </remarks>
	private static void Stamp(RepositoryIssue issue, DependabotTriage triage)
	{
		issue.TriageVerdict = triage.Verdict;
		issue.TriageReason = triage.Reason;
	}

	/// <summary>
	/// Explains, then closes. In that order, so a human who finds the pull request closed has
	/// something to read — and so a failure to close still leaves the explanation behind.
	/// </summary>
	/// <param name="pass">The pass this close belongs to.</param>
	/// <param name="triage">The verdict being acted on.</param>
	/// <param name="marker">
	/// The hidden marker identifying why this close happened: <see cref="ClosedMarker"/> for a pull
	/// request the repository had already outgrown, <see cref="AdoptedMarker"/> for one whose bumps
	/// were just written.
	/// </param>
	private async Task CloseAsync(TriagePass pass, DependabotTriage triage, string marker)
	{
		var key = $"{pass.Owner}/{pass.Name}#{triage.Issue.Number}";

		pass.OnOutput($"✂️ Closing #{triage.Issue.Number} ({triage.Issue.Title}): {triage.Reason}");

		if (_commented.Add(key))
		{
			await pass.WriteApi
				.CommentAsync(
					pass.Owner, pass.Name, triage.Issue.Number, CommentBody(triage, marker), pass.CancellationToken)
				.ConfigureAwait(false);
		}

		await pass.WriteApi
			.ClosePullRequestAsync(pass.Owner, pass.Name, triage.Issue.Number, pass.CancellationToken)
			.ConfigureAwait(false);
	}

	/// <summary>
	/// The closing comment. Says what happened and why, in terms a human reading the pull request can
	/// act on, and carries the marker so its provenance is obvious.
	/// </summary>
	private static string CommentBody(DependabotTriage triage, string marker)
		=> string.Join(
			"\n",
			marker,
			string.Empty,
			$"Closing automatically: {triage.Reason}",
			string.Empty,
			Provenance(marker));

	/// <summary>
	/// The paragraph explaining who closed this and on what grounds. One per marker: the grounds
	/// differ, and a reader deciding whether to reopen needs to know which claim is being made.
	/// </summary>
	private static string Provenance(string marker) => marker switch
	{
		_ when marker == AdoptedMarker =>
			"Raised by PanoramicData.NugetManagement's Dependabot triage, which has written these "
				+ "versions into the repository directly rather than merging this pull request. If this "
				+ "is wrong, reopen it — and the mistake is worth reporting.",

		_ when marker == ObsoleteMarker =>
			"Raised by PanoramicData.NugetManagement's Dependabot triage, which found no reference to "
				+ "this dependency in any project file, props or targets file, packages.config, tool "
				+ "manifest or workflow in the repository. If it is declared somewhere that list misses, "
				+ "reopen it — and please report it, because the missing place is a bug here.",

		_ =>
			"Raised by PanoramicData.NugetManagement's Dependabot triage. If this is wrong, reopen it — "
				+ "and the mistake is worth reporting, because triage only closes pull requests whose "
				+ "target version the repository already declares."
	};

	private static (string Owner, string Name) Split(string fullName)
	{
		var parts = fullName.Split('/', 2);

		return parts.Length == 2
			? (parts[0], parts[1])
			: throw new ArgumentException(
				$"'{fullName}' is not an owner/name repository.", nameof(fullName));
	}
}
