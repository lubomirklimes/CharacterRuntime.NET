using System.Runtime.ExceptionServices;
using CharacterRuntime.Core;
using CharacterRuntime.Script.Binding;
using CharacterRuntime.Script.Execution;
using CharacterRuntime.Script.Syntax;
using CharacterRuntime.Script.Values;

namespace CharacterRuntime.Script;

/// <summary>
/// The script host (CharacterScript.md §9.3, §10.1 <c>createScriptHost</c>): it owns the <see cref="AgentHost"/>'s manual clock and is
/// advanced by the application instead of the agent host. Its state is the processed time T, the instances in creation order and a queue
/// of pending host input. <see cref="Advance"/> implements the clock algorithm of §9.3 exactly: it steps the clock to the next
/// <c>Sleep</c> deadline, the target, or — only while some execution waits for a request — the agent host's
/// <see cref="AgentHost.NextDueTime"/> (runtime extension R2, RT §4.7); it never polls in fixed steps.
/// <para>Single-threaded: every member must be called from one thread (the application's update loop), except the completion of a
/// <see cref="ScriptHostCall"/> and <see cref="ScriptHostObject.RaiseEvent"/>, which may come from any thread and are queued as host
/// input.</para>
/// </summary>
public sealed class ScriptHost : IDisposable
{
    readonly List<ScriptHostInstance> instances = [];
    readonly Queue<Action> input = new();
    readonly object inputGate = new();
    readonly List<RequestRecord> requests = [];
    readonly List<AgentEvent> runtimeEvents = [];
    readonly List<ScriptEvent> scriptEvents = [];
    readonly List<ScriptTraceItem> trace = [];
    readonly ScriptStatementBudget budget = new(DefaultAdvanceBudget);
    /// <summary>The settle pass the per-advance budget stopped (decision N.3), continued first by the next <see cref="Advance"/>.</summary>
    StoppedPass? stopped;
    int executionIds, callIds, operations;
    ExceptionDispatchInfo? listenerFailure;
    long requestSequence;
    bool disposed, advancing, polling, runtimeCalled, delivered;

    /// <summary>Creates the script host of <paramref name="agentHost"/>, whose clock must be <paramref name="clock"/>. T starts at the
    /// clock's time. The script host does not own the agent host (disposing it unloads only the characters scripts loaded).</summary>
    public ScriptHost(AgentHost agentHost, ManualClock clock)
    {
        ArgumentNullException.ThrowIfNull(agentHost); ArgumentNullException.ThrowIfNull(clock);
        if (!ReferenceEquals(agentHost.Clock, clock)) throw new ArgumentException("The agent host must run on the given manual clock.", nameof(clock));
        AgentHost = agentHost; Clock = clock; ProcessedTime = clock.NowMs;
    }

    /// <summary>The default per-advance budget in work units (CharacterScript.md §9.3 <i>Partial advance</i>, §17).</summary>
    public const int DefaultAdvanceBudget = ScriptStatementBudget.DefaultLimit;

