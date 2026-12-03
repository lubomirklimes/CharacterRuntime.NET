using CharacterRuntime.Script.Syntax;
using CharacterRuntime.Script.Values;
using static CharacterRuntime.Script.ScriptDiagnosticCodes;

namespace CharacterRuntime.Script.Binding;

internal sealed partial class Binder
{
    enum ContextKind { Branch, For, Do, While, With }

    /// <summary>An enclosing block during statement binding.</summary>
    sealed class Context(ContextKind kind, ScriptNode node)
    {
        public ContextKind Kind { get; } = kind;
        public ScriptNode Node { get; } = node;
        public BoundWith? With { get; init; }
        public VariableSymbol? ForVariable { get; init; }
        /// <summary>The effects of a branch (§9.4).</summary>
        public Effects? Effects { get; init; }
        /// <summary>The body of a branch: the scope of its labels.</summary>
        public BoundBlock? Body { get; init; }
        /// <summary>Calls inside a <c>For</c> body (for <c>loop-variable-assigned</c> through <c>ByRef</c>).</summary>
        public List<CallSite> Calls { get; } = [];
    }

    readonly List<Context> contexts = [];
    readonly Dictionary<ProcedureSymbol, Effects> procedureEffects = [];
    readonly List<(VariableSymbol Variable, List<CallSite> Calls)> forChecks = [];
    readonly List<(BoundParallel Block, List<Effects> Branches)> parallels = [];
    readonly List<(EventKind Kind, ScriptNode At)> waits = [];
    readonly List<VariableSymbol> locals = [];
    Effects procEffects = new();
    int withSlots;

    // ───────────────────────────── procedures ─────────────────────────────

    void BindProcedure(ProcedureSymbol p)
    {
        proc = p;
        var d = p.Declaration;
        currentStatement = d;
        DeclareLocals(p);
        procEffects = new Effects();
        procedureEffects[p] = procEffects;
        withSlots = 0;
        p.Body = new BoundBlock();
        BindList(d.Body, p.Body, d);
        p.WithSlots = withSlots;
        long cells = 0;
        foreach (var v in p.FrameSlots) if (!v.IsReference) cells = SaturatingAdd(cells, v.Type.Cells);
        p.FrameCells = cells;
        proc = null; currentStatement = null;
    }

    /// <summary>Declares the procedure's locals, <c>Static</c> locals, constants and labels (§5.1: the whole procedure is their scope;
    /// there is no block scope).</summary>
    void DeclareLocals(ProcedureSymbol p)
    {
        var declared = new List<(VariableSymbol Variable, VariableDeclarator Declaration)>();
        foreach (var node in p.Declaration.Body.SelectMany(n => n.DescendantsAndSelf()))
        {
            currentStatement = node;
            switch (node)
            {
                case DimStatement or StaticStatement:
                    bool isStatic = node is StaticStatement;
                    var variables = node is DimStatement dim ? dim.Variables : ((StaticStatement)node).Variables;
                    foreach (var v in variables)
                    {
                        var variable = new VariableSymbol(v.Name.Text, v.Name.Span, isStatic ? VariableKind.Static : VariableKind.Local, ErrorType.Instance, p, v)
                        { DeclaringBranch = Ancestor<BranchClause>(v) };
                        if (!DeclareLocalName(p, v.Name, variable)) continue;
                        declared.Add((variable, v));
                    }
                    break;
                case ConstStatement c:
                    foreach (var d in c.Constants)
                    {
                        var constant = new ConstantSymbol(d.Name.Text, d.Name.Span, d, p);
                        if (DeclareLocalName(p, d.Name, constant)) p.Constants.Add(constant);
                    }
                    break;
                case LabelNode label:
                    var scope = label.Parent is ProcedureDeclaration or BranchClause ? label.Parent : null;
                    if (p.Labels.TryGetValue(label.Name.Text, out var first))
                        Report(DuplicateDeclaration, label.Name, $"The label '{label.Name.Text}' is already defined in this procedure (CharacterScript.md §12.2).", [first.Node.Name.Span]);
                    else p.Labels.Add(label.Name.Text, new LabelInfo(label.Name.Text, label, scope!));
                    break;
            }
        }
        foreach (var (variable, d) in declared)
        {
            currentStatement = d.Parent;
            variable.Type = DeclaredType(d.Name, d.TypeName, d.Bounds);
            if (variable.Kind == VariableKind.Static)
            {
                variable.Slot = staticVariables.Count;
                staticVariables.Add(variable);
                p.Statics.Add(variable);
            }
            else
            {
                variable.Slot = p.FrameSlots.Count;
                p.FrameSlots.Add(variable);
            }
            locals.Add(variable);
        }
        currentStatement = null;
    }

    static T? Ancestor<T>(ScriptNode node) where T : ScriptNode
    {
        for (var n = node.Parent; n is not null; n = n.Parent) if (n is T t) return t;
        return null;
    }

    // ───────────────────────────── statement lists ─────────────────────────────

