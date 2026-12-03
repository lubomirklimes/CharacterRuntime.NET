using CharacterRuntime.Script.Syntax;
using CharacterRuntime.Script.Values;
using static CharacterRuntime.Script.ScriptDiagnosticCodes;

namespace CharacterRuntime.Script.Binding;

/// <summary>
/// Binding and static validation (CharacterScript.md §5–§12, §16.3, §17): resolves every name, type, member and label, inserts every
/// conversion, evaluates constant expressions, checks the static rules and, with an environment, resolves characters, resources and
/// host interfaces. Produces a <see cref="BoundProgram"/> and the static and resolution diagnostics. Never executes script code.
/// This file holds the module-level declarations; statements, expressions, calls and analyses are in the other parts.
/// </summary>
internal sealed partial class Binder
{
    readonly ScriptSyntaxTree tree;
    readonly ScriptEnvironment? env;
    readonly ScriptLimits limits;
    /// <summary>The storage limits of the static checks are always the defaults (§17, §17.1): a host's lowered or raised storage
    /// limits apply at <c>createInstance</c> (<c>limit-exceeded</c>) and at run time (error 7).</summary>
    static ScriptLimits StaticStorage => ScriptLimits.Default;
    readonly List<ScriptDiagnostic> diagnostics = [];

    readonly Dictionary<string, Symbol> module = new(StringComparer.OrdinalIgnoreCase);
    readonly List<VariableSymbol> moduleVariables = [];
    readonly List<VariableSymbol> staticVariables = [];
    readonly List<RecordType> records = [];
    readonly Dictionary<RecordType, int> recordStates = [];
    readonly List<ProcedureSymbol> procedures = [];
    readonly List<EventSymbol> events = [];
    readonly List<ConstantSymbol> constants = [];
    readonly Dictionary<string, ObjectType> hostTypes = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<(VariableSymbol, string), EventKind> eventKinds = [];
    readonly Dictionary<EventKind, ProcedureSymbol> handlers = [];
    readonly Dictionary<int, BoundStatement> statementsById = [];
    bool uncheckedMembers;
    /// <summary>True while binding a <c>Const</c> value, a declared array bound or an <c>Optional</c> default: the only places where a
    /// failing constant expression is <c>constant-error</c> (decision I.5); elsewhere it is evaluated, and fails, at run time.</summary>
    bool constantContext;
    /// <summary>Fixed-size array types already reported as invalid (more than 8 dimensions): indexing them gives no follow-on.</summary>
    readonly HashSet<ArrayType> invalidArrays = [];

    /// <summary>The statement being bound (for the statement id of diagnostics).</summary>
    ScriptNode? currentStatement;
    /// <summary>The procedure being bound; null at module level.</summary>
    ProcedureSymbol? proc;

    Binder(ScriptSyntaxTree tree, ScriptEnvironment? env) { this.tree = tree; this.env = env; limits = tree.Limits; }

    /// <summary>Binds a tree. The diagnostics are the static and resolution diagnostics only (the caller adds parse diagnostics).</summary>
    public static BoundProgram Bind(ScriptSyntaxTree tree, ScriptEnvironment? environment, out List<ScriptDiagnostic> diagnostics)
    {
        var binder = new Binder(tree, environment);
        var program = binder.Run();
        diagnostics = binder.diagnostics;
        return program;
    }

    /// <summary>Binds a tree and collects its facts (CharacterPack.md §12.2).</summary>
    public static BoundProgram Bind(ScriptSyntaxTree tree, ScriptEnvironment? environment, out List<ScriptDiagnostic> diagnostics, out ScriptFacts facts)
    {
        var binder = new Binder(tree, environment);
        var program = binder.Run();
        diagnostics = binder.diagnostics;
        facts = binder.Facts();
        return program;
    }

