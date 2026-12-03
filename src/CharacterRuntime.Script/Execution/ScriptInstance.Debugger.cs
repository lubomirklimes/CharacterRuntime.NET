using CharacterRuntime.Script.Binding;
using CharacterRuntime.Script.Values;

namespace CharacterRuntime.Script.Execution;

internal enum ScriptStepKind { None, Into, Over, Out }

/// <summary>A variable as the debugger shows it (§16.2): its name, its type, and its value — a scalar, an object handle (null for
/// <c>Nothing</c>), or the fields or elements of a record or array (elements named by their index tuple, at most
/// <see cref="ScriptInstance.MaxInspectedElements"/>).</summary>
internal sealed record ScriptVariableView(string Name, string Type, ScriptValue? Scalar, ScriptObject? Object, IReadOnlyList<ScriptVariableView>? Children);

/// <summary>One frame of a paused fiber's call stack, innermost first: the procedure, the statement and its variables (parameters,
/// function result, locals and <c>Static</c> locals).</summary>
internal sealed record ScriptFrameView(string Procedure, int Statement, IReadOnlyList<ScriptVariableView> Variables);

/// <summary>A running execution or branch (§16.2 "branches"): the branch path, its state and the statement it is at.</summary>
internal sealed record ScriptBranchView(ScriptExecution Execution, IReadOnlyList<int> Branch, FiberState State, int Statement);

internal sealed partial class ScriptInstance
{
    public const int MaxInspectedElements = 1000;

    readonly HashSet<int> breakpoints = [];
    ScriptFiber? pausedFiber;
    PauseWait? pause;
    bool pauseRequested;
    ScriptStepKind stepKind;
    ScriptFiber? stepFiber;
    int stepDepth;

    bool DebuggerActive => breakpoints.Count > 0 || stepKind != ScriptStepKind.None || pauseRequested;

    /// <summary>The instance is suspended by the debugger (§9.3 "Paused execution"): <see cref="Settle"/> runs nothing; the script host
    /// does not advance the clock.</summary>
    public bool IsSuspended => pausedFiber is not null;
    /// <summary>The paused fiber (execution or branch), or null.</summary>
    public ScriptFiber? PausedFiber => pausedFiber;
    /// <summary>The statement the instance is paused before (§16.2 current statement), or -1.</summary>
    public int PausedStatement { get; private set; } = -1;

    /// <summary>Breakpoints by statement id (§16.1): the execution pauses before such a statement or clause.</summary>
    public void SetBreakpoints(IEnumerable<int> statementIds)
    {
        breakpoints.Clear();
        foreach (var id in statementIds) breakpoints.Add(id);
    }

    public IReadOnlyCollection<int> Breakpoints => breakpoints;

    /// <summary>Pauses before the next statement any fiber of the instance executes.</summary>
    public void RequestPause() => pauseRequested = true;

    /// <summary>Continues a paused instance (the host then advances as usual).</summary>
    public void Continue() => Release(ScriptStepKind.None);

    /// <summary>Continues and pauses again at the next statement of the paused fiber (entering calls).</summary>
    public void StepInto() => Release(ScriptStepKind.Into);

    /// <summary>Continues and pauses again at the next statement of the paused fiber in the same or an outer procedure.</summary>
    public void StepOver() => Release(ScriptStepKind.Over);

    /// <summary>Continues and pauses again at the next statement of the paused fiber in an outer procedure.</summary>
    public void StepOut() => Release(ScriptStepKind.Out);

    void Release(ScriptStepKind kind)
    {
        if (pausedFiber is not { } fiber) return;
        stepKind = kind;
        stepFiber = kind == ScriptStepKind.None ? null : fiber;
        stepDepth = fiber.Depth;
        ReleaseSuspension();
    }

    /// <summary>Ends a suspension without stepping (also used by disposal and cancellation).</summary>
    void ReleaseSuspension()
    {
        if (pause is { } p) p.Released = true;
        pause = null;
        pausedFiber = null;
        PausedStatement = -1;
    }

    void ClearStep() { stepKind = ScriptStepKind.None; stepFiber = null; }

    /// <summary>The stepped branch finished: stepping continues in the enclosing branch, as a step over the <c>Parallel</c>.</summary>
    void RetargetStep(ScriptFiber parent)
    {
        stepFiber = parent;
        stepKind = ScriptStepKind.Over;
        stepDepth = parent.Depth;
    }