    /// <summary>Binds a statement list. Labels are bound only in the list of their scope (a procedure or <c>Branch</c> body);
    /// statements after <c>Exit</c>, <c>End</c> or <c>Resume</c> up to the next label are <c>unreachable-code</c>.</summary>
    void BindList(IEnumerable<ScriptNode> nodes, BoundBlock block, ScriptNode owner)
    {
        bool unreachable = false, warned = false;
        foreach (var node in nodes)
        {
            if (node is LabelNode label)
            {
                if (proc!.Labels.TryGetValue(label.Name.Text, out var info) && ReferenceEquals(info.Node, label) && ReferenceEquals(info.Scope, owner))
                    block.Labels[label.Name.Text] = block.Statements.Count;
                unreachable = false;
                continue;
            }
            var bound = BindStatement(node);
            if (bound is null) continue;
            if (unreachable && !warned)
            {
                currentStatement = node;
                Warn(UnreachableCode, node, "This statement can never run: it follows Exit, End or Resume without a label in between.");
                warned = true;
            }
            block.Statements.Add(bound);
            if (bound.Id >= 0) statementsById[bound.Id] = bound;
            if (bound is BoundExit or BoundEnd or BoundResume) unreachable = true;
        }
    }

    BoundBlock BindBody(IEnumerable<ScriptNode> nodes, ScriptNode owner)
    {
        var block = new BoundBlock();
        BindList(nodes, block, owner);
        return block;
    }

    BoundStatement? BindStatement(ScriptNode node)
    {
        currentStatement = node;
        switch (node)
        {
            case DimStatement or StaticStatement or InvalidStatement: return null;
            case ConstStatement c:
                foreach (var d in c.Constants) if (proc!.Scope.GetValueOrDefault(d.Name.Text) is ConstantSymbol { } constant && ReferenceEquals(constant.Declaration, d)) EvaluateConstant(constant);
                return null;
            case AssignmentStatement a: return BindAssignment(a);
            case SetStatement s: return BindSet(s);
            case CallStatement c: return BindCallStatement(c);
            case ExitStatement e: return BindExit(e);
            case OnErrorStatement o: return BindOnError(o);
            case ResumeStatement r: return new BoundResume(r, r.Label is null ? null : ResolveLabel(r.Label));
            case RaiseEventStatement r: return BindRaiseEvent(r);
            case SleepStatement s: return new BoundSleep(s, LongValue(s.Duration, "a Sleep duration"));
            case WaitForStatement w: return BindWaitFor(w);
            case UnloadStatement u: return BindUnload(u);
            case DoEventsStatement d:
                foreach (var e in Sinks()) e.DoEvents.Add(d);
                return new BoundDoEvents(d);
            case EndStatement e:
                foreach (var x in Sinks()) x.Ends.Add(e);
                return new BoundEnd(e);
            case SingleLineIfStatement s:
                {
                    var condition = Condition(s.Condition);
                    var then = BindBody(s.ThenStatements, s);
                    var @else = s.ElseStatements is null ? null : BindBody(s.ElseStatements, s);
                    return new BoundIf(s, [new BoundConditional(s, condition, then)], @else);
                }
            case IfBlock i: return BindIf(i);
            case SelectBlock s: return BindSelect(s);
            case ForBlock f: return BindFor(f);
            case DoBlock d: return BindDo(d);
            case WhileBlock w:
                {
                    var condition = new BoundLoopCondition(false, Condition(w.Condition));
                    contexts.Add(new Context(ContextKind.While, w));
                    var body = BindBody(w.Body, w);
                    contexts.RemoveAt(contexts.Count - 1);
                    return new BoundDo(w, condition, null, body);
                }
            case WithBlock w: return BindWith(w);
            case ParallelBlock p: return BindParallel(p);
            case ReDimStatement r: return BindReDim(r);
            case EraseStatement e: return BindErase(e);
            default:
                Report(UnexpectedToken, node, "This declaration is not allowed inside a procedure.");
                return null;
        }
    }

    /// <summary>A condition (§6.5: Boolean only).</summary>
    BoundExpression Condition(ScriptExpression expression)
    {
        var value = BindValue(expression);
        if (value.Type.IsLenient || value.Type.Is(ScriptScalarType.Boolean)) return value;
        Report(TypeMismatch, expression, $"A condition must be Boolean, not {value.Type.Name}; compare explicitly, for example x <> 0 (CharacterScript.md §6.5).");
        return new BoundError(expression);
    }

    /// <summary>A value converted to Long as for assignment (§6.2: indexes, bounds, durations, Long member arguments).</summary>
    BoundExpression LongValue(ScriptExpression expression, string what)
    {
        var value = BindValue(expression);
        if (value.Type.IsLenient) return value;
        if (!value.Type.IsNumeric())
        {
            Report(TypeMismatch, expression, $"{Capitalize(what)} is a number, not {value.Type.Name} (CharacterScript.md §6.2).");
            return new BoundError(expression);
        }
        return Convert(value, ScalarType.Long, expression);
    }

