using CharacterRuntime.Script.Binding;
using CharacterRuntime.Script.Values;

namespace CharacterRuntime.Script.Execution;

/// <summary>Execution states of §10.1.</summary>
internal enum ScriptExecutionStatus { Running, Completed, Failed, Cancelled, Ended }

/// <summary>One entry of a call stack (§16.4 <c>callStack</c>, innermost first): the procedure in its declared spelling and the statement
/// it is executing.</summary>
internal sealed record ScriptStackEntry(string Procedure, int Statement);

/// <summary>A run-time error as the host sees it (§10.1 <c>error</c>, §16.4 <c>script-error</c>): number, description (not normative
/// except after <c>Err.Raise</c> with a description), <c>Err.Source</c>, the statement that raised it, the branch path (statement ids
/// of the enclosing <c>Branch</c> headers, outermost first) and the call stack at that moment.</summary>
internal sealed record ScriptErrorInfo(int Number, string Description, string Source, int Statement, IReadOnlyList<int> Branch, IReadOnlyList<ScriptStackEntry> CallStack);

/// <summary>A script event of §16.4 produced by the engine. The host stamps it with T and adds its own events (<c>script-submitted</c>,
/// <c>script-request-ended</c>, <c>script-host-call</c>, <c>script-host-result</c>).</summary>
internal abstract record ScriptObservation;

/// <summary><c>script-started</c>: <see cref="Entry"/> is the entry point or the handler (declared spelling).</summary>
internal sealed record ScriptStarted(ScriptExecution Execution, string Entry, IReadOnlyList<ScriptValue> Arguments) : ScriptObservation;

/// <summary><c>script-statement</c> (only while tracing is enabled).</summary>
internal sealed record ScriptStatementTraced(ScriptExecution Execution, int Statement, IReadOnlyList<int> Branch) : ScriptObservation;

/// <summary><c>script-raised</c> (<c>RaiseEvent</c>): the event in its declared spelling.</summary>
internal sealed record ScriptRaised(ScriptExecution Execution, string Event, IReadOnlyList<ScriptValue> Arguments) : ScriptObservation;

/// <summary><c>script-event-queued</c> and <c>script-event-dropped</c>.</summary>
internal sealed record ScriptEventQueued(string Event, ScriptObject Source, IReadOnlyList<ScriptValue> Arguments, bool Dropped) : ScriptObservation;

/// <summary><c>script-event-taken</c>: <see cref="ByHandler"/> true for <c>handler</c>, false for <c>wait-for</c> (then
/// <see cref="Statement"/> is the <c>Wait For</c>).</summary>
internal sealed record ScriptEventTaken(string Event, ScriptObject Source, IReadOnlyList<ScriptValue> Arguments, ScriptExecution Execution, bool ByHandler, int Statement) : ScriptObservation;

/// <summary><c>script-event-removed</c>: <see cref="ByEnd"/> true for <c>end</c>, false for <c>rebinding</c>.</summary>
internal sealed record ScriptEventRemoved(string Event, ScriptObject Source, IReadOnlyList<ScriptValue> Arguments, bool ByEnd) : ScriptObservation;

/// <summary><c>script-error</c>: every error, handled or not (§12.1).</summary>
internal sealed record ScriptErrorRaised(ScriptExecution Execution, ScriptErrorInfo Error, bool Handled) : ScriptObservation;

/// <summary><c>script-paused</c> (§16.4, §16.6): the suspended context (execution and branch path), the statement, the reason and the call
/// stack, captured at the suspension point.</summary>
internal sealed record ScriptPaused(ScriptExecution Execution, IReadOnlyList<int> Branch, int Statement, SuspendReason Reason, IReadOnlyList<ScriptStackEntry> CallStack) : ScriptObservation;

/// <summary><c>script-ended</c>.</summary>
internal sealed record ScriptEnded(ScriptExecution Execution, ScriptExecutionStatus Status, ScriptErrorInfo? Error) : ScriptObservation;
