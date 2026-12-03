using CharacterRuntime.Script.Binding;
using CharacterRuntime.Script.Syntax;
using CharacterRuntime.Script.Values;

namespace CharacterRuntime.Script.Execution;

internal enum ScriptStepKind { None, Into, Over, Out }

/// <summary>Why the debugger suspended the instance (§16.6 <i>Reasons</i>), in precedence order.</summary>
internal enum SuspendReason { Breakpoint, Step, Pause }

/// <summary>Variable categories of §16.6.</summary>
internal enum VariableCategory { Parameter, Result, Local, Static, Module, Field, Element }

/// <summary>
/// A variable as the debugger shows it (§16.6): its name, type name, category, parameter passing, declaration and value — a scalar, an
/// object handle (null for <c>Nothing</c>), the fields of a record, or an array (<see cref="Array"/>, the live storage, read only by the
/// inspection code; <see cref="Children"/> holds the first <see cref="ScriptInstance.MaxInspectedElements"/> elements only when the
/// caller asked for them eagerly).
/// </summary>
internal sealed record ScriptVariableView(string Name, string Type, VariableCategory Category, ParameterPassing? Passing, bool WithEvents,
    SourceSpan? Declaration, ScriptValue? Scalar, ScriptObject? Object, IReadOnlyList<ScriptVariableView>? Children, ScriptArray? Array);

/// <summary>One frame of a context's call stack, innermost first: the procedure, the statement and its variables (parameters, function
/// result, locals and <c>Static</c> locals).</summary>
internal sealed record ScriptFrameView(string Procedure, int Statement, IReadOnlyList<ScriptVariableView> Variables);

/// <summary>Context states and blocking points of §16.6.</summary>
internal enum ContextState { NotStarted, Running, Runnable, Waiting, Suspended, Completed, Failed, Cancelled }
internal enum ContextWait { None, Request, HostCall, Sleep, Event, Branches, Handlers, Budget }

/// <summary>An execution context (§16.6) as inspected: the fiber (kept only by the snapshot that holds this view) and its members.</summary>
internal sealed record ScriptContextView(ScriptFiber Fiber, ContextState State, ContextWait Wait, double? Until, string? Procedure, int? Statement,
    bool IsSuspension, IReadOnlyList<ScriptStackEntry> CallStack);

internal sealed partial class ScriptInstance
{
    /// <summary>Elements given eagerly by the legacy views (<c>frames(execution)</c>, <c>moduleVariables()</c>).</summary>
    public const int MaxInspectedElements = 1000;
    /// <summary>The largest page <see cref="Elements"/> returns (§16.6: at least 1,000).</summary>
    public const int MaxElementPage = 10_000;

    readonly HashSet<int> breakpoints = [];
    ScriptFiber? pausedFiber;
    PauseWait? pause;
    bool pauseRequested;
    ScriptStepKind stepKind;
    ScriptFiber? stepFiber;
    int stepDepth;
    /// <summary><c>Parallel</c> statements that stopped starting their branches because of a suspension (§16.6), innermost last.</summary>
    readonly List<ScriptFiber> held = [];

    bool DebuggerActive => breakpoints.Count > 0 || stepKind != ScriptStepKind.None || pauseRequested;

    /// <summary>The instance is suspended by the debugger (§9.3 "Paused execution"): <see cref="Settle"/> runs nothing; the script host
    /// does not advance the clock.</summary>
    public bool IsSuspended => pausedFiber is not null;
    /// <summary>The paused fiber (execution or branch), or null.</summary>
    public ScriptFiber? PausedFiber => pausedFiber;
    /// <summary>The statement the instance is paused before (§16.2 current statement), or -1.</summary>
    public int PausedStatement { get; private set; } = -1;
    /// <summary>The reason of the current suspension (§16.6); meaningless while not suspended.</summary>
    public SuspendReason PausedReason { get; private set; }
    /// <summary>A pause is pending (§16.6 <c>suspendPending</c>).</summary>
    public bool IsPauseRequested => pauseRequested;

