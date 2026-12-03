using System.Globalization;
using System.Text;
using CharacterRuntime.Script.Binding;
using CharacterRuntime.Script.Syntax;
using CharacterRuntime.Script.Values;

namespace CharacterRuntime.Script;

/// <summary>How a parameter is passed (§7.4): <c>ByVal</c>, <c>ByRef</c>, or an array parameter (always a reference, §5.2).</summary>
public enum ScriptParameterPassing { ByVal, ByRef, Array }
/// <summary>One dimension of an array: its lower and upper bound.</summary>
public readonly record struct ScriptArrayBound(int Lower, int Upper)
{
    public long Length => (long)Upper - Lower + 1;
}
/// <summary>The kind of a symbol of the semantic model (CharacterScript.md §16.7).</summary>
public enum ScriptSymbolKind
{
    Sub, Function, Parameter, Local, Static, ModuleVariable, Constant, Record, Field, Event, Label,
    /// <summary>A member of an object type without a value (character request and control methods, host subs, <c>Err.Raise</c>).</summary>
    Method,
    /// <summary>A property of an object type (§8.3, §10.2, §10.3, <c>Err</c>).</summary>
    Property,
    BuiltinFunction, BuiltinSub, BuiltinConstant, BuiltinObject, BuiltinType,
}

/// <summary>A parameter of a procedure, an event, a built-in function or a member: name, type name, passing (null for built-ins and members,
/// which take values), optional, and the typed default of an optional parameter that has one.</summary>
public sealed record ScriptSymbolParameter(string Name, string Type, ScriptParameterPassing? Passing, bool IsOptional, ScriptValue? Default);

/// <summary>
/// A symbol of the semantic model (§16.7): a declaration of the script, a built-in name or a member of a type. Members that do not apply
/// to the symbol's kind are null. Immutable.
/// </summary>
public sealed class ScriptSymbol
{
    internal ScriptSymbol(string name, ScriptSymbolKind kind) { Name = name; Kind = kind; }

    /// <summary>The declared spelling.</summary>
    public string Name { get; }
    public ScriptSymbolKind Kind { get; }
    /// <summary>The value type name (§16.6 type names, <c>T()</c> for arrays); for a function its result type; null for subs, events,
    /// labels, records, methods without value and built-in objects and types.</summary>
    public string? Type { get; internal init; }
    /// <summary>The procedure, record or type the symbol belongs to; null at module level and for built-in names.</summary>
    public string? Container { get; internal init; }
    /// <summary>The span of the declared name; null for built-in names and members of object types.</summary>
    public SourceSpan? Declaration { get; internal init; }
    /// <summary>Procedures: <c>Public</c> or <c>Private</c>.</summary>
    public string? Access { get; internal init; }
    /// <summary>Procedures: an entry point (§3.2).</summary>
    public bool? IsEntry { get; internal init; }
    /// <summary>A handler (§9.5): the event kind it handles, <c>variable.Event</c>.</summary>
    public string? Handler { get; internal init; }
    /// <summary>Procedures, events, built-in functions and methods: the parameters in order.</summary>
    public IReadOnlyList<ScriptSymbolParameter>? Parameters { get; internal init; }
    /// <summary>Constants: the typed value (null when its evaluation failed).</summary>
    public ScriptValue? Value { get; internal init; }
    /// <summary>Module variables: declared <c>WithEvents</c>.</summary>
    public bool? IsWithEvents { get; internal init; }
    /// <summary>Fixed-size arrays: the constant bounds.</summary>
    public IReadOnlyList<ScriptArrayBound>? Bounds { get; internal init; }
    /// <summary>Properties: writable.</summary>
    public bool? IsWritable { get; internal init; }
    /// <summary>Methods: a character request method (§8.3).</summary>
    public bool? IsRequest { get; internal init; }

