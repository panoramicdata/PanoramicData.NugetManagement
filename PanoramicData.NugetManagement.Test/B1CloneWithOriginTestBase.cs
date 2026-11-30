using PanoramicData.NugetManagement.Web.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// A real clone with one commit whose origin is a bare repository nested inside it, removed again on
/// disposal. No network is involved.
/// </summary>
public abstract class B1CloneWithOriginTestBase : IDisposable
{
	private readonly string _owner;
	private readonly string _name;

	protected B1CloneWithOriginTestBase(string owner, string name)
	{
		_owner = owner;
		_name = name;
		Root = B1GitHarness.NewRoot();
		LocalRepo = B1GitHarness.CreateLocalRepoService(Root);
		B1GitHarness.CreateClone(Root, owner, name);
	}

	protected string Root { get; }

	protected LocalRepoService LocalRepo { get; }

	protected string Identity => $"{_owner}/{_name}";

	protected string Clone => Path.Combine(Root, _owner, _name);

	protected string Origin => Path.Combine(Clone, _owner, _name);

	protected static string Git(string workingDirectory, params string[] arguments)
		=> B1GitHarness.Git(workingDirectory, arguments);

	/// <inheritdoc />
	public void Dispose()
	{
		B1GitHarness.DeleteTreeQuietly(Root);
		GC.SuppressFinalize(this);
	}
}