    /// <summary>Breakpoints by statement id (§16.1): the execution pauses before such a statement or clause.</summary>
    public void SetBreakpoints(IEnumerable<int> statementIds)
    {
        breakpoints.Clear();
        foreach (var id in statementIds) breakpoints.Add(id);
    }

    public IReadOnlyCollection<int> Breakpoints => breakpoints;

    /// <summary><c>suspend</c> (§16.6): a pause becomes pending unless the instance is suspended (then nothing happens) or has ended.</summary>
    public void RequestPause()
    {
        if (IsSuspended || IsEnded) return;
        pauseRequested = true;
    }

    /// <summary><c>cancelSuspend</c> (§16.6): withdraws a pending pause; true when one was pending. Nothing else changes.</summary>
    public bool CancelPause()
    {
        bool was = pauseRequested;
        pauseRequested = false;
        return was;
    }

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

    /// <summary>Before a statement or clause while the debugger is active (a suspension point, §16.6): suspends for a breakpoint, a
    /// completed step or a pending pause — the reason is the first of these that holds — reports <c>script-paused</c> with the context's
    /// identity captured here, and waits until the host continues. Every suspension ends the step and clears the pending pause.</summary>
    async ScriptTask Checkpoint(Activation act, int statement)
    {
        var fiber = act.Fiber;
        if (IsSuspended) return;   // defensive: nothing of a suspended instance runs (§16.6)
        bool byBreakpoint = breakpoints.Contains(statement);
        bool byStep = stepFiber is not null && (ReferenceEquals(stepFiber, fiber) || stepKind == ScriptStepKind.Into && stepFiber.IsAncestorOf(fiber)) && stepKind switch
        {
            ScriptStepKind.Into => true,
            ScriptStepKind.Over => fiber.Depth <= stepDepth,
            ScriptStepKind.Out => fiber.Depth < stepDepth,
            _ => false,
        };
        if (!byBreakpoint && !byStep && !pauseRequested) return;
        var reason = byBreakpoint ? SuspendReason.Breakpoint : byStep ? SuspendReason.Step : SuspendReason.Pause;
        pauseRequested = false;
        ClearStep();
        pausedFiber = fiber;
        PausedStatement = statement;
        PausedReason = reason;
        var wait = new PauseWait();
        pause = wait;
        Host.Observe(new ScriptPaused(fiber.Execution, fiber.BranchPath, statement, reason, fiber.CallStack()));
        await fiber.Block(wait);
    }

    // ─────────────────────────────────────────── Parallel starts across a suspension ───────────────────────────────────────────

    /// <summary>The branch <paramref name="child"/> (or a context nested in it) waits for the debugger: it is suspended, or it is itself
    /// holding the start of a nested <c>Parallel</c>.</summary>
    static bool HeldByDebugger(ScriptFiber child)
    {
        if (child.State == FiberState.Waiting && child.Wait is PauseWait or HoldWait) return true;
        if (child.Children is { } children) foreach (var c in children) if (HeldByDebugger(c)) return true;
        return false;
    }

    /// <summary>A suspension inside the branch a <c>Parallel</c> was starting: the parent stops starting branches (§16.6 <i>Suspension
    /// points</i>) and continues, in <see cref="ContinueHeld"/>, right after that branch reaches its next blocking point.</summary>
    async ScriptTask HoldForSuspension(ScriptFiber parent, ScriptFiber child)
    {
        var block = parent.Block(new HoldWait(child));
        held.Add(parent);
        await block;
    }

    /// <summary>Resumes the held <c>Parallel</c> starts whose branch no longer waits for the debugger, innermost first, while the instance
    /// is not suspended and the advance budget lasts.</summary>
    bool ContinueHeld()
    {
        bool progressed = false;
        while (held.Count > 0 && !IsSuspended && !Budget.IsExhausted)
        {
            var top = held[^1];
            if (top.State != FiberState.Waiting || top.Wait is not HoldWait h) { held.RemoveAt(held.Count - 1); continue; }
            if (HeldByDebugger(h.Child)) break;
            held.RemoveAt(held.Count - 1);
            Resume(top);
            progressed = true;
        }
        return progressed;
    }

