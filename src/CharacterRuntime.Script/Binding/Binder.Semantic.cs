using CharacterRuntime.Script.Syntax;
using CharacterRuntime.Script.Values;

namespace CharacterRuntime.Script.Binding;

internal sealed partial class Binder
{
    /// <summary>Resolutions recorded for the semantic model (§16.7): identifier token offset → the symbol, field, member, label or built-in
    /// it refers to. Null when binding for validation or execution.</summary>
    Dictionary<int, object>? references;

    void Note(ScriptToken token, object? target)
    {
        if (references is not null && target is not null) references[token.Offset] = target;
    }

    void NoteBuiltin(ScriptToken token, string name)
    {
        if (references is not null && SemanticCatalog.Builtin(name) is { } builtin) references[token.Offset] = builtin;
    }

    /// <summary><c>analyze(tree, environment)</c> (§16.7): binds the tree recording every resolution, and builds the immutable model.</summary>
    public static ScriptSemanticModel Analyze(ScriptSyntaxTree tree, ScriptEnvironment? environment)
    {
        var binder = new Binder(tree, environment) { references = [] };
        binder.Run();
        var diagnostics = tree.HasErrors ? tree.Diagnostics : ScriptDiagnosticCodes.Normalize(tree.Diagnostics.Concat(binder.diagnostics));
        return binder.BuildModel(diagnostics);
    }

    ScriptSemanticModel BuildModel(IReadOnlyList<ScriptDiagnostic> diagnostics)
    {
        var map = new Dictionary<object, ScriptSymbol>(ReferenceEqualityComparer.Instance);
        var all = new List<ScriptSymbol>();
        var moduleList = new List<(int Start, ScriptSymbol Symbol)>();
        var procedureScopes = new List<(ScriptSymbol, int, int, IReadOnlyList<ScriptSymbol>)>();
        var members = new Dictionary<string, IReadOnlyList<ScriptSymbol>>(StringComparer.Ordinal);

        foreach (var symbol in module.Values)
        {
            var s = ModuleSymbol(symbol);
            if (s is null) continue;
            map[symbol] = s;
            moduleList.Add((symbol.Span.Start, s));
            all.Add(s);
        }
        moduleList.Sort((a, b) => a.Start.CompareTo(b.Start));
        IReadOnlyList<ScriptSymbol> moduleSymbols = [.. moduleList.Select(m => m.Symbol)];

        foreach (var record in records)
        {
            if (!module.TryGetValue(record.Name, out var rs) || rs is not RecordSymbol { } owner || !ReferenceEquals(owner.Type, record)) continue;
            var fields = new List<ScriptSymbol>();
            foreach (var f in record.Fields)
            {
                var s = new ScriptSymbol(f.Name, ScriptSymbolKind.Field)
                {
                    Type = TypeName(f.Type), Container = record.Name, Declaration = f.Declaration.Name.Span, Bounds = FixedBounds(f.Type),
                };
                map[f] = s; fields.Add(s); all.Add(s);
            }
            members[record.Name.ToUpperInvariant()] = fields;
        }

        foreach (var p in procedures)
        {
            if (!module.TryGetValue(p.Name, out var declared) || !ReferenceEquals(declared, p)) continue;
            var locals = new List<(int Start, ScriptSymbol Symbol)>();
            foreach (var symbol in p.Scope.Values)
            {
                var s = LocalSymbol(p, symbol);
                if (s is null) continue;
                map[symbol] = s;
                locals.Add((symbol.Span.Start, s));
                all.Add(s);
            }
            foreach (var label in p.Labels.Values)
            {
                var s = new ScriptSymbol(label.Name, ScriptSymbolKind.Label) { Container = p.Name, Declaration = label.Node.Name.Span };
                map[label] = s;
                locals.Add((label.Node.Name.Span.Start, s));
                all.Add(s);
            }
            locals.Sort((a, b) => a.Start.CompareTo(b.Start));
            var span = p.Declaration.Span;
            procedureScopes.Add((map[p], span.Start, span.End, [.. locals.Select(l => l.Symbol)]));
        }

        members["CHARACTER"] = SemanticCatalog.CharacterMembers;
        members["RESOURCE"] = SemanticCatalog.ResourceMembers;
        members["ERR"] = SemanticCatalog.ErrMembers;
        var interfaces = new List<ScriptInterfaceDescription>();
        if (env?.Interfaces is { } described) interfaces.AddRange(described);
        foreach (var t in hostTypes.Values) if (t.Interface is { } i && !interfaces.Contains(i)) interfaces.Add(i);
        foreach (var i in interfaces)
        {
            string key = i.Name.ToUpperInvariant();
            if (!members.ContainsKey(key)) members[key] = SemanticCatalog.InterfaceMembers(i);
        }

        var byToken = new Dictionary<int, ScriptSymbol>();
        foreach (var s in all) if (s.Declaration is { } d) byToken[d.Start] = s;
        foreach (var (offset, target) in references!)
        {
            var s = target switch
            {
                ScriptSymbol builtin => builtin,
                ObjectMember member => SemanticCatalog.MemberSymbol(member, members),
                SemanticEventReference e => members.TryGetValue(e.Type.ToUpperInvariant(), out var list)
                    ? list.FirstOrDefault(m => m.Kind == ScriptSymbolKind.Event && string.Equals(m.Name, e.Event, StringComparison.OrdinalIgnoreCase)) : null,
                _ => map.GetValueOrDefault(target),
            };
            if (s is not null) byToken[offset] = s;
        }

        all.Sort((a, b) => a.Declaration!.Value.Start.CompareTo(b.Declaration!.Value.Start));
        return new ScriptSemanticModel(tree, diagnostics, all, moduleSymbols, procedureScopes, byToken, members);
    }

