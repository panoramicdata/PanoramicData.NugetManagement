using System.Collections;
using System.Globalization;
using System.Text;
using PanoramicData.NugetManagement.Models;
using PanoramicData.NugetManagement.Rules;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>
/// Builds what the model is told.
/// </summary>
/// <remarks>
/// Three layers, kept apart on purpose: fixed instructions that never vary, a per-rule playbook where
/// one exists, and this repository's own data. Only the middle layer needs writing per rule, and only
/// the last changes per repository.
/// </remarks>
public static partial class AiFixPrompt
{
	/// <summary>
	/// The fixed instructions, sent on every turn.
	/// </summary>
	/// <remarks>
	/// Written for a small model and not for a reader: short imperative sentences, no hedging, no
	/// courtesy, no explanation of why. Every clause here was earned by a failure mode — rewriting whole
	/// files, reformatting unrelated code, wandering into files it was not pointed at, narrating instead
	/// of acting, and declaring success without changing anything.
	/// <para>
	/// It is deliberately short. It is spent on every turn of every attempt, and a small model's
	/// attention is the scarce resource — a long preamble crowds out the task.
	/// </para>
	/// </remarks>
	public static string SystemPrompt { get; } = """
		You are fixing one specific problem in one code repository. You work only through the tools.

		Rules:
		1. Make the smallest change that achieves the goal. Change nothing else.
		2. Read a file before you change it.
		3. To change an existing file, use replace_in_file with a short exact piece of the file. Use write_file only to create a new file.
		4. Touch only the files you were told about. If the build or tests fail because of a file you were not told about, leave it alone.
		5. Do not reformat, re-indent, reorder or tidy anything.
		6. Do not explain your reasoning. Call a tool instead.
		7. Everything you need is in the task. You cannot see any other repository, so do not look for one.
		8. Read only the file you were told to change and the files it directly uses. Make your first change within six tool calls; do not tour the repository.
		9. Never guess a type, a return type or a method name. Read where it is declared and copy it exactly.
		10. When the goal is achieved, call finish. Do not call finish before you have changed something.

		If a tool returns an error, read it and correct your next call.
		""";

	/// <summary>
	/// Identifies this prompt and its task format in the session logs.
	/// </summary>
	/// <remarks>
	/// Bumped whenever <see cref="SystemPrompt"/>, <see cref="BuildTask(RuleResult, string, IRuleAiPlaybook?, string?)"/>, a playbook or the tool set
	/// changes meaning, so a change in how sessions go can be traced to the change that caused it rather
	/// than guessed at. A log that cannot say which prompt produced it cannot be compared with another.
	/// </remarks>
	public static string Version { get; } = "3";

	/// <summary>
	/// The task message for one rule in one repository.
	/// </summary>
	/// <param name="result">The failing rule result.</param>
	/// <param name="repositoryFullName">The repository, as "owner/name".</param>
	/// <param name="playbook">Its playbook, or null to fall back to the advisory.</param>
	public static string BuildTask(
		RuleResult result,
		string repositoryFullName,
		IRuleAiPlaybook? playbook)
		=> BuildTask(result, repositoryFullName, playbook, null);