    // ─────────────────────────────────────────── execution contexts (§16.6) ───────────────────────────────────────────

    /// <summary>The live execution contexts: executions in start order, each in pre-order (the implicit branch, then each running
    /// <c>Parallel</c>'s branches in source order, each followed by its nested contexts).</summary>
    public IReadOnlyList<ScriptContextView> Contexts()
    {
        var list = new List<ScriptContextView>();
        foreach (var e in executions) Visit(e.Root);
        return list;

        void Visit(ScriptFiber f)
        {
            list.Add(ContextOf(f));
            if (f.Children is { } children) foreach (var c in children) Visit(c);
        }
    }

    ScriptContextView ContextOf(ScriptFiber f)
    {
        var state = ContextState.Running;
        var wait = ContextWait.None;
        double? until = null;
        switch (f.State)
        {
            case FiberState.NotStarted: state = ContextState.NotStarted; break;
            case FiberState.Finished:
                state = f.Outcome switch { FiberOutcome.Completed => ContextState.Completed, FiberOutcome.Failed => ContextState.Failed, _ => ContextState.Cancelled };
                break;
            case FiberState.Waiting when ReferenceEquals(f, pausedFiber): state = ContextState.Suspended; break;
            case FiberState.Waiting:
                wait = f.Wait switch
                {
                    OperationWait o => o.IsHostCall ? ContextWait.HostCall : ContextWait.Request,
                    SleepWait => ContextWait.Sleep,
                    EventWait => ContextWait.Event,
                    ParallelWait or HoldWait => ContextWait.Branches,
                    ExecutionWait => ContextWait.Handlers,
                    BudgetWait => ContextWait.Budget,
                    _ => ContextWait.None,
                };
                if (f.Wait is SleepWait s) until = s.Deadline;
                state = f.Wait is BudgetWait || f.Wait is not HoldWait && f.Wait!.IsSatisfied(this) ? ContextState.Runnable : ContextState.Waiting;
                if (f.Wait is PauseWait) { wait = ContextWait.None; state = ContextState.Runnable; }   // released, not yet continued
                break;
        }
        string? procedure = null; int? statement = null;
        if (f.State is not (FiberState.NotStarted or FiberState.Finished) && f.Stack.Count > 0)
        {
            procedure = f.Stack[^1].Frame.Procedure.Name;
            statement = f.Stack[^1].Statement;
        }
        var stack = f.State is FiberState.NotStarted or FiberState.Finished ? [] : f.CallStack();
        return new ScriptContextView(f, state, wait, until, procedure, statement, ReferenceEquals(f, pausedFiber), stack);
    }

    /// <summary>Every execution and branch that has not finished, executions in start order, branches depth first in source order.</summary>
    internal IReadOnlyList<(ScriptExecution Execution, IReadOnlyList<int> Branch, FiberState State, int Statement)> Branches() =>
        [.. Contexts().Where(c => c.Fiber.State != FiberState.Finished).Select(c => (c.Fiber.Execution, c.Fiber.BranchPath, c.Fiber.State, c.Fiber.Stack.Count > 0 ? c.Fiber.Stack[^1].Statement : -1))];

    // ─────────────────────────────────────────── frames and variables (§16.6) ───────────────────────────────────────────

    /// <summary>The frames of a fiber's call stack, innermost first, with their variables; none for a fiber that has not started or has
    /// finished. <paramref name="eagerElements"/>: arrays also list their first elements (the legacy views).</summary>
    public IReadOnlyList<ScriptFrameView> Frames(ScriptFiber fiber, bool eagerElements = true)
    {
        var list = new List<ScriptFrameView>();
        if (fiber.State is FiberState.NotStarted or FiberState.Finished) return list;
        for (int i = fiber.Stack.Count - 1; i >= 0; i--) list.Add(FrameView(fiber.Stack[i], eagerElements));
        for (int i = fiber.Outer.Count - 1; i >= 0; i--) list.Add(FrameView(fiber.Outer[i], eagerElements));
        return list;
    }

