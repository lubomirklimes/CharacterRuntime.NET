using CharacterRuntime.Core;
using CharacterRuntime.Script.Execution;
using CharacterRuntime.Script.Values;

namespace CharacterRuntime.Script;

/// <summary>
/// A script instance on a <see cref="ScriptHost"/> (CharacterScript.md §3.3, §10.1): module state, the event queue, the executions and the
/// debugger. Nothing runs outside the script host's <see cref="ScriptHost.Advance"/>, except the synchronous unwinding of a cancellation
/// or of <see cref="Dispose"/>. Script events (§16.4) are reported to <see cref="ScriptEventRaised"/> as they happen and returned by the
/// next <c>advance</c>; <c>RaiseEvent</c> calls <see cref="EventRaised"/> synchronously.
/// </summary>
public sealed class ScriptHostInstance : IDisposable
{
    readonly Dictionary<ScriptExecution, ScriptHostExecution> executions = new(ReferenceEqualityComparer.Instance);

    internal ScriptHostInstance(ScriptHost host, ScriptBindings bindings)
    {
        Host = host;
        Port = new InstancePort(this, bindings);
    }

    /// <summary>The script host this instance belongs to.</summary>
    public ScriptHost Host { get; }
    internal InstancePort Port { get; }
    internal ScriptInstance Engine { get; private set; } = null!;

    internal void Attach(ScriptInstance engine)
    {
        Engine = engine;
        Port.BindHostObjects();
    }

    public long Seed => Engine.Seed;
    public bool IsDisposed { get; private set; }
    /// <summary><c>End</c> ran or the instance was disposed (§9.7): entries are refused with <c>instance-ended</c>.</summary>
    public bool IsEnded => Engine.IsEnded;
    /// <summary>No execution is active (§3.3).</summary>
    public bool IsIdle => Engine.IsIdle;
    /// <summary>Report <c>script-statement</c> events (§16.4; editors highlight the running statement).</summary>
    public bool Tracing { get => Engine.Tracing; set => Engine.Tracing = value; }
    /// <summary>The executions that have not finished, in start order.</summary>
    public IReadOnlyList<ScriptHostExecution> Executions => [.. Engine.Executions.Select(Wrap)];

    /// <summary>Every script event of §16.4 this instance produces, at the moment it is produced.</summary>
    public event EventHandler<ScriptEvent>? ScriptEventRaised;
    /// <summary><c>RaiseEvent</c> (§9.5): called synchronously inside the statement. The listener may deliver input (queued) or cancel
    /// executions; starting an execution of this instance is refused (<c>instance-busy</c>).</summary>
    public event EventHandler<ScriptRaisedEventArgs>? EventRaised;

    // ─────────────────────────────────────────── session API (§10.1) ───────────────────────────────────────────

