using System.Text;
using CharacterRuntime.Script.Values;

namespace CharacterRuntime.Script.Syntax;

/// <summary>Token kinds (CharacterScript.md §4.2, §15.1). Keywords (§4.3) have one kind each, named after their canonical spelling.</summary>
public enum ScriptTokenKind
{
    EndOfFile, NewLine, Identifier, StringFunctionName, IntegerLiteral, FloatLiteral, StringLiteral,
    Plus, Minus, Asterisk, Slash, Backslash, Caret, Ampersand, Equals, NotEquals, Less, Greater, LessOrEqual, GreaterOrEqual,
    OpenParen, CloseParen, Comma, Dot, ColonEquals, Colon,
    And, Any, As, Boolean, Branch, Byte, ByRef, ByVal, Call, Case, Const, Declare, Dim, Do, DoEvents, Double, Each, Else, ElseIf, End,
    Eqv, Erase, Error, Event, Exit, False, For, Function, Global, GoSub, GoTo, If, Imp, In, Integer, Is, Let, Like, Local, Long, Loop,
    Me, Mod, New, Next, Not, Nothing, Object, On, Option, Optional, Or, Parallel, ParamArray, Preserve, Private, Property, Public,
    RaiseEvent, ReDim, Rem, Resume, Select, Set, Shared, Single, Sleep, Static, Step, Stop, String, Sub, Then, To, True, Type, Unload,
    Until, Variant, Version, Wait, Wend, While, With, WithEvents, Xor,
}

/// <summary>Highlighting classes of tokens (CharacterScript.md §16.2). The lexer assigns the lexical class; the parser refines
/// identifiers that are member names, labels or type names.</summary>
public enum ScriptTokenClass { None, Keyword, TypeName, Identifier, Member, Label, IntegerLiteral, FloatLiteral, StringLiteral, Operator, Punctuation }

/// <summary>Trivia kinds: everything between tokens that is not a token (CharacterScript.md §16.1).</summary>
public enum ScriptTriviaKind
{
    /// <summary>Spaces and tabs.</summary>
    Whitespace,
    /// <summary>The line end of a physical line that does not end a logical line (a blank or comment-only line).</summary>
    EndOfLine,
    /// <summary>A line continuation: <c>_</c> and the following line end (§4.1); the whitespace before <c>_</c> is separate trivia.</summary>
    LineContinuation,
    /// <summary>A <c>'</c> comment up to the line end.</summary>
    Comment,
    /// <summary>A <c>Rem</c> comment up to the line end.</summary>
    RemComment,
    /// <summary>Characters the lexer refused (an <c>invalid-character</c> or a <c>type-suffix</c>); always with a parse diagnostic.</summary>
    Skipped,
}

/// <summary>One piece of trivia with its text.</summary>
public readonly record struct ScriptTrivia(ScriptTriviaKind Kind, string Text, int Offset);

/// <summary>An element of the concrete syntax tree: a token or a node.</summary>
public abstract class ScriptSyntaxElement
{
    private protected ScriptSyntaxElement() { }
    /// <summary>The span of the element's tokens without the leading trivia of the first one.</summary>
    public abstract SourceSpan Span { get; }
    /// <summary>The span including the leading trivia of the first token.</summary>
    public abstract SourceSpan FullSpan { get; }
    /// <summary>Appends the exact source text of the element (trivia included).</summary>
    public abstract void WriteTo(StringBuilder text);
    internal abstract ScriptToken? FirstToken { get; }
    internal abstract ScriptToken? LastToken { get; }
    /// <summary>The exact source text of the element (trivia included).</summary>
    public string ToFullString() { var text = new StringBuilder(); WriteTo(text); return text.ToString(); }
}

/// <summary>
/// A token of the concrete tree (CharacterScript.md §16.1): kind, exact text, offset and leading trivia (every piece of trivia between two
/// tokens belongs to the second; the end-of-file token holds the final trivia). Literal tokens carry their value: <see cref="Value"/> is the
/// typed <see cref="ScriptValue"/> of numeric literals (Integer, Long or Double, §4.2) and <see cref="Text"/> content of strings.
/// </summary>
public sealed class ScriptToken : ScriptSyntaxElement
{
    readonly SourceText source;

    internal ScriptToken(SourceText source, ScriptTokenKind kind, int offset, string text, IReadOnlyList<ScriptTrivia> leading, ScriptTokenClass tokenClass)
    { this.source = source; Kind = kind; Offset = offset; Text = text; LeadingTrivia = leading; Class = tokenClass; }