    ScriptFacts Facts() => new()
    {
        VersionMajor = tree.Root.Version?.Major,
        VersionMinor = tree.Root.Version?.Minor,
        Entries = [.. procedures.Where(p => p.IsEntry).Select(p => new ScriptEntryFact(p.Name, [.. p.Parameters.Select(x =>
            new ScriptParameterFact(x.Name, ((ScalarType)x.Type).Scalar, x.Passing == ParameterPassing.ByRef, x.IsOptional, x.Default))]))],
        CharacterIds = loadCharacterIds, ResourceIds = loadResourceIds, ResStringIds = loadResStringIds, HostCharacters = hostCharacterNames,
        HostObjects = [.. hostObjects.Select(h => new ScriptHostObjectDescription(h.Name, h.Interface))],
        Events = [.. events.Select(e => new ScriptEventFact(e.Name, [.. e.Parameters.Select(x => new ScriptParameterFact(x.Name, x.Type.Scalar))]))],
        ObservedEvents = [.. eventKinds.Values.Where(observed.Contains).Select(k => new ScriptObservedEventFact(k.Source.Name, k.Event, handlers.ContainsKey(k)))],
    };

    BoundProgram Run()
    {
        DeclareModule();
        foreach (var r in records) ResolveRecord(r);
        ResolveModuleVariables();
        foreach (var c in constants) EvaluateConstant(c);
        foreach (var e in events) ResolveEvent(e);
        foreach (var p in procedures) ResolveSignature(p);
        foreach (var p in procedures) ResolveHandler(p);
        foreach (var p in procedures) BindProcedure(p);
        Analyze();
        CheckStaticLimits();
        return new BoundProgram
        {
            Tree = tree, ModuleVariables = moduleVariables, StaticVariables = staticVariables, Procedures = procedures, Records = records,
            Events = events, ObservedEvents = [.. eventKinds.Values.Where(k => observed.Contains(k))], Handlers = handlers,
            ModuleCells = ModuleCells(), HasErrors = diagnostics.Any(d => d.IsError) || tree.HasErrors, HasUncheckedMembers = uncheckedMembers,
            StatementsById = statementsById,
        };
    }

    // ───────────────────────────── diagnostics ─────────────────────────────

    void Report(string code, SourceSpan span, string message, IReadOnlyList<SourceSpan>? related = null) =>
        diagnostics.Add(new(code, ScriptDiagnosticSeverity.Error, span, message, StatementIdOf(currentStatement), related));

    void Report(string code, ScriptSyntaxElement at, string message, IReadOnlyList<SourceSpan>? related = null) => Report(code, at.Span, message, related);

    void Warn(string code, ScriptSyntaxElement at, string message) =>
        diagnostics.Add(new(code, ScriptDiagnosticSeverity.Warning, at.Span, message, StatementIdOf(currentStatement)));

    static int? StatementIdOf(ScriptNode? node)
    {
        for (var n = node; n is not null; n = n.Parent) if (n.StatementId >= 0) return n.StatementId;
        return null;
    }

    // ───────────────────────────── names ─────────────────────────────

