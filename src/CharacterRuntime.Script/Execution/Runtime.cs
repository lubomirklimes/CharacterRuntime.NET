using CharacterRuntime.Script.Binding;
using CharacterRuntime.Script.Syntax;
using CharacterRuntime.Script.Values;

namespace CharacterRuntime.Script.Execution;

/// <summary>
/// A run-time error travelling up the interpreter (§12): created at the statement that raised it (with its call stack), caught by the
/// <c>On Error</c> state of the activations it passes, reported once as a <c>script-error</c> when its fate is decided. A
/// <see cref="Fatal"/> error (the statement limits of §9.3, error 1050) cannot be handled: it fails the execution.
/// </summary>
internal sealed class ScriptRuntimeError(ScriptErrorInfo info, bool fatal = false) : Exception(info.Description)
{
    public ScriptErrorInfo Info { get; } = info;
    public bool Fatal { get; } = fatal;
}

/// <summary>Cancellation or the end of the instance unwinding an execution or branch (§9.6, §9.7). It is not an error: <c>On Error</c>
/// never sees it and <c>Err</c> is not set.</summary>
internal sealed class ScriptAbort(bool ended) : Exception(ended ? "The script instance ended." : "The execution was cancelled.")
{
    public bool Ended { get; } = ended;
}

/// <summary>The <c>Err</c> object of an execution or branch (§12.2).</summary>
internal sealed class ErrState
{
    public int Number;
    public string Description = "";
    public string Source = "";
    public void Clear() { Number = 0; Description = ""; Source = ""; }
    public void Set(ScriptErrorInfo e) { Number = e.Number; Description = e.Description; Source = e.Source; }
}

/// <summary>
/// The storage of one procedure call (§5.1, §7.4, §17.1): parameters, the function result and the non-static locals by
/// <see cref="VariableSymbol.Slot"/>, the <c>With</c> holders, the argument temporaries and the references the frame owns (released,
/// with their array locks, when the call ends).
/// </summary>
internal sealed class Frame(ProcedureSymbol procedure, Slot[] slots, int depth)
{
    public ProcedureSymbol Procedure { get; } = procedure;
    public Slot[] Slots { get; } = slots;
    public Slot[] Withs { get; } = new Slot[procedure.WithSlots];
    public int Depth { get; } = depth;
    public long Cells;
    public readonly List<Reference> References = [];
    public readonly List<Slot[]> Temporaries = [];
    public bool Released;
}

/// <summary>A procedure body (or a <c>Branch</c> body) being executed by one fiber in one frame: the statement it is at and its own
/// <c>On Error</c> state (§12.2; a branch has its own, §9.4).</summary>
internal sealed class Activation(ScriptFiber fiber, Frame frame, BoundBlock body)
{
    public ScriptFiber Fiber { get; } = fiber;
    public Frame Frame { get; } = frame;
    public BoundBlock Body { get; } = body;
    public int Statement = -1;
    public OnErrorMode Mode = OnErrorMode.Disable;
    public BoundLabel? Label;
    /// <summary>A handler is active: it is handling an error and has not yet resumed (§12.2).</summary>
    public bool InHandler;
    public ScriptInstance Instance => Fiber.Execution.Instance;
    public ScriptCallContext Context => new(Fiber.Execution, Fiber, Statement);
}

internal enum FiberState { NotStarted, Running, Waiting, Finished }
internal enum FiberOutcome { None, Completed, Failed, Cancelled, Ended }

/// <summary>
/// A cooperative thread of an execution (§9.4): the execution's implicit branch, or one <c>Branch</c> of a running <c>Parallel</c>.
/// It runs until it reaches a blocking point (<see cref="Block"/>), then the scheduler resumes it when its <see cref="Wait"/> is
/// satisfied. Each branch has its own <c>Err</c> and activations; the frames of the procedure that contains the <c>Parallel</c> are
/// shared with its parent.
/// </summary>
internal sealed class ScriptFiber
{
    internal ScriptFiber(ScriptExecution execution, ScriptFiber? parent, BoundBranch? branch, int index)
    {
        Execution = execution; Parent = parent; Branch = branch; Index = index;
        BranchPath = parent is null ? [] : branch is null ? parent.BranchPath : [.. parent.BranchPath, branch.Id];
    }

