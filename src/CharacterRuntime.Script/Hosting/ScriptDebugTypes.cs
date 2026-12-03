using CharacterRuntime.Core;
using CharacterRuntime.Script.Execution;
using CharacterRuntime.Script.Syntax;

namespace CharacterRuntime.Script;

// Public debugger and inspection types (CharacterScript.md §16.6). Every value here is an immutable copy taken at the moment of the call:
// nothing gives access to interpreter storage, and nothing changes when the instance runs again.

/// <summary>Why the debugger suspended an instance (§16.6 <i>Reasons</i>; the event <c>script-paused</c> carries the same reason as
/// <c>breakpoint</c>, <c>step</c> or <c>pause</c>). When several hold at one statement the first of these applies.</summary>
public enum ScriptSuspendReason { Breakpoint, Step, Pause }

/// <summary>The kind of an execution context (§16.6): the implicit branch of an entry, of a handler, or a <c>Branch</c> of a
/// <c>Parallel</c>.</summary>
public enum ScriptContextKind { Execution, Handler, Branch }

/// <summary>The state of an execution context (§16.6).</summary>
public enum ScriptContextState
{
    /// <summary>Created, not yet run (an execution before its first settle; a branch its <c>Parallel</c> has not started yet).</summary>
    NotStarted,
    /// <summary>Executing a statement (visible only from a host callback during an advance).</summary>
    Running,
    /// <summary>At a blocking point whose condition is satisfied, or stopped by the advance budget: continues in the next settle.</summary>
    Runnable,
    /// <summary>At a blocking point whose condition is not satisfied.</summary>
    Waiting,
    /// <summary>The context the debugger suspended.</summary>
    Suspended,
    /// <summary>A branch that finished normally while its <c>Parallel</c> still runs.</summary>
    Completed,
    /// <summary>A branch that failed while its <c>Parallel</c> still runs.</summary>
    Failed,
    /// <summary>A branch that was cancelled (for example a losing <c>Parallel Any</c> branch) while its <c>Parallel</c> still runs.</summary>
    Cancelled,
}

/// <summary>The blocking point of a waiting or runnable context (§16.6 <c>wait</c>).</summary>
public enum ScriptContextWait { None, Request, HostCall, Sleep, Event, Branches, Handlers, Budget }

/// <summary>The <c>Parallel</c> of a branch context: its statement id, whether it is <c>Parallel Any</c>, and the branch's position
/// (1 for the first <c>Branch</c>).</summary>
public sealed record ScriptParallelInfo(int Statement, bool IsAny, int Position);

/// <summary>
/// An execution context (§16.6): one cooperative thread of an execution — its implicit branch, or one <c>Branch</c> of a running
/// <c>Parallel</c> — identified by the execution and the branch path (the statement ids of the enclosing <c>Branch</c> clauses, outermost
/// first; empty for the implicit branch), the same <c>Branch</c> as <c>script-paused</c>, <c>script-error</c> and
/// <c>script-statement</c> carry. A snapshot from <see cref="ScriptHostInstance.GetExecutionContexts"/>: its members never change; pass
/// it to <see cref="ScriptHostInstance.Frames(ScriptExecutionContext)"/> to read the live context's frames.
/// </summary>
public sealed class ScriptExecutionContext
{
    internal ScriptExecutionContext(ScriptHostInstance instance, ScriptContextView view)
    {
        var f = view.Fiber;
        Fiber = f;
        Instance = instance;
        Execution = instance.Wrap(f.Execution);
        Branch = f.BranchPath;
        Kind = f.Parent is not null ? ScriptContextKind.Branch : f.Execution.IsHandler ? ScriptContextKind.Handler : ScriptContextKind.Execution;
        Parent = f.Parent?.BranchPath;
        if (f.Branch?.Syntax.Parent is ParallelBlock block) Parallel = new ScriptParallelInfo(block.StatementId, block.IsAny, f.Index + 1);
        State = (ScriptContextState)view.State;
        Wait = (ScriptContextWait)view.Wait;
        WakeTimeMs = view.Until;
        Procedure = view.Procedure;
        Statement = view.Statement;
        IsSuspension = view.IsSuspension;
        CallStack = [.. view.CallStack.Select(ScriptHostExecution.Frame)];
    }

