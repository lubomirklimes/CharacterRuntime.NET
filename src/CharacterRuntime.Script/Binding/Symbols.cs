using CharacterRuntime.Script.Syntax;
using CharacterRuntime.Script.Values;

namespace CharacterRuntime.Script.Binding;

/// <summary>A declared name (CharacterScript.md §16.1 "Binding"): its declared spelling and the span of its declaration.</summary>
internal abstract class Symbol(string name, SourceSpan span)
{
    /// <summary>The spelling of the declaration (references are compared ignoring ASCII case).</summary>
    public string Name { get; } = name;
    public SourceSpan Span { get; } = span;
    public override string ToString() => Name;
}

/// <summary>Where a variable lives.</summary>
internal enum VariableKind
{
    /// <summary>A module variable: slot in the instance's module storage (allocated by <c>createInstance</c>).</summary>
    Module,
    /// <summary>A <c>Static</c> local: slot in the instance's static storage (shared by all activations of its procedure).</summary>
    Static,
    /// <summary>A local variable: slot in the frame of each call.</summary>
    Local,
    /// <summary>A parameter: slot in the frame; holds a value (<c>ByVal</c>) or a reference (<c>ByRef</c>, arrays).</summary>
    Parameter,
    /// <summary>The return value of a <c>Function</c> (assigned through the function's name): slot in the frame.</summary>
    FunctionResult,
}

/// <summary>Parameter passing (§7.4).</summary>
internal enum ParameterPassing
{
    /// <summary>A writable local copy initialized from the argument converted as for assignment.</summary>
    ByVal,
    /// <summary>The argument's storage location (or a temporary for a non-assignable argument).</summary>
    ByRef,
    /// <summary>An array parameter <c>Name() As T</c>: always a reference to the caller's array.</summary>
    Array,
}

/// <summary>
/// A variable, parameter or function result. <see cref="Slot"/> indexes the module storage (<see cref="VariableKind.Module"/>), the
/// instance's static storage (<see cref="VariableKind.Static"/>) or the frame (<see cref="ProcedureSymbol.FrameSlots"/>) of its
/// procedure. A frame slot of a <c>ByRef</c> or array parameter holds a reference (§7.4), every other slot holds storage of
/// <see cref="Type"/> (default-initialized, §5.1).
/// </summary>
internal sealed class VariableSymbol(string name, SourceSpan span, VariableKind kind, BoundType type, ProcedureSymbol? procedure, ScriptNode declaration) : Symbol(name, span)
{
    public VariableKind Kind { get; } = kind;
    public BoundType Type { get; internal set; } = type;
    /// <summary>The owning procedure; null for module variables.</summary>
    public ProcedureSymbol? Procedure { get; } = procedure;
    public int Slot { get; internal set; } = -1;
    public ScriptNode Declaration { get; } = declaration;
    /// <summary>A module <c>Dim WithEvents</c> variable (§9.5).</summary>
    public bool IsWithEvents { get; internal set; }
    // parameters
    public int ParameterIndex { get; internal set; } = -1;
    public ParameterPassing Passing { get; internal set; }
    public bool IsOptional { get; internal set; }
    /// <summary>The default of an <c>Optional</c> parameter, converted to the parameter type (§7.3); null for object parameters
    /// (whose default is <c>Nothing</c>).</summary>
    public ScriptValue? Default { get; internal set; }
    /// <summary>True when the frame slot holds a reference rather than storage (<c>ByRef</c> and array parameters).</summary>
    public bool IsReference => Kind == VariableKind.Parameter && Passing != ParameterPassing.ByVal;
    /// <summary>Static rule data: the variable is referenced somewhere (for <c>unused-variable</c>).</summary>
    internal bool Referenced { get; set; }
    /// <summary>True for local variables and parameters declared inside <see cref="DeclaringBranch"/> (§9.4 "locals of a branch").</summary>
    internal BranchClause? DeclaringBranch { get; set; }
}

