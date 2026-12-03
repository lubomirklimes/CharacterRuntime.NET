using System.Text;

namespace CharacterRuntime.Script.Syntax;

/// <summary>
/// A parsed script (CharacterScript.md §16.1): the concrete tree with every token and trivia (<see cref="ToFullString"/> reproduces the
/// decoded text exactly; a leading byte-order mark is not part of the text), the parse diagnostics, the limits it was parsed with,
/// and the statements by id.
/// </summary>
public sealed class ScriptSyntaxTree
{
    readonly SourceText source;

    internal ScriptSyntaxTree(SourceText source, ScriptRoot root, IReadOnlyList<ScriptDiagnostic> diagnostics, ScriptLimits limits, IReadOnlyList<ScriptNode> statements)
    { this.source = source; Root = root; Diagnostics = diagnostics; Limits = limits; Statements = statements; }

    public ScriptRoot Root { get; }
    /// <summary>The decoded source text.</summary>
    public string Text => source.Text;
    /// <summary>The parse diagnostics (sorted by position, at most 100).</summary>
    public IReadOnlyList<ScriptDiagnostic> Diagnostics { get; }
    public bool HasErrors => Diagnostics.Any(d => d.IsError);
    public ScriptLimits Limits { get; }
    /// <summary>Statement and clause nodes indexed by statement id (§16.1): <c>Statements[id].StatementId == id</c>.</summary>
    public IReadOnlyList<ScriptNode> Statements { get; }
    internal SourceText Source => source;

    /// <summary>The exact source text (trivia included).</summary>
    public string ToFullString() => Root.ToFullString();

    /// <summary>The canonical form (§16.1) as a value of the Conformance.md §3.1 model.</summary>
    public SortedDictionary<string, object?> ToCanonical() => ScriptCanonicalForm.Of(Root);

    /// <summary>The canonical JSON text (Conformance.md §3.2) of <see cref="ToCanonical"/>.</summary>
    public string ToCanonicalJson() => ScriptCanonicalForm.Serialize(ToCanonical());

    /// <summary>The 1-based line and column of an offset (decision B.5).</summary>
    public (int Line, int Column) Position(int offset) => source.Position(offset);

    /// <summary>The innermost statement or clause whose span contains the offset, or null.</summary>
    public ScriptNode? StatementAt(int offset)
    {
        ScriptNode? found = null;
        foreach (var s in Statements) { var span = s.Span; if (span.Start <= offset && offset < Math.Max(span.End, span.Start + 1)) found = s; }
        return found;
    }

    /// <inheritdoc/>
    public override string ToString() { var b = new StringBuilder(); Root.WriteTo(b); return b.ToString(); }
}

/// <summary>The result of <see cref="CharacterScript.Parse(string, ScriptLimits?)"/> (§10.1): the tree (null when the text could not be
/// read as a script at all: <c>invalid-encoding</c>, <c>document-too-large</c>, <c>unsupported-version</c>) and the parse diagnostics.</summary>
public sealed class ScriptParseResult
{
    internal ScriptParseResult(ScriptSyntaxTree? tree, IReadOnlyList<ScriptDiagnostic> diagnostics) { Tree = tree; Diagnostics = diagnostics; }
    public ScriptSyntaxTree? Tree { get; }
    public IReadOnlyList<ScriptDiagnostic> Diagnostics { get; }
    /// <summary>True when there is a tree and no parse error.</summary>
    public bool Success => Tree is not null && !Diagnostics.Any(d => d.IsError);
}
