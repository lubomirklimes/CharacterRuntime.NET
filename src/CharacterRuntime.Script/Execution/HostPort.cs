using CharacterRuntime.Script.Binding;
using CharacterRuntime.Script.Values;

namespace CharacterRuntime.Script.Execution;

// The object binding port of CharacterScript.md §14: the only way the portable engine reaches characters, resources and host objects.
// The Hosting layer (the CharacterRuntime adapter and the host capability adapter) implements IScriptHost; the headless runner of the
// conformance kind script-eval implements it without any object (ScriptEvalRunner). The engine knows objects only as opaque handles
// and members only as the binder's ObjectMember descriptors.

/// <summary>
/// An opaque handle of an object a script holds (§6.1: a character, a resource or a host object). <c>Is</c> (§6.5), leases (§9.4) and
/// event subscriptions (§9.5) compare handles by reference: the host must give one handle per agent (or resource, or bound object) per
/// instance, and a new handle after an <c>Unload</c> and a new <c>LoadCharacter</c> (§8.1).
/// </summary>
internal abstract class ScriptObject
{
    public abstract ObjectKind Kind { get; }
    /// <summary><c>Err.Source</c> for failures of this object (§12.2): the character's <c>Name</c> or the host binding name.</summary>
    public abstract string SourceName { get; }
}

/// <summary>Where a host operation comes from: the execution, its branch (§9.4) and the statement (§16.4 events).</summary>
internal readonly record struct ScriptCallContext(ScriptExecution Execution, ScriptFiber Branch, int Statement);

internal enum ScriptOperationState { Pending, Completed, Failed, Abandoned }

/// <summary>
/// A member call in progress (§8.3 request methods, §10.2 host methods, control methods). The host returns it from
/// <see cref="IScriptHost.Invoke"/> completed (the statement continues at once: a request completed inside its submission, a control
/// method, a host call completed inside the call) or pending (a blocking point, §9.2). The host later calls <see cref="Complete"/> or
/// <see cref="Fail"/>; the waiting statement resumes in the next settle round (§9.3). When the waiting execution or branch is cancelled
/// the engine calls <see cref="Abandon"/>, which invokes <see cref="Abandoned"/> once (the host cancels the request gracefully or sends
/// the host call its cancellation signal); a later completion is ignored (§10.2 "Cancellation").
/// </summary>
internal sealed class ScriptOperation
{
    public ScriptOperationState State { get; private set; }
    /// <summary>The value of a host <c>function</c> (converted by the engine to the declared type; a value that does not convert is error
    /// 1060, §10.2); null for subs and requests.</summary>
    public ScriptValue? Result { get; private set; }
    public int ErrorNumber { get; private set; }
    public string ErrorSource { get; private set; } = "";
    public string? ErrorDescription { get; private set; }
    /// <summary>Called once when the engine abandons a pending operation (cancellation).</summary>
    public Action? Abandoned { get; set; }
    internal Action? Changed { get; set; }

    public static ScriptOperation Done(ScriptValue? result = null) => new() { State = ScriptOperationState.Completed, Result = result };
    public static ScriptOperation Error(int number, string source, string? description = null) =>
        new() { State = ScriptOperationState.Failed, ErrorNumber = number, ErrorSource = source, ErrorDescription = description };

    public bool IsPending => State == ScriptOperationState.Pending;

    /// <summary>Completes a pending operation; ignored when it is not pending.</summary>
    public void Complete(ScriptValue? result = null)
    {
        if (State != ScriptOperationState.Pending) return;
        State = ScriptOperationState.Completed; Result = result;
        Changed?.Invoke();
    }

    /// <summary>Fails a pending operation with a run-time error (request failures 1001–1012, 1020; host failures 1060, 438,
    /// 20,000–29,999); ignored when it is not pending.</summary>
    public void Fail(int number, string source, string? description = null)
    {
        if (State != ScriptOperationState.Pending) return;
        State = ScriptOperationState.Failed; ErrorNumber = number; ErrorSource = source; ErrorDescription = description;
        Changed?.Invoke();
    }

    internal void Abandon()
    {
        if (State != ScriptOperationState.Pending) return;
        State = ScriptOperationState.Abandoned;
        var abandoned = Abandoned;
        Abandoned = null;
        abandoned?.Invoke();
    }
}

/// <summary>
/// The engine's view of its host (§14 "Object binding port"). Every method is called synchronously from inside a statement at the
/// script host's processed time T; none may block. Run-time failures are reported by throwing <see cref="ScriptErrorException"/> with
/// the error number and <c>Err.Source</c> (its <see cref="ScriptErrorException.ErrorSource"/>); anything else that is thrown is a host
/// bug and propagates to the caller of <see cref="ScriptInstance.Settle"/>.
/// </summary>
internal interface IScriptHost
{
    /// <summary>The processed logical time T in milliseconds (§9.3): the clock of <c>Sleep</c> deadlines and of the statement limits.</summary>
    double Now { get; }
    /// <summary>The id of a new execution (§10.1; conformance numbers them 1, 2, … in start order, CF §13.5).</summary>
    int NextExecutionId();
    /// <summary>A script event of §16.4 produced by the engine, at T (the host stamps the time and adds its own request and host-call events).</summary>
    void Observe(ScriptObservation observation);