    internal ScriptFiber Fiber { get; }
    public ScriptHostInstance Instance { get; }
    public ScriptHostExecution Execution { get; }
    /// <summary>The branch path (empty for the implicit branch of the execution).</summary>
    public IReadOnlyList<int> Branch { get; }
    public ScriptContextKind Kind { get; }
    /// <summary>For a branch, the branch path of the context that runs its <c>Parallel</c>; null for an implicit branch.</summary>
    public IReadOnlyList<int>? Parent { get; }
    /// <summary>For a branch, its <c>Parallel</c>; null otherwise.</summary>
    public ScriptParallelInfo? Parallel { get; }
    public ScriptContextState State { get; }
    /// <summary>The blocking point of a <see cref="ScriptContextState.Waiting"/> or <see cref="ScriptContextState.Runnable"/> context.</summary>
    public ScriptContextWait Wait { get; }
    /// <summary>For <see cref="ScriptContextWait.Sleep"/>, the logical time (ms) the <c>Sleep</c> ends; null otherwise.</summary>
    public double? WakeTimeMs { get; }
    /// <summary>The procedure of the innermost frame (declared spelling), or null when the context has no frame.</summary>
    public string? Procedure { get; }
    /// <summary>The current statement of the innermost frame, or null when the context has no frame.</summary>
    public int? Statement { get; }
    /// <summary>The instance is suspended in this context.</summary>
    public bool IsSuspension { get; }
    /// <summary>The call stack, innermost first, through the frames of the enclosing contexts (as <c>script-error</c>'s).</summary>
    public IReadOnlyList<ScriptCallFrame> CallStack { get; }

    /// <summary>True when <paramref name="execution"/> and <paramref name="branch"/> identify this context (for example the
    /// <see cref="ScriptEvent.Execution"/> and <see cref="ScriptEvent.Branch"/> of <c>script-paused</c>).</summary>
    public bool Is(ScriptHostExecution? execution, IReadOnlyList<int>? branch) =>
        ReferenceEquals(execution, Execution) && (branch ?? []).SequenceEqual(Branch);

    public override string ToString() => $"execution {Execution.Id} [{string.Join(", ", Branch)}] {State}";
}

/// <summary>The declaration category of a debugger variable (§16.6).</summary>
public enum ScriptVariableCategory { Parameter, Result, Local, Static, Module, Field, Element }



/// <summary>What an object variable holds (§6.1).</summary>
public enum ScriptObjectKind { Character, Resource, HostObject }



/// <summary>Array metadata (§16.6): element type, storage, fixedness, rank, bounds and the total element count — without elements. Read
/// pages of elements with <see cref="ScriptHostInstance.GetArrayElements"/>.</summary>
public sealed record ScriptArrayInfo(string ElementType, bool IsAllocated, bool IsFixed, int Rank, IReadOnlyList<ScriptArrayBound> Bounds, long Count);

internal static class ScriptDebugFacts
{
    public static string ReasonText(SuspendReason reason) => reason switch
    {
        SuspendReason.Breakpoint => "breakpoint",
        SuspendReason.Step => "step",
        _ => "pause",
    };

    public static ScriptArrayInfo ArrayInfo(ScriptArray array)
    {
        var bounds = new ScriptArrayBound[array.Rank];
        for (int d = 0; d < bounds.Length; d++) bounds[d] = new ScriptArrayBound(array.Lower![d], array.Upper(d));
        return new ScriptArrayInfo(array.Element.Name, array.HasStorage, array.IsFixed, array.Rank, bounds, ScriptInstance.ElementCount(array));
    }

    public static ScriptDebugVariable Variable(ScriptHostInstance owner, ScriptVariableView v) =>
        new(v.Name, v.Type, v.Scalar, v.Object?.SourceName, v.Children is null ? null : [.. v.Children.Select(c => Variable(owner, c))])
        {
            Category = (ScriptVariableCategory)v.Category,
            Passing = v.Passing is { } p ? (ScriptParameterPassing)p : null,
            IsWithEvents = v.WithEvents,
            Declaration = v.Declaration,
            ObjectKind = v.Object switch { CharacterHandle => ScriptObjectKind.Character, ResourceHandle => ScriptObjectKind.Resource, HostObjectHandle => ScriptObjectKind.HostObject, _ => null },
            Agent = (v.Object as CharacterHandle)?.Agent,
            Array = v.Array is { } a ? ArrayInfo(a) : null,
            Storage = v.Array,
            Owner = owner,
        };
}
