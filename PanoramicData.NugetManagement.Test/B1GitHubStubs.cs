using PanoramicData.NugetManagement.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// A GitHub issue read port answering with no issues and no comments. A test overrides the one call it
/// cares about.
/// </summary>
internal abstract class B1EmptyIssueApi : IGitHubIssueApi
{
	public virtual Task<IReadOnlyList<GitHubOpenItem>> GetOpenItemsAsync(
		string owner, string name, CancellationToken cancellationToken)
	{
		FakeArguments.Accept(owner, name, cancellationToken);
		return Task.FromResult<IReadOnlyList<GitHubOpenItem>>([]);
	}

	public Task<IReadOnlyList<GitHubIssueComment>> GetRepositoryCommentsPageAsync(
		string owner, string name, int pageNumber, CancellationToken cancellationToken)
	{
		FakeArguments.Accept(owner, name, pageNumber, cancellationToken);
		return Task.FromResult<IReadOnlyList<GitHubIssueComment>>([]);
	}

	public Task<IReadOnlyList<GitHubIssueComment>> GetCommentsForItemAsync(
		string owner, string name, int issueNumber, CancellationToken cancellationToken)
	{
		FakeArguments.Accept(owner, name, issueNumber, cancellationToken);
		return Task.FromResult<IReadOnlyList<GitHubIssueComment>>([]);
	}

	public Task<GitHubIssueThread> GetThreadAsync(
		string owner, string name, int issueNumber, CancellationToken cancellationToken)
	{
		FakeArguments.Accept(owner, name, issueNumber, cancellationToken);
		throw new NotSupportedException("This double never reads an issue thread.");
	}
}

/// <summary>
/// A GitHub write port that does nothing for the issue and comment calls and refuses the pull request
/// calls. A test overrides the calls it records.
/// </summary>
internal abstract class B1IssueWriteApi : IGitHubWriteApi
{
	public virtual Task<int> CreateIssueAsync(
		string owner, string name, string title, string body,
		IReadOnlyList<string> labels, CancellationToken cancellationToken)
	{
		FakeArguments.Accept(owner, name, title, body, labels, cancellationToken);
		return Task.FromResult(1);
	}

	public virtual Task UpdateIssueBodyAsync(
		string owner, string name, int number, string body, CancellationToken cancellationToken)
	{
		FakeArguments.Accept(owner, name, number, body, cancellationToken);
		return Task.CompletedTask;
	}

	public virtual Task CommentAsync(
		string owner, string name, int number, string body, CancellationToken cancellationToken)
	{
		FakeArguments.Accept(owner, name, number, body, cancellationToken);
		return Task.CompletedTask;
	}

	public virtual Task CloseIssueAsync(
		string owner, string name, int number, CancellationToken cancellationToken)
	{
		FakeArguments.Accept(owner, name, number, cancellationToken);
		return Task.CompletedTask;
	}

	public virtual Task ClosePullRequestAsync(
		string owner, string name, int number, CancellationToken cancellationToken)
	{
		FakeArguments.Accept(owner, name, number, cancellationToken);
		return Task.CompletedTask;
	}

	public Task<int> CreatePullRequestAsync(
		string owner, string name, string head, string baseBranch, string title, string body, CancellationToken cancellationToken)
	{
		FakeArguments.Accept(owner, name, head, baseBranch, title, body, cancellationToken);
		throw new NotSupportedException();
	}

	public Task<IReadOnlyList<CheckRunState>> GetCheckRunsAsync(
		string owner, string name, string sha, CancellationToken cancellationToken)
	{
		FakeArguments.Accept(owner, name, sha, cancellationToken);
		throw new NotSupportedException();
	}

	public Task<AutoMergeResult> EnableAutoMergeAsync(
		string owner, string name, int number, string expectedHeadSha, CancellationToken cancellationToken)
	{
		FakeArguments.Accept(owner, name, number, expectedHeadSha, cancellationToken);
		throw new NotSupportedException();
	}

	public Task MergePullRequestAsync(
		string owner, string name, int number, string expectedHeadSha, CancellationToken cancellationToken)
	{
		FakeArguments.Accept(owner, name, number, expectedHeadSha, cancellationToken);
		throw new NotSupportedException();
	}
}

/// <summary>
/// A read port answering with a fixed set of open issues, so a test can state "this gap has
/// already been raised" without writing anything first.
/// </summary>
internal sealed class B3FakeReadApi(params GitHubOpenItem[] openItems) : B1EmptyIssueApi
{
	public override Task<IReadOnlyList<GitHubOpenItem>> GetOpenItemsAsync(
		string owner, string name, CancellationToken cancellationToken)
	{
		FakeArguments.Accept(owner, name, cancellationToken);
		return Task.FromResult<IReadOnlyList<GitHubOpenItem>>(openItems);
	}
}

/// <summary>A write port that records every create, body update and close instead of making it.</summary>
internal sealed class B3RecordingWriteApi : B1IssueWriteApi
{
	public List<(string Repository, string Title, string Body)> Created { get; } = [];

	public List<(int Number, string Body)> BodyUpdates { get; } = [];

	public List<int> ClosedIssues { get; } = [];

	public override Task<int> CreateIssueAsync(
		string owner, string name, string title, string body,
		IReadOnlyList<string> labels, CancellationToken cancellationToken)
	{
		FakeArguments.Accept(labels, cancellationToken);
		lock (Created)
		{
			Created.Add(($"{owner}/{name}", title, body));
			return Task.FromResult(100 + Created.Count);
		}
	}

	public override Task UpdateIssueBodyAsync(
		string owner, string name, int number, string body, CancellationToken cancellationToken)
	{
		FakeArguments.Accept(owner, name, cancellationToken);
		lock (BodyUpdates)
		{
			BodyUpdates.Add((number, body));
		}

		return Task.CompletedTask;
	}

	public override Task CloseIssueAsync(
		string owner, string name, int number, CancellationToken cancellationToken)
	{
		FakeArguments.Accept(owner, name, cancellationToken);
		ClosedIssues.Add(number);
		return Task.CompletedTask;
	}
}
