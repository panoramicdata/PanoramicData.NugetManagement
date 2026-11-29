using System.Text.Json;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>
/// Reads the version Nerdbank.GitVersioning reports for a working tree out of its JSON output.
/// </summary>
/// <remarks>
/// Separate from the process launch so the part with a decision in it can be tested without one.
/// Every answer it cannot be sure of is null: an informational finding built on a wrong number is
/// worse than one that stays quiet.
/// </remarks>
public static class NbgvVersionReader
{
	/// <summary>
	/// Names the nbgv executable to launch: where the global dotnet tool installs it when it is
	/// there, and the bare command otherwise.
	/// </summary>
	/// <param name="userProfilePath">The user's home directory, or null when there is none.</param>
	/// <param name="fileExists">Tests whether a path exists.</param>
	/// <remarks>
	/// nbgv is a global dotnet tool, and its install directory is not reliably on the PATH of the
	/// process that runs it — on the machine this was written for it resolved from one shell and not
	/// from another. Naming the install location first makes it work regardless; falling back to the
	/// bare command keeps a machine that installed it some other way working. Neither found, the
	/// launch fails and the caller reads that as no version known.
	/// </remarks>
	public static string ResolveExecutable(string? userProfilePath, Func<string, bool> fileExists)
	{
		if (string.IsNullOrWhiteSpace(userProfilePath))
		{
			return "nbgv";
		}

		// The extension is platform-dependent: a global dotnet tool is "nbgv.exe" on Windows and
		// "nbgv" everywhere else. Hardcoding the Windows name meant this never found the installed
		// tool on Linux and always fell back to the PATH — which is the exact failure this method
		// exists to avoid, silently, on the platform CI runs on.
		var executableName = OperatingSystem.IsWindows() ? "nbgv.exe" : "nbgv";
		var installed = Path.Combine(userProfilePath, ".dotnet", "tools", executableName);
		return fileExists(installed) ? installed : "nbgv";
	}

	/// <summary>
	/// Reads the version the next release from this working tree would carry, or null when the output
	/// does not establish one.
	/// </summary>
	/// <param name="json">The stdout of `nbgv get-version -f json`.</param>
	public static string? ReadVersion(string? json)
	{
		if (ParseObject(json) is not { } root || !HasVersionFile(root))
		{
			return null;
		}

		// NuGetPackageVersion is the one a release would actually publish. The three version fields
		// agree on a plain release build and diverge on a prerelease, where this is the one that
		// carries the prerelease tag — and so the one worth comparing with a tag.
		return root.TryGetProperty("NuGetPackageVersion", out var version)
			&& version.ValueKind is JsonValueKind.String
			&& !string.IsNullOrWhiteSpace(version.GetString())
				? version.GetString()
				: null;
	}

	/// <summary>
	/// The root object of nbgv's output, or null when it is not a JSON object.
	/// </summary>
	private static JsonElement? ParseObject(string? json)
	{
		if (string.IsNullOrWhiteSpace(json))
		{
			return null;
		}

		JsonElement root;
		try
		{
			using var document = JsonDocument.Parse(json);
			root = document.RootElement.Clone();
		}
		catch (JsonException)
		{
			// What an nbgv that failed leaves on stdout — a sentence, not a document.
			return null;
		}

		return root.ValueKind is JsonValueKind.Object ? root : null;
	}

	/// <summary>
	/// nbgv answers for a repository with no version.json too, with a version nothing asked for.
	/// Compared against a tag, that number is an invention.
	/// </summary>
	private static bool HasVersionFile(JsonElement root)
		=> root.TryGetProperty("VersionFileFound", out var found)
			&& found.ValueKind is JsonValueKind.True;
}
