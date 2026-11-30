using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PanoramicData.NugetManagement.Web.Services.Governance;

/// <summary>The query members of <see cref="GovernanceLedger"/>.</summary>
public partial class GovernanceLedger
{
	/// <summary>
	/// Entries, newest first.
	/// </summary>
	/// <param name="kind">Only this kind, or null for all.</param>
	/// <param name="repository">Only this repository, or null for all.</param>
	/// <param name="take">At most this many.</param>
	/// <param name="beforeSeq">Only entries older than this one, for paging.</param>
	public IReadOnlyList<LedgerEntry> Query(string? kind, string? repository, int take, long? beforeSeq)
	{
		lock (_gate)
		{
			return [.. ReadLines()
				.Select(Parse)
				.Where(entry => kind is null || string.Equals(entry.Kind, kind, StringComparison.OrdinalIgnoreCase))
				.Where(entry => repository is null || string.Equals(entry.Repository, repository, StringComparison.OrdinalIgnoreCase))
				.Where(entry => beforeSeq is null || entry.Seq < beforeSeq)
				.Reverse()
				.Take(Math.Clamp(take, 1, 1000))];
		}
	}

	/// <summary>
	/// Walks the whole chain and reports where it first fails.
	/// </summary>
	public LedgerVerification Verify()
	{
		lock (_gate)
		{
			var walk = new ChainWalk();

			foreach (var line in ReadLines())
			{
				if (walk.Check(line) is { } failure)
				{
					return failure;
				}
			}

			return new LedgerVerification(true, walk.Count, null, null, walk.PreviousHash, walk.StartsAfterRetention);
		}
	}

	/// <summary>
	/// Removes months older than the retention period, whole files only, and records that it did.
	/// </summary>
	/// <param name="months">How many months to keep, counting the current one.</param>
	/// <returns>The names of the files removed.</returns>
	public IReadOnlyList<string> ApplyRetention(int months)
	{
		if (months < 1)
		{
			return [];
		}

		var cutoff = _clock.GetUtcNow().UtcDateTime.AddMonths(-(months - 1));
		var oldest = $"ledger-{cutoff.ToString("yyyy-MM", CultureInfo.InvariantCulture)}.jsonl";

		var removed = new List<string>();
		string? lastHash = null;

		lock (_gate)
		{
			foreach (var file in System.IO.Directory.EnumerateFiles(_directory, "ledger-*.jsonl").Order(StringComparer.Ordinal))
			{
				var name = Path.GetFileName(file);

				if (string.CompareOrdinal(name, oldest) >= 0)
				{
					continue;
				}

				lastHash = File.ReadLines(file).LastOrDefault() is { } last ? Parse(last).Hash : lastHash;
				File.Delete(file);
				removed.Add(name);
			}
		}

		if (removed.Count > 0)
		{
			Append("autopilot", "retention_applied", null, null, new { months, removed, lastHashRemoved = lastHash });
		}

		return removed;
	}

	private static LedgerEntry Parse(string line)
	{
		using var document = JsonDocument.Parse(line);
		var root = document.RootElement;

		string? Optional(string name) => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

		return new LedgerEntry(
			root.GetProperty("seq").GetInt64(),
			DateTimeOffset.Parse(root.GetProperty("atUtc").GetString()!, CultureInfo.InvariantCulture),
			root.GetProperty("actor").GetString()!,
			root.GetProperty("kind").GetString()!,
			Optional("repository"),
			Optional("ruleId"),
			Optional("policyHash"),
			root.GetProperty("data").Clone(),
			root.GetProperty("prevHash").GetString()!,
			root.GetProperty("hash").GetString()!);
	}
}