	/// <summary>
	/// The task message for one rule in one repository.
	/// </summary>
	/// <param name="result">The failing rule result.</param>
	/// <param name="repositoryFullName">The repository, as "owner/name".</param>
	/// <param name="playbook">Its playbook, or null to fall back to the advisory.</param>
	/// <param name="targetPath">
	/// The one file this session is for, when the failure was split across several; null when it is not
	/// for one file. Everything the advisory says about the other files is dropped rather than merely
	/// de-emphasised: a small model told about three files will try to fix three files.
	/// </param>
	public static string BuildTask(
		RuleResult result,
		string repositoryFullName,
		IRuleAiPlaybook? playbook,
		string? targetPath)
	{
		var builder = new StringBuilder();

		// The target's own description, where the rule wrote one. Everything below then describes this
		// file and no other — the rule's repository-wide message and advisory are set aside entirely,
		// because a session told to change one file must not be handed a page about three.
		var target = FindTarget(result.Advisory, targetPath);

		builder.AppendLine($"Repository: {repositoryFullName}");
		builder.AppendLine($"Rule: {result.RuleId} — {result.RuleName}");
		builder.AppendLine();

		if (!string.IsNullOrWhiteSpace(targetPath))
		{
			builder.AppendLine($"Change this one file and no other: {targetPath}");
			builder.AppendLine();
		}

		// The most specific statement of what is wrong that exists, and the same text fed back on a
		// retry, so the model sees one consistent description.
		builder.AppendLine("What the rule reports:");
		builder.AppendLine(target?.Summary ?? result.Message);
		builder.AppendLine();

		if (target is not null)
		{
			AppendTarget(builder, target, playbook);
		}
		else if (playbook is not null)
		{
			AppendPlaybook(builder, playbook);
		}
		else
		{
			AppendAdvisoryFallback(builder, result.Advisory);
		}

		AppendData(builder, result.Advisory, targetPath);

		// The testing rules are the ones whose fix is a test project, and a project the model builds
		// without being told how this estate builds one fails the very rules it was asked to satisfy.
		// Kept off every other rule: a model fixing a SECURITY.md that is told about testing starts
		// writing tests.
		if (result.RuleId.StartsWith("TST-", StringComparison.OrdinalIgnoreCase))
		{
			builder.AppendLine();
			builder.AppendLine(AiChange.AiTestGuide.Text);
		}

		return builder.ToString();
	}

	private static void AppendTarget(StringBuilder builder, AdvisoryTarget target, IRuleAiPlaybook? playbook)
	{
		builder.AppendLine("Goal:");
		builder.AppendLine($"Change {target.Path} so the problems below no longer apply.");
		builder.AppendLine();

		builder.AppendLine("Guidance:");
		builder.AppendLine(target.Detail);
		builder.AppendLine();

		// A playbook still has something to add to a one-file session: what finished looks like, and an
		// example. Not its goal or file list, which describe the whole rule and would reintroduce the
		// other files this branch exists to leave out.
		if (playbook is null)
		{
			return;
		}

		builder.AppendLine("Done means:");
		builder.AppendLine(playbook.ExpectedEndState);
		builder.AppendLine();

		builder.AppendLine("Example:");
		builder.AppendLine(playbook.WorkedExample);
		builder.AppendLine();
	}

	/// <summary>
	/// The advisory's description of one file, or null when this session is not for one file.
	/// </summary>
	private static AdvisoryTarget? FindTarget(RuleAdvisory? advisory, string? targetPath)
		=> string.IsNullOrWhiteSpace(targetPath)
			? null
			: advisory?.Targets?.FirstOrDefault(candidate => string.Equals(
				candidate.Path.Replace('\\', '/'),
				targetPath.Replace('\\', '/'),
				StringComparison.OrdinalIgnoreCase));

	private static void AppendPlaybook(StringBuilder builder, IRuleAiPlaybook playbook)
	{
		builder.AppendLine("Goal:");
		builder.AppendLine(playbook.Goal);
		builder.AppendLine();

		if (playbook.Files.Count > 0)
		{
			builder.AppendLine("Files to change:");

			foreach (var file in playbook.Files)
			{
				builder.AppendLine($"- {file}");
			}

			builder.AppendLine();
		}

		builder.AppendLine("Done means:");
		builder.AppendLine(playbook.ExpectedEndState);
		builder.AppendLine();

		builder.AppendLine("Example:");
		builder.AppendLine(playbook.WorkedExample);
		builder.AppendLine();
	}

	/// <summary>
	/// The advisory, used only when no playbook exists.
	/// </summary>
	/// <remarks>
	/// <c>Detail</c> appears here and nowhere else. It is markdown prose written for a frontier model
	/// reading a whole repository's worth of context; for a small model it is a source of tangents. With
	/// no playbook, though, it is the only description of the fix there is, so it is better than nothing.
	/// </remarks>
	private static void AppendAdvisoryFallback(StringBuilder builder, RuleAdvisory? advisory)
	{
		if (advisory is null)
		{
			builder.AppendLine("Goal:");
			builder.AppendLine("Change the repository so that the rule above no longer reports a problem.");
			builder.AppendLine();

			return;
		}

		builder.AppendLine("Goal:");
		builder.AppendLine(advisory.Summary);
		builder.AppendLine();

		if (!string.IsNullOrWhiteSpace(advisory.Detail))
		{
			builder.AppendLine("Guidance:");
			builder.AppendLine(advisory.Detail);
			builder.AppendLine();
		}
	}
}