    public ScriptExecution Execution { get; }
    public ScriptFiber? Parent { get; }
    /// <summary>The <c>Branch</c>, or null for the execution's implicit branch.</summary>
    public BoundBranch? Branch { get; }
    /// <summary>Position among the branches of its <c>Parallel</c> (source order).</summary>
    public int Index { get; }
    /// <summary>Statement ids of the enclosing <c>Branch</c> headers, outermost first (§16.4 <c>branch</c>).</summary>
    public IReadOnlyList<int> BranchPath { get; }
    public FiberState State { get; internal set; }
    public FiberOutcome Outcome { get; internal set; }
    internal Wait? Wait;
    internal Action? Continuation;
    internal Exception? ResumeWith;
    internal ScriptFiber[]? Children;
    internal bool CancelRequested;
    internal ScriptRuntimeError? Failure;
    internal readonly ErrState Err = new();
    internal readonly List<Activation> Stack = [];
    /// <summary>The activations below this branch (its parent's, for the call stack of §16.4).</summary>
    internal IReadOnlyList<Activation> Outer = [];
    /// <summary>The debugger resumed this fiber at the statement it paused before: do not pause there again.</summary>
    internal int SkipPauseAt = -1;
    internal Func<ScriptTask>? Body;

    public bool IsAncestorOf(ScriptFiber other)
    {
        for (var f = other.Parent; f is not null; f = f.Parent) if (ReferenceEquals(f, this)) return true;
        return false;
    }

    /// <summary>The call stack, innermost first (§16.4).</summary>
    public IReadOnlyList<ScriptStackEntry> CallStack()
    {
        var list = new List<ScriptStackEntry>();
        for (int i = Stack.Count - 1; i >= 0; i--) list.Add(new(Stack[i].Frame.Procedure.Name, Stack[i].Statement));
        for (int i = Outer.Count - 1; i >= 0; i--) list.Add(new(Outer[i].Frame.Procedure.Name, Outer[i].Statement));
        return list;
    }

    /// <summary>The number of procedure frames of this fiber's call stack (for stepping).</summary>
    internal int Depth => Stack.Count + Outer.Count;

    internal void ThrowIfCancelled()
    {
        if (CancelRequested || Execution.CancelRequested) throw new ScriptAbort(Execution.EndRequested);
    }

    /// <summary>Suspends the fiber at a blocking point until the scheduler resumes it (§9.2).</summary>
    internal BlockAwaitable Block(Wait wait)
    {
        // cancelled while running (a host callback cancelled or disposed): the wait it was about to enter is abandoned as a waiting
        // fiber's would be (§9.6: its request is cancelled, its host call receives the cancellation signal), then the fiber unwinds
        if (CancelRequested || Execution.CancelRequested) { wait.Abandon(); ThrowIfCancelled(); }
        return new BlockAwaitable(this, wait);
    }

    internal readonly struct BlockAwaitable(ScriptFiber fiber, Wait wait) : System.Runtime.CompilerServices.ICriticalNotifyCompletion
    {
        public BlockAwaitable GetAwaiter() => this;
        public bool IsCompleted => false;
        public void OnCompleted(Action continuation)
        {
            fiber.Wait = wait;
            fiber.Continuation = continuation;
            fiber.State = FiberState.Waiting;
        }
        public void UnsafeOnCompleted(Action continuation) => OnCompleted(continuation);
        public void GetResult()
        {
            if (fiber.ResumeWith is { } e) { fiber.ResumeWith = null; throw e; }
            fiber.ThrowIfCancelled();
        }
    }

    public override string ToString() => Branch is null ? $"execution {Execution.Id}" : $"execution {Execution.Id} branch {Branch.Id}";
}

/// <summary>What a waiting fiber waits for (§9.2).</summary>
internal abstract class Wait
{
    public abstract bool IsSatisfied(ScriptInstance instance);
    /// <summary>Cancellation of the waiting fiber: abandon host operations (§9.6).</summary>
    public virtual void Abandon() { }
}

sealed class SleepWait(double deadline) : Wait
{
    public double Deadline { get; } = deadline;
    public override bool IsSatisfied(ScriptInstance instance) => instance.Host.Now >= Deadline;
}