    static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    // ───────────────────────────── assignment ─────────────────────────────

    /// <summary>The target of an assignment: a storage reference, or a property of an object.</summary>
    sealed record Target(BoundReference? Reference, BoundExpression? Object, ObjectMember? Property);

    Target? BindTarget(ScriptExpression syntax)
    {
        switch (syntax)
        {
            case NameExpression n:
                {
                    var symbol = Lookup(n.Identifier);
                    Note(n.Name, symbol);
                    if (symbol is null) NoteBuiltin(n.Name, n.Identifier);
                    switch (symbol)
                    {
                        case VariableSymbol v: v.Referenced = true; return new(new BoundVariableReference(n, v), null, null);
                        case ProcedureSymbol p when ReferenceEquals(p, proc) && p.Result is not null: return new(new BoundVariableReference(n, p.Result), null, null);
                        case ConstantSymbol c:
                            Report(ReadOnly, n, $"'{c.Name}' is a constant and cannot be assigned (CharacterScript.md §5.1).");
                            return null;
                        case ProcedureSymbol p:
                            Report(TypeMismatch, n, p.IsFunction ? $"The return value of '{p.Name}' can only be assigned inside '{p.Name}' (CharacterScript.md §7.3)." : $"'{p.Name}' is a Sub, not a variable.");
                            return null;
                        case null when BuiltinNames.Contains(n.Identifier.TrimEnd('$')):
                            Report(ReadOnly, n, $"'{n.Identifier}' is built in and cannot be assigned (CharacterScript.md §11).");
                            return null;
                        case null:
                            Report(UnknownName, n, $"'{n.Identifier}' is not declared; declare it with Dim (CharacterScript.md §5.1).");
                            return null;
                        default:
                            Report(TypeMismatch, n, $"'{symbol.Name}' is not a variable.");
                            return null;
                    }
                }
            case MemberAccessExpression m:
                {
                    if (IsErr(m.Target))
                    {
                        Report(ReadOnly, m, "The members of Err are read-only; use Err.Raise and Err.Clear (CharacterScript.md §12.2).");
                        return null;
                    }
                    var target = MemberTarget(m);
                    if (target is null) return null;
                    switch (target.Type)
                    {
                        case RecordType:
                            return BindMemberAccess(m, target, null, statement: false, m) is BoundReference r ? new(r, null, null) : null;
                        case ObjectType o:
                            Note(m.Member, MemberCatalog.Find(o, m.Member.Text));
                            if (MemberCatalog.Find(o, m.Member.Text) is not { } member)
                            {
                                if (o.Kind == ObjectKind.Host && o.Interface is null) { Unchecked(m, o); return new(null, target, null); }
                                Report(UnknownMember, m.Member, $"'{o.Name}' has no member '{m.Member.Text}' (CharacterScript.md §8.3, §10.2).");
                                return null;
                            }
                            if (member.Kind != MemberKind.Property)
                            {
                                Report(TypeMismatch, m.Member, $"'{member.Name}' is a method, not a property.");
                                return null;
                            }
                            if (!member.IsWritable)
                            {
                                Report(ReadOnly, m.Member, $"The property '{member.Name}' is read-only (CharacterScript.md §8.3, §10.2).");
                                return null;
                            }
                            return new(null, target, member);
                        default:
                            if (!target.Type.IsLenient) Report(TypeMismatch, m.Member, $"A value of type {target.Type.Name} has no members.");
                            return null;
                    }
                }
            default:
                {
                    var bound = BindExpression(syntax);
                    if (bound is BoundReference reference && Assignable(bound, syntax)) return new(reference, null, null);
                    if (!bound.Type.IsLenient) Report(TypeMismatch, syntax, "Only variables, array elements, record fields and writable properties can be assigned (CharacterScript.md §7.1).");
                    return null;
                }
        }
    }

    /// <summary>The object or record before <c>.Member</c> (or the <c>With</c> holder).</summary>
    BoundExpression? MemberTarget(MemberAccessExpression m)
    {
        if (m.Target is null)
        {
            if (InnermostWith() is { } with) return new BoundWithReference(m, with, with.Target.Type);
            Report(WithRequired, m, "A member without an object ('.Name') is only valid inside With … End With (CharacterScript.md §7.2, §15.5).");
            return null;
        }
        var target = BindExpression(m.Target);
        return RequireValue(target, m.Target);
    }

    BoundWith? InnermostWith()
    {
        for (int i = contexts.Count - 1; i >= 0; i--) if (contexts[i].Kind == ContextKind.With) return contexts[i].With;
        return null;
    }