    /// <summary>The work units one <see cref="Advance"/> may run over all executions of the script host (§9.3 <i>Partial advance</i>,
    /// §17; default 1,000,000). Running out fails nothing: the advance returns early with <see cref="ScriptAdvanceResult.ReachedTarget"/>
    /// false, and the next one continues exactly where it stopped. Misuse (throws): a value below 1, a change during an advance.</summary>
    public int AdvanceBudget
    {
        get => budget.Limit;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            if (advancing) throw HostMisuse.Raise(new InvalidOperationException("The advance budget cannot change during an advance."));
            budget.Limit = value;
        }
    }

    public AgentHost AgentHost { get; }
    public ManualClock Clock { get; }
    /// <summary>The processed logical time T in milliseconds (§9.3).</summary>
    public double ProcessedTime { get; private set; }
    /// <summary>Agent options for the characters scripts load with <c>LoadCharacter</c> (by id); the script host then makes them start
    /// hidden at (0, 0) under the id as name (§8.1). Null: the runtime defaults.</summary>
    public Func<string, AgentOptions>? CharacterOptions { get; set; }
    /// <summary>The live instances in creation order.</summary>
    public IReadOnlyList<ScriptHostInstance> Instances => [.. instances];
    /// <summary>An instance is suspended by the debugger: <see cref="Advance"/> does not move T (§9.3 "Paused execution").</summary>
    public bool IsSuspended => instances.Exists(i => i.IsSuspended);
    /// <summary>A script loaded a character (<c>LoadCharacter</c>, §8.1): its agent is now on the agent host.</summary>
    public event EventHandler<ScriptCharacterLoadedEventArgs>? CharacterLoaded;
    /// <summary>A script-owned character was unloaded (<c>Unload</c>, end or disposal of its instance) and removed from the agent host.</summary>
    public event EventHandler<ScriptCharacterLoadedEventArgs>? CharacterUnloaded;

    /// <summary>Test mode of conformance runners (Conformance.md §13.6 <c>oracle</c>): the R2 candidate is replaced by T + 1 ms.</summary>
    internal bool OracleMode { get; set; }
    /// <summary>Called with the events of every <see cref="AgentHost.Advance()"/> the loop makes (conformance frame sampling).</summary>
    internal Action<IReadOnlyList<AgentEvent>>? AfterRuntimeAdvance { get; set; }
    /// <summary>Called with the runtime events delivered at T between two steps (decision N.4), without a step of the clock.</summary>
    internal Action<IReadOnlyList<AgentEvent>>? AfterRuntimeEvents { get; set; }
    /// <summary>Called after a settle round in which scripts called the runtime, once its events were delivered (conformance frame
    /// sampling at T).</summary>
    internal Action? AfterSettleRound { get; set; }

    // ─────────────────────────────────────────── createInstance (§10.1) ───────────────────────────────────────────

    /// <summary>
    /// <c>scriptHost.createInstance(tree, bindings, {seed, limits})</c> (§10.1): validates the script against the bound characters, host
    /// objects and interfaces (decision H.4), then creates the instance (module variables and <c>Static</c> locals, §17.1). A script with
    /// errors, or with members the environment cannot check, is refused with its diagnostics; storage beyond the limits is refused with
    /// <c>limit-exceeded</c>. Misuse (throws): a bound agent of another agent host, a host object missing a required member.
    /// </summary>
    public ScriptCreateResult CreateInstance(ScriptSyntaxTree tree, ScriptBindings? bindings = null, ScriptInstanceOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ObjectDisposedException.ThrowIf(disposed, this);
        bindings ??= new ScriptBindings();
        options ??= new ScriptInstanceOptions();
        (options.Limits ?? ScriptLimits.Default).Validate();
        var agents = AgentHost.Agents;
        foreach (var (name, agent) in bindings.Characters)
        {
            ArgumentNullException.ThrowIfNull(agent, nameof(bindings));
            if (!agents.Contains(agent)) throw new ArgumentException($"The character bound as '{name}' is not an agent of this script host's agent host.", nameof(bindings));
        }
        foreach (var (name, target) in bindings.HostObjects)
        {
            ArgumentNullException.ThrowIfNull(target, nameof(bindings));
            target.CheckImplemented(name);
        }
        var interfaces = new List<ScriptInterfaceDescription>();
        foreach (var d in bindings.Interfaces.Concat(bindings.HostObjects.Values.Select(o => o.Interface)))
            if (!interfaces.Exists(i => string.Equals(i.Name, d.Name, StringComparison.OrdinalIgnoreCase))) interfaces.Add(d);
        var environment = new ScriptEnvironment
        {
            Characters = bindings.CharacterDescriptions,
            Resources = bindings.ResourceDescriptions,
            Interfaces = interfaces,
            HostCharacters = [.. bindings.Characters.Keys],
            HostObjects = [.. bindings.HostObjects.Select(p => new ScriptHostObjectDescription(p.Key, p.Value.Interface.Name))],
        };
        var program = CharacterScript.Bind(tree, environment, out var diagnostics);
        if (!program.IsExecutable)
        {
            var refusing = diagnostics.Where(d => d.IsError).ToList();
            if (refusing.Count == 0) refusing = [.. diagnostics.Where(d => d.Code.StartsWith("unchecked", StringComparison.Ordinal))];
            return new ScriptCreateResult(null, diagnostics, [.. refusing.Select(d => d.Code).Distinct().Order(StringComparer.Ordinal)]);
        }
        var instance = new ScriptHostInstance(this, bindings);
        var engine = ScriptInstance.Create(program, instance.Port, options.Seed, options.Limits, out var refusals);
        if (engine is null) return new ScriptCreateResult(null, diagnostics, [.. refusals.Distinct().Order(StringComparer.Ordinal)]);
        engine.Budget = budget;
        instance.Attach(engine);
        instances.Add(instance);
        return new ScriptCreateResult(instance, diagnostics, []);
    }

    // ─────────────────────────────────────────── advance (§9.3) ───────────────────────────────────────────

    /// <summary>
    /// <c>scriptHost.advance(target)</c> (§9.3): settles at T, then, while T &lt; target, moves the clock to the earliest of the target,
    /// every <c>Sleep</c> deadline after T and — while an execution or branch waits for a request — the agent host's next due time,
    /// advances the agent host there and settles. Returns the runtime events and script events in trace order (with the script events
    /// produced since the previous call first). While an instance is suspended by the debugger nothing runs, T does not move and
    /// <see cref="ScriptAdvanceResult.ReachedTarget"/> is false (§9.3 <i>Paused execution</i>), also when T equals the target.
    /// <para>Disposal during the advance (from a listener or host callback): the advance stops at once — no further settle round runs,
    /// the clock and the agent host are not moved further — and returns the events so far with
    /// <see cref="ScriptAdvanceResult.ReachedTarget"/> false.</para>
    /// <para>Partial advance (§9.3, decision N.3): when the per-advance budget (<see cref="AdvanceBudget"/>) runs out, the advance returns
    /// at once — without settling the other instances, taking input or moving the clock — with T ≤ target and
    /// <see cref="ScriptAdvanceResult.ReachedTarget"/> false. The next advance resets the budget and continues the same settle pass from the
    /// stopped instance, so outcomes never depend on how the host splits time into advances.</para>
    /// Misuse (throws): a target before T, a non-finite target, a call from inside an <c>advance</c>, a clock moved by someone else.
    /// </summary>
    public ScriptAdvanceResult Advance(double target)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (advancing) throw HostMisuse.Raise(new InvalidOperationException("advance is not reentrant: host callbacks deliver input instead (CharacterScript.md §9.3)."));
        if (!double.IsFinite(target) || target < ProcessedTime) throw new ArgumentOutOfRangeException(nameof(target), "The target must be finite and not before the processed time.");
        if (Clock.NowMs != ProcessedTime) throw HostMisuse.Raise(new InvalidOperationException("The script host owns the agent host's clock: only advance moves it (CharacterScript.md §9.3)."));
        advancing = true;
        operations++;
        bool normal = false;
        try
        {
            if (!IsSuspended)
            {
                budget.Reset();
                double lastStep = double.NaN;
                bool progressed = true;
                bool afterStep = stopped is { AfterStep: true };
                if (Settle(afterStep) is not { } settled) { normal = true; return Drain(false); }
                if (afterStep) { lastStep = ProcessedTime; progressed = settled; }
                while (ProcessedTime < target && !IsSuspended && !disposed)
                {
                    double t = target;
                    foreach (var instance in instances)
                        if (instance.Engine.NextSleepDeadline(ProcessedTime) is double deadline && deadline < t) t = deadline;
                    if (AwaitsRequest && (OracleMode ? OracleCandidate() : AgentHost.NextDueTime()) is double due)
                    {
                        due = Math.Max(due, ProcessedTime);
                        // R2 never names T again right after an advance at T unless something was called in between (RT §4.7); asynchronously
                        // due work that keeps naming T without any progress is left to the next step.
                        bool stale = due == ProcessedTime && lastStep == ProcessedTime && !progressed;
                        if (!stale && due < t) t = due;
                    }
                    Step(t);
                    lastStep = t;
                    if (Settle(afterStep: true) is not { } next) { normal = true; return Drain(false); }
                    progressed = next;
                }
            }
            normal = true;
        }
        finally { advancing = false; EndOperation(normal); }
        // §9.3 Paused execution: reachedTarget is false while an instance is suspended, also when T = target; a disposal during the
        // advance stopped it where it was (the clock and the agent host are not moved further)
        return Drain(!disposed && ProcessedTime == target && !IsSuspended);
    }

    /// <summary>The oracle's candidate (Conformance.md §13.6): T + 1 ms instead of R2's future times; work already due at T (events and
    /// sound cues a call recorded, RT §4.7) is still processed at T, as the R2 loop does, so the oracle never delays it.</summary>
    double OracleCandidate() => AgentHost.NextDueTime() is double due && due <= ProcessedTime ? ProcessedTime : ProcessedTime + 1;

    /// <summary>One step of the loop: the clock to <paramref name="t"/>, the agent host's work due by then, then the requests that became
    /// terminal.</summary>
    void Step(double t)
    {
        if (t > Clock.NowMs) Clock.Set(t);
        ProcessedTime = t;
        var events = AgentHost.Advance(t);
        foreach (var e in events) { runtimeEvents.Add(e); trace.Add(new ScriptTraceItem(e, null)); }
        AfterRuntimeAdvance?.Invoke(events);
        Poll();
    }

    /// <summary>A settle pass the per-advance budget stopped: its round (instances in creation order), the stopped instance's position,
    /// the round's and the pass's progress, and whether the pass followed a step (the advance loop's stale-time guard, §9.3).</summary>
    sealed record StoppedPass(ScriptHostInstance[] Round, int Index, bool Progressed, bool Any, bool AfterStep);

    /// <summary><c>settle()</c> at T (§9.3): host input into the instances, then every instance in creation order runs what is runnable,
    /// in rounds until nothing is runnable and no input is pending. Returns true when anything happened, or null when the per-advance
    /// budget stopped an instance (the pass is kept in <see cref="stopped"/>; a pending stopped pass is continued instead of starting a
    /// new one).</summary>
    bool? Settle(bool afterStep)
    {
        bool any = false;
        while (true)
        {
            bool progressed = false;
            ScriptHostInstance[] round;
            int from = 0;
            if (stopped is { } resume)
            {
                // continue the stopped pass exactly: no input is taken and no other instance settles before the stopped one
                stopped = null;
                (round, from, progressed, any, afterStep) = (resume.Round, resume.Index, resume.Progressed, resume.Any, resume.AfterStep);
            }
            else
            {
                Poll();   // requests the host or the agent host ended between two calls are observed at T
                while (TakeInput() is { } action) { action(); progressed = true; }
                round = instances.ToArray();
            }
            for (int i = from; i < round.Length; i++)
            {
                var instance = round[i];
                if (instance.IsDisposed) continue;
                if (instance.Engine.Settle()) progressed = true;
                if (instance.Engine.IsStoppedByBudget)
                {
                    stopped = new StoppedPass(round, i, progressed, any, afterStep);
                    return null;
                }
                Poll();
            }
            if (runtimeCalled) { Deliver(); Poll(); runtimeCalled = false; }
            any |= progressed;
            if (disposed) return any;   // disposed from a callback during this round: no further round, no step (§9.7)
            if (!progressed && !HasInput)
            {
                // Where the loop used to make a step at T (work due at T while a statement waits for a request), the conformance
                // observer samples now (CF §6.2 frames).
                if (delivered && AwaitsRequest) AfterSettleRound?.Invoke();
                delivered = false;
                return any;
            }
        }
    }

    // ─────────────────────────────────────────── host input ───────────────────────────────────────────

    /// <summary>Host input (clicks, host object events, host call completions): queued in delivery order, moved into the instances at the
    /// next settle round (§9.3 "Host event delivery"). Never processed reentrantly.</summary>
    internal void Enqueue(Action action) { lock (inputGate) if (!disposed) input.Enqueue(action); }   // input after disposal is ignored

    Action? TakeInput() { lock (inputGate) return input.Count > 0 ? input.Dequeue() : null; }
    internal bool HasInput { get { lock (inputGate) return input.Count > 0; } }

    // ─────────────────────────────────────────── requests ───────────────────────────────────────────

    internal int NextExecutionId() => ++executionIds;
    internal int NextCallNumber() => ++callIds;

    /// <summary>Some execution or branch waits for a request (§9.3: R2 is consulted only then).</summary>
    bool AwaitsRequest => requests.Exists(r => r.Operation is { IsPending: true });

    internal RequestRecord Track(AgentRequest request, CharacterHandle character, ScriptHostInstance instance, ScriptHostExecution execution,
        ScriptFiber branch, int statement, bool waitsForStart)
    {
        var record = new RequestRecord(++requestSequence, request, character, instance, execution, branch, statement, waitsForStart);
        requests.Add(record);
        return record;
    }

    /// <summary>The script's live requests (not yet observed terminal), in submission order.</summary>
    internal IEnumerable<RequestRecord> LiveRequests => requests.ToArray();

    /// <summary>
    /// Observes the script's requests (§8.3): a <c>PlayState</c> that started resumes its statement; every request that became terminal is
    /// reported (<c>script-request-ended</c>, at its own end time, in end-time then submission order) and resolves the statement waiting
    /// for it — completed; failed with the error of §12.3; cancelled without error when the cancellation was the owner's own, else 1020.
    /// Called after every runtime call the script host makes, so the waits are satisfied in the settle round in which they end.
    /// </summary>
    internal void Poll()
    {
        if (polling) return;
        polling = true;
        try
        {
            while (true)
            {
                List<RequestRecord>? ended = null;
                foreach (var r in requests)
                {
                    if (r.Request.IsTerminal) (ended ??= []).Add(r);
                    else if (r.WaitsForStart && r.Operation is { IsPending: true } op && r.Request.StartedAtMs is not null) op.Complete();
                }
                if (ended is null) return;
                ended.Sort((a, b) =>
                {
                    int c = a.Request.EndedAtMs!.Value.CompareTo(b.Request.EndedAtMs!.Value);
                    return c != 0 ? c : a.Sequence.CompareTo(b.Sequence);
                });
                foreach (var r in ended)
                {
                    requests.Remove(r);
                    Resolve(r);
                    r.Instance.RequestEnded(r);
                }
            }
        }
        finally { polling = false; }
    }

    /// <summary>
    /// Decision N.4: the runtime events recorded since the last delivery are taken from the agent host (<c>AgentHost.Advance(T)</c>, which
    /// processes only work due at T) after every runtime call and every settle round, so script activity at one logical time can never
    /// fill the runtime's bounded event buffer, and the trace keeps execution order.
    /// </summary>
    void Deliver()
    {
        if (disposed || Clock.NowMs != ProcessedTime) return;
        var events = AgentHost.Advance(ProcessedTime);
        if (events.Count == 0) return;
        delivered = true;
        foreach (var e in events) { runtimeEvents.Add(e); trace.Add(new ScriptTraceItem(e, null)); }
        AfterRuntimeEvents?.Invoke(events);
    }

    /// <summary>After a runtime call of a script (a request, a property write, Stop, Unload): the call's events are delivered at once
    /// (decision N.4), then the script's requests are observed.</summary>
    internal void AfterRuntimeCall()
    {
        runtimeCalled = true;
        if (!polling) Deliver();
        Poll();
    }

    static void Resolve(RequestRecord r)
    {
        if (r.Operation is not { IsPending: true } op) return;
        var request = r.Request;
        switch (request.Status)
        {
            case RequestStatus.Completed: op.Complete(); break;
            case RequestStatus.Failed: op.Fail(FailureNumber(request.FailureCode), r.Character.SourceName, request.FailureCode); break;
            default:
                if (r.OwnCancel) op.Complete();
                else op.Fail(ScriptErrors.RequestCancelled, r.Character.SourceName);
                break;
        }
    }

    /// <summary>Request failure codes and their errors (§12.3).</summary>
    internal static int FailureNumber(string code) => code switch
    {
        RequestFailureCodes.UnknownAnimation => 1001, RequestFailureCodes.UnavailableAnimation => 1002, RequestFailureCodes.InvalidAnimation => 1003,
        RequestFailureCodes.UnknownState => 1004, RequestFailureCodes.StateUnusable => 1005, RequestFailureCodes.Resource => 1006,
        RequestFailureCodes.QueueLimit => 1007, RequestFailureCodes.UpdateLimit => 1008, RequestFailureCodes.TransitionLimit => 1009,
        RequestFailureCodes.EffectDuration => 1010, RequestFailureCodes.RandomSample => 1011, _ => 1012,
    };

    /// <summary>Cancels requests through the runtime as the owner's own cancellation (§9.6), then observes them.</summary>
    internal void CancelOwned(IEnumerable<RequestRecord> records)
    {
        foreach (var r in records.ToArray())
        {
            if (r.Request.IsTerminal) continue;
            r.OwnCancel = true;
            r.Request.Cancel();
        }
        Poll();
    }

    // ─────────────────────────────────────────── events ───────────────────────────────────────────

    internal void Record(ScriptEvent e)
    {
        scriptEvents.Add(e);
        trace.Add(new ScriptTraceItem(null, e));
    }

    ScriptAdvanceResult Drain(bool reachedTarget)
    {
        var result = new ScriptAdvanceResult([.. runtimeEvents], [.. scriptEvents], [.. trace], reachedTarget && stopped is null);
        runtimeEvents.Clear(); scriptEvents.Clear(); trace.Clear();
        return result;
    }

    internal void OnCharacterLoaded(ScriptCharacterLoadedEventArgs e) => Notify(CharacterLoaded, this, e);
    internal void OnCharacterUnloaded(ScriptCharacterLoadedEventArgs e) => Notify(CharacterUnloaded, this, e);

    // ─────────────────────────────────────────── listeners (decision N.6) ───────────────────────────────────────────

    /// <summary>
    /// Calls the application's listener of a script host or instance event. Host state (request resolution, execution completion,
    /// cancellations, <c>Completion</c> tasks) is updated before listeners run, and a listener exception does not interrupt the script
    /// host: the work in progress finishes, then the first such exception is rethrown by the public call that was running
    /// (<see cref="Advance"/>, a dispose, a cancel, a run). Script events not yet returned stay for the next <see cref="Advance"/>.
    /// </summary>
    internal void Notify<TArgs>(EventHandler<TArgs>? handler, object sender, TArgs args)
    {
        if (handler is null) return;
        try { handler(sender, args); }
        catch (Exception ex)
        {
            listenerFailure ??= ExceptionDispatchInfo.Capture(ex);
            if (operations == 0) ThrowListenerFailure();
        }
    }

    /// <summary>Runs a public operation of the script host or an instance; a listener exception it caused is rethrown at its end.</summary>
    internal void Operation(Action action)
    {
        operations++;
        bool normal = false;
        try { action(); normal = true; }
        finally { EndOperation(normal); }
    }

    /// <inheritdoc cref="Operation(Action)"/>
    internal T Operation<T>(Func<T> function)
    {
        T result = default!;
        Operation(() => { result = function(); });
        return result;
    }

    void EndOperation(bool normal)
    {
        if (--operations > 0) return;
        if (normal) ThrowListenerFailure();
        listenerFailure = null;   // the operation's own exception propagates instead
    }

    void ThrowListenerFailure()
    {
        var failure = listenerFailure;
        listenerFailure = null;
        failure?.Throw();
    }

    internal void Remove(ScriptHostInstance instance)
    {
        instances.Remove(instance);
    }

    internal bool IsDisposed => disposed;

    /// <summary>Disposes every instance (§9.7: their executions are cancelled and their script-owned characters unloaded). The agent host
    /// and its other agents are untouched. Pending host input is dropped, and input delivered later is ignored. Disposing twice is
    /// harmless; disposing from a callback during <see cref="Advance"/> ends that advance where it is (see there).</summary>
    public void Dispose()
    {
        if (disposed) return;
        Operation(() =>
        {
            try { foreach (var instance in instances.ToArray()) instance.Dispose(); }
            finally
            {
                stopped = null;
                lock (inputGate) { disposed = true; input.Clear(); }
            }
        });
    }
}