    /// <summary>A one-line signature for display, for example <c>Function Twice(ByVal V As Long) As Long</c>; not normative.</summary>
    public string Signature
    {
        get
        {
            var b = new StringBuilder();
            b.Append(Kind switch
            {
                ScriptSymbolKind.Sub or ScriptSymbolKind.BuiltinSub => "Sub ",
                ScriptSymbolKind.Function or ScriptSymbolKind.BuiltinFunction => "Function ",
                ScriptSymbolKind.Event => "Event ",
                ScriptSymbolKind.Constant or ScriptSymbolKind.BuiltinConstant => "Const ",
                ScriptSymbolKind.Property => "Property ",
                ScriptSymbolKind.Record => "Type ",
                _ => "",
            });
            if (Container is { } c && Kind is ScriptSymbolKind.Method or ScriptSymbolKind.Property or ScriptSymbolKind.Field) b.Append(c).Append('.');
            b.Append(Name);
            if (Parameters is { } ps)
            {
                b.Append('(');
                for (int i = 0; i < ps.Count; i++)
                {
                    if (i > 0) b.Append(", ");
                    var p = ps[i];
                    if (p.IsOptional) b.Append("Optional ");
                    if (p.Passing is ScriptParameterPassing.ByVal) b.Append("ByVal ");
                    else if (p.Passing is ScriptParameterPassing.ByRef) b.Append("ByRef ");
                    b.Append(p.Name);
                    if (p.Passing is ScriptParameterPassing.Array) b.Append("()");
                    b.Append(" As ").Append(p.Type.EndsWith("()", StringComparison.Ordinal) && p.Passing is ScriptParameterPassing.Array ? p.Type[..^2] : p.Type);
                    if (p.Default is { } d) b.Append(" = ").Append(Display(d));
                }
                b.Append(')');
            }
            if (Type is { } t) b.Append(" As ").Append(t);
            if (Value is { } v) b.Append(" = ").Append(Display(v));
            return b.ToString();
        }
    }

    static string Display(ScriptValue v) => v.Type switch
    {
        ScriptScalarType.String => "\"" + v.AsString.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"",
        ScriptScalarType.Boolean => v.AsBoolean ? "True" : "False",
        _ => ScriptConversions.Explicit(v, ScriptScalarType.String).AsString,
    };

    public override string ToString() => Signature;
}

/// <summary>Signature help at a position (§16.7 <c>signatureAt</c>): the called symbol and the 0-based index of the argument.</summary>
public sealed record ScriptSignatureHelp(ScriptSymbol Callee, int ArgumentIndex);

/// <summary>
/// The semantic model of a parsed tree (CharacterScript.md §16.7, <see cref="CharacterScript.Analyze"/>): the symbols the binder declares
/// and the resolutions it makes, computed without running anything. Immutable and tied to its <see cref="Tree"/> (one source snapshot);
/// safe to query from any thread any number of times. A tree with parse errors gives an incomplete model (<see cref="IsComplete"/> false)
/// with only the declarations and resolutions of the lines that parsed.
/// </summary>
public sealed class ScriptSemanticModel
{
    readonly IReadOnlyDictionary<int, ScriptSymbol> byToken;
    readonly IReadOnlyList<(ScriptSymbol Procedure, int Start, int End, IReadOnlyList<ScriptSymbol> Locals)> procedures;
    readonly IReadOnlyList<ScriptSymbol> moduleSymbols;
    readonly IReadOnlyDictionary<string, IReadOnlyList<ScriptSymbol>> members;
    readonly ScriptToken[] identifiers;

    internal ScriptSemanticModel(ScriptSyntaxTree tree, IReadOnlyList<ScriptDiagnostic> diagnostics, IReadOnlyList<ScriptSymbol> symbols,
        IReadOnlyList<ScriptSymbol> moduleSymbols, IReadOnlyList<(ScriptSymbol, int, int, IReadOnlyList<ScriptSymbol>)> procedures,
        IReadOnlyDictionary<int, ScriptSymbol> byToken, IReadOnlyDictionary<string, IReadOnlyList<ScriptSymbol>> members)
    {
        Tree = tree; Diagnostics = diagnostics; Symbols = symbols; this.moduleSymbols = moduleSymbols; this.procedures = procedures;
        this.byToken = byToken; this.members = members;
        identifiers = [.. tree.Root.Tokens().Where(t => t.Kind is ScriptTokenKind.Identifier or ScriptTokenKind.StringFunctionName || byToken.ContainsKey(t.Offset))];
    }