    /// <summary>
    /// <c>instance.run(entry, arguments)</c> (§10.1): creates an execution of the <c>Public Sub</c> <paramref name="entry"/>; its first
    /// statement runs in the next <c>advance</c>. Arguments are positional and/or named and are converted to the parameter types as for
    /// assignment. Refusals: <c>instance-ended</c>, <c>instance-busy</c>, <c>unknown-entry</c>, <c>argument-missing</c>,
    /// <c>argument-unknown</c>, <c>argument-type</c>. Throws <see cref="ObjectDisposedException"/> after <see cref="Dispose"/>.
    /// </summary>
    public ScriptStartResult Run(string entry = "Main", IReadOnlyList<ScriptValue>? arguments = null, IReadOnlyDictionary<string, ScriptValue>? namedArguments = null)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        ArgumentNullException.ThrowIfNull(entry);
        IReadOnlyList<string> refusals = [];
        var execution = Host.Operation(() => { var x = Engine.Run(entry, arguments, namedArguments, out var r); refusals = r; return x; });
        return execution is null ? new ScriptStartResult(null, [.. refusals.Order(StringComparer.Ordinal)]) : new ScriptStartResult(Wrap(execution), []);
    }

    /// <summary><c>instance.reportClick(agent)</c> (§8.3, §10.1): the player reports a click on the character; host input (§9.3).</summary>
    public void ReportClick(CharacterAgent agent) => Report(agent, "Click");

    /// <summary><c>instance.reportDoubleClick(agent)</c>.</summary>
    public void ReportDoubleClick(CharacterAgent agent) => Report(agent, "DoubleClick");

    void Report(CharacterAgent agent, string name)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        ArgumentNullException.ThrowIfNull(agent);
        Host.Enqueue(() => { if (Port.HandleOf(agent) is { } handle) DeliverEvent(handle, name, []); });
    }

    /// <summary>Queues an event of an object for the instance's subscriptions (moved in at settle).</summary>
    internal void DeliverEvent(ScriptObject source, string name, ScriptValue[] arguments)
    {
        if (IsDisposed) return;
        Engine.DeliverEvent(source, name, arguments);
    }

    /// <summary><c>instance.dispose()</c> (§9.7, §10.1): as <c>End</c> — every execution is cancelled, the queue cleared, the
    /// script-owned characters unloaded — then the instance's storage is released. Further calls are misuse, except this one.</summary>
    public void Dispose()
    {
        if (IsDisposed) return;
        Host.Operation(() =>
        {
            try { Engine.Dispose(); }
            finally
            {
                IsDisposed = true;
                Port.UnbindHostObjects();
                Host.Remove(this);
            }
            Host.Poll();
        });
    }

    // ─────────────────────────────────────────── debugger (§16.2) ───────────────────────────────────────────

    /// <summary>The instance is suspended at a breakpoint, a step or a pause: the script host does not advance (§9.3 "Paused execution").</summary>
    public bool IsSuspended => !IsDisposed && Engine.IsSuspended;
    /// <summary>The statement the instance is suspended before, or null.</summary>
    public int? SuspendedStatement => IsSuspended ? Engine.PausedStatement : null;
    /// <summary>Why the instance is suspended (§16.6 <i>Reasons</i>), or null when it is not.</summary>
    public ScriptSuspendReason? SuspendReason => IsSuspended ? (ScriptSuspendReason)Engine.PausedReason : null;
    /// <summary><c>suspendPending</c> (§16.6): a pause was requested with <see cref="Suspend"/> and has neither taken effect nor been
    /// withdrawn. It takes effect before the next statement any execution of the instance runs, also one started later.</summary>
    public bool IsSuspendPending => !IsDisposed && Engine.IsPauseRequested;

    /// <summary><c>setBreakpoints(statementIds)</c>: an execution pauses before such a statement or clause (§16.1 ids).</summary>
    public void SetBreakpoints(IEnumerable<int> statementIds)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        ArgumentNullException.ThrowIfNull(statementIds);
        Engine.SetBreakpoints(statementIds);
    }

    /// <summary><c>suspend</c> (§16.6): requests a pause before the next statement any execution of the instance runs
    /// (<see cref="IsSuspendPending"/>); it is reported by <c>script-paused</c> with reason <c>pause</c>. Nothing happens while the
    /// instance is suspended. Withdraw a pending pause with <see cref="CancelSuspend"/>.</summary>
    public void Suspend() { ObjectDisposedException.ThrowIf(IsDisposed, this); Engine.RequestPause(); }
    /// <summary><c>cancelSuspend</c> (§16.6): withdraws a pending pause; false when none was pending. It never resumes a suspended
    /// instance and changes nothing else (breakpoints, an active step, executions, time).</summary>
    public bool CancelSuspend() { ObjectDisposedException.ThrowIf(IsDisposed, this); return Engine.CancelPause(); }
    /// <summary><c>resume</c>: continues a suspended instance; the next <c>advance</c> continues from T.</summary>
    public void Resume() { ObjectDisposedException.ThrowIf(IsDisposed, this); Engine.Continue(); }
    public void StepInto() { ObjectDisposedException.ThrowIf(IsDisposed, this); Engine.StepInto(); }
    public void StepOver() { ObjectDisposedException.ThrowIf(IsDisposed, this); Engine.StepOver(); }
    public void StepOut() { ObjectDisposedException.ThrowIf(IsDisposed, this); Engine.StepOut(); }

    /// <summary>
    /// <c>contexts()</c> (§16.6): a snapshot of the instance's execution contexts — every unfinished execution in start order, each as its
    /// implicit branch followed by the branches of its running <c>Parallel</c> in source order, each followed by its nested contexts. A
    /// finished branch stays listed (completed, failed or cancelled) while its <c>Parallel</c> still runs. Read-only: it changes nothing
    /// in the instance.
    /// </summary>
    public IReadOnlyList<ScriptExecutionContext> GetExecutionContexts()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        return [.. Engine.Contexts().Select(v => new ScriptExecutionContext(this, v))];
    }

    /// <summary><c>frames(execution)</c>: the call stack of the execution (of its suspended context when the instance is suspended in
    /// it, else of its implicit branch), innermost first, with the variables of each frame; arrays also list their first 1,000 elements
    /// in <see cref="ScriptDebugVariable.Children"/>. Prefer <see cref="Frames(ScriptExecutionContext)"/>, which reads arrays in pages.</summary>
    public IReadOnlyList<ScriptDebugFrame> Frames(ScriptHostExecution execution)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        ArgumentNullException.ThrowIfNull(execution);
        if (!ReferenceEquals(execution.Instance, this)) throw new ArgumentException("The execution belongs to another instance.", nameof(execution));
        var fiber = Engine.PausedFiber is { } paused && ReferenceEquals(paused.Execution, execution.Engine) ? paused : execution.Engine.Root;
        return FramesOf(fiber, eagerElements: true);
    }

    /// <summary><c>frames(context)</c> (§16.6): the frames of a live execution context, innermost first, through the frames of its
    /// enclosing contexts, with classified variables; arrays give their metadata (<see cref="ScriptDebugVariable.Array"/>) and no
    /// elements. Empty when the context has not started, has finished or no longer exists. Reading frames changes nothing.</summary>
    public IReadOnlyList<ScriptDebugFrame> Frames(ScriptExecutionContext context)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        ArgumentNullException.ThrowIfNull(context);
        if (!ReferenceEquals(context.Instance, this)) throw new ArgumentException("The context belongs to another instance.", nameof(context));
        return FramesOf(context.Fiber, eagerElements: false);
    }

    IReadOnlyList<ScriptDebugFrame> FramesOf(ScriptFiber fiber, bool eagerElements) =>
        [.. Engine.Frames(fiber, eagerElements).Select(f => new ScriptDebugFrame(f.Procedure, f.Statement, [.. f.Variables.Select(v => ScriptDebugFacts.Variable(this, v))]))];

    /// <summary>The module variables in declaration order; arrays also list their first 1,000 elements.</summary>
    public IReadOnlyList<ScriptDebugVariable> ModuleVariables() => ModuleVariables(includeElements: true);

    /// <summary>The module variables in declaration order (§16.6 <c>moduleVariables()</c>); with <paramref name="includeElements"/> false
    /// arrays give their metadata only (read their elements with <see cref="GetArrayElements"/>).</summary>
    public IReadOnlyList<ScriptDebugVariable> ModuleVariables(bool includeElements)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        return [.. Engine.ModuleVariables(includeElements).Select(v => ScriptDebugFacts.Variable(this, v))];
    }

    /// <summary>
    /// <c>elements(array, start, count)</c> (§16.6): at most <paramref name="count"/> elements (at most 10,000 per call) of an array variable
    /// this instance reported, from the 0-based position <paramref name="start"/> in index-tuple order with the last index varying fastest,
    /// read from the array's current storage. Each element is named by its index tuple (<c>(1, 2)</c>); arrays inside elements give
    /// metadata only. Empty when <paramref name="start"/> is at or after the element count.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="array"/> is not an array variable of this instance.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="start"/> or <paramref name="count"/> is negative.</exception>
    public IReadOnlyList<ScriptDebugVariable> GetArrayElements(ScriptDebugVariable array, long start, int count)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        ArgumentNullException.ThrowIfNull(array);
        if (array.Storage is not { } storage || !ReferenceEquals(array.Owner, this)) throw new ArgumentException("Not an array variable of this instance.", nameof(array));
        return [.. ScriptInstance.Elements(storage, start, count).Select(v => ScriptDebugFacts.Variable(this, v))];
    }

    /// <summary>The current metadata of an array variable this instance reported (the array may have changed since the variable was
    /// read).</summary>
    public ScriptArrayInfo GetArrayInfo(ScriptDebugVariable array)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        ArgumentNullException.ThrowIfNull(array);
        if (array.Storage is not { } storage || !ReferenceEquals(array.Owner, this)) throw new ArgumentException("Not an array variable of this instance.", nameof(array));
        return ScriptDebugFacts.ArrayInfo(storage);
    }

    // ─────────────────────────────────────────── internals ───────────────────────────────────────────

    internal ScriptHostExecution Wrap(ScriptExecution execution)
    {
        if (!executions.TryGetValue(execution, out var wrapper)) executions[execution] = wrapper = new ScriptHostExecution(this, execution);
        return wrapper;
    }

    internal void Forget(ScriptExecution execution) => executions.Remove(execution);

    internal void Emit(ScriptEvent e)
    {
        Host.Record(e);
        Host.Notify(ScriptEventRaised, this, e);
    }

    internal void Raise(ScriptHostExecution execution, string name, IReadOnlyList<ScriptValue> arguments) =>
        Host.Notify(EventRaised, this, new ScriptRaisedEventArgs(execution, name, arguments));

    /// <summary><c>script-request-ended</c> (§16.4) at the request's own end time.</summary>
    internal void RequestEnded(RequestRecord r) => Emit(new ScriptEvent
    {
        Type = "script-request-ended", TimeMs = r.Request.EndedAtMs!.Value, Instance = this, Execution = r.Execution,
        Agent = r.Character.Agent, Request = r.Request,
        Status = r.Request.Status switch { RequestStatus.Completed => "completed", RequestStatus.Failed => "failed", _ => "cancelled" },
        Code = r.Request.FailureCode.Length > 0 ? r.Request.FailureCode : null,
    });

    public override string ToString() => $"script instance (seed {Seed})";
}