    static string? TypeName(BoundType type) => type is ErrorType or UncheckedType or VoidType ? null : type.Name;

    static IReadOnlyList<ScriptArrayBound>? FixedBounds(BoundType type) =>
        type is ArrayType { IsFixed: true, Bounds: { } bounds } ? [.. bounds.Select(b => new ScriptArrayBound(b.Lower, b.Upper))] : null;

    static ScriptSymbolParameter Parameter(VariableSymbol p) => new(p.Name, TypeName(p.Type) ?? "?", Passing(p.Passing), p.IsOptional, p.Default);

    static ScriptParameterPassing Passing(ParameterPassing passing) => passing switch
    {
        ParameterPassing.ByVal => ScriptParameterPassing.ByVal,
        ParameterPassing.ByRef => ScriptParameterPassing.ByRef,
        _ => ScriptParameterPassing.Array,
    };

    ScriptSymbol? ModuleSymbol(Symbol symbol) => symbol switch
    {
        ProcedureSymbol p => new ScriptSymbol(p.Name, p.IsFunction ? ScriptSymbolKind.Function : ScriptSymbolKind.Sub)
        {
            Type = p.IsFunction ? TypeName(p.ReturnType) : null, Declaration = p.Span, Access = p.IsPublic ? "Public" : "Private", IsEntry = p.IsEntry,
            Handler = p.HandledEvent?.ToString(), Parameters = [.. p.Parameters.Select(Parameter)],
        },
        VariableSymbol v => new ScriptSymbol(v.Name, ScriptSymbolKind.ModuleVariable)
        {
            Type = TypeName(v.Type), Declaration = v.Span, IsWithEvents = v.IsWithEvents, Bounds = FixedBounds(v.Type),
        },
        ConstantSymbol c => new ScriptSymbol(c.Name, ScriptSymbolKind.Constant) { Type = TypeName(c.Type), Declaration = c.Span, Value = c.Value },
        RecordSymbol r => new ScriptSymbol(r.Name, ScriptSymbolKind.Record) { Declaration = r.Span },
        EventSymbol e => new ScriptSymbol(e.Name, ScriptSymbolKind.Event)
        {
            Declaration = e.Span, Parameters = [.. e.Parameters.Select(x => new ScriptSymbolParameter(x.Name, x.Type.Name, ScriptParameterPassing.ByVal, false, null))],
        },
        _ => null,
    };

    static ScriptSymbol? LocalSymbol(ProcedureSymbol p, Symbol symbol) => symbol switch
    {
        VariableSymbol { Kind: VariableKind.Parameter } v => new ScriptSymbol(v.Name, ScriptSymbolKind.Parameter)
        {
            Type = TypeName(v.Type), Container = p.Name, Declaration = v.Span, Parameters = null,
        },
        VariableSymbol v => new ScriptSymbol(v.Name, v.Kind == VariableKind.Static ? ScriptSymbolKind.Static : ScriptSymbolKind.Local)
        {
            Type = TypeName(v.Type), Container = p.Name, Declaration = v.Span, Bounds = FixedBounds(v.Type),
        },
        ConstantSymbol c => new ScriptSymbol(c.Name, ScriptSymbolKind.Constant) { Type = TypeName(c.Type), Container = p.Name, Declaration = c.Span, Value = c.Value },
        _ => null,
    };
}

