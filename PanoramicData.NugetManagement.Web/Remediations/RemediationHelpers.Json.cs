using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.FileSystemGlobbing;
using PanoramicData.NugetManagement.Models;

namespace PanoramicData.NugetManagement.Web.Remediations;

internal static partial class RemediationHelpers
{
	/// <summary>
	/// Removes a property from a JSON file, addressed by a dotted path such as <c>test.runner</c>.
	/// Does nothing when the property is already absent.
	/// </summary>
	public static void RemoveJsonProperty(
		string localPath,
		string relativePath,
		string propertyPath,
		RuleResult result,
		List<string> applied,
		Action<string>? onOutput)
	{
		var fullPath = ResolvePath(localPath, relativePath);
		if (!File.Exists(fullPath))
		{
			return;
		}

		var segments = propertyPath.Split('.', StringSplitOptions.RemoveEmptyEntries);
		if (segments.Length == 0)
		{
			return;
		}

		var removed = TryEditJson(fullPath, relativePath, result, onOutput, root =>
		{
			var target = FindObject(root, segments[..^1]);
			return target is not null && target.Remove(segments[^1]);
		});
		if (removed)
		{
			applied.Add(relativePath);
			Say(onOutput, $"✅ [{result.RuleId}] Removed {propertyPath} from {relativePath}");
		}
	}

	/// <summary>
	/// Reads a JSON object file, lets <paramref name="edit"/> change it, and writes it back indented
	/// when the edit reports a change. Parse failures are reported, not thrown.
	/// </summary>
	/// <returns>True if the file was changed and written.</returns>
	private static bool TryEditJson(string fullPath, string relativePath, RuleResult result, Action<string>? onOutput, Func<JsonObject, bool> edit)
	{
		try
		{
			if (!TryReadJsonObject(fullPath, relativePath, result, onOutput, out var root) || !edit(root))
			{
				return false;
			}

			File.WriteAllText(fullPath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
			return true;
		}
		catch (JsonException ex)
		{
			Say(onOutput, $"❌ [{result.RuleId}] Failed to parse {relativePath}: {ex.Message}");
			return false;
		}
	}

	private static bool TryReadJsonObject(string fullPath, string relativePath, RuleResult result, Action<string>? onOutput, out JsonObject root)
	{
		var json = File.ReadAllText(fullPath);
		var node = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
		if (node is JsonObject parsed)
		{
			root = parsed;
			return true;
		}

		root = [];
		Say(onOutput, $"⏭️ [{result.RuleId}] {relativePath} root is not a JSON object.");
		return false;
	}

	private static JsonObject? FindObject(JsonObject root, string[] segments)
	{
		var target = root;
		foreach (var segment in segments)
		{
			if (!target.TryGetPropertyValue(segment, out var child) || child is not JsonObject childObject)
			{
				return null;
			}

			target = childObject;
		}

		return target;
	}

	private static JsonObject GetOrCreateObject(JsonObject root, string[] segments)
	{
		var target = root;
		foreach (var segment in segments)
		{
			if (target.TryGetPropertyValue(segment, out var child) && child is JsonObject childObject)
			{
				target = childObject;
				continue;
			}

			var created = new JsonObject();
			target[segment] = created;
			target = created;
		}

		return target;
	}

	/// <summary>How <see cref="EnsureJsonProperty(string, string, string, string, RuleResult, List{string}, Action{string}?, JsonPropertyOptions)"/> creates a missing file and writes the value.</summary>
	internal sealed class JsonPropertyOptions
	{
		/// <summary>
		/// When supplied, the content to write if the file does not exist. Without it a missing file is
		/// left alone: a rule that only knows the property cannot invent the rest of the document.
		/// </summary>
		public string? CreateContent { get; init; }

		/// <summary>
		/// How to write the value: <c>string</c> (the default), <c>bool</c> or <c>number</c>. Writing
		/// <c>"true"</c> where a schema wants <c>true</c> is not a fix.
		/// </summary>
		public string ValueKind { get; init; } = "string";
	}
}
