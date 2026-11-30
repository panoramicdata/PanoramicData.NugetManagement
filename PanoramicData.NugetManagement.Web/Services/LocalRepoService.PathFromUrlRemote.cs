using System.Text.RegularExpressions;
using PanoramicData.NugetManagement.Web.Models;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The pathfromurlremote members of <see cref="LocalRepoService"/>.</summary>
public partial class LocalRepoService
{
	private static string? PathFromUrlRemote(string value)
	{
		// https://github.com/owner/name.git, and the ssh:// form of the same.
		var authorityStart = value.IndexOf("://", StringComparison.Ordinal) + 3;
		var pathStart = value.IndexOf('/', authorityStart);
		if (pathStart < 0)
		{
			return null;
		}

		// Ignore any user@ prefix, and any :port suffix, before comparing the host.
		var host = HostOf(value[authorityStart..pathStart]);
		var port = host.IndexOf(':');
		if (port >= 0)
		{
			host = host[..port];
		}

		return IsGitHubHost(host) ? value[pathStart..] : null;
	}

	private static string? PathFromScpRemote(string value, int colon)
		// git@github.com:owner/name.git — everything before the first colon is user@host.
		=> IsGitHubHost(HostOf(value[..colon])) ? value[(colon + 1)..] : null;

	private static string HostOf(string authority)
	{
		var at = authority.LastIndexOf('@');
		return at >= 0 ? authority[(at + 1)..] : authority;
	}

	private static bool IsGitHubHost(string host)
		=> string.Equals(host, "github.com", StringComparison.OrdinalIgnoreCase);

	/// <summary>
	/// Gets the local path for a repository, given its <c>owner/name</c> identity.
	/// </summary>
	/// <remarks>
	/// Paths are qualified by owner, so two organisations owning a same-named repository resolve to
	/// different directories instead of colliding in one. A bare name (no owner) is still accepted and
	/// resolves directly under the root, so a hand-configured or legacy layout keeps working.
	/// </remarks>
	public string GetLocalPath(string repoIdentity)
	{
		var (owner, name) = SplitIdentity(repoIdentity);
		return owner is null
			? Path.Combine(GetReposRoot(), name)
			: Path.Combine(GetReposRoot(), owner, name);
	}

	/// <summary>
	/// Splits an <c>owner/name</c> identity into its parts, tolerating a bare name.
	/// </summary>
	private static (string? Owner, string Name) SplitIdentity(string repoIdentity)
	{
		var segments = repoIdentity.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		return segments.Length >= 2
			? (segments[^2], segments[^1])
			: (null, segments.Length == 1 ? segments[0] : repoIdentity);
	}
}