    public ScriptSyntaxTree Tree { get; }
    /// <summary>The tree has no parse errors (§16.7 <i>Completeness</i>).</summary>
    public bool IsComplete => !Tree.HasErrors;
    /// <summary>The diagnostics of validation without an environment, or with the environment the model was analysed with (the same as
    /// <see cref="CharacterScript.Validate"/>).</summary>
    public IReadOnlyList<ScriptDiagnostic> Diagnostics { get; }
    /// <summary><c>symbols()</c>: the declared symbols in the order of their declared names in the text.</summary>
    public IReadOnlyList<ScriptSymbol> Symbols { get; }
    /// <summary><c>builtins()</c>: the built-in names (§11, §12.2, §6.1), the same for every script.</summary>
    public static IReadOnlyList<ScriptSymbol> Builtins => SemanticCatalog.Builtins;

    /// <summary>The 0-based UTF-16 offset of a 1-based line and column, clamped to the text.</summary>
    public int OffsetOf(int line, int column)
    {
        string text = Tree.Text;
        int offset = 0;
        for (int l = 1; l < line && offset < text.Length; l++)
        {
            int next = text.IndexOf('\n', offset);
            if (next < 0) { offset = text.Length; break; }
            offset = next + 1;
        }
        return Math.Clamp(offset + column - 1, 0, text.Length);
    }

    /// <summary><c>scopeAt(p)</c>: the procedure whose declaration contains the offset, or null for the module.</summary>
    public ScriptSymbol? ScopeAt(int offset) => ProcedureAt(offset)?.Procedure;

    (ScriptSymbol Procedure, int Start, int End, IReadOnlyList<ScriptSymbol> Locals)? ProcedureAt(int offset)
    {
        foreach (var p in procedures) if (p.Start <= offset && offset <= p.End) return p;
        return null;
    }

    /// <summary><c>visibleAt(p)</c>: the declared symbols a name at the offset can denote — the procedure's parameters, locals,
    /// <c>Static</c> locals, constants and labels, then the module's symbols (no block scope, §5.1). Built-in names are
    /// <see cref="Builtins"/>; fields and object members are <see cref="Members"/>.</summary>
    public IReadOnlyList<ScriptSymbol> VisibleAt(int offset) => ProcedureAt(offset) is { } p ? [.. p.Locals, .. moduleSymbols] : moduleSymbols;

    /// <summary><c>symbolAt(p)</c>: the symbol the identifier at the offset declares or refers to (the identifier whose span contains the
    /// offset, else the one ending at it), or null when there is none or it is not resolved.</summary>
    public ScriptSymbol? SymbolAt(int offset) => IdentifierAt(offset) is { } token && byToken.TryGetValue(token.Offset, out var symbol) ? symbol : null;