    /// <summary>Before a statement or clause while the debugger is active: pauses for a breakpoint, a step or a pause request
    /// (<c>script-paused</c>, decision E.2) until the host continues.</summary>
    async ScriptTask Checkpoint(Activation act, int statement)
    {
        var fiber = act.Fiber;
        bool byBreakpoint = breakpoints.Contains(statement);
        bool byStep = stepFiber is not null && (ReferenceEquals(stepFiber, fiber) || stepKind == ScriptStepKind.Into && stepFiber.IsAncestorOf(fiber)) && stepKind switch
        {
            ScriptStepKind.Into => true,
            ScriptStepKind.Over => fiber.Depth <= stepDepth,
            ScriptStepKind.Out => fiber.Depth < stepDepth,
            _ => false,
        };
        if (!byBreakpoint && !byStep && !pauseRequested) return;
        pauseRequested = false;
        ClearStep();
        pausedFiber = fiber;
        PausedStatement = statement;
        var wait = new PauseWait();
        pause = wait;
        Host.Observe(new ScriptPaused(fiber.Execution, statement, byBreakpoint, fiber.CallStack()));
        await fiber.Block(wait);
    }

    // ─────────────────────────────────────────── inspection ───────────────────────────────────────────

    /// <summary>The frames of a fiber's call stack, innermost first, with their variables.</summary>
    public IReadOnlyList<ScriptFrameView> Frames(ScriptFiber fiber)
    {
        var list = new List<ScriptFrameView>();
        for (int i = fiber.Stack.Count - 1; i >= 0; i--) list.Add(FrameView(fiber.Stack[i]));
        for (int i = fiber.Outer.Count - 1; i >= 0; i--) list.Add(FrameView(fiber.Outer[i]));
        return list;
    }

    ScriptFrameView FrameView(Activation act)
    {
        var frame = act.Frame;
        var variables = new List<ScriptVariableView>();
        foreach (var v in frame.Procedure.FrameSlots)
        {
            var location = Variable(frame, v).Location;
            variables.Add(View(v.Name, v.Type, location.Slot));
        }
        foreach (var v in frame.Procedure.Statics) variables.Add(View(v.Name, v.Type, StaticSlots[v.Slot]));
        return new ScriptFrameView(frame.Procedure.Name, act.Statement, variables);
    }

    /// <summary>The module variables in declaration order.</summary>
    public IReadOnlyList<ScriptVariableView> ModuleVariables() =>
        [.. Program.ModuleVariables.Select(v => View(v.Name, v.Type, ModuleSlots[v.Slot]))];

    /// <summary>Every execution and branch that has not finished, executions in start order, branches depth first in source order.</summary>
    public IReadOnlyList<ScriptBranchView> Branches()
    {
        var list = new List<ScriptBranchView>();
        foreach (var e in executions) Visit(e.Root);
        return list;
        void Visit(ScriptFiber f)
        {
            if (f.State != FiberState.Finished)
                list.Add(new ScriptBranchView(f.Execution, f.BranchPath, f.State, f.Stack.Count > 0 ? f.Stack[^1].Statement : -1));
            if (f.Children is { } children) foreach (var c in children) Visit(c);
        }
    }

    static ScriptVariableView View(string name, BoundType type, in Slot slot)
    {
        switch (type)
        {
            case ScalarType: return new ScriptVariableView(name, type.Name, slot.Value, null, null);
            case RecordType r:
                {
                    var record = slot.Record;
                    return new ScriptVariableView(name, type.Name, null, null, [.. r.Fields.Select(f => View(f.Name, f.Type, record.Fields[f.Index]))]);
                }
            case ArrayType a:
                {
                    var array = slot.Array;
                    var children = new List<ScriptVariableView>();
                    if (array.Elements is { } elements)
                    {
                        var index = new int[array.Rank];
                        for (int i = 0; i < elements.Length && i < MaxInspectedElements; i++)
                        {
                            int rest = i;
                            for (int d = array.Rank - 1; d >= 0; d--) { index[d] = array.Lower![d] + rest % array.Length![d]; rest /= array.Length[d]; }
                            children.Add(View("(" + string.Join(", ", index.Select(x => x.ToString(System.Globalization.CultureInfo.InvariantCulture))) + ")", a.Element, elements[i]));
                        }
                    }
                    return new ScriptVariableView(name, type.Name, null, null, children);
                }
            default: return new ScriptVariableView(name, type.Name, null, slot.Object, null);
        }
    }
}
