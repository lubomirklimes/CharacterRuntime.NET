using System.Runtime.ExceptionServices;
using CharacterRuntime.Script.Binding;
using CharacterRuntime.Script.Values;

namespace CharacterRuntime.Script.Execution;

/// <summary>
/// A script instance (CharacterScript.md §3.3): module variables, the <c>Static</c> locals of every procedure, the random generator, the
/// event queue and subscriptions, the executions and their scheduler, the storage accounting of §17.1 and the debugger state. It is the
/// portable engine: it knows the host only through <see cref="IScriptHost"/>. Nothing runs except inside <see cref="Settle"/> (and the
/// synchronous unwinding of <see cref="ScriptExecution.Cancel"/> and <see cref="Dispose"/>), which the host calls from its
/// <c>advance</c> (§9.3).
/// </summary>
internal sealed partial class ScriptInstance
{
    readonly List<ScriptExecution> executions = [];
    readonly List<QueuedEvent> queue = [];
    readonly Dictionary<VariableSymbol, ScriptObject?> subscriptions = [];
    readonly HashSet<Frame> liveFrames = [];
    ExceptionDispatchInfo? fault;
    /// <summary>Bulk work units not yet counted (decision N.1; <see cref="Work"/>).</summary>
    long pendingWork;
    /// <summary>Fibers stopped by the exhausted advance budget, in the order they stopped (innermost first).</summary>
    List<ScriptFiber> budgetStopped = [];
    /// <summary>The scheduling round the budget interrupted, and the position of its next fiber; null between rounds.</summary>
    List<ScriptFiber>? round;
    int roundNext;
    bool stoppedByBudget;

    ScriptInstance(BoundProgram program, IScriptHost host, long seed, ScriptLimits limits)
    {
        Program = program; Host = host; Seed = seed; Limits = limits;
        Random = new ScriptRandom(seed);
        Account = new StorageAccount(limits);
        Budget = new ScriptStatementBudget(ScriptStatementBudget.DefaultLimit);
        ModuleSlots = new Slot[program.ModuleVariables.Count];
        foreach (var v in program.ModuleVariables) ModuleSlots[v.Slot] = StorageOps.Default(v.Type);
        StaticSlots = new Slot[program.StaticVariables.Count];
        foreach (var v in program.StaticVariables) StaticSlots[v.Slot] = StorageOps.Default(v.Type);
        foreach (var v in program.ModuleVariables) if (v.IsWithEvents) subscriptions[v] = null;
        Account.Allocate(program.ModuleCells, 0);
    }