    BoundStatement? BindAssignment(AssignmentStatement a)
    {
        var target = BindTarget(a.Target);
        if (target is null) { BindExpression(a.Value); return null; }
        if (target.Property is { } property)
        {
            var value = ConvertAssignment(BindValue(a.Value), property.ValueType!, a.Value, $"the property {property.Name}");
            RecordLease(target.Object!, a);
            return new BoundPropertyAssignment(a, target.Object!, property, value);
        }
        if (target.Reference is null) { BindExpression(a.Value); return null; }
        var reference = target.Reference;
        CheckLoopVariable(reference, a.Target);
        RecordWrite(reference, a);
        switch (reference.Type)
        {
            case ObjectType:
                BindExpression(a.Value);
                Report(SetRequired, a, "Object references are assigned with Set: write Set " + a.Target.ToFullString().Trim() + " = … (CharacterScript.md §7.1).");
                return null;
            case ArrayType array:
                {
                    var value = BindExpression(a.Value);
                    if (array.IsFixed == true)
                    {
                        Report(ArrayFixed, a.Target, "A fixed-size array cannot be assigned; only dynamic arrays receive copies (CharacterScript.md §5.2).");
                        return null;
                    }
                    if (value.Type.IsLenient) return null;
                    if (value is not BoundReference || value.Type is not ArrayType source || !TypeFacts.SameType(source.Element, array.Element))
                    {
                        Report(TypeMismatch, a.Value, $"An array of {array.Element.Name} can only receive an array with the same element type (CharacterScript.md §5.2).");
                        return null;
                    }
                    return new BoundAssignment(a, reference, value);
                }
            default:
                {
                    var value = ConvertAssignment(BindValue(a.Value), reference.Type, a.Value, "the target");
                    return new BoundAssignment(a, reference, value);
                }
        }
    }

    BoundStatement? BindSet(SetStatement s)
    {
        var target = BindTarget(s.Target);
        if (target is null) { BindExpression(s.Value); return null; }
        if (target.Property is not null || target.Reference is null)
        {
            BindExpression(s.Value);
            if (target.Property is not null) Report(SetNotAllowed, s, "Properties have scalar types: assign them without Set (CharacterScript.md §7.1).");
            return null;
        }
        var reference = target.Reference;
        CheckLoopVariable(reference, s.Target);
        RecordWrite(reference, s);
        if (reference.Type is not ObjectType objectType)
        {
            BindExpression(s.Value);
            if (!reference.Type.IsLenient) Report(SetNotAllowed, s, $"Set assigns object references; a {reference.Type.Name} is assigned without Set (CharacterScript.md §7.1).");
            return null;
        }
        BoundExpression value = IsHostObjectCall(s.Value, out var invocation) ? BindHostObject(invocation!, objectType) : RequireValue(BindExpression(s.Value), s.Value);
        if (!value.Type.IsLenient && !(value.Type is NothingType || value.Type is ObjectType o && o.SameAs(objectType)))
        {
            Report(TypeMismatch, s.Value, $"A {value.Type.Name} cannot be assigned to a {objectType.Name} reference (CharacterScript.md §6.2).");
            return null;
        }
        if (reference.Root is { } root) RecordSource(root, value);
        return new BoundSet(s, reference, value);
    }