/// <summary>An execution (§3.3, §10.1): an entry started by <see cref="ScriptHostInstance.Run"/> or an event handler.</summary>
public sealed class ScriptHostExecution
{
    readonly TaskCompletionSource<ScriptExecutionResult> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal ScriptHostExecution(ScriptHostInstance instance, ScriptExecution engine) { Instance = instance; Engine = engine; }

    internal ScriptExecution Engine { get; }
    public ScriptHostInstance Instance { get; }
    /// <summary>The execution number (1, 2, … per script host in start order, handlers included).</summary>
    public int Id => Engine.Id;
    /// <summary>The entry point or handler, in its declared spelling.</summary>
    public string Entry => Engine.Entry.Name;
    public bool IsHandler => Engine.IsHandler;
    public ScriptExecutionState State => Map(Engine.Status);
    public ScriptExecutionError? Error => Engine.Error is { } e ? Map(e) : null;
    /// <summary>The awaitable result (§10.1); never faults.</summary>
    public Task<ScriptExecutionResult> Completion => completion.Task;

    /// <summary><c>execution.cancel()</c> (§9.6): takes effect at once at T — its requests are cancelled through the runtime, its waits and
    /// host calls abandoned — and the execution ends <c>cancelled</c>. False when it had already finished.</summary>
    public bool Cancel()
    {
        return Instance.Host.Operation(() =>
        {
            bool cancelled = Engine.Cancel();
            Instance.Host.Poll();
            return cancelled;
        });
    }

    internal void Finished() => completion.TrySetResult(new ScriptExecutionResult(State, Error));

    internal static ScriptExecutionState Map(ScriptExecutionStatus status) => status switch
    {
        ScriptExecutionStatus.Running => ScriptExecutionState.Running,
        ScriptExecutionStatus.Completed => ScriptExecutionState.Completed,
        ScriptExecutionStatus.Failed => ScriptExecutionState.Failed,
        ScriptExecutionStatus.Ended => ScriptExecutionState.Ended,
        _ => ScriptExecutionState.Cancelled,
    };

    internal static ScriptExecutionError Map(ScriptErrorInfo e) => new(e.Number, e.Description, e.Source, e.Statement < 0 ? null : e.Statement,
        e.Branch, [.. e.CallStack.Select(Frame)]);

    internal static ScriptCallFrame Frame(ScriptStackEntry s) => new(s.Procedure, s.Statement < 0 ? null : s.Statement);

    public override string ToString() => $"execution {Id} ({Entry}, {State})";
}