sealed class OperationWait(ScriptOperation operation, bool hostCall) : Wait
{
    public ScriptOperation Operation { get; } = operation;
    /// <summary>A host member call (§10.2) rather than a character request (§8.3), for inspection (§16.6 <c>wait</c>).</summary>
    public bool IsHostCall { get; } = hostCall;
    public override bool IsSatisfied(ScriptInstance instance) => !Operation.IsPending;
    public override void Abandon() => Operation.Abandon();
}

sealed class EventWait(EventKind kind) : Wait
{
    public EventKind Kind { get; } = kind;
    public override bool IsSatisfied(ScriptInstance instance) => instance.HasQueued(Kind);
}

sealed class ParallelWait(ScriptFiber parent, bool any) : Wait
{
    public override bool IsSatisfied(ScriptInstance instance) => ScriptInstance.ParallelResolved(parent.Children!, any);
}

sealed class ExecutionWait(ScriptExecution child) : Wait
{
    public override bool IsSatisfied(ScriptInstance instance) => child.Status != ScriptExecutionStatus.Running;
}

/// <summary>Stopped before a statement because the advance budget ran out (decision N.3): resumed only by the next settle, in the order
/// the fibers stopped (<see cref="ScriptInstance.Settle"/>).</summary>
sealed class BudgetWait : Wait
{
    public static readonly BudgetWait Instance = new();
    public override bool IsSatisfied(ScriptInstance instance) => false;
}

sealed class PauseWait : Wait
{
    public bool Released;
    public override bool IsSatisfied(ScriptInstance instance) => Released && !instance.IsSuspended;
}

/// <summary>A <c>Parallel</c> stopped starting its branches because the debugger suspended the instance inside the branch it was starting
/// (§16.6 <i>Suspension points</i>): the remaining branches start, in <see cref="ScriptInstance.Settle"/>, right after that branch has
/// reached its next blocking point or finished. Never satisfied by itself: the instance resumes the held fibers explicitly.</summary>
sealed class HoldWait(ScriptFiber child) : Wait
{
    public ScriptFiber Child { get; } = child;
    public override bool IsSatisfied(ScriptInstance instance) => false;
}

/// <summary>
/// One execution (§3.3, §10.1): an entry point started by the host, or an event handler. Its implicit branch is <see cref="Root"/>.
/// </summary>
internal sealed class ScriptExecution
{
    internal ScriptExecution(ScriptInstance instance, int id, ProcedureSymbol entry, IReadOnlyList<ScriptValue> arguments, ScriptExecution? parent)
    {
        Instance = instance; Id = id; Entry = entry; Arguments = arguments; Parent = parent;
        Root = new ScriptFiber(this, null, null, 0);
    }

    public ScriptInstance Instance { get; }
    public int Id { get; }
    public ProcedureSymbol Entry { get; }
    /// <summary>The entry or handler arguments (converted).</summary>
    public IReadOnlyList<ScriptValue> Arguments { get; }
    /// <summary>The execution whose <c>DoEvents</c> runs this handler, or null.</summary>
    public ScriptExecution? Parent { get; }
    public ScriptExecutionStatus Status { get; internal set; } = ScriptExecutionStatus.Running;
    public ScriptErrorInfo? Error { get; internal set; }
    public ScriptFiber Root { get; }
    public bool IsHandler => Entry.HandledEvent is not null;
    internal bool CancelRequested, EndRequested, Started;
    internal long StatementsAtTime;
    internal double CounterTime = double.NegativeInfinity;
    internal int Requests;
    /// <summary>Character and host-object leases of the branches (§9.4), by handle.</summary>
    internal readonly Dictionary<ScriptObject, ScriptFiber> Leases = new(ReferenceEqualityComparer.Instance);
    /// <summary>Arguments of the entry, already placed and converted, or the handler's event arguments.</summary>
    internal Slot[] EntryArguments = [];
    internal ScriptExecution? DoEventsChild;

    /// <summary>Cancels the execution (§9.6): false when it has already finished. Takes effect at once when it is waiting; a running
    /// statement (a host callback calling in) is abandoned at its next statement or blocking point.</summary>
    public bool Cancel()
    {
        if (Status != ScriptExecutionStatus.Running) return false;
        Instance.CancelExecution(this, ended: false);
        return true;
    }

    public override string ToString() => $"execution {Id} ({Entry.Name}, {Status})";
}

/// <summary>A queued event (§9.5).</summary>
internal sealed record QueuedEvent(EventKind Kind, ScriptObject Source, ScriptValue[] Arguments);
