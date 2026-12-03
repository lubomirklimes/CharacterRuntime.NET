using CharacterRuntime.Script.Syntax;
using CharacterRuntime.Script.Values;

namespace CharacterRuntime.Script.Binding;

// The bound tree is the contract between the binder and the interpreter (CharacterScript.md §14, §16.1 "Binding"). It is produced
// only for scripts without errors and contains everything an asynchronous tree-walking interpreter needs: typed expressions with
// every conversion explicit, exact literal values, resolved storage (module, static and frame slots, element and field
// designators), procedures with frame layouts, statement ids, resolved labels and the static data of Parallel blocks. It holds no
// runtime objects: characters, resources and host members are referenced by name and descriptor.

/// <summary>
/// A bound script (§3): module storage layout, procedures, records, events and the facts the interpreter and <c>createInstance</c>
/// need. Executable only when <see cref="IsExecutable"/> is true (no errors and no unchecked host members, §10.2).
/// </summary>
internal sealed class BoundProgram
{
    public required ScriptSyntaxTree Tree { get; init; }
    /// <summary>Module variables by <see cref="VariableSymbol.Slot"/> (module storage, default-initialized by <c>createInstance</c>).</summary>
    public required IReadOnlyList<VariableSymbol> ModuleVariables { get; init; }
    /// <summary><c>Static</c> locals of all procedures by <see cref="VariableSymbol.Slot"/> (instance storage).</summary>
    public required IReadOnlyList<VariableSymbol> StaticVariables { get; init; }
    public required IReadOnlyList<ProcedureSymbol> Procedures { get; init; }
    public required IReadOnlyList<RecordType> Records { get; init; }
    /// <summary>Events the script raises (<c>Event</c> declarations, §9.5).</summary>
    public required IReadOnlyList<EventSymbol> Events { get; init; }
    /// <summary>Every observed event kind (§9.5): handled or named by a <c>Wait For</c>. Kinds are interned: the same instance
    /// everywhere.</summary>
    public required IReadOnlyList<EventKind> ObservedEvents { get; init; }
    /// <summary>Handlers by event kind (§9.5).</summary>
    public required IReadOnlyDictionary<EventKind, ProcedureSymbol> Handlers { get; init; }
    /// <summary>Storage cells allocated by <c>createInstance</c>: module variables and all <c>Static</c> locals (decision B.6).</summary>
    public long ModuleCells { get; init; }
    public bool HasErrors { get; init; }
    /// <summary>The script refers to host members of interfaces that were not described: it validates with warnings but cannot run.</summary>
    public bool HasUncheckedMembers { get; init; }
    public bool IsExecutable => !HasErrors && !HasUncheckedMembers;
    /// <summary>All bound statements by statement id (§16.1).</summary>
    public required IReadOnlyDictionary<int, BoundStatement> StatementsById { get; init; }

