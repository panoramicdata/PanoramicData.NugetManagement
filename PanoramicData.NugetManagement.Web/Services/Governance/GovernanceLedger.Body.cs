using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PanoramicData.NugetManagement.Web.Services.Governance;

/// <summary>The body members of <see cref="GovernanceLedger"/>.</summary>
public partial class GovernanceLedger
{
	/// <summary>
	/// The entry as text, without its hash: the form the hash is taken over and the line is written in.
	/// </summary>
	private static string Body(LedgerEntry entry)
	{
		var (seq, at, actor, kind, repository, ruleId, policyHash, data, prevHash, _) = entry;

		using var stream = new MemoryStream();

		using (var writer = new Utf8JsonWriter(stream))
		{
			writer.WriteStartObject();
			writer.WriteNumber("seq", seq);
			writer.WriteString("atUtc", at.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
			writer.WriteString("actor", actor);
			writer.WriteString("kind", kind);

			if (repository is not null)
			{
				writer.WriteString("repository", repository);
			}

			if (ruleId is not null)
			{
				writer.WriteString("ruleId", ruleId);
			}

			if (policyHash is not null)
			{
				writer.WriteString("policyHash", policyHash);
			}

			writer.WritePropertyName("data");
			data.WriteTo(writer);
			writer.WriteString("prevHash", prevHash);
			writer.WriteEndObject();
		}

		return Encoding.UTF8.GetString(stream.ToArray());
	}

	private static string Sha256(string text)
		=> Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

	[GeneratedRegex(@",""hash"":""(?<hash>[0-9a-f]{64})""\}$")]
	private static partial Regex HashSuffix();

	private IEnumerable<string> ReadLines()
		=> System.IO.Directory.EnumerateFiles(_directory, "ledger-*.jsonl")
			.Order(StringComparer.Ordinal)
			.SelectMany(File.ReadLines)
			.Where(line => line.Length > 0);
}
