using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>
/// One run of a file that also appears somewhere else.
/// </summary>
/// <param name="StartLine">First line of the run in the measured file, from one.</param>
/// <param name="EndLine">Last line of the run in the measured file.</param>
/// <param name="PeerFile">A file the same run appears in, relative to the clone root.</param>
/// <param name="PeerStartLine">Where it starts there.</param>
public sealed record DuplicatedBlock(int StartLine, int EndLine, string PeerFile, int PeerStartLine);

/// <summary>
/// How much of one file is repeated elsewhere in the repository.
/// </summary>
/// <param name="Percent">Repeated tokens as a percentage of all the file's code tokens.</param>
/// <param name="DuplicatedLines">How many lines are part of a repeated run.</param>
/// <param name="CodeLines">How many lines hold code at all.</param>
/// <param name="Blocks">The repeated runs, in file order.</param>
public sealed record DuplicationReport(double Percent, int DuplicatedLines, int CodeLines, IReadOnlyList<DuplicatedBlock> Blocks)
{
	/// <summary>The other files that share code with this one, which are the files a fix may need to change too.</summary>
	public IReadOnlyList<string> PeerFiles
		=> [.. Blocks.Select(block => block.PeerFile).Distinct(StringComparer.OrdinalIgnoreCase)];
}

/// <summary>
/// Measures duplication in a C# clone without Codacy, so a fix can be judged before it is pushed.
/// </summary>
/// <remarks>
/// Written because the only local check a CQ-06 session had was "does it still build", which a model can
/// satisfy by joining two lines together. Codacy measures duplication over runs of tokens, ignoring
/// layout, and so does this: a run of <c>minTokens</c> tokens that appears elsewhere makes every line it
/// touches a duplicated line. Whitespace, comments and using directives do not count, which is what makes
/// a cosmetic edit score the same as no edit.
/// <para>
/// An approximation, not Codacy's number. It is meant to answer "did this change make the file less
/// repetitive", where being roughly right is enough and being checkable on a laptop in a second is the
/// point.
/// </para>
/// </remarks>
public static partial class DuplicationMeasurement
{
	/// <summary>The shortest run that counts as a repeat.</summary>
	public static int DefaultMinTokens { get; } = 50;

	private static readonly Regex _token = new(
		"""//[^\n]*|/\*.*?\*/|@"(?:[^"]|"")*"|\$?"(?:[^"\\\n]|\\.)*"|'(?:[^'\\]|\\.)*'|[A-Za-z_]\w*|\d[\w.]*|\S""",
		RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.CultureInvariant,
		TimeSpan.FromSeconds(5));

	private sealed record FileTokens(string RelativePath, string[] Tokens, int[] Lines);

	/// <summary>
	/// Whether <paramref name="after"/> is a real improvement on <paramref name="before"/>.
	/// </summary>
	/// <param name="before">The file as the session found it.</param>
	/// <param name="after">The file as it now stands.</param>
	/// <remarks>
	/// A quarter off, or under ten percent. A smaller step is indistinguishable from the noise of
	/// moving a few lines about, and a file that was almost all repeats needs to end up mostly unique
	/// before anyone should believe it.
	/// </remarks>
	public static bool IsMeaningfulImprovement(DuplicationReport before, DuplicationReport after)
		=> after.Percent < 10 || after.Percent <= before.Percent * 0.75;

	/// <summary>Measures one file with the default minimum run length.</summary>
	/// <param name="cloneRoot">The clone's root folder.</param>
	/// <param name="targetRelativePath">The file to measure, relative to the root.</param>
	/// <returns>The report, or null when the file does not exist or is not C#.</returns>
	public static DuplicationReport? Measure(string cloneRoot, string targetRelativePath)
		=> Measure(cloneRoot, targetRelativePath, DefaultMinTokens);

	/// <summary>
	/// Recognises the tokens of using and namespace directives, which are left out of the comparison.
	/// </summary>
	/// <remarks>
	/// Set while skipping a directive, to what ends it: a using ends at its semicolon, and a namespace at
	/// its semicolon or, when it is block-scoped, at the brace that opens it.
	/// </remarks>
	private sealed class DirectiveFilter
	{
		private bool _skipUntilSemicolon;
		private bool _endsAtBrace;
		private string _previous = string.Empty;

		public bool Skips(string value)
		{
			var skip = false;

			if (_skipUntilSemicolon)
			{
				_skipUntilSemicolon = !(value == ";" || (_endsAtBrace && value == "{"));
				skip = true;
			}
			else if (StartsDirective(value))
			{
				_skipUntilSemicolon = true;
				_endsAtBrace = value == "namespace";
				skip = true;
			}

			_previous = value;
			return skip;
		}

		// A directive starts a statement; "using (" and "using var" later in a method do not.
		private bool StartsDirective(string value)
			=> (value == "using" || value == "namespace") && _previous is "" or ";" or "}" or "{";
	}
}
