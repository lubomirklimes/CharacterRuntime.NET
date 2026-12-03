using System.Text;
using CharacterRuntime.Script.Syntax;
using static CharacterRuntime.Script.ScriptDiagnosticCodes;

namespace CharacterRuntime.Script;

/// <summary>
/// The language-neutral operations of CharacterScript.md §10.1 that need no host: <c>parse</c>, <c>validate</c> and the facts the
/// CharacterPack script checker needs (CharacterPack.md §12.2). None of them throws for problems in the script text.
/// </summary>
public static partial class CharacterScript
{
    /// <summary>The highest language version this implementation supports (§3.1).</summary>
    public const int SupportedMajor = 1, SupportedMinor = 0;

    /// <summary>Parses UTF-16 text (§10.1). A leading U+FEFF is ignored like a UTF-8 byte-order mark; an unpaired surrogate is
    /// <c>invalid-encoding</c>; the size limit applies to the UTF-8 length.</summary>
    public static ScriptParseResult Parse(string text, ScriptLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        limits = Checked(limits);
        if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) { i++; continue; }
            if (char.IsSurrogate(text[i]))
            {
                var source = new SourceText(text);
                return Failed(new(InvalidEncoding, ScriptDiagnosticSeverity.Error, source.Span(i, i + 1), "The text contains an unpaired surrogate (CharacterScript.md §4.1)."));
            }
        }
        long bytes = Encoding.UTF8.GetByteCount(text);
        return bytes > limits.MaxScriptBytes ? TooLarge(bytes, limits) : ParseText(text, limits);
    }

    /// <summary>Parses UTF-8 bytes (§4.1): a leading byte-order mark is ignored; invalid UTF-8 is <c>invalid-encoding</c> at the first
    /// invalid byte.</summary>
    public static ScriptParseResult Parse(ReadOnlySpan<byte> utf8, ScriptLimits? limits = null)
    {
        limits = Checked(limits);
        if (utf8.Length > limits.MaxScriptBytes) return TooLarge(utf8.Length, limits);
        if (utf8.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) utf8 = utf8[3..];
        var strict = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        string text;
        try { text = strict.GetString(utf8); }
        catch (DecoderFallbackException failure)
        {
            int index = Math.Clamp(failure.Index, 0, utf8.Length);
            // the valid prefix may end inside a sequence that the decoder reported at its start
            string prefix = Encoding.UTF8.GetString(utf8[..index]);
            var source = new SourceText(prefix);
            return Failed(new(InvalidEncoding, ScriptDiagnosticSeverity.Error, source.Span(prefix.Length, prefix.Length), $"Invalid UTF-8 at byte {index} (CharacterScript.md §4.1)."));
        }
        return ParseText(text, limits);
    }

    static ScriptLimits Checked(ScriptLimits? limits) { limits ??= ScriptLimits.Default; limits.Validate(); return limits; }

    static ScriptParseResult Failed(ScriptDiagnostic diagnostic) => new(null, [diagnostic]);

    static ScriptParseResult TooLarge(long bytes, ScriptLimits limits) =>
        Failed(new(DocumentTooLarge, ScriptDiagnosticSeverity.Error, new SourceSpan(0, 0, 1, 1, 1, 1),
            $"The script has {bytes} bytes; at most {limits.MaxScriptBytes} are allowed (CharacterScript.md §17)."));

    /// <summary>Decision I.1: after a parse error the rest of the logical line is skipped, so a logical line has at most one parse
    /// diagnostic: the first by position. Logical lines end at line ends that are not part of a line continuation.</summary>
    static List<ScriptDiagnostic> FirstPerLogicalLine(string text, List<ScriptToken> tokens, List<ScriptDiagnostic> diagnostics)
    {
        var continued = new HashSet<int>();
        foreach (var token in tokens)
            foreach (var trivia in token.LeadingTrivia)
                if (trivia.Kind == ScriptTriviaKind.LineContinuation) continued.Add(trivia.Offset + trivia.Text.IndexOf('\n'));
        var ends = new List<int>();
        for (int i = 0; i < text.Length; i++) if (text[i] == '\n' && !continued.Contains(i)) ends.Add(i);
        var seen = new HashSet<int>();
        var kept = new List<ScriptDiagnostic>();
        foreach (var d in diagnostics.OrderBy(d => d.Span.Start))
        {
            int line = ends.BinarySearch(d.Span.Start);
            if (line < 0) line = ~line;
            if (seen.Add(line)) kept.Add(d);
        }
        return kept;
    }

    static ScriptParseResult ParseText(string text, ScriptLimits limits)
    {
        var source = new SourceText(text);
        var diagnostics = new List<ScriptDiagnostic>();
        var tokens = Lexer.Tokenize(source, limits, diagnostics);
        var root = Parser.Parse(source, tokens, limits, diagnostics, out int consumedEnd);
        if (root is null) return new(null, ScriptDiagnosticCodes.Normalize(diagnostics.Where(d => d.Span.Start < consumedEnd || d.Code == UnsupportedVersion)));
        var statements = new List<ScriptNode>();
        foreach (var member in root.Members)
        {
            if (member is not ProcedureDeclaration procedure) continue;
            foreach (var node in procedure.DescendantsAndSelf())
            {
                if (!node.IsStatement) continue;
                node.StatementId = statements.Count;
                statements.Add(node);
            }
        }
        var normalized = ScriptDiagnosticCodes.Normalize(FirstPerLogicalLine(text, tokens, diagnostics));
        return new(new ScriptSyntaxTree(source, root, normalized, limits, statements), normalized);
    }
}