/// <summary>A <c>Wait For</c> event name: an event of the object type (§9.5).</summary>
internal sealed record SemanticEventReference(string Type, string Event);

/// <summary>The built-in names (§11, §12.2, §6.1) and the members of the built-in object types as semantic symbols (§16.7).</summary>
internal static class SemanticCatalog
{
    static readonly ScriptValue L1 = ScriptValue.FromLong(1), L0 = ScriptValue.FromLong(0), Lm1 = ScriptValue.FromLong(-1);

    static ScriptSymbolParameter P(string name, string type, bool optional = false, ScriptValue? @default = null) => new(name, type, null, optional, @default);

    static ScriptSymbol F(string name, string? type, params ScriptSymbolParameter[] ps) => new(name, ScriptSymbolKind.BuiltinFunction) { Type = type, Parameters = ps };

    /// <summary><c>builtins()</c> in the order of §16.7.</summary>
    public static readonly IReadOnlyList<ScriptSymbol> Builtins =
    [
        F("Len", "Long", P("s", "String")),
        F("Left$", "String", P("s", "String"), P("n", "Long")),
        F("Right$", "String", P("s", "String"), P("n", "Long")),
        F("Mid$", "String", P("s", "String"), P("start", "Long"), P("length", "Long", true)),
        F("InStr", "Long", P("start", "Long", true, L1), P("s", "String"), P("find", "String")),
        F("InStrRev", "Long", P("s", "String"), P("find", "String"), P("start", "Long", true, Lm1)),
        F("UCase$", "String", P("s", "String")),
        F("LCase$", "String", P("s", "String")),
        F("Trim$", "String", P("s", "String")),
        F("LTrim$", "String", P("s", "String")),
        F("RTrim$", "String", P("s", "String")),
        F("Space$", "String", P("n", "Long")),
        F("String$", "String", P("n", "Long"), P("c", "scalar")),
        F("Replace", "String", P("s", "String"), P("find", "String"), P("repl", "String"), P("start", "Long", true, L1), P("count", "Long", true, Lm1)),
        F("Asc", "Long", P("s", "String")),
        F("Chr$", "String", P("n", "Long")),
        F("Str$", "String", P("x", "numeric")),
        F("Val", "Double", P("s", "String")),
        F("Hex$", "String", P("n", "Long")),
        F("Oct$", "String", P("n", "Long")),
        F("Abs", "numeric", P("x", "numeric")),
        F("Sgn", "Integer", P("x", "numeric")),
        F("Int", "numeric", P("x", "numeric")),
        F("Fix", "numeric", P("x", "numeric")),
        F("Round", "numeric", P("x", "numeric"), P("digits", "Long", true, L0)),
        F("Sqr", "Double", P("x", "Double")),
        F("Sin", "Double", P("x", "Double")),
        F("Cos", "Double", P("x", "Double")),
        F("Tan", "Double", P("x", "Double")),
        F("Atn", "Double", P("x", "Double")),
        F("Log", "Double", P("x", "Double")),
        F("Exp", "Double", P("x", "Double")),
        F("CByte", "Byte", P("x", "scalar")),
        F("CInt", "Integer", P("x", "scalar")),
        F("CLng", "Long", P("x", "scalar")),
        F("CSng", "Single", P("x", "scalar")),
        F("CDbl", "Double", P("x", "scalar")),
        F("CBool", "Boolean", P("x", "scalar")),
        F("CStr", "String", P("x", "scalar")),
        F("Rnd", "Single"),
        F("LBound", "Long", P("a", "array"), P("d", "Long", true, L1)),
        F("UBound", "Long", P("a", "array"), P("d", "Long", true, L1)),
        F("LoadCharacter", "Character", P("id", "String")),
        F("HostCharacter", "Character", P("name", "String")),
        F("HostObject", null, P("name", "String")),
        F("LoadResource", "Resource", P("id", "String")),
        F("LoadResString", "String", P("id", "String")),
        new("Randomize", ScriptSymbolKind.BuiltinSub) { Parameters = [P("seed", "Long", true)] },
        new("Pi", ScriptSymbolKind.BuiltinConstant) { Type = "Double" },
        new("vbCrLf", ScriptSymbolKind.BuiltinConstant) { Type = "String" },
        new("vbLf", ScriptSymbolKind.BuiltinConstant) { Type = "String" },
        new("vbTab", ScriptSymbolKind.BuiltinConstant) { Type = "String" },
        new("Err", ScriptSymbolKind.BuiltinObject),
        .. new[] { "Byte", "Integer", "Long", "Single", "Double", "Boolean", "String", "Character", "Resource" }.Select(t => new ScriptSymbol(t, ScriptSymbolKind.BuiltinType)),
    ];