    public ScriptTokenKind Kind { get; }
    /// <summary>The exact source text (for a string literal including the quotes).</summary>
    public string Text { get; }
    public int Offset { get; }
    public IReadOnlyList<ScriptTrivia> LeadingTrivia { get; }
    /// <summary>The highlighting class (§16.2).</summary>
    public ScriptTokenClass Class { get; internal set; }
    /// <summary>The literal value of an integer or floating literal (§4.2); null for other tokens and for invalid numbers.</summary>
    public ScriptValue? Value { get; internal set; }
    /// <summary>The content of a string literal (doubled quotes reduced); null for other tokens.</summary>
    public string? StringValue { get; internal set; }
    /// <summary>True for keywords (§4.3).</summary>
    public bool IsKeyword => Kind >= ScriptTokenKind.And;
    /// <summary>The identifier or keyword text as written; the keyword's canonical spelling is <see cref="Keywords.Spelling"/>.</summary>
    internal string CanonicalText => IsKeyword ? Keywords.Spelling(Kind) : Text;

    public override SourceSpan Span => source.Span(Offset, Offset + Text.Length);
    public override SourceSpan FullSpan => source.Span(LeadingTrivia.Count > 0 ? LeadingTrivia[0].Offset : Offset, Offset + Text.Length);
    public override void WriteTo(StringBuilder text) { foreach (var t in LeadingTrivia) text.Append(t.Text); text.Append(Text); }
    internal override ScriptToken FirstToken => this;
    internal override ScriptToken LastToken => this;
    internal SourceText Source => source;
    /// <inheritdoc/>
    public override string ToString() => $"{Kind} '{Text}'";
}

/// <summary>Reserved words (CharacterScript.md §4.3), the string-function names (§4.2, §11) and their canonical spellings.</summary>
public static class Keywords
{
    static readonly Dictionary<string, ScriptTokenKind> words = new(StringComparer.OrdinalIgnoreCase);

    static Keywords()
    {
        for (var k = ScriptTokenKind.And; k <= ScriptTokenKind.Xor; k++) words.Add(k.ToString(), k);
    }

    /// <summary>The keyword kind of a word (ASCII case ignored), or null when it is not reserved.</summary>
    public static ScriptTokenKind? Lookup(string word) => words.TryGetValue(word, out var kind) ? kind : null;
    /// <summary>The canonical spelling of a keyword kind (§4.3).</summary>
    public static string Spelling(ScriptTokenKind kind) => kind >= ScriptTokenKind.And ? kind.ToString() : throw new ArgumentOutOfRangeException(nameof(kind));

    /// <summary>The names of §11 marked "$ form" in canonical spelling (without <c>$</c>).</summary>
    public static IReadOnlyList<string> StringFunctionNames { get; } =
        ["Left", "Right", "Mid", "UCase", "LCase", "Trim", "LTrim", "RTrim", "Space", "String", "Chr", "Str", "Hex", "Oct"];
    static readonly HashSet<string> stringFunctions = new(StringFunctionNames, StringComparer.OrdinalIgnoreCase);
    internal static bool IsStringFunction(string name) => stringFunctions.Contains(name);

    /// <summary>Reserved words without a meaning in version 1 (§4.3), with the alternative a <c>not-supported</c> diagnostic names.</summary>
    internal static string? Unsupported(ScriptTokenKind kind) => kind switch
    {
        ScriptTokenKind.Declare => "Declare is not available: scripts cannot call native code; use a host object (CharacterScript.md §10.2).",
        ScriptTokenKind.Each => "For Each is not available; use For with LBound and UBound.",
        ScriptTokenKind.GoSub => "GoSub is not available; call a Sub procedure.",
        ScriptTokenKind.Like => "Like is not available in version 1; use InStr or compare strings.",
        ScriptTokenKind.Local or ScriptTokenKind.Shared or ScriptTokenKind.Global => "This declaration form is not available; use Dim (module or procedure) or Static.",
        ScriptTokenKind.Me => "Me is not available: a script is one module, not a class.",
        ScriptTokenKind.New => "New is not available: there are no classes; obtain objects with LoadCharacter, HostCharacter, HostObject or LoadResource.",
        ScriptTokenKind.Object => "Object is not available; declare the specific type (Character, Resource or a host interface).",
        ScriptTokenKind.ParamArray => "ParamArray is not available; pass an array parameter.",
        ScriptTokenKind.Property => "Property procedures are not available; use Sub and Function.",
        ScriptTokenKind.Stop => "Stop is not available; use a debugger breakpoint.",
        ScriptTokenKind.Variant => "Variant is not available; declare a specific type.",
        ScriptTokenKind.In => "For Each … In is not available; use For with LBound and UBound.",
        ScriptTokenKind.GoTo => "GoTo is available only in On Error GoTo.",
        _ => null,
    };
}
