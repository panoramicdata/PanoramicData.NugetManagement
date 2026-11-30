using System.Collections;
using System.Globalization;
using System.Text;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The appenddata members of <see cref="AiFixPrompt"/>.</summary>
public static partial class AiFixPrompt
{
	/// <summary>
	/// The advisory's structured data, flattened to lines of "key: value".
	/// </summary>
	/// <remarks>
	/// Rendered rather than serialised as JSON: a small model reads a flat list more reliably than nested
	/// braces, and these values are already the concrete facts — paths, versions, expected content — that
	/// the fix turns on. Collections are expanded, because <c>System.String[]</c> tells the model nothing.
	/// </remarks>
	private static void AppendData(StringBuilder builder, RuleAdvisory? advisory, string? targetPath)
	{
		if (advisory is null || advisory.Data.Count == 0)
		{
			return;
		}

		builder.AppendLine("Facts:");

		foreach (var (key, value) in advisory.Data)
		{
			AppendFact(builder, string.Empty, key, Narrow(value, targetPath));
		}
	}

	/// <summary>
	/// One advisory fact, and anything nested inside it, rendered as lines of "key: value".
	/// </summary>
	/// <param name="key">The fact's name.</param>
	/// <param name="value">Its value, of any shape.</param>
	/// <param name="indent">Leading whitespace for the fact's own line; nesting adds two spaces a level.</param>
	/// <param name="markdown">
	/// True to render as a markdown nested list, for the frontier-model prompt the dashboard builds;
	/// false for the plain indented form the small-model prompt uses.
	/// </param>
	/// <remarks>
	/// Shared with the dashboard's remediation prompt, which used to join a fact's items with
	/// <c>string.Join</c> and so rendered CQ-06's list of file dictionaries as a row of
	/// <c>System.Collections.Generic.Dictionary`2[...]</c> — every per-file grade the rule had gathered,
	/// thrown away at the last step.
	/// </remarks>
	public static string RenderFact(string key, object? value, string indent, bool markdown)
	{
		var builder = new StringBuilder();

		AppendFact(builder, indent, key, value, markdown);

		return builder.ToString();
	}

	/// <summary>
	/// Writes one fact, and anything nested inside it, as indented lines of "key: value".
	/// </summary>
	/// <remarks>
	/// Nesting arrives whether or not it is wanted: CQ-06's <c>files</c> is a list of dictionaries, each
	/// holding a list of dictionaries of its own. Flattening the lot with <c>ToString</c> produced
	/// <c>[path, Publish.ps1]</c> and worse, which is how the model came to be guessing at issues it had
	/// in fact been sent. Indentation is enough structure for a small model and costs a line each.
	/// </remarks>
	private static void AppendFact(
		StringBuilder builder,
		string indent,
		string key,
		object? value,
		bool markdown = false)
	{
		var lead = markdown ? $"{indent}- `{key}`" : $"{indent}{key}";

		switch (value)
		{
			case IDictionary dictionary:
				AppendDictionaryFact(builder, indent + "  ", lead, dictionary, markdown);
				return;

			case string or null:
				builder.AppendLine($"{lead}: {Render(value)}");
				return;

			case IEnumerable items:
				AppendListFact(builder, indent + "  ", lead, items.Cast<object?>().ToList(), markdown);
				return;

			default:
				builder.AppendLine($"{lead}: {Render(value)}");
				return;
		}
	}

	private static void AppendDictionaryFact(
		StringBuilder builder,
		string childIndent,
		string lead,
		IDictionary dictionary,
		bool markdown)
	{
		builder.AppendLine($"{lead}:");

		foreach (DictionaryEntry entry in dictionary)
		{
			AppendFact(
				builder,
				childIndent,
				entry.Key?.ToString() ?? "(none)",
				entry.Value,
				markdown);
		}
	}

	private static void AppendListFact(
		StringBuilder builder,
		string childIndent,
		string lead,
		List<object?> list,
		bool markdown)
	{
		if (list.Count == 0)
		{
			builder.AppendLine($"{lead}: (none)");
			return;
		}

		// A list of scalars reads better on one line than as a stack of numbered bullets, and
		// most advisory data — missing files, package names — is exactly that.
		if (list.All(item => item is null or string or ValueType))
		{
			builder.AppendLine($"{lead}: {string.Join(", ", list.Select(Render))}");
			return;
		}

		builder.AppendLine($"{lead}:");

		var index = 1;

		foreach (var item in list)
		{
			AppendFact(
				builder,
				childIndent,
				index++.ToString(CultureInfo.InvariantCulture),
				item,
				markdown);
		}
	}
}
