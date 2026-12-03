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

    /// <summary>The instance is suspended at a breakpoint or step: the script host does not advance (§9.3 "Paused execution").</summary>
    public bool IsSuspended => !IsDisposed && Engine.IsSuspended;
    /// <summary>The statement the instance is suspended before, or null.</summary>
    public int? SuspendedStatement => IsSuspended ? Engine.PausedStatement : null;

    /// <summary><c>setBreakpoints(statementIds)</c>: an execution pauses before such a statement or clause (§16.1 ids).</summary>
    public void SetBreakpoints(IEnumerable<int> statementIds)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        ArgumentNullException.ThrowIfNull(statementIds);
        Engine.SetBreakpoints(statementIds);
    }

    /// <summary><c>suspend</c>: pauses before the next statement any execution of the instance runs.</summary>
    public void Suspend() { ObjectDisposedException.ThrowIf(IsDisposed, this); Engine.RequestPause(); }
    /// <summary><c>resume</c>: continues a suspended instance; the next <c>advance</c> continues from T.</summary>
    public void Resume() { ObjectDisposedException.ThrowIf(IsDisposed, this); Engine.Continue(); }
    public void StepInto() { ObjectDisposedException.ThrowIf(IsDisposed, this); Engine.StepInto(); }
    public void StepOver() { ObjectDisposedException.ThrowIf(IsDisposed, this); Engine.StepOver(); }
    public void StepOut() { ObjectDisposedException.ThrowIf(IsDisposed, this); Engine.StepOut(); }

    /// <summary><c>frames(execution)</c>: the call stack of the execution (of its suspended branch when the instance is suspended in it),
    /// innermost first, with the variables of each frame.</summary>
    public IReadOnlyList<ScriptDebugFrame> Frames(ScriptHostExecution execution)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        ArgumentNullException.ThrowIfNull(execution);
        if (!ReferenceEquals(execution.Instance, this)) throw new ArgumentException("The execution belongs to another instance.", nameof(execution));
        var fiber = Engine.PausedFiber is { } paused && ReferenceEquals(paused.Execution, execution.Engine) ? paused : execution.Engine.Root;
        return [.. Engine.Frames(fiber).Select(f => new ScriptDebugFrame(f.Procedure, f.Statement, [.. f.Variables.Select(View)]))];
    }

    /// <summary>The module variables in declaration order.</summary>
    public IReadOnlyList<ScriptDebugVariable> ModuleVariables()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        return [.. Engine.ModuleVariables().Select(View)];
    }

    static ScriptDebugVariable View(ScriptVariableView v) =>
        new(v.Name, v.Type, v.Scalar, v.Object?.SourceName, v.Children is null ? null : [.. v.Children.Select(View)]);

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
