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
		File.WriteAllText(Path.Combine(Clone, "local.txt"), "local\n");
		Git(Clone, "add", "-A");
		Git(Clone, "commit", "-q", "-m", "local work");
		var lines = new List<string>();

		var (success, _) = await LocalRepo.GitSyncAsync(Identity, lines.Add, TestContext.Current.CancellationToken);

		success.Should().BeTrue("the sync itself worked");
		Git(Origin, "rev-parse", "main").Should().Be(originBefore, "Git Sync must never push main");
		lines.Should().Contain(line => line.Contains("1 local commit", StringComparison.Ordinal)
			&& line.Contains("pull request", StringComparison.Ordinal));
	}

	[Fact]
	public async Task WhenOriginHasMovedOn_FastForwardsTheClone()
	{
		var other = Path.Combine(Root, "other");
		Git(Root, "clone", "-q", Origin, other);
		Git(other, "config", "user.name", "Test");
		Git(other, "config", "user.email", "test@example.com");
		File.WriteAllText(Path.Combine(other, "theirs.txt"), "theirs\n");
		Git(other, "add", "-A");
		Git(other, "commit", "-q", "-m", "their work");
		Git(other, "push", "-q", "origin", "main");

		var (success, output) = await LocalRepo.GitSyncAsync(Identity, null, TestContext.Current.CancellationToken);

		success.Should().BeTrue(output);
		Git(Clone, "rev-parse", "main").Should().Be(Git(Origin, "rev-parse", "main"));
	}
}
