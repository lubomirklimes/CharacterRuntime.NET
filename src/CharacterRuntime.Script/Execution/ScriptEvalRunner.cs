using CharacterRuntime.Script.Binding;
using CharacterRuntime.Script.Syntax;
using CharacterRuntime.Script.Values;

namespace CharacterRuntime.Script.Execution;

/// <summary>A <c>script-error</c> of the evaluation (CF §13.4 <c>errors</c>).</summary>
internal sealed record ScriptEvalErrorEvent(int Number, int Statement, bool Handled);

/// <summary>A <c>RaiseEvent</c> of the evaluation (CF §13.4 <c>raised</c>).</summary>
internal sealed record ScriptEvalRaised(string Event, IReadOnlyList<ScriptValue> Arguments);

/// <summary>
/// The result of a BASIC-only evaluation (Conformance.md §13.4 <c>script-eval</c>): validation diagnostics (when validation reports an
/// error, or the program cannot run), or refusal codes of <c>createInstance</c>/<c>run</c>, or the execution's status
/// (<c>completed</c>, <c>failed</c>, <c>ended</c>, <c>running</c>), the raised events, every <c>script-error</c> and the final error.
/// </summary>
internal sealed record ScriptEvalResult
{
    public IReadOnlyList<ScriptDiagnostic>? Diagnostics { get; init; }
    public IReadOnlyList<string>? Refused { get; init; }
    public string? Status { get; init; }
    public IReadOnlyList<ScriptEvalRaised> Raised { get; init; } = [];
    public IReadOnlyList<ScriptEvalErrorEvent> Errors { get; init; } = [];
    /// <summary>The final error (number, statement), or null.</summary>
    public (int Number, int Statement)? Error { get; init; }
}

/// <summary>
/// The headless runner of the conformance kind <c>script-eval</c> (CF §13.4): validates without an environment, creates one instance
/// with no characters, host objects or resources (<c>LoadCharacter</c>/<c>HostCharacter</c> raise 1031, <c>LoadResource</c>/
/// <c>LoadResString</c> 1040), runs the entry and advances the logical clock to each <c>Sleep</c> deadline while the execution sleeps.
/// An execution that waits for anything else can never continue: the run stops with status <c>running</c>.
/// </summary>
internal static class ScriptEvalRunner
{
    public static ScriptEvalResult Run(string source, string entry = "Main", IReadOnlyList<ScriptValue>? positional = null,
        IReadOnlyDictionary<string, ScriptValue>? named = null, long seed = 0, ScriptLimits? limits = null, int advanceBudget = ScriptStatementBudget.DefaultLimit) =>
        Run(CharacterScript.Parse(source, limits), entry, positional, named, seed, limits, advanceBudget);

    /// <summary>The same for the exact bytes of a script (CF §13.1 <c>sourceBase64</c>).</summary>
    public static ScriptEvalResult Run(byte[] utf8, string entry = "Main", IReadOnlyList<ScriptValue>? positional = null,
        IReadOnlyDictionary<string, ScriptValue>? named = null, long seed = 0, ScriptLimits? limits = null, int advanceBudget = ScriptStatementBudget.DefaultLimit) =>
        Run(CharacterScript.Parse(utf8, limits), entry, positional, named, seed, limits, advanceBudget);

    static ScriptEvalResult Run(ScriptParseResult parsed, string entry, IReadOnlyList<ScriptValue>? positional,
        IReadOnlyDictionary<string, ScriptValue>? named, long seed, ScriptLimits? limits, int advanceBudget)
    {
        if (!parsed.Success) return new ScriptEvalResult { Diagnostics = parsed.Diagnostics };
        var program = CharacterScript.Bind(parsed.Tree!, null, out var diagnostics);
        if (!program.IsExecutable) return new ScriptEvalResult { Diagnostics = diagnostics };

        var host = new EvalHost();
        var instance = ScriptInstance.Create(program, host, seed, limits, out var refusals);
        if (instance is null) return new ScriptEvalResult { Refused = [.. refusals.Order(StringComparer.Ordinal)] };
        instance.Budget.Limit = advanceBudget;
        var execution = instance.Run(entry, positional, named, out refusals);
        if (execution is null) return new ScriptEvalResult { Refused = [.. refusals.Order(StringComparer.Ordinal)] };

        // one advance per Sleep deadline (§9.3): settle at T, then move T to the next deadline; an advance the budget stopped is
        // followed by another at the same T (decision N.3)
        while (true)
        {
            instance.Budget.Reset();
            instance.Settle();
            if (execution.Status != ScriptExecutionStatus.Running) break;
            if (instance.IsStoppedByBudget) continue;
            if (instance.NextSleepDeadline(host.Now) is not { } next) break;
            host.Now = next;
        }
        instance.Dispose();

        string status = execution.Status switch
        {
            ScriptExecutionStatus.Completed => "completed",
            ScriptExecutionStatus.Failed => "failed",
            ScriptExecutionStatus.Ended => "ended",
            _ => "running",
        };
        return new ScriptEvalResult
        {
            Status = status,
            Raised = host.Raised,
            Errors = host.Errors,
            Error = status == "failed" && execution.Error is { } e ? (e.Number, e.Statement) : null,
        };
    }

    sealed class EvalHost : IScriptHost
    {
        int ids;
        public double Now { get; set; }
        public List<ScriptEvalRaised> Raised { get; } = [];
        public List<ScriptEvalErrorEvent> Errors { get; } = [];

        public int NextExecutionId() => ++ids;

        public void Observe(ScriptObservation observation)
        {
            switch (observation)
            {
                case ScriptRaised r: Raised.Add(new ScriptEvalRaised(r.Event, [.. r.Arguments])); break;
                case ScriptErrorRaised e: Errors.Add(new ScriptEvalErrorEvent(e.Error.Number, e.Error.Statement, e.Handled)); break;
            }
        }

        public ScriptObject LoadCharacter(ScriptCallContext context, string id) => throw new ScriptErrorException(ScriptErrors.CharacterUnavailable);
        public ScriptObject HostCharacter(ScriptCallContext context, string name) => throw new ScriptErrorException(ScriptErrors.CharacterUnavailable);
        public ScriptObject HostObject(ScriptCallContext context, string name, string interfaceName) => throw new ScriptErrorException(ScriptErrors.CharacterUnavailable);
        public ScriptObject LoadResource(ScriptCallContext context, string id) => throw new ScriptErrorException(ScriptErrors.ResourceNotFound);
        public string LoadResString(ScriptCallContext context, string id) => throw new ScriptErrorException(ScriptErrors.ResourceNotFound);
        public ScriptValue GetProperty(ScriptCallContext context, ScriptObject target, ObjectMember member) => throw new InvalidOperationException("No objects exist in script-eval.");
        public void SetProperty(ScriptCallContext context, ScriptObject target, ObjectMember member, ScriptValue value) => throw new InvalidOperationException("No objects exist in script-eval.");
        public ScriptOperation Invoke(ScriptCallContext context, ScriptObject target, ObjectMember member, IReadOnlyList<object?> arguments) => throw new InvalidOperationException("No objects exist in script-eval.");
        public void Unload(ScriptCallContext context, ScriptObject character) => throw new InvalidOperationException("No objects exist in script-eval.");
        public void RaiseEvent(ScriptCallContext context, EventSymbol @event, IReadOnlyList<ScriptValue> arguments) { }
        public void ExecutionFinished(ScriptExecution execution) { }
        public void BranchCancelled(ScriptFiber branch) { }
        public void InstanceEnded(ScriptInstance instance) { }
    }
}
