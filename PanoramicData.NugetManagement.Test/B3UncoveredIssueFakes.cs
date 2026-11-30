using PanoramicData.NugetManagement.Services;
using PanoramicData.NugetManagement.Web.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// A read port answering with a fixed set of open issues, so a test can state "this gap has
/// already been raised" without writing anything first.
/// </summary>
internal sealed class B3FakeReadApi(params GitHubOpenItem[] openItems) : IGitHubIssueApi
{
	public Task<IReadOnlyList<GitHubOpenItem>> GetOpenItemsAsync(
		string owner, string name, CancellationToken cancellationToken)
	{
		FakeArguments.Accept(owner, name, cancellationToken);
		return Task.FromResult<IReadOnlyList<GitHubOpenItem>>(openItems);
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
		throw new NotSupportedException("This double raises issues; it never reads one.");
	}
}

/// <summary>A write port that records every call instead of making it.</summary>
internal sealed class B3RecordingWriteApi : IGitHubWriteApi
{
	public List<(string Repository, string Title, string Body)> Created { get; } = [];

	public List<(int Number, string Body)> BodyUpdates { get; } = [];

	public List<int> ClosedIssues { get; } = [];

	public Task<int> CreateIssueAsync(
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

	public Task UpdateIssueBodyAsync(
		string owner, string name, int number, string body, CancellationToken cancellationToken)
	{
		FakeArguments.Accept(owner, name, cancellationToken);
		lock (BodyUpdates)
		{
			BodyUpdates.Add((number, body));
		}

		return Task.CompletedTask;
	}

	public Task CommentAsync(
		string owner, string name, int number, string body, CancellationToken cancellationToken)
	{
		FakeArguments.Accept(owner, name, number, body, cancellationToken);
		return Task.CompletedTask;
	}

	public Task ClosePullRequestAsync(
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

	public Task CloseIssueAsync(
		string owner, string name, int number, CancellationToken cancellationToken)
	{
		FakeArguments.Accept(owner, name, cancellationToken);
		ClosedIssues.Add(number);
		return Task.CompletedTask;
	}
}