/// <summary>A <c>Const</c> (module or procedure) with its value (§5.1); <see cref="Value"/> is null when its evaluation failed.</summary>
internal sealed class ConstantSymbol(string name, SourceSpan span, ConstantDeclarator declaration, ProcedureSymbol? procedure) : Symbol(name, span)
{
    public ConstantDeclarator Declaration { get; } = declaration;
    public ProcedureSymbol? Procedure { get; } = procedure;
    public BoundType Type { get; internal set; } = ErrorType.Instance;
    public ScriptValue? Value { get; internal set; }
    internal int State { get; set; }   // 0 not evaluated, 1 evaluating, 2 done
    internal bool Referenced { get; set; }
}

/// <summary>A script-declared event (§9.5): parameters are <c>ByVal</c> scalars.</summary>
internal sealed class EventSymbol(string name, SourceSpan span, EventDeclaration declaration) : Symbol(name, span)
{
    public EventDeclaration Declaration { get; } = declaration;
    public List<(string Name, ScalarType Type)> Parameters { get; } = [];
}

/// <summary>A record type name in the module scope.</summary>
internal sealed class RecordSymbol(string name, SourceSpan span, RecordType type) : Symbol(name, span)
{
    public RecordType Type { get; } = type;
}

/// <summary>
/// A <c>Sub</c> or <c>Function</c> (§7.3) with its frame layout: <see cref="FrameSlots"/> lists the parameters (in order), then the
/// function result, then the non-static locals; <see cref="Statics"/> are its <c>Static</c> locals (instance storage). A call allocates
/// <see cref="FrameCells"/> storage cells plus the argument temporaries (decision B.6).
/// </summary>
internal sealed class ProcedureSymbol(string name, SourceSpan span, ProcedureDeclaration declaration) : Symbol(name, span)
{
    public ProcedureDeclaration Declaration { get; } = declaration;
    public bool IsFunction => Declaration is FunctionProcedure;
    public bool IsPublic => Declaration.IsPublic;
    public List<VariableSymbol> Parameters { get; } = [];
    public BoundType ReturnType { get; internal set; } = VoidType.Instance;
    public VariableSymbol? Result { get; internal set; }
    public List<VariableSymbol> FrameSlots { get; } = [];
    public List<VariableSymbol> Statics { get; } = [];
    public List<ConstantSymbol> Constants { get; } = [];
    /// <summary>Number of <c>With</c> statements in the procedure: each has a frame-local holder (<see cref="BoundWith.Slot"/>).</summary>
    public int WithSlots { get; internal set; }
    /// <summary>The bound body; null only when binding failed before the body.</summary>
    public BoundBlock? Body { get; internal set; }
    /// <summary>An entry point (§3.2): a <c>Public Sub</c> with scalar parameters.</summary>
    public bool IsEntry { get; internal set; }
    /// <summary>The event this procedure handles (§9.5), or null.</summary>
    public EventKind? HandledEvent { get; internal set; }
    /// <summary>Storage cells of a frame without argument temporaries: <c>ByVal</c> parameters, non-static locals and the result.</summary>
    public long FrameCells { get; internal set; }
    /// <summary>Per parameter (in order): the procedure may write it, directly or through calls (§7.4 may-write fixed point).</summary>
    public bool[] MayWriteParameter { get; internal set; } = [];
    /// <summary>Module variables and <c>Static</c> locals the procedure may write, directly or through calls (§9.4 write sets).</summary>
    public HashSet<VariableSymbol> MayWriteGlobals { get; } = [];
    internal Dictionary<string, Symbol> Scope { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal Dictionary<string, LabelInfo> Labels { get; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>A label (§12.2) and the body that owns it (the procedure body or a <c>Branch</c> body).</summary>
internal sealed record LabelInfo(string Name, LabelNode Node, ScriptNode Scope);

/// <summary>
/// An event kind (§9.5): the <c>WithEvents</c> module variable and the event name (canonical spelling of the event's declaration when
/// known, else as written). Character events are <c>Click</c> and <c>DoubleClick</c>; host events come from the interface.
/// </summary>
internal sealed record EventKind(VariableSymbol Source, string Event, IReadOnlyList<ScalarType> ParameterTypes)
{
    public bool Matches(EventKind other) => ReferenceEquals(Source, other.Source) && string.Equals(Event, other.Event, StringComparison.OrdinalIgnoreCase);
    public override string ToString() => Source.Name + "." + Event;
}