    /// <summary>Names of the language that scripts cannot declare (§11, §6.1): built-in functions, constants, <c>Err</c> and the
    /// built-in object types. Declaring one is <c>shadowed-name</c>.</summary>
    internal static readonly HashSet<string> BuiltinNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Len", "Left", "Right", "Mid", "InStr", "InStrRev", "UCase", "LCase", "Trim", "LTrim", "RTrim", "Space", "Replace", "Asc", "Chr",
        "Str", "Val", "Hex", "Oct", "Abs", "Sgn", "Int", "Fix", "Round", "Sqr", "Sin", "Cos", "Tan", "Atn", "Log", "Exp",
        "CByte", "CInt", "CLng", "CSng", "CDbl", "CBool", "CStr", "Rnd", "Randomize", "LBound", "UBound",
        "LoadCharacter", "HostCharacter", "HostObject", "LoadResource", "LoadResString", "Pi", "vbCrLf", "vbLf", "vbTab", "Err",
        "Character", "Resource",
    };

    /// <summary>Declares a module-level name (§5.1: unique per scope).</summary>
    bool DeclareModuleName(ScriptToken name, Symbol symbol)
    {
        if (BuiltinNames.Contains(name.Text))
        {
            Report(DuplicateDeclaration, name, $"'{name.Text}' is a built-in name and cannot be declared (CharacterScript.md §4.3, decision H.1).");
            return false;
        }
        if (module.TryGetValue(name.Text, out var existing))
        {
            Report(DuplicateDeclaration, name, $"'{name.Text}' is already declared in this module (CharacterScript.md §5.1).", [existing.Span]);
            return false;
        }
        module.Add(name.Text, symbol);
        return true;
    }

    /// <summary>Declares a procedure-level name: unique in the procedure and not repeating a module-level name (§5.1 <c>shadowed-name</c>).</summary>
    bool DeclareLocalName(ProcedureSymbol p, ScriptToken name, Symbol symbol)
    {
        if (BuiltinNames.Contains(name.Text))
        {
            Report(DuplicateDeclaration, name, $"'{name.Text}' is a built-in name and cannot be declared (CharacterScript.md §4.3, decision H.1).");
            return false;
        }
        if (module.TryGetValue(name.Text, out var outer))
        {
            Report(ShadowedName, name, $"'{name.Text}' repeats a module-level name; choose another name (CharacterScript.md §5.1).", [outer.Span]);
            return false;
        }
        if (p.Scope.TryGetValue(name.Text, out var existing))
        {
            Report(DuplicateDeclaration, name, $"'{name.Text}' is already declared in this procedure (CharacterScript.md §5.1).", [existing.Span]);
            return false;
        }
        p.Scope.Add(name.Text, symbol);
        return true;
    }

    Symbol? Lookup(string name)
    {
        if (proc is not null && proc.Scope.TryGetValue(name, out var local)) return local;
        return module.GetValueOrDefault(name);
    }

    // ───────────────────────────── module declarations ─────────────────────────────

    void DeclareModule()
    {
        foreach (var member in tree.Root.Members)
        {
            currentStatement = member;
            switch (member)
            {
                case TypeDeclaration t:
                    var record = new RecordType(t.Name.Text, t, records.Count);
                    if (records.Count == limits.MaxRecordTypes) Report(LimitExceeded, t.Name, $"At most {limits.MaxRecordTypes} record types are allowed (CharacterScript.md §17).");
                    records.Add(record);
                    DeclareModuleName(t.Name, new RecordSymbol(t.Name.Text, t.Name.Span, record));
                    break;
                case ProcedureDeclaration p:
                    var procedure = new ProcedureSymbol(p.Name.Text, p.Name.Span, p);
                    if (procedures.Count == limits.MaxProcedures) Report(LimitExceeded, p.Name, $"At most {limits.MaxProcedures} procedures are allowed (CharacterScript.md §17).");
                    procedures.Add(procedure);
                    DeclareModuleName(p.Name, procedure);
                    break;
                case EventDeclaration e:
                    var ev = new EventSymbol(e.Name.Text, e.Name.Span, e);
                    events.Add(ev);
                    DeclareModuleName(e.Name, ev);
                    break;
                case ConstStatement c:
                    foreach (var d in c.Constants)
                    {
                        var constant = new ConstantSymbol(d.Name.Text, d.Name.Span, d, null);
                        constants.Add(constant);
                        DeclareModuleName(d.Name, constant);
                    }
                    break;
                case DimStatement dim:
                    foreach (var v in dim.Variables)
                    {
                        var variable = new VariableSymbol(v.Name.Text, v.Name.Span, VariableKind.Module, ErrorType.Instance, null, v) { IsWithEvents = dim.WithEvents };
                        if (moduleVariables.Count == limits.MaxModuleVariables) Report(LimitExceeded, v.Name, $"At most {limits.MaxModuleVariables} module variables are allowed (CharacterScript.md §17).");
                        variable.Slot = moduleVariables.Count;
                        moduleVariables.Add(variable);
                        DeclareModuleName(v.Name, variable);
                    }
                    break;
            }
        }
        currentStatement = null;
    }

    void ResolveModuleVariables()
    {
        foreach (var v in moduleVariables)
        {
            var d = (VariableDeclarator)v.Declaration;
            currentStatement = d.Parent;
            v.Type = DeclaredType(d.Name, d.TypeName, d.Bounds);
            if (v.IsWithEvents) CheckWithEventsType(v, d);
        }
        currentStatement = null;
    }

    /// <summary><c>Dim WithEvents x As T</c>: T is <c>Character</c> or a host interface type with events (§5.1, §9.5).</summary>
    void CheckWithEventsType(VariableSymbol v, VariableDeclarator d)
    {
        if (v.Type.IsLenient) return;
        if (v.Type is ObjectType { Kind: ObjectKind.Character }) return;
        if (v.Type is ObjectType { Kind: ObjectKind.Host } host)
        {
            if (host.Interface is { Events.Count: 0 })
                Report(TypeMismatch, d.TypeName ?? d.Name, $"WithEvents needs an interface with events; '{host.Name}' has none (CharacterScript.md §9.5).");
            return;
        }
        Report(TypeMismatch, d.TypeName ?? d.Name, "WithEvents variables have the type Character or a host interface type with events (CharacterScript.md §5.1, §9.5).");
    }

    // ───────────────────────────── types ─────────────────────────────

    /// <summary>The type named by <c>As T</c> (§6.1); <c>missing-type</c> when there is no <c>As</c> clause (§5.1).</summary>
    BoundType ResolveType(ScriptToken name, ScriptToken? typeName)
    {
        if (typeName is null)
        {
            Report(MissingType, name, $"'{name.Text}' needs an explicit type: add 'As Type' (CharacterScript.md §5.1).");
            return ErrorType.Instance;
        }
        if (typeName.IsKeyword)
        {
            if (TypeFacts.ScalarFromKeyword(typeName.Kind) is { } scalar) return scalar;
            Report(UnknownType, typeName, $"'{typeName.Text}' is not a type (CharacterScript.md §6.1).");
            return ErrorType.Instance;
        }
        string text = typeName.Text;
        if (text.Equals("Character", StringComparison.OrdinalIgnoreCase)) { NoteBuiltin(typeName, "Character"); return ObjectType.Character; }
        if (text.Equals("Resource", StringComparison.OrdinalIgnoreCase)) { NoteBuiltin(typeName, "Resource"); return ObjectType.Resource; }
        if (module.TryGetValue(text, out var symbol))
        {
            Note(typeName, symbol as RecordSymbol);
            if (symbol is RecordSymbol r) { ResolveRecord(r.Type); return r.Type; }
            Report(UnknownType, typeName, $"'{text}' is not a type (CharacterScript.md §6.1).", [symbol.Span]);
            return ErrorType.Instance;
        }
        if (BuiltinNames.Contains(text) || proc?.Scope.ContainsKey(text) == true)
        {
            Report(UnknownType, typeName, $"'{text}' is not a type (CharacterScript.md §6.1).");
            return ErrorType.Instance;
        }
        return HostType(typeName);
    }

    /// <summary>Any other name is a host interface type (§10.2, decision J.1): when the environment lists interface descriptions (even
    /// none) one must describe it, else <c>unknown-type</c>; when it lists none the type is unchecked (<c>unchecked-member</c>).</summary>
    BoundType HostType(ScriptToken typeName)
    {
        if (hostTypes.TryGetValue(typeName.Text, out var known)) return known;
        ScriptInterfaceDescription? description = null;
        if (env?.Interfaces is { } interfaces)
        {
            description = interfaces.FirstOrDefault(i => string.Equals(i.Name, typeName.Text, StringComparison.OrdinalIgnoreCase));
            if (description is null)
            {
                Report(UnknownType, typeName, $"'{typeName.Text}' is neither a type of the language, a record type nor an interface the environment describes (CharacterScript.md §6.1, §10.2, decision J.1).");
                return ErrorType.Instance;
            }
        }
        var type = ObjectType.Host(typeName.Text, description);
        hostTypes[typeName.Text] = type;
        return type;
    }

    /// <summary>The type of a declared variable or field: the element type, or a fixed-size array with constant bounds, or a dynamic
    /// array (§5.2).</summary>
    BoundType DeclaredType(ScriptToken name, ScriptToken? typeName, IReadOnlyList<ArrayBound>? bounds)
    {
        var element = ResolveType(name, typeName);
        if (bounds is null) return element;
        if (bounds.Count == 0) return new ArrayType(element, false, null);
        return FixedArray(element, bounds, name);
    }

    ArrayType FixedArray(BoundType element, IReadOnlyList<ArrayBound> bounds, ScriptToken name) => FixedArray(element, bounds, name, out _);

    /// <summary>A fixed-size array type; <paramref name="oversize"/> when it exceeds the per-array element limit (reported at the
    /// declared name). An invalid array (bounds, more than 8 dimensions, size) has no bounds, so uses of it give no follow-ons.</summary>
    ArrayType FixedArray(BoundType element, IReadOnlyList<ArrayBound> bounds, ScriptToken name, out bool oversize)
    {
        oversize = false;
        if (bounds.Count > 8)
        {
            Report(LimitExceeded, name, "An array has at most 8 dimensions (CharacterScript.md §5.2, §17).");
            var invalid = new ArrayType(element, true, null);
            invalidArrays.Add(invalid);
            return invalid;
        }
        var values = new List<(int, int)>();
        bool valid = true;
        bool savedContext = constantContext;
        constantContext = true;
        foreach (var b in bounds)
        {
            int lower = b.Lower is null ? 0 : ConstantLong(b.Lower, ref valid);
            int upper = ConstantLong(b.Upper, ref valid);
            if (valid && upper < lower)
            {
                Report(ConstantError, b, $"The upper bound {upper} is below the lower bound {lower} (CharacterScript.md §5.2).");
                valid = false;
            }
            values.Add((lower, upper));
        }
        constantContext = savedContext;
        if (!valid) return new ArrayType(element, true, null);
        var type = new ArrayType(element, true, values);
        if (type.ElementCount > StaticStorage.MaxArrayElements)
        {
            oversize = true;
            Report(LimitExceeded, name, $"The array has {type.ElementCount} elements; one array may have at most {StaticStorage.MaxArrayElements} (CharacterScript.md §17, decision B.6).");
            return new ArrayType(element, true, null);
        }
        return type;
    }

    /// <summary>A constant expression converted to Long (§5.2 bounds).</summary>
    int ConstantLong(ScriptExpression expression, ref bool valid)
    {
        var bound = BindValue(expression);
        if (bound.Type.IsLenient) { valid = false; return 0; }
        if (!bound.Type.IsNumeric())
        {
            Report(TypeMismatch, expression, $"An array bound is a number, not {bound.Type.Name} (CharacterScript.md §5.2).");
            valid = false; return 0;
        }
        var converted = Convert(bound, ScalarType.Long, expression);
        if (RequireConstant(converted, expression) is { } value) return value.AsLong;
        valid = false;
        return 0;
    }

    /// <summary>The value of a constant expression (§5.1), or null after <c>constant-required</c> (or an earlier error).</summary>
    ScriptValue? RequireConstant(BoundExpression bound, ScriptNode at)
    {
        if (bound.Constant is { } value) return value;
        if (!bound.Type.IsLenient)
            Report(ConstantRequired, at, "A constant expression is required here: literals, constants, operators, Pi and Chr$, Len, Abs, CByte, CInt, CLng, CSng, CDbl (CharacterScript.md §5.1).");
        return null;
    }

    // ───────────────────────────── records ─────────────────────────────

    /// <summary>Resolves the fields of a record (§5.3): types, duplicates, recursion (<c>recursive-type</c>) and cells (decision B.6).</summary>
    void ResolveRecord(RecordType record)
    {
        int state = recordStates.GetValueOrDefault(record);
        if (state != 0) return;
        recordStates[record] = 1;
        var saved = currentStatement; var savedProc = proc;
        currentStatement = record.Declaration; proc = null;
        var names = new Dictionary<string, FieldDeclarator>(StringComparer.OrdinalIgnoreCase);
        bool oversize = false;
        foreach (var f in record.Declaration.Fields)
        {
            if (names.TryGetValue(f.Name.Text, out var first))
            {
                Report(DuplicateDeclaration, f.Name, $"The record already has a field '{f.Name.Text}' (CharacterScript.md §5.3).", [first.Name.Span]);
                continue;
            }
            names.Add(f.Name.Text, f);
            if (record.Fields.Count == limits.MaxRecordFields) Report(LimitExceeded, f.Name, $"A record has at most {limits.MaxRecordFields} fields (CharacterScript.md §17).");
            var element = FieldElementType(record, f);
            bool fieldOversize = false;
            var type = f.Bounds is null || element.IsLenient && element is ErrorType ? element : FixedArray(element, f.Bounds, f.Name, out fieldOversize);
            oversize |= fieldOversize;
            record.Add(new RecordField(f.Name.Text, record.Fields.Count, type, f));
        }
        long cells = 0;
        foreach (var f in record.Fields) cells = Math.Min(long.MaxValue / 2, cells + Math.Min(long.MaxValue / 4, f.Type.Cells));
        record.CellCount = cells;
        // §16.3: a record over the cell limit is reported at the type name (and each oversize field, above)
        if (cells > StaticStorage.MaxStorageCells || oversize)
            Report(LimitExceeded, record.Declaration.Name, $"A value of this record occupies {cells} storage cells; at most {StaticStorage.MaxStorageCells} are allowed (decision B.6).");
        recordStates[record] = 2;
        currentStatement = saved; proc = savedProc;
    }

    BoundType FieldElementType(RecordType record, FieldDeclarator f)
    {
        if (f.TypeName is { IsKeyword: false } typeName && module.TryGetValue(typeName.Text, out var symbol) && symbol is RecordSymbol inner)
        {
            Note(typeName, inner);
            // §16.3, decision I.3: every field on a cycle (its record type leads back to the field's record) is reported at the field
            if (Reaches(inner.Type.Declaration, record.Declaration, []))
            {
                Report(RecursiveType, f.Name, $"The record '{record.Name}' contains itself through the field '{f.Name.Text}' of type '{inner.Name}' (CharacterScript.md §5.3).");
                return ErrorType.Instance;
            }
            ResolveRecord(inner.Type);
            return inner.Type;
        }
        return ResolveType(f.Name, f.TypeName);
    }

    /// <summary>True when the record declaration <paramref name="from"/> contains <paramref name="target"/> through its fields
    /// (directly, nested, or as the element type of a fixed-size array field), judged on the declarations.</summary>
    bool Reaches(TypeDeclaration from, TypeDeclaration target, HashSet<TypeDeclaration> visited)
    {
        if (ReferenceEquals(from, target)) return true;
        if (!visited.Add(from)) return false;
        foreach (var f in from.Fields)
            if (f.TypeName is { IsKeyword: false } t && module.TryGetValue(t.Text, out var s) && s is RecordSymbol r && Reaches(r.Type.Declaration, target, visited))
                return true;
        return false;
    }

    // ───────────────────────────── constants ─────────────────────────────

    /// <summary>Evaluates a <c>Const</c> (§5.1): a scalar type, a constant expression converted as for assignment; a cycle or a run-time
    /// error during evaluation is <c>constant-error</c>.</summary>
    void EvaluateConstant(ConstantSymbol c)
    {
        if (c.State == 2) return;
        if (c.State == 1)
        {
            Report(ConstantError, c.Declaration.Name, $"The constant '{c.Name}' depends on itself (CharacterScript.md §5.1).");
            return;
        }
        c.State = 1;
        var saved = currentStatement; var savedProc = proc;
        currentStatement = c.Declaration.Parent; proc = c.Procedure;
        var type = ResolveType(c.Declaration.Name, c.Declaration.TypeName);
        if (!type.IsLenient && type is not ScalarType)
        {
            Report(TypeMismatch, c.Declaration.TypeName!, "A constant has a scalar type (CharacterScript.md §5.1).");
            type = ErrorType.Instance;
        }
        c.Type = type;
        bool savedContext = constantContext;
        constantContext = true;
        var value = BindValue(c.Declaration.Value);
        if (!type.IsLenient)
        {
            var converted = ConvertAssignment(value, type, c.Declaration.Value, "the constant's value");
            c.Value = RequireConstant(converted, c.Declaration.Value);
        }
        constantContext = savedContext;
        currentStatement = saved; proc = savedProc;
        c.State = 2;
    }

    // ───────────────────────────── events ─────────────────────────────

    /// <summary><c>Event Name(ByVal p As T, …)</c> (§9.5): scalar parameters, unique names, at most 16.</summary>
    void ResolveEvent(EventSymbol e)
    {
        currentStatement = e.Declaration;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in e.Declaration.Parameters)
        {
            if (!names.Add(p.Name.Text)) Report(DuplicateDeclaration, p.Name, $"The event already has a parameter '{p.Name.Text}'.");
            if (names.Count == limits.MaxParameters + 1) Report(LimitExceeded, p.Name, $"At most {limits.MaxParameters} parameters are allowed (CharacterScript.md §17).");
            var type = ResolveType(p.Name, p.TypeName);
            if (type is ScalarType scalar) e.Parameters.Add((p.Name.Text, scalar));
            else
            {
                if (!type.IsLenient) Report(TypeMismatch, p.TypeName ?? p.Name, "Event parameters are scalars (CharacterScript.md §5.1, §9.5).");
                e.Parameters.Add((p.Name.Text, ScalarType.Long));
            }
        }
        currentStatement = null;
    }

    // ───────────────────────────── procedures ─────────────────────────────

    /// <summary>Parameters, return type, entry status (§3.2, §7.3, §7.4).</summary>
    void ResolveSignature(ProcedureSymbol p)
    {
        var d = p.Declaration;
        currentStatement = d; proc = p;
        if (d.Parameters.Count > limits.MaxParameters)
            Report(LimitExceeded, d.Tokens().First(), $"A procedure has at most {limits.MaxParameters} parameters (CharacterScript.md §17).");
        foreach (var pd in d.Parameters)
        {
            var element = ResolveType(pd.Name, pd.TypeName);
            var variable = new VariableSymbol(pd.Name.Text, pd.Name.Span, VariableKind.Parameter, element, p, pd)
            {
                ParameterIndex = p.Parameters.Count, IsOptional = pd.IsOptional,
                Passing = pd.IsArray ? ParameterPassing.Array : pd.IsByVal ? ParameterPassing.ByVal : ParameterPassing.ByRef,
            };
            if (pd.IsArray)
            {
                variable.Type = new ArrayType(element, null, null);
                if (pd.IsByVal) Report(ArrayByVal, pd.Passing!, "Array parameters are always passed by reference: remove ByVal (CharacterScript.md §5.2).");
            }
            else if (element is RecordType && pd.IsByVal)
                Report(RecordByVal, pd.Passing!, "Records are passed by reference only: remove ByVal (CharacterScript.md §5.3).");
            if (pd.IsOptional) ResolveDefault(variable, pd);
            DeclareLocalName(p, pd.Name, variable);
            p.Parameters.Add(variable);
            variable.Slot = p.FrameSlots.Count;
            p.FrameSlots.Add(variable);
        }
        if (d is FunctionProcedure f)
        {
            p.ReturnType = ResolveType(f.Name, f.ReturnType);   // decision J.2: the same rule as variable types
            p.Result = new VariableSymbol(f.Name.Text, f.Name.Span, VariableKind.FunctionResult, p.ReturnType, p, f) { Slot = p.FrameSlots.Count };
            p.FrameSlots.Add(p.Result);
        }
        if (d.IsPublic)
        {
            if (d is FunctionProcedure)
                Report(InvalidEntry, d.Access!, "Entry points return no value: a Public Function is not allowed; make it Private, or a Public Sub that raises an event (CharacterScript.md §3.2).");
            else if (p.Parameters.FirstOrDefault(x => x.Type is not ScalarType && !x.Type.IsLenient) is { } bad)
                Report(InvalidEntry, ((ParameterDeclaration)bad.Declaration).Name, "Entry point parameters have scalar types (CharacterScript.md §3.2).");
            else p.IsEntry = true;
        }
        currentStatement = null; proc = null;
    }

    /// <summary>The default of an <c>Optional</c> parameter: a constant expression converted as for assignment; <c>Nothing</c> for object
    /// parameters; arrays and records cannot be optional (§7.3).</summary>
    void ResolveDefault(VariableSymbol variable, ParameterDeclaration pd)
    {
        if (pd.Default is null) return;
        if (variable.Type is ArrayType or RecordType)
        {
            Report(TypeMismatch, pd.Name, "Array and record parameters cannot be Optional (CharacterScript.md §7.3).");
            return;
        }
        if (variable.Type is ObjectType)
        {
            if (pd.Default is not LiteralExpression { Token.Kind: ScriptTokenKind.Nothing })
                Report(TypeMismatch, pd.Default, "The default of an optional object parameter is Nothing (CharacterScript.md §7.3).");
            return;
        }
        bool savedContext = constantContext;
        constantContext = true;
        var bound = BindValue(pd.Default);
        if (!variable.Type.IsLenient)
            variable.Default = RequireConstant(ConvertAssignment(bound, variable.Type, pd.Default, "the default value"), pd.Default);
        constantContext = savedContext;
    }

    /// <summary>Event handlers (§9.5): <c>Private Sub var_Event(ByVal …)</c> where <c>var</c> is a module <c>WithEvents</c> variable
    /// (the longest matching name). Other procedures with an underscore are ordinary procedures.</summary>
    void ResolveHandler(ProcedureSymbol p)
    {
        var d = p.Declaration;
        VariableSymbol? source = null;
        foreach (var v in moduleVariables)
        {
            if (!v.IsWithEvents || p.Name.Length <= v.Name.Length + 1) continue;
            if (!p.Name.StartsWith(v.Name + "_", StringComparison.OrdinalIgnoreCase)) continue;
            if (source is null || v.Name.Length > source.Name.Length) source = v;
        }
        if (source is null || source.Type is not ObjectType type) return;
        currentStatement = d;
        source.Referenced = true;
        string eventName = p.Name[(source.Name.Length + 1)..];
        var known = MemberCatalog.Events(type);
        IReadOnlyList<ScalarType> parameterTypes;
        if (known is null)
        {
            uncheckedMembers = true;
            Warn(UncheckedMember, d.Name, $"The interface '{type.Name}' is not described: the event '{eventName}' is not checked (CharacterScript.md §10.2).");
            parameterTypes = [.. p.Parameters.Select(x => x.Type as ScalarType ?? ScalarType.Long)];
        }
        else if (known.FirstOrDefault(e => e.Name.Equals(eventName, StringComparison.OrdinalIgnoreCase)) is { Name: not null } match)
        {
            eventName = match.Name;
            parameterTypes = match.Parameters;
        }
        else
        {
            Report(UnknownMember, d.Name, $"'{type.Name}' has no event '{eventName}' (CharacterScript.md §8.3, §10.2).");
            currentStatement = null;
            return;
        }
        var kind = Intern(source, eventName, parameterTypes);
        p.HandledEvent = kind;
        observed.Add(kind);
        if (!handlers.TryAdd(kind, p)) Report(DuplicateDeclaration, d.Name, $"The event {kind} already has a handler.");
        string? problem = null;
        if (d is FunctionProcedure) problem = "a handler is a Sub";
        else if (d.IsPublic) problem = "a handler is Private (it is never an entry point)";
        else if (p.Parameters.Count != parameterTypes.Count) problem = $"the event has {parameterTypes.Count} parameter(s)";
        else
        {
            for (int i = 0; i < parameterTypes.Count && problem is null; i++)
            {
                var pd = (ParameterDeclaration)p.Parameters[i].Declaration;
                if (!pd.IsByVal || pd.IsOptional || pd.IsArray) problem = $"parameter {i + 1} must be declared ByVal";
                else if (!p.Parameters[i].Type.IsLenient && !TypeFacts.SameType(p.Parameters[i].Type, parameterTypes[i])) problem = $"parameter {i + 1} has the type {parameterTypes[i].Name}";
            }
        }
        if (problem is not null)
            Report(HandlerSignature, d.Name, $"The handler of {kind} does not match the event: {problem}. Write Private Sub {source.Name}_{eventName}({string.Join(", ", parameterTypes.Select((t, i) => $"ByVal Arg{i + 1} As {t.Name}"))}) (CharacterScript.md §9.5).");
        currentStatement = null;
    }

    EventKind Intern(VariableSymbol source, string eventName, IReadOnlyList<ScalarType> parameterTypes)
    {
        var key = (source, eventName.ToUpperInvariant());
        if (!eventKinds.TryGetValue(key, out var kind)) eventKinds[key] = kind = new EventKind(source, eventName, parameterTypes);
        return kind;
    }

    readonly HashSet<EventKind> observed = [];

    // ───────────────────────────── storage (decision B.6) ─────────────────────────────

    long ModuleCells()
    {
        long total = 0;
        foreach (var v in moduleVariables) total = SaturatingAdd(total, v.Type.Cells);
        foreach (var v in staticVariables) total = SaturatingAdd(total, v.Type.Cells);
        return total;
    }

    static long SaturatingAdd(long a, long b) => a > long.MaxValue - b ? long.MaxValue : a + b;

    /// <summary>The static limits of §17 that are not checked where the declarations are bound, and the module storage limit of B.6.</summary>
    void CheckStaticLimits()
    {
        currentStatement = null;
        if (tree.Statements.Count > limits.MaxStatements)
            Report(LimitExceeded, tree.Statements[limits.MaxStatements], $"A script has at most {limits.MaxStatements} statements (CharacterScript.md §17).");
        long total = 0;
        foreach (var v in moduleVariables.Concat(staticVariables))
        {
            total = SaturatingAdd(total, v.Type.Cells);
            if (total > StaticStorage.MaxStorageCells)
            {
                Report(LimitExceeded, v.Span, $"Module variables and Static locals need more than {StaticStorage.MaxStorageCells} storage cells (decision B.6).");
                break;
            }
        }
    }
}