    ScriptToken? IdentifierAt(int offset)
    {
        int lo = 0, hi = identifiers.Length - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (identifiers[mid].Offset <= offset) { found = mid; lo = mid + 1; } else hi = mid - 1;
        }
        if (found < 0) return null;
        var t = identifiers[found];
        if (offset < t.Offset + t.Text.Length) return t;
        if (offset == t.Offset + t.Text.Length) return t;
        return null;
    }

    /// <summary><c>members(type)</c>: the members of a type name (a record, <c>Character</c>, <c>Resource</c>, a described interface,
    /// <c>Err</c>), or null when the type is unknown or undescribed.</summary>
    public IReadOnlyList<ScriptSymbol>? Members(string type)
    {
        ArgumentNullException.ThrowIfNull(type);
        string key = type.EndsWith("()", StringComparison.Ordinal) ? type : type.ToUpperInvariant();
        return members.TryGetValue(key, out var list) ? list : null;
    }

    /// <summary><c>signatureAt(p)</c>: inside the argument list of a call of a procedure, a built-in, a member or a <c>RaiseEvent</c>, the
    /// callee and the index of the argument at the offset; else null.</summary>
    public ScriptSignatureHelp? SignatureAt(int offset)
    {
        ScriptSignatureHelp? best = null;
        int bestStart = -1;
        foreach (var node in Tree.Root.DescendantsAndSelf())
        {
            ScriptToken? callee; IReadOnlyList<ScriptSyntaxElement> elements; int listStart, listEnd;
            switch (node)
            {
                case InvocationExpression i:
                    {
                        callee = CalleeToken(i.Target);
                        var open = i.Elements.OfType<ScriptToken>().FirstOrDefault(t => t.Kind == ScriptTokenKind.OpenParen);
                        var close = i.Elements.OfType<ScriptToken>().LastOrDefault(t => t.Kind == ScriptTokenKind.CloseParen);
                        if (open is null) continue;
                        listStart = open.Offset + 1; listEnd = close?.Offset ?? int.MaxValue;
                        elements = i.Elements;
                        break;
                    }
                case CallStatement c when c.Arguments.Count > 0 || !c.HasCall:
                    {
                        callee = CalleeToken(c.Callee);
                        var calleeEnd = c.Callee.Span.End;
                        var open = c.HasCall ? c.Elements.OfType<ScriptToken>().FirstOrDefault(t => t.Kind == ScriptTokenKind.OpenParen) : null;
                        listStart = open is not null ? open.Offset + 1 : calleeEnd + 1;
                        var last = c.Tokens().LastOrDefault(t => t.Kind is not (ScriptTokenKind.NewLine or ScriptTokenKind.EndOfFile or ScriptTokenKind.Colon));
                        listEnd = c.HasCall ? (c.Elements.OfType<ScriptToken>().LastOrDefault(t => t.Kind == ScriptTokenKind.CloseParen)?.Offset ?? int.MaxValue) : (last is null ? calleeEnd : last.Offset + last.Text.Length);
                        elements = c.Elements;
                        break;
                    }
                case RaiseEventStatement r:
                    {
                        callee = r.Name;
                        var open = r.Elements.OfType<ScriptToken>().FirstOrDefault(t => t.Kind == ScriptTokenKind.OpenParen);
                        var close = r.Elements.OfType<ScriptToken>().LastOrDefault(t => t.Kind == ScriptTokenKind.CloseParen);
                        if (open is null) continue;
                        listStart = open.Offset + 1; listEnd = close?.Offset ?? int.MaxValue;
                        elements = r.Elements;
                        break;
                    }
                default: continue;
            }
            if (offset < listStart || offset > listEnd || callee is null) continue;
            if (!byToken.TryGetValue(callee.Offset, out var symbol) || symbol.Parameters is null) continue;
            if (listStart <= bestStart) continue;
            int index = 0;
            foreach (var e in elements)
            {
                if (e is ScriptToken { Kind: ScriptTokenKind.Comma } comma && comma.Offset < offset && comma.Offset >= listStart) index++;
            }
            best = new ScriptSignatureHelp(symbol, index);
            bestStart = listStart;
        }
        return best;
    }

    static ScriptToken? CalleeToken(ScriptExpression? callee) => callee switch
    {
        NameExpression n => n.Name,
        MemberAccessExpression m => m.Member,
        _ => null,
    };

    /// <summary>Line and column helper for diagnostics and tests.</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"semantic model ({Symbols.Count} symbols, {(IsComplete ? "complete" : "incomplete")})");
}

public static partial class CharacterScript
{
    /// <summary>
    /// <c>analyze(tree, environment)</c> (CharacterScript.md §16.7): the semantic model of a parsed tree — its symbols, scopes and
    /// resolutions, the built-in names and the members of types — computed by the same binder as <see cref="Validate"/> without running
    /// anything. The model is immutable and tied to this tree; it is complete only when the tree has no parse errors.
    /// </summary>
    public static ScriptSemanticModel Analyze(ScriptSyntaxTree tree, ScriptEnvironment? environment = null)
    {
        ArgumentNullException.ThrowIfNull(tree);
        return Binder.Analyze(tree, environment);
    }
}