    ScriptFrameView FrameView(Activation act, bool eager)
    {
        var frame = act.Frame;
        var variables = new List<ScriptVariableView>();
        foreach (var v in frame.Procedure.FrameSlots)
        {
            var location = Variable(frame, v).Location;
            var category = v.Kind == VariableKind.Parameter ? VariableCategory.Parameter : v.Kind == VariableKind.FunctionResult ? VariableCategory.Result : VariableCategory.Local;
            variables.Add(View(v.Name, v.Type, category, v.Kind == VariableKind.Parameter ? v.Passing : null, false, v.Span, location.Slot, eager));
        }
        foreach (var v in frame.Procedure.Statics) variables.Add(View(v.Name, v.Type, VariableCategory.Static, null, false, v.Span, StaticSlots[v.Slot], eager));
        return new ScriptFrameView(frame.Procedure.Name, act.Statement, variables);
    }

    /// <summary>The module variables in declaration order.</summary>
    public IReadOnlyList<ScriptVariableView> ModuleVariables(bool eagerElements = true) =>
        [.. Program.ModuleVariables.Select(v => View(v.Name, v.Type, VariableCategory.Module, null, v.IsWithEvents, v.Span, ModuleSlots[v.Slot], eagerElements))];

    static ScriptVariableView View(string name, BoundType type, VariableCategory category, ParameterPassing? passing, bool withEvents, SourceSpan? declaration, in Slot slot, bool eager)
    {
        switch (type)
        {
            case ScalarType: return new(name, type.Name, category, passing, withEvents, declaration, slot.Value, null, null, null);
            case RecordType r:
                {
                    var record = slot.Record;
                    return new(name, type.Name, category, passing, withEvents, declaration, null, null,
                        [.. r.Fields.Select(f => View(f.Name, f.Type, VariableCategory.Field, null, false, f.Declaration.Name.Span, record.Fields[f.Index], eager))], null);
                }
            case ArrayType:
                {
                    var array = slot.Array;
                    List<ScriptVariableView>? children = null;
                    if (eager)
                    {
                        children = [];
                        if (array.Elements is not null) children.AddRange(ElementViews(array, 0, MaxInspectedElements, eager));
                    }
                    return new(name, type.Name, category, passing, withEvents, declaration, null, null, children, array);
                }
            default: return new(name, type.Name, category, passing, withEvents, declaration, null, slot.Object, null, null);
        }
    }

    /// <summary>Total elements of an array's current storage (0 without storage).</summary>
    public static long ElementCount(ScriptArray array) => array.Elements?.LongLength ?? 0;

    /// <summary><c>elements(array, start, count)</c> (§16.6): at most <paramref name="count"/> elements from the flat position
    /// <paramref name="start"/>, last index fastest, read from the array's current storage; nested arrays give metadata only.</summary>
    public static IReadOnlyList<ScriptVariableView> Elements(ScriptArray array, long start, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        return [.. ElementViews(array, start, Math.Min(count, MaxElementPage), eager: false)];
    }

    static IEnumerable<ScriptVariableView> ElementViews(ScriptArray array, long start, int count, bool eager)
    {
        if (array.Elements is not { } elements) yield break;
        var index = new int[array.Rank];
        long end = Math.Min(elements.LongLength, start + count);
        for (long i = start; i < end; i++)
        {
            long rest = i;
            for (int d = array.Rank - 1; d >= 0; d--) { index[d] = (int)(array.Lower![d] + rest % array.Length![d]); rest /= array.Length[d]; }
            string name = "(" + string.Join(", ", index.Select(x => x.ToString(System.Globalization.CultureInfo.InvariantCulture))) + ")";
            yield return View(name, array.Element, VariableCategory.Element, null, false, null, elements[i], eager);
        }
    }
}