    /// <summary>
    /// <c>createInstance</c> (§10.1, §17.1): allocates the module variables and every procedure's <c>Static</c> locals. Returns null with
    /// the runtime diagnostic <c>limit-exceeded</c> when they need more storage cells than <paramref name="limits"/> allow. The program
    /// must be executable (<see cref="BoundProgram.IsExecutable"/>): anything else is misuse.
    /// </summary>
    public static ScriptInstance? Create(BoundProgram program, IScriptHost host, long seed, ScriptLimits? limits, out IReadOnlyList<string> refusals)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(host);
        if (!program.IsExecutable) throw new ArgumentException("The script has errors or unchecked host members and cannot run (CharacterScript.md §16.3).", nameof(program));
        limits ??= ScriptLimits.Default;
        limits.Validate();
        if (program.ModuleCells > limits.MaxStorageCells) { refusals = [ScriptDiagnosticCodes.LimitExceeded]; return null; }
        refusals = [];
        return new ScriptInstance(program, host, seed, limits);
    }

    public BoundProgram Program { get; }
    public IScriptHost Host { get; }
    public long Seed { get; }
    public ScriptLimits Limits { get; }
    public ScriptRandom Random { get; }
    public StorageAccount Account { get; }
    /// <summary>The statement budget of the current <c>advance</c> (§9.3); the script host replaces it by one budget shared by its
    /// instances and resets it at every <c>advance</c>.</summary>
    public ScriptStatementBudget Budget { get; set; }
    /// <summary>Report <c>script-statement</c> events (§16.4; editors).</summary>
    public bool Tracing { get; set; }
    internal Slot[] ModuleSlots { get; }
    internal Slot[] StaticSlots { get; }
    /// <summary>The execution started by the host or at idle (§3.3: at most one is active), or null when the instance is idle.</summary>
    public ScriptExecution? Active { get; private set; }
    public bool IsIdle => Active is null;
    /// <summary><c>End</c> ran or the host disposed the instance (§9.7): entries are refused with <c>instance-ended</c>.</summary>
    public bool IsEnded { get; private set; }
    public bool IsDisposed { get; private set; }
    /// <summary>The executions that have not finished, in start order (the active one and the handlers its <c>DoEvents</c> runs).</summary>
    public IReadOnlyList<ScriptExecution> Executions => executions;
    /// <summary>The events in the queue (§9.5), oldest first.</summary>
    public IReadOnlyList<QueuedEvent> Queue => queue;

    // ─────────────────────────────────────────── run ───────────────────────────────────────────

    /// <summary>
    /// <c>instance.run(entry, arguments)</c> (§3.2, §10.1): creates an execution of a <c>Public Sub</c>; its first statement runs in the
    /// next <see cref="Settle"/>. Arguments are positional (<paramref name="positional"/>) and/or named (<paramref name="named"/>,
    /// names ignoring case) and are converted to the parameter types as for assignment (§6.2). Refusals: <c>instance-ended</c>,
    /// <c>instance-busy</c>, <c>unknown-entry</c>, <c>argument-missing</c>, <c>argument-unknown</c> (an extra positional argument, an
    /// unknown or repeated name), <c>argument-type</c>.
    /// </summary>
    public ScriptExecution? Run(string entry, IReadOnlyList<ScriptValue>? positional, IReadOnlyDictionary<string, ScriptValue>? named, out IReadOnlyList<string> refusals)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        ArgumentNullException.ThrowIfNull(entry);
        if (IsEnded) { refusals = ["instance-ended"]; return null; }
        if (Active is not null) { refusals = ["instance-busy"]; return null; }
        var procedure = Program.Entry(entry);
        if (procedure is null) { refusals = ["unknown-entry"]; return null; }
        var codes = new SortedSet<string>(StringComparer.Ordinal);
        var parameters = procedure.Parameters;
        var given = new ScriptValue?[parameters.Count];
        positional ??= [];
        for (int i = 0; i < positional.Count; i++)
        {
            if (i >= parameters.Count) { codes.Add("argument-unknown"); break; }
            given[i] = positional[i];
        }
        if (named is not null)
        {
            foreach (var (name, value) in named)
            {
                int index = parameters.FindIndex(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
                if (index < 0 || given[index] is not null) { codes.Add("argument-unknown"); continue; }
                given[index] = value;
            }
        }
        var values = new ScriptValue[parameters.Count];
        for (int i = 0; i < parameters.Count; i++)
        {
            var p = parameters[i];
            if (given[i] is not { } value)
            {
                if (p.IsOptional && p.Default is { } d) values[i] = d;
                else codes.Add("argument-missing");
                continue;
            }
            if (ConvertForEntry(value, (ScalarType)p.Type) is { } converted) values[i] = converted;
            else codes.Add("argument-type");
        }
        if (codes.Count > 0) { refusals = [.. codes]; return null; }
        refusals = [];
        var execution = new ScriptExecution(this, Host.NextExecutionId(), procedure, values, null)
        {
            EntryArguments = [.. values.Select(Slot.Of)],
        };
        execution.Root.Body = () => RunExecution(execution);
        Active = execution;
        executions.Add(execution);
        return execution;
    }

    /// <summary>Host values converted to a parameter type as for assignment (§3.2, §6.2): numbers to any numeric type (error 6 → null),
    /// Strings and Booleans only to their own type; a String longer than the instance's string limit is refused (decision N.7).</summary>
    ScriptValue? ConvertForEntry(ScriptValue value, ScalarType type)
    {
        if (value.Type == ScriptScalarType.String) return type.Scalar == ScriptScalarType.String && ScalarText.Length(value.AsString) <= Limits.MaxStringLength ? value : null;
        if (value.Type == type.Scalar) return value;
        if (!value.IsNumeric || !type.IsNumeric) return null;
        try { return ScriptConversions.ToNumeric(value, type.Scalar); }
        catch (ScriptErrorException) { return null; }
    }

    // ─────────────────────────────────────────── scheduler (§9.3, §9.4) ───────────────────────────────────────────

    /// <summary>
    /// The instance's part of <c>settle()</c> (§9.3) at the host's processed time: starts an event handler when the instance is idle
    /// (§9.5), then runs every runnable execution and branch — executions in start order, each execution's branches depth first in
    /// source order — each until it reaches an unsatisfied blocking point, in rounds, until nothing is runnable. Returns true when
    /// anything ran. Does nothing while the debugger suspends the instance (§9.3 "Paused execution").
    /// <para>
    /// The advance budget (decision N.3): when <see cref="Budget"/> runs out, every running fiber stops before its next statement and
    /// <see cref="Settle"/> returns at once with <see cref="IsStoppedByBudget"/> set; with the budget exhausted it does nothing at all. The
    /// host returns from its <c>advance</c> without moving the logical time; the next <c>advance</c> resets the budget and settles this
    /// instance first: the stopped fibers continue in the order they would have run (innermost first), then the interrupted round, so
    /// everything happens in the same order as without the stop.
    /// </para>
    /// </summary>
    public bool Settle()
    {
        stoppedByBudget = false;
        if (IsDisposed) return false;
        bool progressed = false;
        while (!IsSuspended)
        {
            if (Budget.IsExhausted) { stoppedByBudget = true; return progressed; }
            if (budgetStopped.Count > 0)
            {
                // continue the stopped fibers; fibers that stop again go before those still waiting (they are inner to them)
                var fiber = budgetStopped[0];
                budgetStopped.RemoveAt(0);
                var rest = budgetStopped;
                budgetStopped = [];
                if (fiber.State == FiberState.Waiting && fiber.Wait is BudgetWait) { Resume(fiber); progressed = true; }
                budgetStopped.AddRange(rest);
                if (ContinueHeld()) progressed = true;
                continue;
            }
            if (round is null)
            {
                if (Active is null && !IsEnded && TryStartHandler()) progressed = true;
                var runnable = new List<ScriptFiber>();
                foreach (var e in executions.ToArray()) Collect(e.Root, runnable);
                if (runnable.Count == 0) break;
                round = runnable;
                roundNext = 0;
            }
            if (roundNext >= round.Count) { round = null; continue; }
            var next = round[roundNext++];
            if (!IsRunnable(next)) continue;
            Resume(next);
            progressed = true;
            // a Parallel held by a suspension continues as soon as the branch it was starting has blocked (§16.6)
            ContinueHeld();
        }
        round = null;   // the debugger suspended the instance: its next settle starts a new round, as before
        return progressed;
    }

    /// <summary>The last <see cref="Settle"/> returned because the advance budget is exhausted (decision N.3); work may remain (stopped
    /// fibers, an unfinished round, or new rounds). The host returns from its <c>advance</c> without moving the logical time, and its
    /// next <c>advance</c> resets the budget and settles this instance first, then continues its own pass where it was.</summary>
    public bool IsStoppedByBudget => stoppedByBudget;

    /// <summary>Stops a fiber before a statement while the advance budget is exhausted (decision N.3).</summary>
    async ScriptTask PauseForBudget(ScriptFiber fiber)
    {
        var block = fiber.Block(BudgetWait.Instance);
        budgetStopped.Add(fiber);
        await block;
    }

    void Collect(ScriptFiber fiber, List<ScriptFiber> into)
    {
        if (IsRunnable(fiber)) into.Add(fiber);
        if (fiber.Children is { } children) foreach (var c in children) Collect(c, into);
    }

    bool IsRunnable(ScriptFiber f) => f.State switch
    {
        FiberState.NotStarted => true,
        FiberState.Waiting => f.Wait!.IsSatisfied(this),
        _ => false,
    };

    /// <summary>Runs a fiber until it blocks or finishes (synchronously).</summary>
    internal void Resume(ScriptFiber fiber)
    {
        if (pendingWork != 0) { Charge(fiber.Execution, pendingWork); pendingWork = 0; }
        if (fiber.State == FiberState.NotStarted)
        {
            fiber.State = FiberState.Running;
            ScriptStack.Run(() => fiber.Body!());
        }
        else
        {
            fiber.State = FiberState.Running;
            fiber.Wait = null;
            var continuation = fiber.Continuation!;
            fiber.Continuation = null;
            ScriptStack.Run(continuation);
        }
        // bulk work after the fiber's last statement (it blocked or finished) is its own; its next statement checks the limit
        if (pendingWork != 0) { Charge(fiber.Execution, pendingWork); pendingWork = 0; }
        if (fault is { } f) { fault = null; f.Throw(); }
    }

    /// <summary>The earliest <c>Sleep</c> deadline after <paramref name="after"/> among the waiting fibers (§9.3 candidates), or null.</summary>
    public double? NextSleepDeadline(double after)
    {
        double? best = null;
        foreach (var e in executions) Visit(e.Root);
        return best;

        void Visit(ScriptFiber f)
        {
            if (f.State == FiberState.Waiting && f.Wait is SleepWait s && s.Deadline > after && (best is null || s.Deadline < best)) best = s.Deadline;
            if (f.Children is { } children) foreach (var c in children) Visit(c);
        }
    }

    /// <summary>True when some fiber waits for a pending host operation (§9.3: R2 is consulted only then).</summary>
    public bool AwaitsOperation
    {
        get
        {
            bool found = false;
            foreach (var e in executions) Visit(e.Root);
            return found;
            void Visit(ScriptFiber f)
            {
                if (f.State == FiberState.Waiting && f.Wait is OperationWait { Operation.IsPending: true }) found = true;
                if (f.Children is { } children) foreach (var c in children) Visit(c);
            }
        }
    }

    // ─────────────────────────────────────────── executions ───────────────────────────────────────────

    async ScriptTask RunExecution(ScriptExecution execution)
    {
        var root = execution.Root;
        execution.Started = true;
        Host.Observe(new ScriptStarted(execution, execution.Entry.Name, execution.Arguments));
        try
        {
            await CallEntry(execution);
            root.Outcome = FiberOutcome.Completed;
        }
        catch (ScriptRuntimeError error)
        {
            root.Outcome = FiberOutcome.Failed;
            root.Failure = error;
        }
        catch (ScriptAbort)
        {
            root.Outcome = execution.EndRequested && ReferenceEquals(endingExecution, execution) ? FiberOutcome.Ended : FiberOutcome.Cancelled;
        }
        catch (Exception unexpected)
        {
            root.Outcome = FiberOutcome.Cancelled;
            fault = ExceptionDispatchInfo.Capture(unexpected);
        }
        finally
        {
            root.State = FiberState.Finished;
            FinishExecution(execution);
        }
    }

    ScriptExecution? endingExecution;

    void FinishExecution(ScriptExecution execution)
    {
        var root = execution.Root;
        execution.Status = root.Outcome switch
        {
            FiberOutcome.Completed => ScriptExecutionStatus.Completed,
            FiberOutcome.Failed => ScriptExecutionStatus.Failed,
            FiberOutcome.Ended => ScriptExecutionStatus.Ended,
            _ => ScriptExecutionStatus.Cancelled,
        };
        if (root.Failure is { } failure)
        {
            execution.Error = failure.Info;
            Host.Observe(new ScriptErrorRaised(execution, failure.Info, Handled: false));
        }
        execution.Leases.Clear();
        executions.Remove(execution);
        if (ReferenceEquals(Active, execution)) Active = null;
        Host.Observe(new ScriptEnded(execution, execution.Status, execution.Error));
        Host.ExecutionFinished(execution);
        if (stepFiber is { } s && ReferenceEquals(s.Execution, execution)) ClearStep();
    }

    /// <summary>Cancels an execution (§9.6) and the handler its <c>DoEvents</c> runs.</summary>
    internal void CancelExecution(ScriptExecution execution, bool ended)
    {
        if (execution.Status != ScriptExecutionStatus.Running) return;
        execution.CancelRequested = true;
        if (ended) execution.EndRequested = true;
        if (execution.DoEventsChild is { } child) CancelExecution(child, ended);
        if (!execution.Started && execution.Root.State == FiberState.NotStarted)
        {
            execution.Root.State = FiberState.Finished;
            execution.Root.Outcome = FiberOutcome.Cancelled;
            FinishExecution(execution);
            return;
        }
        CancelFiber(execution.Root);
    }

    /// <summary>Cancels a fiber: its nested branches first (innermost first), then the fiber. A waiting fiber unwinds at once (its host
    /// operation is abandoned); a running fiber (a host callback calling in) at its next statement or blocking point; a fiber waiting
    /// for branches or a handler that are still running is resumed when they have finished.</summary>
    internal void CancelFiber(ScriptFiber fiber)
    {
        if (fiber.State == FiberState.Finished) return;
        fiber.CancelRequested = true;
        if (ReferenceEquals(fiber, pausedFiber)) ReleaseSuspension();
        if (fiber.Children is { } children) foreach (var c in children) CancelFiber(c);
        switch (fiber.State)
        {
            case FiberState.NotStarted:
                fiber.State = FiberState.Finished;
                fiber.Outcome = FiberOutcome.Cancelled;
                break;
            case FiberState.Waiting:
                if (fiber.Wait is ParallelWait or ExecutionWait && !fiber.Wait.IsSatisfied(this)) break;
                fiber.Wait!.Abandon();
                fiber.ResumeWith = new ScriptAbort(fiber.Execution.EndRequested);
                Resume(fiber);
                break;
        }
    }

    /// <summary>True when a <c>Parallel</c> needs its parent's attention: a branch failed, a <c>Parallel Any</c> branch finished normally,
    /// or every branch has finished (§9.4).</summary>
    internal static bool ParallelResolved(ScriptFiber[] children, bool any)
    {
        bool all = true;
        foreach (var c in children)
        {
            if (c.State != FiberState.Finished) { all = false; continue; }
            if (c.Outcome == FiberOutcome.Failed) return true;
            if (any && c.Outcome == FiberOutcome.Completed) return true;
        }
        return all;
    }

    // ─────────────────────────────────────────── events (§9.5) ───────────────────────────────────────────

    /// <summary>
    /// Host input: the object <paramref name="source"/> raised <paramref name="eventName"/> (a character's <c>Click</c> or
    /// <c>DoubleClick</c>, or a host object event). For every <c>WithEvents</c> variable currently subscribed to the object whose kind
    /// is observed, the event is queued (<c>script-event-queued</c>), or dropped when the queue is full (<c>script-event-dropped</c>).
    /// The script host calls this in <c>settle</c>, never inside a running statement (§9.3). Arguments must have the event's types.
    /// </summary>
    public void DeliverEvent(ScriptObject source, string eventName, IReadOnlyList<ScriptValue> arguments)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (IsEnded) return;
        foreach (var kind in Program.ObservedEvents)
        {
            if (!string.Equals(kind.Event, eventName, StringComparison.OrdinalIgnoreCase)) continue;
            if (!subscriptions.TryGetValue(kind.Source, out var subscribed) || !ReferenceEquals(subscribed, source)) continue;
            if (arguments.Count != kind.ParameterTypes.Count || arguments.Where((a, i) => a.Type != kind.ParameterTypes[i].Scalar).Any())
                throw new ArgumentException($"The event {kind} takes ({string.Join(", ", kind.ParameterTypes)}).", nameof(arguments));
            var args = arguments.ToArray();
            if (queue.Count >= Limits.MaxQueuedEvents) { Host.Observe(new ScriptEventQueued(kind.Event, source, args, Dropped: true)); continue; }
            queue.Add(new QueuedEvent(kind, source, args));
            Host.Observe(new ScriptEventQueued(kind.Event, source, args, Dropped: false));
        }
    }

    internal bool HasQueued(EventKind kind) => queue.Exists(e => ReferenceEquals(e.Kind, kind));

    internal QueuedEvent Take(EventKind kind)
    {
        int index = queue.FindIndex(e => ReferenceEquals(e.Kind, kind));
        var e = queue[index];
        queue.RemoveAt(index);
        return e;
    }

    /// <summary>A <c>Set</c> of a <c>WithEvents</c> variable (§9.5 rebinding): removes its pending events and subscribes to the new object.</summary>
    internal void Rebind(VariableSymbol variable, ScriptObject? value)
    {
        for (int i = 0; i < queue.Count;)
        {
            var e = queue[i];
            if (ReferenceEquals(e.Kind.Source, variable)) { queue.RemoveAt(i); Host.Observe(new ScriptEventRemoved(e.Kind.Event, e.Source, e.Arguments, ByEnd: false)); }
            else i++;
        }
        subscriptions[variable] = value;
    }

    /// <summary>When idle: consumes the oldest queued event that has a handler and starts its handler execution (§9.5).</summary>
    bool TryStartHandler()
    {
        int index = queue.FindIndex(e => Program.Handlers.ContainsKey(e.Kind));
        if (index < 0) return false;
        var e = queue[index];
        queue.RemoveAt(index);
        Active = StartHandler(e, null);
        return true;
    }

    ScriptExecution StartHandler(QueuedEvent e, ScriptExecution? parent)
    {
        var handler = Program.Handlers[e.Kind];
        var execution = new ScriptExecution(this, Host.NextExecutionId(), handler, e.Arguments, parent) { EntryArguments = [.. e.Arguments.Select(Slot.Of)] };
        execution.Root.Body = () => RunExecution(execution);
        executions.Add(execution);
        Host.Observe(new ScriptEventTaken(e.Kind.Event, e.Source, e.Arguments, execution, ByHandler: true, -1));
        return execution;
    }

    // ─────────────────────────────────────────── End and disposal (§9.7) ───────────────────────────────────────────

    /// <summary><c>End</c>: ends the instance; the executing execution ends with status <c>ended</c>, every other one is cancelled.</summary>
    internal void EndInstance(ScriptExecution executing)
    {
        if (IsEnded) return;
        IsEnded = true;
        pauseRequested = false;
        endingExecution = executing;
        foreach (var e in executions.ToArray()) CancelExecution(e, ended: true);
        ClearQueue();
        Host.InstanceEnded(this);
    }

    void ClearQueue()
    {
        foreach (var e in queue) Host.Observe(new ScriptEventRemoved(e.Kind.Event, e.Source, e.Arguments, ByEnd: true));
        queue.Clear();
    }

    /// <summary><c>instance.dispose()</c> (§9.7, §10.1): as <c>End</c> (every execution is cancelled), then the instance's storage is
    /// released. Further calls are misuse, except <see cref="Dispose"/> itself and <see cref="Settle"/> (which does nothing).</summary>
    public void Dispose()
    {
        if (IsDisposed) return;
        if (!IsEnded)
        {
            IsEnded = true;
            foreach (var e in executions.ToArray()) CancelExecution(e, ended: false);
            ClearQueue();
            Host.InstanceEnded(this);
        }
        // waiting fibers were unwound by the cancellation; those that waited for running work are resumed here
        pauseRequested = false;
        ReleaseSuspension();
        Settle();
        held.Clear();
        IsDisposed = true;
        Account.Close();
    }

    // ─────────────────────────────────────────── storage helpers ───────────────────────────────────────────

    internal void FrameStarted(Frame frame) => liveFrames.Add(frame);
    internal void FrameEnded(Frame frame) => liveFrames.Remove(frame);

    /// <summary><c>Unload</c> (§8.2): every variable, array element and field of the instance that refers to the character becomes
    /// <c>Nothing</c>; a <c>WithEvents</c> variable loses its subscription (its queued events stay).</summary>
    internal void ClearReferences(ScriptObject target)
    {
        StorageOps.ClearObject(ModuleSlots, target, (slots, index) =>
        {
            var variable = Program.ModuleVariables[index];
            if (variable.IsWithEvents) subscriptions[variable] = null;
        });
        StorageOps.ClearObject(StaticSlots, target);
        foreach (var frame in liveFrames)
        {
            for (int i = 0; i < frame.Slots.Length; i++)
                if (!frame.Procedure.FrameSlots[i].IsReference) ClearOne(frame.Slots, i, target);
            foreach (var t in frame.Temporaries) StorageOps.ClearObject(t, target);
        }
    }

    static void ClearOne(Slot[] slots, int index, ScriptObject target)
    {
        switch (slots[index].Ref)
        {
            case ScriptObject o when ReferenceEquals(o, target): slots[index].Ref = null; break;
            case ScriptRecord r: StorageOps.ClearObject(r.Fields, target); break;
            case ScriptArray { Elements: { } e }: StorageOps.ClearObject(e, target); break;
        }
    }
}
