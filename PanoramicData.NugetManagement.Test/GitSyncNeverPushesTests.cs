using PanoramicData.NugetManagement.Web.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// Git Sync brings a clone up to date with origin and never pushes: with branch protection on, main
/// only changes through a pull request.
/// </summary>
/// <remarks>Real git, no network: the origin is a bare repository nested in the clone.</remarks>
public sealed class GitSyncNeverPushesTests() : B1CloneWithOriginTestBase(Owner, Name)
{
	private const string Owner = "panoramicdata";
	private const string Name = "sync-test";


	[Fact]
	public async Task WithLocalCommitsAhead_PushesNothingAndSaysCommitAndPushWillDeliverThem()
	{
		var originBefore = Git(Origin, "rev-parse", "main");
		CommitLocalFile();
		var lines = new List<string>();

		var (success, _) = await SyncAsync(lines.Add);

		success.Should().BeTrue("the sync itself worked");
		Git(Origin, "rev-parse", "main").Should().Be(originBefore, "Git Sync must never push main");
		lines.Should().Contain(line => line.Contains("1 local commit", StringComparison.Ordinal)
			&& line.Contains("pull request", StringComparison.Ordinal));
	}

	[Fact]
	public async Task WhenOriginHasMovedOn_FastForwardsTheClone()
	{
		PushTheirs();

		var (success, output) = await SyncAsync(null);

		success.Should().BeTrue(output);
		Git(Clone, "rev-parse", "main").Should().Be(Git(Origin, "rev-parse", "main"));
	}

	[Fact]
	public async Task WhenMainHasDiverged_SavesTheLocalCommitsOnARecoveredBranchAndLevelsMain()
	{
		var stranded = CommitLocalFile();
		var theirs = PushTheirs();
		var lines = new List<string>();

		var (success, output) = await SyncAsync(lines.Add);

		success.Should().BeTrue(output);
		Git(Origin, "rev-parse", "main").Should().Be(theirs, "Git Sync must never push main");
		var recovered = RecoveredBranchesOnOrigin();
		recovered.Should().ContainSingle("the stranded commit is saved on origin before main moves");
		Git(Origin, "rev-parse", recovered[0]).Should().Be(stranded);
		Git(Clone, "rev-parse", "main").Should().Be(theirs, "local main is level with origin's again");
		Git(Clone, "branch", "--show-current").Should().Be("main");
		lines.Should().Contain(line => line.Contains(recovered[0], StringComparison.Ordinal));
		output.Should().Contain(recovered[0], "the Sync result names where the commits went");
	}

	[Fact]
	public async Task WhenMainHasDivergedAndAnUncommittedEditWouldBeLost_SavesTheCommitsButLeavesMainAlone()
	{
		var stranded = CommitLocalFile();
		PushTheirs();
		File.WriteAllText(Path.Combine(Clone, "local.txt"), "uncommitted edit\n");
		var lines = new List<string>();

		var (success, _) = await SyncAsync(lines.Add);

		success.Should().BeFalse("main could not be levelled without losing the edit");
		RecoveredBranchesOnOrigin().Should().ContainSingle("the commits are safe on origin whatever happens to main");
		Git(Clone, "rev-parse", "main").Should().Be(stranded, "reset --keep refuses rather than lose the edit");
		File.ReadAllText(Path.Combine(Clone, "local.txt")).Should().Be("uncommitted edit\n");
		lines.Should().Contain(line => line.Contains("uncommitted", StringComparison.OrdinalIgnoreCase));
	}

	[Fact]
	public async Task WhenTheLocalCommitsAreAlreadyOnAnOriginBranch_LevelsMainWithoutAnotherBranch()
	{
		var stranded = CommitLocalFile();
		PushMainToDeliveredBranch();
		var theirs = PushTheirs();

		var (success, output) = await SyncAsync(null);

		success.Should().BeTrue(output);
		RecoveredBranchesOnOrigin().Should().BeEmpty("the commits are already on origin");
		Git(Origin, "rev-parse", "gov/20261128-120000-abc123").Should().Be(stranded);
		Git(Clone, "rev-parse", "main").Should().Be(theirs);
	}

	[Fact]
	public async Task WhenOnlyAheadWithCommitsAlreadyOnAnOriginBranch_LevelsMain()
	{
		CommitLocalFile();
		PushMainToDeliveredBranch();
		var originMain = Git(Origin, "rev-parse", "main");

		var (success, output) = await SyncAsync(null);

		success.Should().BeTrue(output);
		Git(Clone, "rev-parse", "main").Should().Be(originMain, "a commit already delivered must not be carried into a second pull request");
		RecoveredBranchesOnOrigin().Should().BeEmpty();
	}

	private string CommitLocalFile() => CommitLocally("local.txt", "local\n");

	private void PushMainToDeliveredBranch()
		=> Git(Clone, "push", "-q", "origin", "main:refs/heads/gov/20261128-120000-abc123");

	private Task<(bool Success, string Output)> SyncAsync(Action<string>? onOutput)
		=> LocalRepo.GitSyncAsync(Identity, onOutput, TestContext.Current.CancellationToken);

	private string CommitLocally(string file, string content)
	{
		File.WriteAllText(Path.Combine(Clone, file), content);
		Git(Clone, "add", "-A");
		Git(Clone, "commit", "-q", "-m", "local work");
		return Git(Clone, "rev-parse", "HEAD");
	}

	private string PushTheirs()
	{
		var other = Path.Combine(Root, "other");
		Git(Root, "clone", "-q", Origin, other);
		Git(other, "config", "user.name", "Test");
		Git(other, "config", "user.email", "test@example.com");
		File.WriteAllText(Path.Combine(other, "theirs.txt"), "theirs\n");
		Git(other, "add", "-A");
		Git(other, "commit", "-q", "-m", "their work");
		Git(other, "push", "-q", "origin", "main");
		return Git(other, "rev-parse", "HEAD");
	}

	private List<string> RecoveredBranchesOnOrigin()
		=> [.. Git(Origin, "branch", "--list", "gov/recovered-*", "--format=%(refname:short)")
			.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
}