    /// <summary>An entry point by name, ignoring case (§3.2, §10.1).</summary>
    public ProcedureSymbol? Entry(string name) => Procedures.FirstOrDefault(p => p.IsEntry && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A bound node with the syntax it came from.</summary>
internal abstract class BoundNode(ScriptNode syntax)
{
    public ScriptNode Syntax { get; } = syntax;
    public SourceSpan Span => Syntax.Span;
}

// ─────────────────────────────────────────── statements ───────────────────────────────────────────

/// <summary>
/// A statement list (a procedure body, a clause body, a <c>Branch</c> body). Declarations (<c>Dim</c>, <c>Static</c>, <c>Const</c> in a
/// procedure) are not part of it: frames are default-initialized when a call starts (§5.1). <see cref="Labels"/> maps the labels of
/// this list to the index of the statement that follows them (§12.2); labels exist only in procedure bodies and <c>Branch</c> bodies.
/// </summary>
internal sealed class BoundBlock
{
    public List<BoundStatement> Statements { get; } = [];
    public Dictionary<string, int> Labels { get; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>A label resolved to the block that owns it (a procedure body or a <c>Branch</c> body); execution continues at
/// <see cref="Index"/> of that block (the statement after the label), unwinding the blocks entered since.</summary>
internal sealed class BoundLabel(string name, BoundBlock block)
{
    public string Name { get; } = name;
    public BoundBlock Block { get; } = block;
    public int Index => Block.Labels[Name];
}

/// <summary>
/// A statement with its id (§16.1). The interpreter executes statements one at a time; a statement is also the unit of error
/// resumption (§12.2): an error while evaluating a block statement's header (condition, selector, <c>For</c> bounds, <c>With</c>
/// expression) has the whole block as resumption statement, an error inside a body statement has that statement.
/// </summary>
internal abstract class BoundStatement(ScriptNode syntax) : BoundNode(syntax)
{
    public int Id => Syntax.StatementId;
}

/// <summary><c>x = e</c>, <c>a(i) = e</c>, <c>p.X = e</c> (§7.1): <see cref="Value"/> is already converted to the target's type. For a
/// record the value is copied field by field; for an array (<see cref="IsArrayCopy"/>, §5.2) the target dynamic array receives a copy
/// of the source array's storage. The target's indexes are evaluated before the value (§6.8).</summary>
internal sealed class BoundAssignment(ScriptNode syntax, BoundReference target, BoundExpression value) : BoundStatement(syntax)
{
    public BoundReference Target { get; } = target;
    public BoundExpression Value { get; } = value;
    public bool IsRecordCopy => Target.Type is RecordType;
    public bool IsArrayCopy => Target.Type is ArrayType;
}

/// <summary><c>Set x = obj</c> (§7.1). When <see cref="Target"/> is a <c>WithEvents</c> variable, the assignment ends the old
/// subscription and starts a new one (§9.5 rebinding).</summary>
internal sealed class BoundSet(ScriptNode syntax, BoundReference target, BoundExpression value) : BoundStatement(syntax)
{
    public BoundReference Target { get; } = target;
    public BoundExpression Value { get; } = value;
    public VariableSymbol? WithEventsVariable => Target is BoundVariableReference { Variable.IsWithEvents: true } v ? v.Variable : null;
}

/// <summary>A property write on a character or host object (§8.3, §10.2): an ordinary operation for <c>Parallel</c> leases.</summary>
internal sealed class BoundPropertyAssignment(ScriptNode syntax, BoundExpression target, ObjectMember member, BoundExpression value) : BoundStatement(syntax)
{
    public BoundExpression Target { get; } = target;
    public ObjectMember Member { get; } = member;
    public BoundExpression Value { get; } = value;
}

/// <summary>A call statement (§7.3): the value of a function is discarded.</summary>
internal sealed class BoundCallStatement(ScriptNode syntax, BoundExpression call) : BoundStatement(syntax)
{
    /// <summary>A <see cref="BoundProcedureCall"/>, <see cref="BoundMemberCall"/>, <see cref="BoundBuiltinCall"/> or <see cref="BoundIntrinsicCall"/>.</summary>
    public BoundExpression Call { get; } = call;
}

/// <summary>A condition and the block it guards (an <c>If</c> or <c>ElseIf</c> clause).</summary>
internal sealed record BoundConditional(ScriptNode Syntax, BoundExpression Condition, BoundBlock Body);

/// <summary>Block and single-line <c>If</c> (§7.2): the first clause whose Boolean condition is true runs, else <see cref="Else"/>.
/// The first clause is the <c>If</c> itself (this statement's id); <c>ElseIf</c> clauses have their own ids (statement events of
/// a clause are optional for the interpreter; errors in an <c>ElseIf</c> condition resume after the whole block).</summary>
internal sealed class BoundIf(ScriptNode syntax, IReadOnlyList<BoundConditional> clauses, BoundBlock? @else) : BoundStatement(syntax)
{
    public IReadOnlyList<BoundConditional> Clauses { get; } = clauses;
    public BoundBlock? Else { get; } = @else;
}

internal enum CaseItemKind { Value, Range, Is }

/// <summary>A <c>Case</c> item, its values converted to the comparison type: <c>v</c> (equality), <c>a To b</c> (a ≤ e ≤ b) or <c>Is op v</c>.</summary>
internal sealed record BoundCaseItem(CaseItemKind Kind, BoundExpression Value, BoundExpression? Upper = null, ScriptBinaryOperator Operator = ScriptBinaryOperator.Equal);

internal sealed record BoundCase(ScriptNode Syntax, IReadOnlyList<BoundCaseItem> Items, BoundBlock Body);

/// <summary><c>Select Case</c> (§7.2): <see cref="Selector"/> (converted to <see cref="ComparisonType"/>: Double for numbers, String or
/// Boolean) is evaluated once; items are compared with <see cref="ScriptOperators.Compare"/> in order until one matches; the first
/// matching case runs.</summary>
internal sealed class BoundSelect(ScriptNode syntax, BoundExpression selector, ScalarType comparisonType, IReadOnlyList<BoundCase> cases, BoundCase? @else) : BoundStatement(syntax)
{
    public BoundExpression Selector { get; } = selector;
    public ScalarType ComparisonType { get; } = comparisonType;
    public IReadOnlyList<BoundCase> Cases { get; } = cases;
    public BoundCase? Else { get; } = @else;
}

/// <summary><c>For v = a To b [Step s]</c> (§7.2): start, limit and step are converted to the variable's type and evaluated once in
/// that order; the step defaults to 1; a zero step is error 5; the increment uses <see cref="ScriptOperators.Arithmetic"/>
/// with <see cref="ScriptBinaryOperator.Add"/> in the variable's type.</summary>
internal sealed class BoundFor(ScriptNode syntax, BoundVariableReference variable, BoundExpression start, BoundExpression limit, BoundExpression step, BoundBlock body) : BoundStatement(syntax)
{
    public BoundVariableReference Variable { get; } = variable;
    public ScalarType Type => (ScalarType)Variable.Type;
    public BoundExpression Start { get; } = start;
    public BoundExpression Limit { get; } = limit;
    public BoundExpression Step { get; } = step;
    public BoundBlock Body { get; } = body;
}

/// <summary>A loop condition: run while the Boolean condition is true, or until it is true (<see cref="IsUntil"/>).</summary>
internal sealed record BoundLoopCondition(bool IsUntil, BoundExpression Condition);

/// <summary><c>Do [While|Until c] … Loop [While|Until c]</c> and <c>While c … Wend</c> (as a <c>Do While</c>).</summary>
internal sealed class BoundDo(ScriptNode syntax, BoundLoopCondition? pre, BoundLoopCondition? post, BoundBlock body) : BoundStatement(syntax)
{
    /// <summary>A <c>While … Wend</c> loop: <c>Exit Do</c> never leaves it (§7.2).</summary>
    public bool IsWhileWend => Syntax is WhileBlock;
    public BoundLoopCondition? PreCondition { get; } = pre;
    public BoundLoopCondition? PostCondition { get; } = post;
    public BoundBlock Body { get; } = body;
}

/// <summary><c>With e … End With</c> (§7.2): evaluates <see cref="Target"/> once into the frame's with-holder <see cref="Slot"/>: an
/// object value, or (<see cref="IsReference"/>) a reference to a record variable, element or field, which locks an array like an
/// element reference (§5.2). <see cref="BoundWithReference"/> reads the holder.</summary>
internal sealed class BoundWith(ScriptNode syntax, int slot, BoundExpression target) : BoundStatement(syntax)
{
    public int Slot { get; } = slot;
    public BoundExpression Target { get; } = target;
    public bool IsReference => Target is BoundReference && Target.Type is RecordType;
    public BoundBlock Body { get; } = new();
}

/// <summary>
/// One <c>Branch</c> (§9.4). <see cref="WriteSet"/> lists the variables whose storage the branch may write (directly, through
/// procedures it calls and through <c>ByRef</c> arguments): the run-time rule resolves each to its storage location at the
/// <c>Parallel</c> statement (a reference parameter to the location it refers to, an element reference to its array; a module or
/// static variable to its slot; a local to the current frame's slot) and raises error 1032 when two branches' resolved sets
/// intersect. The body's labels are the branch's own (own error handler state and own <c>Err</c>, §12.2).
/// </summary>
internal sealed class BoundBranch(ScriptNode syntax, BoundBlock body) : BoundNode(syntax)
{
    public int Id => Syntax.StatementId;
    public BoundBlock Body { get; } = body;
    public List<VariableSymbol> WriteSet { get; } = [];
}

/// <summary><c>Parallel [Any] … End Parallel</c> (§9.4).</summary>
internal sealed class BoundParallel(ScriptNode syntax, bool isAny, IReadOnlyList<BoundBranch> branches) : BoundStatement(syntax)
{
    public bool IsAny { get; } = isAny;
    public IReadOnlyList<BoundBranch> Branches { get; } = branches;
}

/// <summary>New bounds for a dynamic array (§5.2): bounds are Long expressions evaluated left to right; a missing lower bound is 0.</summary>
internal sealed record BoundReDimItem(BoundReference Target, IReadOnlyList<(BoundExpression? Lower, BoundExpression Upper)> Bounds);

internal sealed class BoundReDim(ScriptNode syntax, bool preserve, IReadOnlyList<BoundReDimItem> items) : BoundStatement(syntax)
{
    public bool Preserve { get; } = preserve;
    public IReadOnlyList<BoundReDimItem> Items { get; } = items;
}

/// <summary><c>Erase a, …</c> (§5.2): resets a fixed-size array, releases a dynamic one.</summary>
internal sealed class BoundErase(ScriptNode syntax, IReadOnlyList<BoundReference> targets) : BoundStatement(syntax)
{
    public IReadOnlyList<BoundReference> Targets { get; } = targets;
}

internal enum ExitKind { Sub, Function, Do, For }

/// <summary><c>Exit Sub|Function|Do|For</c>: leaves the procedure or the innermost loop of that kind (never a <c>Branch</c>).</summary>
internal sealed class BoundExit(ScriptNode syntax, ExitKind kind) : BoundStatement(syntax)
{
    public ExitKind Kind { get; } = kind;
}

/// <summary><c>On Error GoTo label | GoTo 0 | Resume Next</c> (§12.2), for the current activation (or branch).</summary>
internal sealed class BoundOnError(ScriptNode syntax, OnErrorMode mode, BoundLabel? label) : BoundStatement(syntax)
{
    public OnErrorMode Mode { get; } = mode;
    public BoundLabel? Label { get; } = label;
}

/// <summary><c>Resume Next</c> (<see cref="Label"/> null) or <c>Resume label</c> (§12.2).</summary>
internal sealed class BoundResume(ScriptNode syntax, BoundLabel? label) : BoundStatement(syntax)
{
    public BoundLabel? Label { get; } = label;
}

/// <summary><c>RaiseEvent Name(args)</c> (§9.5): arguments converted to the event's parameter types, in parameter order.</summary>
internal sealed class BoundRaiseEvent(ScriptNode syntax, EventSymbol @event, IReadOnlyList<BoundExpression> arguments) : BoundStatement(syntax)
{
    public EventSymbol Event { get; } = @event;
    public IReadOnlyList<BoundExpression> Arguments { get; } = arguments;
}

/// <summary><c>Sleep ms</c> (§9.2): a Long duration, 0 … 600,000 (error 5 otherwise).</summary>
internal sealed class BoundSleep(ScriptNode syntax, BoundExpression duration) : BoundStatement(syntax)
{
    public BoundExpression Duration { get; } = duration;
}

/// <summary><c>Wait For x.Event[(captures)]</c> (§9.5): takes the oldest queued event of the kind and writes its arguments into the
/// capture variables (exactly the event's parameter types).</summary>
internal sealed class BoundWaitFor(ScriptNode syntax, EventKind kind, IReadOnlyList<BoundVariableReference> captures) : BoundStatement(syntax)
{
    public EventKind Kind { get; } = kind;
    public IReadOnlyList<BoundVariableReference> Captures { get; } = captures;
}

/// <summary><c>Unload x</c> (§8.2): <see cref="Target"/> is a <c>Character</c> value.</summary>
internal sealed class BoundUnload(ScriptNode syntax, BoundExpression target) : BoundStatement(syntax)
{
    public BoundExpression Target { get; } = target;
}

/// <summary><c>DoEvents</c> (§9.5).</summary>
internal sealed class BoundDoEvents(ScriptNode syntax) : BoundStatement(syntax);

/// <summary><c>End</c> (§9.7).</summary>
internal sealed class BoundEnd(ScriptNode syntax) : BoundStatement(syntax);

// ─────────────────────────────────────────── expressions ───────────────────────────────────────────

/// <summary>
/// A typed expression. When <see cref="Constant"/> is set the expression is a constant expression (§5.1) already evaluated by the
/// binder: the interpreter uses the value and evaluates nothing.
/// </summary>
internal abstract class BoundExpression(ScriptNode syntax, BoundType type) : BoundNode(syntax)
{
    public BoundType Type { get; } = type;
    public ScriptValue? Constant { get; init; }
}

/// <summary>A literal or folded constant (exact value; Single and Double keep their bits).</summary>
internal sealed class BoundLiteral(ScriptNode syntax, ScriptValue value) : BoundExpression(syntax, ScalarType.Of(value.Type))
{
    public ScriptValue Value { get; } = value;
}

/// <summary><c>Nothing</c>.</summary>
internal sealed class BoundNothing(ScriptNode syntax) : BoundExpression(syntax, NothingType.Instance);

internal enum ConversionKind
{
    /// <summary>§6.2 numeric conversion (<see cref="ScriptConversions.ToNumeric"/>): widening of operands, assignment narrowing.</summary>
    Numeric,
    /// <summary>The conversion functions <c>CByte … CStr</c> and the <c>CStr</c> of <c>&amp;</c> operands (<see cref="ScriptConversions.Explicit"/>).</summary>
    Explicit,
}

internal sealed class BoundConversion(ScriptNode syntax, BoundExpression operand, ScalarType target, ConversionKind kind) : BoundExpression(syntax, target)
{
    public BoundExpression Operand { get; } = operand;
    public ScalarType Target => (ScalarType)Type;
    public ConversionKind Kind { get; } = kind;
}

internal enum UnaryOperator { Negate, Not }

/// <summary>Unary <c>-</c> (<see cref="ScriptOperators.Negate"/>; a Byte operand was converted to Integer) or <c>Not</c>
/// (<see cref="ScriptOperators.Not"/>; Single and Double operands were converted to Long).</summary>
internal sealed class BoundUnary(ScriptNode syntax, UnaryOperator op, BoundExpression operand) : BoundExpression(syntax, operand.Type)
{
    public UnaryOperator Operator { get; } = op;
    public BoundExpression Operand { get; } = operand;
}

/// <summary>
/// A binary operator with operands already converted as the Values contract requires: <c>Add … Modulo</c> →
/// <see cref="ScriptOperators.Arithmetic"/>, <c>Power</c> → <see cref="ScriptOperators.Power"/>, <c>Concatenate</c> (<c>&amp;</c> and
/// String <c>+</c>) → <see cref="ScriptOperators.Concatenate"/>, comparisons → <see cref="ScriptOperators.Compare"/> (Boolean result),
/// <c>And … Imp</c> → <see cref="ScriptOperators.Logical"/>. Both operands are always evaluated, left first (§6.5).
/// </summary>
internal sealed class BoundBinary(ScriptNode syntax, ScriptBinaryOperator op, BoundExpression left, BoundExpression right, BoundType type) : BoundExpression(syntax, type)
{
    public ScriptBinaryOperator Operator { get; } = op;
    public BoundExpression Left { get; } = left;
    public BoundExpression Right { get; } = right;
}

/// <summary><c>a Is b</c>: reference identity of two objects (or both <c>Nothing</c>).</summary>
internal sealed class BoundIs(ScriptNode syntax, BoundExpression left, BoundExpression right) : BoundExpression(syntax, ScalarType.Boolean)
{
    public BoundExpression Left { get; } = left;
    public BoundExpression Right { get; } = right;
}

/// <summary>A pure built-in (§11) with exactly the arguments <see cref="Builtins.Evaluate"/> expects (converted, defaults filled).</summary>
internal sealed class BoundBuiltinCall(ScriptNode syntax, BuiltinFunction function, IReadOnlyList<BoundExpression> arguments, BoundType type) : BoundExpression(syntax, type)
{
    public BuiltinFunction Function { get; } = function;
    public IReadOnlyList<BoundExpression> Arguments { get; } = arguments;
}

/// <summary>Built-ins that are not pure (§11): they need the instance, the execution or the host.</summary>
internal enum Intrinsic
{
    /// <summary><c>Rnd</c> → Single (§11.5).</summary>
    Rnd,
    /// <summary><c>Randomize [seed]</c>: argument 0 is a Long (already converted with <c>CLng</c>) or absent (instance seed).</summary>
    Randomize,
    /// <summary><c>LBound(a[, d])</c>, <c>UBound(a[, d])</c> → Long: argument 0 is an array reference, argument 1 a Long or absent (1).</summary>
    LBound, UBound,
    /// <summary><c>LoadCharacter(id)</c>, <c>HostCharacter(name)</c> → Character; <see cref="BoundIntrinsicCall.Name"/> is the constant.</summary>
    LoadCharacter, HostCharacter,
    /// <summary><c>HostObject(name)</c> → the target's interface type (<see cref="BoundIntrinsicCall.Interface"/>).</summary>
    HostObject,
    /// <summary><c>LoadResource(id)</c> → Resource; <c>LoadResString(id)</c> → String (§10.3).</summary>
    LoadResource, LoadResString,
    /// <summary><c>Err.Number</c> → Long, <c>Err.Description</c>, <c>Err.Source</c> → String (§12.2).</summary>
    ErrNumber, ErrDescription, ErrSource,
    /// <summary><c>Err.Raise number[, source[, description]]</c>: Long, String, String (absent when not written).</summary>
    ErrRaise,
    /// <summary><c>Err.Clear</c>.</summary>
    ErrClear,
}

/// <summary>A non-pure built-in. Arguments are converted; an absent optional argument is null.</summary>
internal sealed class BoundIntrinsicCall(ScriptNode syntax, Intrinsic intrinsic, IReadOnlyList<BoundExpression?> arguments, BoundType type) : BoundExpression(syntax, type)
{
    public Intrinsic Intrinsic { get; } = intrinsic;
    public IReadOnlyList<BoundExpression?> Arguments { get; } = arguments;
    /// <summary>The constant id or binding name of <c>LoadCharacter</c>, <c>HostCharacter</c>, <c>HostObject</c>, <c>LoadResource</c>, <c>LoadResString</c>.</summary>
    public string? Name { get; init; }
    /// <summary>The interface the target of <c>HostObject</c> declares (checked against the binding at <c>createInstance</c>).</summary>
    public string? Interface { get; init; }
}

internal enum ArgumentKind
{
    /// <summary><c>ByVal</c>: <see cref="BoundArgument.Value"/> converted to the parameter type, copied into a new frame slot.</summary>
    Value,
    /// <summary><c>ByRef</c> with an assignable argument of exactly the parameter type: <see cref="BoundArgument.Value"/> is a
    /// <see cref="BoundReference"/> whose location the parameter refers to (indexes evaluated once at the call; an element or a field
    /// of an element locks its array until the call returns).</summary>
    Reference,
    /// <summary><c>ByRef</c> with another argument (expression, constant, parenthesized, property, <c>With</c> object member): a
    /// temporary initialized with <see cref="BoundArgument.Value"/> (converted), counted as a storage cell (decision B.6).</summary>
    Temporary,
    /// <summary>An array parameter: <see cref="BoundArgument.Value"/> is a reference to an array of exactly the element type.</summary>
    Array,
    /// <summary>An omitted <c>Optional</c> argument: <see cref="BoundArgument.Default"/> (null for an object parameter: <c>Nothing</c>);
    /// a <c>ByRef</c> parameter receives a temporary holding it.</summary>
    Default,
}

internal sealed record BoundArgument(ArgumentKind Kind, BoundExpression? Value, ScriptValue? Default = null);

/// <summary>A call of a script procedure (§7.3): one argument per parameter, in parameter order (named arguments are already
/// placed). The arguments are evaluated left to right in source order (§6.8): <see cref="EvaluationOrder"/> lists parameter indexes
/// in the order their arguments were written; omitted ones follow.</summary>
internal sealed class BoundProcedureCall(ScriptNode syntax, ProcedureSymbol procedure, IReadOnlyList<BoundArgument> arguments, IReadOnlyList<int> order) : BoundExpression(syntax, procedure.IsFunction ? procedure.ReturnType : VoidType.Instance)
{
    public ProcedureSymbol Procedure { get; } = procedure;
    public IReadOnlyList<BoundArgument> Arguments { get; } = arguments;
    public IReadOnlyList<int> EvaluationOrder { get; } = order;
}

/// <summary>
/// A method or function call on a character or host object (§8.3, §10.2). <see cref="Target"/> is evaluated first (error 91 for
/// <c>Nothing</c>), then the arguments in <see cref="EvaluationOrder"/>. <see cref="Arguments"/> has one entry per member parameter in
/// parameter order, converted to the parameter type; null for an omitted optional parameter without default (passed as absent).
/// </summary>
internal sealed class BoundMemberCall(ScriptNode syntax, BoundExpression target, ObjectMember member, IReadOnlyList<BoundExpression?> arguments, IReadOnlyList<int> order) : BoundExpression(syntax, member.ValueType ?? VoidType.Instance)
{
    public BoundExpression Target { get; } = target;
    public ObjectMember Member { get; } = member;
    public IReadOnlyList<BoundExpression?> Arguments { get; } = arguments;
    public IReadOnlyList<int> EvaluationOrder { get; } = order;
}

/// <summary>A property read of a character, resource or host object (synchronous; no lease, §9.4).</summary>
internal sealed class BoundPropertyRead(ScriptNode syntax, BoundExpression target, ObjectMember member) : BoundExpression(syntax, member.ValueType!)
{
    public BoundExpression Target { get; } = target;
    public ObjectMember Member { get; } = member;
}

/// <summary>An access to a member of an interface without description (§10.2): accepted with <c>unchecked-member</c>, never executable.</summary>
internal sealed class BoundUnchecked(ScriptNode syntax) : BoundExpression(syntax, UncheckedType.Instance);

/// <summary>An expression after a reported error.</summary>
internal sealed class BoundError(ScriptNode syntax) : BoundExpression(syntax, ErrorType.Instance);

// ─────────────────────────────────────────── references ───────────────────────────────────────────

/// <summary>
/// A storage designator (§7.4 "Representation"): read as a value in value positions, used as a location for assignment targets,
/// <c>ByRef</c> arguments, <c>With</c> holders, <c>ReDim</c>/<c>Erase</c> and captures.
/// </summary>
internal abstract class BoundReference(ScriptNode syntax, BoundType type) : BoundExpression(syntax, type)
{
    /// <summary>The variable whose storage contains the location (the <c>Parallel</c> storage unit, §9.4); null for a <c>With</c> holder.</summary>
    public abstract VariableSymbol? Root { get; }
}

/// <summary>A variable, parameter or function result. A reference parameter's slot holds a reference that is followed.</summary>
internal sealed class BoundVariableReference(ScriptNode syntax, VariableSymbol variable) : BoundReference(syntax, variable.Type)
{
    public VariableSymbol Variable { get; } = variable;
    public override VariableSymbol? Root => Variable;
}

/// <summary><c>a(i, …)</c>: indexes are Long expressions, one per dimension (error 9 for a wrong count at run time for dynamic arrays).</summary>
internal sealed class BoundElementReference(ScriptNode syntax, BoundReference array, IReadOnlyList<BoundExpression> indexes) : BoundReference(syntax, ((ArrayType)array.Type).Element)
{
    public BoundReference Array { get; } = array;
    public IReadOnlyList<BoundExpression> Indexes { get; } = indexes;
    public override VariableSymbol? Root => Array.Root;
}

/// <summary><c>p.Field</c>: a field of a record designator (a location), or of a record value such as a function result (then only
/// readable).</summary>
internal sealed class BoundFieldReference(ScriptNode syntax, BoundExpression record, RecordField field) : BoundReference(syntax, field.Type)
{
    public BoundExpression Record { get; } = record;
    public RecordField Field { get; } = field;
    public override VariableSymbol? Root => (Record as BoundReference)?.Root;
}

/// <summary>The value or reference held by an enclosing <c>With</c> (<see cref="BoundWith.Slot"/>).</summary>
internal sealed class BoundWithReference(ScriptNode syntax, BoundWith with, BoundType type) : BoundReference(syntax, type)
{
    public BoundWith With { get; } = with;
    public int Slot => With.Slot;
    /// <summary>The root of the <c>With</c> expression when it is a designator (also for an object variable: its lease unit).</summary>
    public override VariableSymbol? Root => (With.Target as BoundReference)?.Root;
}