    static bool IsHostObjectCall(ScriptExpression e, out InvocationExpression? invocation)
    {
        invocation = e as InvocationExpression;
        return invocation is { Target: NameExpression { Name.Kind: ScriptTokenKind.Identifier } n } && n.Identifier.Equals("HostObject", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A direct assignment of the active <c>For</c> variable (§7.2 <c>loop-variable-assigned</c>).</summary>
    void CheckLoopVariable(BoundReference reference, ScriptNode at)
    {
        if (reference is not BoundVariableReference { Variable: var v }) return;
        if (contexts.Any(c => c.Kind == ContextKind.For && ReferenceEquals(c.ForVariable, v)))
            Report(LoopVariableAssigned, at, $"'{v.Name}' is the variable of an enclosing For loop and cannot be assigned in its body (CharacterScript.md §7.2).");
    }

    // ───────────────────────────── calls ─────────────────────────────

    BoundStatement? BindCallStatement(CallStatement c)
    {
        var call = BindCall(c.Callee, c.Arguments, c, statement: true);
        return call is BoundMemberCall or BoundProcedureCall or BoundIntrinsicCall or BoundBuiltinCall ? new BoundCallStatement(c, call) : null;
    }

    // ───────────────────────────── control flow ─────────────────────────────

    BoundStatement BindIf(IfBlock i)
    {
        var clauses = new List<BoundConditional> { new(i, Condition(i.Condition), BindBody(i.Body, i)) };
        foreach (var e in i.ElseIfs)
        {
            currentStatement = e;
            clauses.Add(new BoundConditional(e, Condition(e.Condition), BindBody(e.Body, e)));
        }
        BoundBlock? @else = null;
        if (i.Else is { } elseClause) { currentStatement = elseClause; @else = BindBody(elseClause.Body, elseClause); }
        var result = new BoundIf(i, clauses, @else);
        foreach (var e in i.ElseIfs) RegisterClause(e, result);
        if (i.Else is { } ec) RegisterClause(ec, result);
        return result;
    }

    /// <summary>Clauses have statement ids (§16.1); they map to the block statement they belong to.</summary>
    void RegisterClause(ScriptNode clause, BoundStatement owner) { if (clause.StatementId >= 0) statementsById[clause.StatementId] = owner; }

    BoundStatement? BindSelect(SelectBlock s)
    {
        var selector = BindValue(s.Selector);
        ScalarType? comparison = selector.Type switch
        {
            ScalarType { IsNumeric: true } => ScalarType.Double,
            ScalarType t => t,
            _ => null,
        };
        if (comparison is null && !selector.Type.IsLenient)
            Report(TypeMismatch, s.Selector, $"Select Case compares numbers, Strings or Booleans, not {selector.Type.Name} (CharacterScript.md §7.2).");
        var converted = comparison is null ? selector : Convert(selector, comparison, s.Selector);
        var cases = new List<BoundCase>();
        foreach (var clause in s.Cases)
        {
            currentStatement = clause;
            var items = new List<BoundCaseItem>();
            foreach (var item in clause.Items)
            {
                switch (item)
                {
                    case CaseValueItem v: items.Add(new BoundCaseItem(CaseItemKind.Value, CaseOperand(v.Value, comparison, false))); break;
                    case CaseRangeItem r: items.Add(new BoundCaseItem(CaseItemKind.Range, CaseOperand(r.Lower, comparison, true), CaseOperand(r.Upper, comparison, true))); break;
                    case CaseIsItem i:
                        var op = ComparisonOperator(i.Operator.Kind);
                        items.Add(new BoundCaseItem(CaseItemKind.Is, CaseOperand(i.Value, comparison, op is not (ScriptBinaryOperator.Equal or ScriptBinaryOperator.NotEqual)), null, op));
                        break;
                }
            }
            cases.Add(new BoundCase(clause, items, BindBody(clause.Body, clause)));
        }
        BoundCase? @else = null;
        if (s.Else is { } e) { currentStatement = e; @else = new BoundCase(e, [], BindBody(e.Body, e)); }
        currentStatement = s;
        if (comparison is null) return null;
        var result = new BoundSelect(s, converted, comparison, cases, @else);
        foreach (var c in s.Cases) RegisterClause(c, result);
        if (s.Else is { } ce) RegisterClause(ce, result);
        return result;
    }

    static ScriptBinaryOperator ComparisonOperator(ScriptTokenKind kind) => kind switch
    {
        ScriptTokenKind.NotEquals => ScriptBinaryOperator.NotEqual,
        ScriptTokenKind.Less => ScriptBinaryOperator.Less,
        ScriptTokenKind.Greater => ScriptBinaryOperator.Greater,
        ScriptTokenKind.LessOrEqual => ScriptBinaryOperator.LessOrEqual,
        ScriptTokenKind.GreaterOrEqual => ScriptBinaryOperator.GreaterOrEqual,
        _ => ScriptBinaryOperator.Equal,
    };

    /// <summary>A <c>Case</c> value: compared with the selector "as for =" (§7.2); Booleans have no order.</summary>
    BoundExpression CaseOperand(ScriptExpression expression, ScalarType? comparison, bool ordered)
    {
        var value = BindValue(expression);
        if (comparison is null || value.Type.IsLenient) return value;
        bool compatible = comparison.Scalar == ScriptScalarType.Double ? value.Type.IsNumeric() : value.Type.Is(comparison.Scalar);
        if (!compatible)
        {
            Report(TypeMismatch, expression, $"A {value.Type.Name} cannot be compared with the Select Case value (CharacterScript.md §6.5, §7.2).");
            return new BoundError(expression);
        }
        if (ordered && comparison.Scalar == ScriptScalarType.Boolean)
        {
            Report(TypeMismatch, expression, "Booleans compare with = and <> only (CharacterScript.md §6.5).");
            return new BoundError(expression);
        }
        return Convert(value, comparison, expression);
    }

    BoundStatement? BindFor(ForBlock f)
    {
        BoundVariableReference? variable = null;
        var symbol = Lookup(f.Variable.Text);
        Note(f.Variable, symbol);
        if (symbol is VariableSymbol v)
        {
            v.Referenced = true;
            if (!(v.Kind == VariableKind.Local || v.Kind == VariableKind.Parameter && v.Passing == ParameterPassing.ByVal))
                Report(TypeMismatch, f.Variable, $"The variable of a For loop is a local variable of the procedure, not {Describe(v)} (CharacterScript.md §7.2).");
            else if (!v.Type.IsLenient && !v.Type.IsNumeric())
                Report(TypeMismatch, f.Variable, $"The variable of a For loop has a numeric type, not {v.Type.Name} (CharacterScript.md §7.2).");
            else variable = new BoundVariableReference(f, v);
            if (contexts.Any(c => c.Kind == ContextKind.For && ReferenceEquals(c.ForVariable, v)))
                Report(LoopVariableAssigned, f.Variable, $"'{v.Name}' is already the variable of an enclosing For loop (CharacterScript.md §7.2).");
        }
        else if (symbol is null) Report(UnknownName, f.Variable, $"'{f.Variable.Text}' is not declared; declare the loop variable with Dim (CharacterScript.md §5.1).");
        else Report(TypeMismatch, f.Variable, $"'{f.Variable.Text}' is not a variable.");
        var type = variable?.Type ?? ErrorType.Instance;
        var start = ConvertAssignment(BindValue(f.Start), type, f.Start, "the loop variable");
        var limit = ConvertAssignment(BindValue(f.End), type, f.End, "the loop variable");
        BoundExpression step = f.Step is null
            ? (type is ScalarType scalar && scalar.IsNumeric ? new BoundLiteral(f, ScriptConversions.ToNumeric(ScriptValue.FromInteger(1), scalar.Scalar)) { Constant = ScriptConversions.ToNumeric(ScriptValue.FromInteger(1), scalar.Scalar) } : new BoundError(f))
            : ConvertAssignment(BindValue(f.Step), type, f.Step, "the loop variable");
        if (variable is not null) RecordWrite(variable, f);
        var context = new Context(ContextKind.For, f) { ForVariable = variable?.Variable };
        contexts.Add(context);
        var body = BindBody(f.Body, f);
        contexts.RemoveAt(contexts.Count - 1);
        currentStatement = f;
        if (variable is null) return null;
        forChecks.Add((variable.Variable, context.Calls));
        return new BoundFor(f, variable, start, limit, step, body);
    }

    static string Describe(VariableSymbol v) => v.Kind switch
    {
        VariableKind.Module => "a module variable",
        VariableKind.Static => "a Static variable",
        VariableKind.Parameter => "a ByRef parameter",
        VariableKind.FunctionResult => "a function result",
        _ => "a local variable",
    };

    BoundStatement BindDo(DoBlock d)
    {
        var pre = d.DoCondition is { } c1 ? new BoundLoopCondition(c1.IsUntil, Condition(c1.Condition)) : null;
        var post = d.LoopCondition is { } c2 ? new BoundLoopCondition(c2.IsUntil, Condition(c2.Condition)) : null;
        contexts.Add(new Context(ContextKind.Do, d));
        var body = BindBody(d.Body, d);
        contexts.RemoveAt(contexts.Count - 1);
        return new BoundDo(d, pre, post, body);
    }

    BoundStatement? BindExit(ExitStatement e)
    {
        var kind = e.Target.Kind switch
        {
            ScriptTokenKind.Sub => ExitKind.Sub,
            ScriptTokenKind.Function => ExitKind.Function,
            ScriptTokenKind.Do => ExitKind.Do,
            _ => ExitKind.For,
        };
        string? problem = null;
        if (kind is ExitKind.Sub or ExitKind.Function)
        {
            if ((kind == ExitKind.Function) != proc!.IsFunction) problem = kind == ExitKind.Function ? "Exit Function is only valid in a Function" : "Exit Sub is only valid in a Sub";
            else if (contexts.Any(c => c.Kind == ContextKind.Branch)) problem = $"Exit {e.Target.Text} cannot leave a Branch of a Parallel block (CharacterScript.md §9.4)";
        }
        else
        {
            var wanted = kind == ExitKind.Do ? ContextKind.Do : ContextKind.For;
            problem = $"Exit {e.Target.Text} is only valid inside a {(kind == ExitKind.Do ? "Do … Loop" : "For … Next")} loop";
            for (int i = contexts.Count - 1; i >= 0; i--)
            {
                if (contexts[i].Kind == wanted) { problem = null; break; }
                if (contexts[i].Kind == ContextKind.Branch) { problem = $"Exit {e.Target.Text} cannot leave a Branch of a Parallel block (CharacterScript.md §9.4)"; break; }
            }
        }
        if (problem is not null) { Report(InvalidExit, e, problem + " (CharacterScript.md §7.2)."); return null; }
        return new BoundExit(e, kind);
    }

    BoundStatement BindOnError(OnErrorStatement o) =>
        new BoundOnError(o, o.Mode, o.Mode == OnErrorMode.GoTo && o.Label is { } label ? ResolveLabel(label) : null);

    /// <summary>A label of <c>On Error GoTo</c> or <c>Resume</c> (§12.2): defined in the same procedure, in the same scope (the procedure
    /// body, or the body of the innermost enclosing <c>Branch</c>, which has its own error handling, §9.4).</summary>
    BoundLabel? ResolveLabel(ScriptToken label)
    {
        BoundBlock scopeBlock = proc!.Body!;
        ScriptNode scopeNode = proc.Declaration;
        for (int i = contexts.Count - 1; i >= 0; i--)
            if (contexts[i].Kind == ContextKind.Branch) { scopeBlock = contexts[i].Body!; scopeNode = contexts[i].Node; break; }
        if (proc.Labels.TryGetValue(label.Text, out var known)) Note(label, known);
        if (!proc.Labels.TryGetValue(label.Text, out var info))
        {
            Report(UnknownLabel, label, $"There is no label '{label.Text}' in this procedure (CharacterScript.md §12.2).");
            return null;
        }
        if (!ReferenceEquals(info.Scope, scopeNode))
        {
            Report(UnknownLabel, label, info.Scope is null
                ? $"The label '{label.Text}' is inside a block; error-handler labels stand at the top level of the procedure or of a Branch (CharacterScript.md §12.2)."
                : $"The label '{label.Text}' belongs to another part of the procedure (a Parallel Branch has its own labels and error handling, CharacterScript.md §9.4, §12.2).",
                [info.Node.Span]);
            return null;
        }
        return new BoundLabel(info.Name, scopeBlock);
    }

    BoundStatement? BindWith(WithBlock w)
    {
        var target = RequireValue(BindExpression(w.Expression), w.Expression);
        bool valid = target.Type.IsLenient;
        switch (target.Type)
        {
            case ObjectType: valid = true; break;
            case RecordType:
                if (Assignable(target, w.Expression)) valid = true;
                else Report(TypeMismatch, w.Expression, "With needs a record variable, element or field (assign the value to a variable first) (CharacterScript.md §7.2).");
                break;
            default:
                if (!target.Type.IsLenient) Report(TypeMismatch, w.Expression, $"With applies to an object or a record, not {target.Type.Name} (CharacterScript.md §7.2).");
                break;
        }
        var with = new BoundWith(w, withSlots++, valid ? target : new BoundError(w.Expression));
        contexts.Add(new Context(ContextKind.With, w) { With = with });
        BindList(w.Body, with.Body, w);
        contexts.RemoveAt(contexts.Count - 1);
        return valid ? with : null;
    }

    BoundStatement BindParallel(ParallelBlock p)
    {
        if (p.Branches.Count > limits.MaxBranches)
            Report(LimitExceeded, p.Branches[limits.MaxBranches], $"A Parallel block has at most {limits.MaxBranches} branches (CharacterScript.md §9.4, §17).");
        var branches = new List<BoundBranch>();
        var effects = new List<Effects>();
        foreach (var b in p.Branches)
        {
            currentStatement = b;
            var body = new BoundBlock();
            var e = new Effects();
            contexts.Add(new Context(ContextKind.Branch, b) { Effects = e, Body = body });
            BindList(b.Body, body, b);
            contexts.RemoveAt(contexts.Count - 1);
            branches.Add(new BoundBranch(b, body));
            effects.Add(e);
        }
        currentStatement = p;
        var result = new BoundParallel(p, p.IsAny, branches);
        foreach (var b in p.Branches) RegisterClause(b, result);
        parallels.Add((result, effects));
        return result;
    }

    // ───────────────────────────── arrays ─────────────────────────────

    BoundStatement? BindReDim(ReDimStatement r)
    {
        var items = new List<BoundReDimItem>();
        foreach (var item in r.Items)
        {
            var target = BindExpression(item.Target);
            var bounds = new List<(BoundExpression?, BoundExpression)>();
            // more than 8 dimensions is run-time error 9 (CharacterScript.md §5.2, decision I.6)
            foreach (var b in item.Bounds) bounds.Add((b.Lower is null ? null : LongValue(b.Lower, "an array bound"), LongValue(b.Upper, "an array bound")));
            if (target.Type.IsLenient) continue;
            if (target is not BoundReference reference || target.Type is not ArrayType array || !IsAssignable(reference))
            {
                Report(TypeMismatch, item.Target, "ReDim needs a dynamic array declared with Dim a() As T (CharacterScript.md §5.2, §15.5).");
                continue;
            }
            if (array.IsFixed == true)
            {
                Report(RedimFixed, item.Target, "A fixed-size array cannot be redimensioned; declare it as a dynamic array with Dim a() As T (CharacterScript.md §5.2).");
                continue;
            }
            if (item.TypeName is not null)
            {
                var declared = ResolveType(item.TypeName, item.TypeName);
                if (!declared.IsLenient && !TypeFacts.SameType(declared, array.Element))
                    Report(TypeMismatch, item.TypeName, $"The array was declared with the element type {array.Element.Name} (CharacterScript.md §5.2).");
            }
            RecordWrite(reference, r);
            items.Add(new BoundReDimItem(reference, bounds));
        }
        return items.Count == r.Items.Count ? new BoundReDim(r, r.Preserve, items) : null;
    }

    BoundStatement? BindErase(EraseStatement e)
    {
        var targets = new List<BoundReference>();
        foreach (var t in e.Targets)
        {
            var target = BindExpression(t);
            if (target.Type.IsLenient) continue;
            if (target is BoundReference reference && target.Type is ArrayType && Assignable(target, t))
            {
                RecordWrite(reference, e);
                targets.Add(reference);
            }
            else Report(TypeMismatch, t, "Erase needs an array (CharacterScript.md §5.2).");
        }
        return targets.Count == e.Targets.Count ? new BoundErase(e, targets) : null;
    }

    // ───────────────────────────── events and objects ─────────────────────────────

    BoundStatement? BindRaiseEvent(RaiseEventStatement r)
    {
        var symbol = Lookup(r.Name.Text);
        Note(r.Name, symbol);
        if (symbol is not EventSymbol e)
        {
            foreach (var a in r.Arguments) BindExpression(a.Value);
            if (symbol is null) Report(UnknownName, r.Name, $"There is no event '{r.Name.Text}'; declare it with Event at module level (CharacterScript.md §9.5).");
            else Report(TypeMismatch, r.Name, $"'{r.Name.Text}' is not an event.");
            return null;
        }
        var parameters = e.Parameters.Select(p => new MemberParameter(p.Name, p.Type, false)).ToList();
        var arguments = BindValueArguments(parameters, r.Arguments, r, $"the event {e.Name}", out _);
        return arguments is null ? null : new BoundRaiseEvent(r, e, [.. arguments.Select(a => a!)]);
    }

    BoundStatement? BindWaitFor(WaitForStatement w)
    {
        var symbol = Lookup(w.Source.Text);
        Note(w.Source, symbol);
        if (symbol is not VariableSymbol { Kind: VariableKind.Module, IsWithEvents: true } source)
        {
            if (symbol is null) Report(UnknownName, w.Source, $"'{w.Source.Text}' is not declared (CharacterScript.md §9.5).");
            else Report(TypeMismatch, w.Source, $"Wait For needs a module variable declared with Dim WithEvents; '{w.Source.Text}' is not one (CharacterScript.md §9.5).");
            return null;
        }
        source.Referenced = true;
        if (source.Type is not ObjectType type) return null;
        var captures = new List<BoundVariableReference>();
        var captureTypes = new List<BoundType>();
        foreach (var c in w.Captures)
        {
            var cs = Lookup(c.Text);
            Note(c, cs);
            if (cs is VariableSymbol v)
            {
                v.Referenced = true;
                var reference = new BoundVariableReference(w, v);
                captures.Add(reference);
                captureTypes.Add(v.Type);
                CheckLoopVariable(reference, w);
                RecordWrite(reference, w);
            }
            else if (cs is null) Report(UnknownName, c, $"'{c.Text}' is not declared (CharacterScript.md §9.5).");
            else Report(TypeMismatch, c, $"'{c.Text}' is not a variable; Wait For captures arguments into variables (CharacterScript.md §9.5).");
        }
        if (captures.Count != w.Captures.Count) return null;
        string eventName = w.EventName.Text;
        Note(w.EventName, new SemanticEventReference(type.Name, eventName));
        IReadOnlyList<ScalarType> parameterTypes;
        var known = MemberCatalog.Events(type);
        if (known is null)
        {
            uncheckedMembers = true;
            Warn(UncheckedMember, w.EventName, $"The interface '{type.Name}' is not described: the event '{eventName}' is not checked (CharacterScript.md §10.2).");
            parameterTypes = [.. captureTypes.Select(t => t as ScalarType ?? ScalarType.Long)];
        }
        else if (known.FirstOrDefault(e => e.Name.Equals(eventName, StringComparison.OrdinalIgnoreCase)) is { Name: not null } match)
        {
            eventName = match.Name;
            parameterTypes = match.Parameters;
        }
        else
        {
            Report(UnknownMember, w.EventName, $"'{type.Name}' has no event '{eventName}' (CharacterScript.md §8.3, §10.2).");
            return null;
        }
        bool valid = true;
        if (captures.Count > parameterTypes.Count)
        {
            Report(TooManyArguments, w.Captures[parameterTypes.Count], $"The event {source.Name}.{eventName} has {parameterTypes.Count} argument(s) (CharacterScript.md §9.5).");
            valid = false;
        }
        else if (captures.Count > 0 && captures.Count < parameterTypes.Count)
        {
            Report(MissingArgument, w, $"Capture all {parameterTypes.Count} arguments of {source.Name}.{eventName}, or none (CharacterScript.md §9.5).");
            valid = false;
        }
        for (int i = 0; i < Math.Min(captures.Count, parameterTypes.Count); i++)
        {
            if (captureTypes[i].IsLenient || TypeFacts.SameType(captureTypes[i], parameterTypes[i])) continue;
            Report(TypeMismatch, w.Captures[i], $"The capture variable must have exactly the event's parameter type {parameterTypes[i].Name} (CharacterScript.md §9.5).");
            valid = false;
        }
        var kind = Intern(source, eventName, parameterTypes);
        observed.Add(kind);
        waits.Add((kind, w));
        foreach (var e in Sinks()) e.Waits.Add(kind);
        return valid ? new BoundWaitFor(w, kind, captures) : null;
    }

    BoundStatement? BindUnload(UnloadStatement u)
    {
        var target = RequireValue(BindExpression(u.Target), u.Target);
        if (target.Type.IsLenient) return null;
        if (target.Type is not ObjectType { Kind: ObjectKind.Character })
        {
            Report(TypeMismatch, u.Target, $"Unload applies to characters, not {target.Type.Name} (CharacterScript.md §8.2).");
            return null;
        }
        return new BoundUnload(u, target);
    }
}
