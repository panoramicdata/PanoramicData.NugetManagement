using System.Collections;
using System.Globalization;
using System.Text;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The narrow members of <see cref="AiFixPrompt"/>.</summary>
public static partial class AiFixPrompt
{
	/// <summary>
	/// Drops everything a fact says about files other than this session's.
	/// </summary>
	/// <remarks>
	/// Recognised by shape rather than by key name: a list whose entries are dictionaries carrying a
	/// <c>path</c> is the form every rule that splits its fix across files already emits, and matching on
	/// it means a new such rule needs nothing here. A value of any other shape is left alone, and a
	/// target that matches nothing leaves the list whole rather than emptying it — an empty Facts block
	/// would tell the model there is nothing to do.
	/// </remarks>
	private static object? Narrow(object? value, string? targetPath)
	{
		if (string.IsNullOrWhiteSpace(targetPath)
			|| value is string
			|| value is not IEnumerable items)
		{
			return value;
		}

		var list = items.Cast<object?>().ToList();

		var matching = list
			.OfType<IDictionary>()
			.Where(entry => entry.Contains("path")
				&& string.Equals(
					entry["path"]?.ToString()?.Replace('\\', '/'),
					targetPath.Replace('\\', '/'),
					StringComparison.OrdinalIgnoreCase))
			.Cast<object?>()
			.ToList();

		return matching.Count == 0 ? value : matching;
	}

	private static string Render(object? value) => value switch
	{
		null => "(none)",
		string text => text,
		IEnumerable items => string.Join(", ", items.Cast<object?>().Select(Render)),
		_ => value.ToString() ?? "(none)"
	};
}