    /// <summary>The built-in name a written name denotes (with or without <c>$</c>, ignoring case), or null.</summary>
    public static ScriptSymbol? Builtin(string written)
    {
        string name = written.TrimEnd('$');
        foreach (var b in Builtins)
            if (string.Equals(b.Name.TrimEnd('$'), name, StringComparison.OrdinalIgnoreCase)) return b;
        return null;
    }

    public static readonly IReadOnlyList<ScriptSymbol> ErrMembers =
    [
        new("Number", ScriptSymbolKind.Property) { Type = "Long", Container = "Err", IsWritable = false },
        new("Description", ScriptSymbolKind.Property) { Type = "String", Container = "Err", IsWritable = false },
        new("Source", ScriptSymbolKind.Property) { Type = "String", Container = "Err", IsWritable = false },
        new("Clear", ScriptSymbolKind.Method) { Container = "Err", Parameters = [], IsRequest = false },
        new("Raise", ScriptSymbolKind.Method) { Container = "Err", Parameters = [P("number", "Long"), P("source", "String", true), P("description", "String", true)], IsRequest = false },
    ];

    public static ScriptSymbol? ErrMember(string name) => ErrMembers.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));

    static ScriptSymbol Member(ObjectMember m, string container) => new(m.Name, m.Kind switch
    {
        MemberKind.Method => ScriptSymbolKind.Method,
        MemberKind.Function => ScriptSymbolKind.Function,
        _ => ScriptSymbolKind.Property,
    })
    {
        Container = container,
        Type = m.ValueType?.Name,
        Parameters = m.Kind == MemberKind.Property ? null : [.. m.Parameters.Select(p => P(p.Name, p.Type.Name, p.IsOptional, p.Default))],
        IsWritable = m.Kind == MemberKind.Property ? m.IsWritable : null,
        IsRequest = m.Kind == MemberKind.Method ? m.IsRequest : null,
    };

    static ScriptSymbol EventMember(string name, string container, IEnumerable<ScriptSymbolParameter> parameters) =>
        new(name, ScriptSymbolKind.Event) { Container = container, Parameters = [.. parameters] };

    public static readonly IReadOnlyList<ScriptSymbol> CharacterMembers =
    [
        .. MemberCatalog.Character.Select(m => Member(m, "Character")),
        .. MemberCatalog.CharacterEvents.Select(e => EventMember(e, "Character", [])),
    ];

    public static readonly IReadOnlyList<ScriptSymbol> ResourceMembers = [.. MemberCatalog.Resource.Select(m => Member(m, "Resource"))];

    public static IReadOnlyList<ScriptSymbol> InterfaceMembers(ScriptInterfaceDescription description)
    {
        var type = ObjectType.Host(description.Name, description);
        var list = new List<ScriptSymbol>();
        foreach (var m in description.Members) if (MemberCatalog.Find(type, m.Name) is { } member) list.Add(Member(member, description.Name));
        foreach (var e in description.Events) list.Add(EventMember(e.Name, description.Name, e.Parameters.Select(p => P(p.Name, ScalarType.Of(p.Type).Name))));
        return list;
    }

    /// <summary>The member symbol of a resolved object member, from the member lists of the model.</summary>
    public static ScriptSymbol? MemberSymbol(ObjectMember member, IReadOnlyDictionary<string, IReadOnlyList<ScriptSymbol>> members)
    {
        string container = member.Owner switch { ObjectKind.Character => "Character", ObjectKind.Resource => "Resource", _ => member.Interface ?? "" };
        return members.TryGetValue(container.ToUpperInvariant(), out var list)
            ? list.FirstOrDefault(s => s.Kind != ScriptSymbolKind.Event && string.Equals(s.Name, member.Name, StringComparison.OrdinalIgnoreCase))
            : null;
    }
}
