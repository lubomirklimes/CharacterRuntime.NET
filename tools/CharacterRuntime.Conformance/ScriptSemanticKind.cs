using CharacterRuntime.Script;
using static CharacterRuntime.Conformance.Canonical;
using Input = System.Collections.Generic.IReadOnlyDictionary<string, object?>;

namespace CharacterRuntime.Conformance;

/// <summary>
/// The fixture kind <c>script-semantic</c> (Conformance.md §13.7): parses the source, analyses the tree with the environment through the
/// public semantic model (CS §16.7) and writes down its completeness, symbols, the requested built-in names and the results of the
/// queries in canonical form.
/// </summary>
static class ScriptSemanticKind
{
    public static object? Execute(Input input, ScriptEnvironment? environment)
    {
        ScriptKinds.Members(input, "script-semantic", "source", "sourceBase64", "limits", "environment", "builtins", "queries");
        var parsed = CharacterScript.Parse(ScriptKinds.Source(input), ScriptKinds.Limits(input));
        if (parsed.Tree is null) return Obj(("diagnostics", ScriptKinds.Diagnostics(parsed.Diagnostics, withSeverity: false)));
        var model = CharacterScript.Analyze(parsed.Tree, environment);
        var queries = new List<object?>();
        foreach (var q in In.ListOrEmpty(input, "queries").Cast<Input>())
        {
            string op = In.Text(q, "op");
            int Offset() => model.OffsetOf((int)In.Int(q, "line"), (int)In.Int(q, "column"));
            queries.Add(op switch
            {
                "scope" => Obj(("procedure", model.ScopeAt(Offset())?.Name)),
                "visible" => ListOf(model.VisibleAt(Offset()).Select(s => Obj(("name", s.Name), ("kind", Kind(s.Kind))))),
                "symbol" => model.SymbolAt(Offset()) is { } s ? Symbol(s) : null,
                "signature" => model.SignatureAt(Offset()) is { } h ? Obj(("callee", Symbol(h.Callee)), ("argument", (long)h.ArgumentIndex)) : null,
                "members" => model.Members(In.Text(q, "type")) is { } list ? ListOf(list.Select(Symbol)) : null,
                _ => throw new ConformanceException("fixture", "Unknown semantic query: " + op),
            });
        }
        var result = Obj(("complete", model.IsComplete), ("symbols", ListOf(model.Symbols.Select(Symbol))), ("queries", queries));
        if (In.Flag(input, "builtins")) result["builtins"] = ListOf(ScriptSemanticModel.Builtins.Select(Symbol));
        return result;
    }

    internal static string Kind(ScriptSymbolKind kind) => ScriptInspection.Kebab(kind.ToString());

    static SortedDictionary<string, object?> Symbol(ScriptSymbol s) => Obj(
        ("name", s.Name), ("kind", Kind(s.Kind)), ("type", s.Type), ("container", s.Container),
        ("line", s.Declaration is { } d ? (long)d.StartLine : null), ("column", s.Declaration is { } d2 ? (long)d2.StartColumn : null),
        ("access", s.Access), ("entry", s.IsEntry), ("handler", s.Handler),
        ("parameters", s.Parameters is { } ps ? ListOf(ps.Select(p => Obj(("name", p.Name), ("type", p.Type),
            ("passing", p.Passing switch { ScriptParameterPassing.ByVal => "ByVal", ScriptParameterPassing.ByRef => "ByRef", ScriptParameterPassing.Array => "array", _ => null }),
            ("optional", p.IsOptional), ("default", p.Default is { } v ? TypedValues.ToTyped(v) : null)))) : null),
        ("value", s.Value is { } value ? TypedValues.ToTyped(value) : null), ("withEvents", s.IsWithEvents),
        ("bounds", s.Bounds is { } bounds ? ListOf(bounds.Select(b => (object?)List((long)b.Lower, (long)b.Upper))) : null),
        ("writable", s.IsWritable), ("request", s.IsRequest));
}