    /// <summary><c>LoadCharacter(id)</c> (§8.1): the same handle while loaded; error 1031 when unresolvable, 1050 above the character limit.</summary>
    ScriptObject LoadCharacter(ScriptCallContext context, string id);
    /// <summary><c>HostCharacter(name)</c> (§8.1): error 1031 when not bound.</summary>
    ScriptObject HostCharacter(ScriptCallContext context, string name);
    /// <summary><c>HostObject(name)</c> (§10.2): the bound object, checked against <paramref name="interfaceName"/> at <c>createInstance</c>.</summary>
    ScriptObject HostObject(ScriptCallContext context, string name, string interfaceName);
    /// <summary><c>LoadResource(id)</c> (§10.3): error 1040 when missing.</summary>
    ScriptObject LoadResource(ScriptCallContext context, string id);
    /// <summary><c>LoadResString(id)</c> (§10.3): errors 1040, 1041, 1042, 14.</summary>
    string LoadResString(ScriptCallContext context, string id);
    /// <summary>A property read (§8.3, §10.2, §10.3): synchronous; the value has the member's type.</summary>
    ScriptValue GetProperty(ScriptCallContext context, ScriptObject target, ObjectMember member);
    /// <summary>A property write (§8.3, §10.2): synchronous; the value has the member's type (error 5 for an invalid value, for
    /// example a <c>Scale</c> ≤ 0).</summary>
    void SetProperty(ScriptCallContext context, ScriptObject target, ObjectMember member, ScriptValue value);
    /// <summary>
    /// A method call (§8.3 request and control methods, §10.2 host subs and functions). <paramref name="arguments"/> has one entry per
    /// member parameter in parameter order: a <see cref="ScriptValue"/> (already converted to the parameter type), a
    /// <see cref="ScriptObject"/>, or null (an omitted optional parameter without default, or <c>Nothing</c>). Argument checks (error 5:
    /// text length, durations) and the request limit of the runtime are the host's. Submission failures are thrown; the rest is the
    /// returned operation.
    /// </summary>
    ScriptOperation Invoke(ScriptCallContext context, ScriptObject target, ObjectMember member, IReadOnlyList<object?> arguments);
    /// <summary><c>Unload x</c> (§8.2): cancels the instance's requests of the character and unloads it (error 5 for a host-bound
    /// character). The engine then sets every reference of the instance to <c>Nothing</c>.</summary>
    void Unload(ScriptCallContext context, ScriptObject character);
    /// <summary><c>RaiseEvent</c> (§9.5): the host's listeners, synchronously, with scalar values. A listener may deliver input (queued)
    /// or cancel the execution (honoured at the next statement); it must not start an execution of this instance (<c>instance-busy</c>).</summary>
    void RaiseEvent(ScriptCallContext context, EventSymbol @event, IReadOnlyList<ScriptValue> arguments);
    /// <summary>An execution ended (§9.6, §10.1): for <c>failed</c>, <c>cancelled</c> and <c>ended</c> the host cancels every request the
    /// execution still has (for example a running <c>PlayState</c>).</summary>
    void ExecutionFinished(ScriptExecution execution);
    /// <summary>A branch was cancelled (a losing <c>Parallel Any</c> branch, or the branches of a failing <c>Parallel</c>, §9.4): the host
    /// cancels the requests the branch submitted that are still pending. Called after the branch has unwound.</summary>
    void BranchCancelled(ScriptFiber branch);
    /// <summary>The instance ended (<c>End</c> or disposal, §9.7): unload the script-owned characters, cancel the instance's requests.</summary>
    void InstanceEnded(ScriptInstance instance);
}

/// <summary>
/// The work-unit budget of one <c>advance</c> call over all instances (§9.3, §17, decision N.3: 1,000,000 by default). The script host
/// shares one budget between its instances and resets it at the start of every <c>advance</c>. It never fails anything: once
/// <see cref="IsExhausted"/>, every fiber stops before its next statement (<see cref="ScriptInstance.Settle"/> returns and the instance
/// reports <see cref="ScriptInstance.IsStoppedByBudget"/>); after <see cref="Reset"/> the next settle continues exactly there.
/// </summary>
internal sealed class ScriptStatementBudget(int limit)
{
    /// <summary>The default per-advance budget in work units (CharacterScript.md §17; a setting of the script host, not an instance limit).</summary>
    public const int DefaultLimit = 1_000_000;
    public int Limit { get; set; } = limit;
    /// <summary>Work units used since <see cref="Reset"/>; may exceed <see cref="Limit"/> by the bulk work of the last statement.</summary>
    public long Used { get; private set; }
    public bool IsExhausted => Used >= Limit;
    public void Reset() => Used = 0;
    public void Take(long units) => Used += units;
}
