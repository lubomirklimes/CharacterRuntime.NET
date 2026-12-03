using CharacterRuntime.Core;
using CharacterRuntime.Script.Syntax;
using CharacterRuntime.Script.Values;

namespace CharacterRuntime.Script;

/// <summary>
/// What a host binds for one script instance (CharacterScript.md §10.1 <c>createInstance</c>): the agents <c>HostCharacter</c> names
/// (§8.1), the host objects <c>HostObject</c> names (§10.2), extra interface descriptions, and the resolver of <c>LoadCharacter</c>,
/// <c>LoadResource</c> and <c>LoadResString</c> (§8.1, §10.3). Binding names are compared exactly (ordinal).
/// </summary>
public sealed class ScriptBindings
{
    /// <summary><c>HostCharacter("name")</c> → an agent of the script host's <see cref="AgentHost"/> (host-bound: the script never unloads it).</summary>
    public IDictionary<string, CharacterAgent> Characters { get; } = new Dictionary<string, CharacterAgent>(StringComparer.Ordinal);
    /// <summary><c>HostObject("name")</c> → a host object; its interface description is part of the validation environment.</summary>
    public IDictionary<string, ScriptHostObject> HostObjects { get; } = new Dictionary<string, ScriptHostObject>(StringComparer.Ordinal);
    /// <summary>Interface descriptions of host types the script may declare without a bound object (§10.2).</summary>
    public IList<ScriptInterfaceDescription> Interfaces { get; } = [];
    /// <summary>The resolver of character and resource ids; null resolves nothing (errors 1031 and 1040).</summary>
    public ScriptResolver? Resolver { get; init; }
    /// <summary>The characters the resolver offers, with their animation and state names (§8.1, §10.1). When set, <c>createInstance</c>
    /// resolves <c>LoadCharacter</c> ids and the animation and state names used on them against this list: an unresolved name is a
    /// diagnostic and no instance is created (§14). Null: not checked (resolution failures are run-time errors, 1031).</summary>
    public IReadOnlyList<ScriptCharacterDescription>? CharacterDescriptions { get; init; }
    /// <summary>The resources the resolver offers (id, media type, language, declared duration; §10.3). When set, unresolved
    /// <c>LoadResource</c> and <c>LoadResString</c> ids refuse the instance; null: not checked (error 1040 at run time).</summary>
    public IReadOnlyList<ScriptResourceDescription>? ResourceDescriptions { get; init; }
}

/// <summary>
/// The host's resolver (CharacterScript.md §8.1, §10.3; for a script from a package the pack bridge builds it, CharacterPack.md §6.3):
/// character sources by id for <c>LoadCharacter</c> and resources by id for <c>LoadResource</c>/<c>LoadResString</c>. A function that
/// returns null means "not found" (errors 1031, 1040). Ids are opaque; there is no file-name or URL form.
/// </summary>
public sealed class ScriptResolver
{
    public Func<string, ICharacterSource?>? Characters { get; init; }
    public Func<string, ScriptResource?>? Resources { get; init; }
}

/// <summary>
/// A resource a resolver supplies (CharacterScript.md §10.3): its id, media type (CharacterPack.md §8), language variant and, for
/// <c>audio/mpeg</c>, the declared duration (CP §8.1). The bytes are read through <c>read</c> when the script first uses them
/// (<c>Speak … Audio:=</c>, <c>LoadResString</c>); <c>read</c> throws <see cref="ScriptResourceException"/> when the entry fails its
/// integrity or content check (error 1042). The result (bytes or failure) is kept for later uses.
/// </summary>
public sealed class ScriptResource
{
    readonly Func<ReadOnlyMemory<byte>> read;
    ReadOnlyMemory<byte>? bytes;
    Exception? failure;

    /// <param name="durationMs">Required for <c>audio/mpeg</c> (0 … 600,000 ms, the runtime's limit, RT §16.5); not allowed for other types.</param>
    /// <exception cref="ArgumentNullException"><paramref name="id"/>, <paramref name="mediaType"/> or <paramref name="read"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="id"/> or <paramref name="mediaType"/> contains an unpaired surrogate, or <paramref name="durationMs"/> is given for a type other than <c>audio/mpeg</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="durationMs"/> is missing or out of range for <c>audio/mpeg</c>.</exception>
    public ScriptResource(string id, string mediaType, Func<ReadOnlyMemory<byte>> read, string? language = null, int? durationMs = null)
    {
        ArgumentNullException.ThrowIfNull(id); ArgumentNullException.ThrowIfNull(mediaType); ArgumentNullException.ThrowIfNull(read);
        // the script reads both as Strings (CharacterScript.md §6.1, §10.3): sequences of Unicode scalar values
        if (!ScalarText.IsWellFormed(id)) throw new ArgumentException("The id contains an unpaired surrogate.", nameof(id));
        if (!ScalarText.IsWellFormed(mediaType)) throw new ArgumentException("The media type contains an unpaired surrogate.", nameof(mediaType));
        bool mpeg = string.Equals(mediaType, EncodedAudio.Mpeg, StringComparison.OrdinalIgnoreCase);
        if (mpeg && durationMs is not (>= 0 and <= EncodedAudio.MaxDurationMs))
            throw new ArgumentOutOfRangeException(nameof(durationMs), "audio/mpeg resources declare their duration (CharacterPack.md §8.1).");
        if (!mpeg && durationMs is not null) throw new ArgumentException("Only audio/mpeg resources have a declared duration.", nameof(durationMs));
        Id = id; MediaType = mediaType; Language = language; DurationMs = durationMs; this.read = read;
    }

    public string Id { get; }
    public string MediaType { get; }
    /// <summary>The BCP 47 tag of the variant, or null for a language-neutral one.</summary>
    public string? Language { get; }
    public int? DurationMs { get; }

    /// <summary>The verified bytes (read once); rethrows the read function's exception — a <see cref="ScriptResourceException"/> for an
    /// invalid entry, or any other failure — which the script sees as error 1042 (decision N.10). A failed read is kept.</summary>
    internal ReadOnlyMemory<byte> Read()
    {
        if (failure is not null) throw failure;
        if (bytes is { } b) return b;
        try { return (bytes = read()).Value; }
        catch (Exception ex) when (ex is not OutOfMemoryException && !HostMisuse.Is(ex)) { failure = ex; throw; }
    }
}

/// <summary>A resource entry failed its integrity or content check when read (CharacterPack.md §10.2): error 1042 in the script.</summary>
public sealed class ScriptResourceException(string message) : Exception(message);

/// <summary>Options of <c>createInstance</c> (CharacterScript.md §10.1): the instance seed (§11.5) and host limits (§17).</summary>
public sealed record ScriptInstanceOptions(long Seed = 0, ScriptLimits? Limits = null);

/// <summary>The result of <c>createInstance</c>: the instance, or the refusal (the diagnostics and their sorted distinct codes).</summary>
public sealed record ScriptCreateResult(ScriptHostInstance? Instance, IReadOnlyList<ScriptDiagnostic> Diagnostics, IReadOnlyList<string> Refusals)
{
    public bool Succeeded => Instance is not null;
}

/// <summary>The result of <c>instance.run</c> (§10.1): the execution, or the sorted refusal codes (<c>instance-busy</c>,
/// <c>instance-ended</c>, <c>unknown-entry</c>, <c>argument-missing</c>, <c>argument-unknown</c>, <c>argument-type</c>).</summary>
public sealed record ScriptStartResult(ScriptHostExecution? Execution, IReadOnlyList<string> Refusals)
{
    public bool Succeeded => Execution is not null;
}

/// <summary>Execution states (§10.1).</summary>
public enum ScriptExecutionState { Running, Completed, Failed, Cancelled, Ended }

/// <summary>One frame of a call stack (§16.4 <c>callStack</c>, innermost first): the procedure in its declared spelling and the statement id
/// (null for an entry frame that could not be allocated, §12.2).</summary>
public sealed record ScriptCallFrame(string Procedure, int? Statement);

/// <summary>A run-time error (§10.1, §16.4): number, description (not normative, §12.2), <c>Err.Source</c>, the statement that raised it
/// (null when no statement did: an entry frame that could not be allocated), the branch path and the call stack.</summary>
public sealed record ScriptExecutionError(int Number, string Description, string Source, int? Statement, IReadOnlyList<int> Branch, IReadOnlyList<ScriptCallFrame> CallStack);

/// <summary>The outcome of an execution (<c>completion</c>, §10.1).</summary>
public sealed record ScriptExecutionResult(ScriptExecutionState State, ScriptExecutionError? Error);

/// <summary>The object that raised a script event (§16.4 <c>source</c>): a character's agent, or a host object by its binding name.</summary>
public sealed record ScriptEventSource(CharacterAgent? Agent, string? Binding);

/// <summary>
/// A script event (CharacterScript.md §16.4) at the logical time it happened (§9.3). <see cref="Type"/> is the event name of §16.4
/// (<c>script-started</c>, <c>script-submitted</c>, …); the other members are set as the table of §16.4 lists them for that type.
/// <c>script-request-ended</c> carries the request's own logical end time.
/// </summary>
public sealed record ScriptEvent
{
    public required string Type { get; init; }
    public required double TimeMs { get; init; }
    public required ScriptHostInstance Instance { get; init; }
    public ScriptHostExecution? Execution { get; init; }
    public int? Statement { get; init; }
    public IReadOnlyList<int>? Branch { get; init; }
    /// <summary><c>script-started</c>: the entry point or handler.</summary>
    public string? Entry { get; init; }
    public IReadOnlyList<ScriptValue>? Arguments { get; init; }
    /// <summary><c>script-submitted</c>, <c>script-request-ended</c>: the agent and the request.</summary>
    public CharacterAgent? Agent { get; init; }
    public AgentRequest? Request { get; init; }
    /// <summary><c>script-request-ended</c>: completed, cancelled or failed; <c>script-ended</c>: the execution state.</summary>
    public string? Status { get; init; }
    /// <summary><c>script-request-ended</c>: the failure code, or null.</summary>
    public string? Code { get; init; }
    /// <summary><c>script-host-call</c>, <c>script-host-result</c>: the call number (1, 2, … per script host).</summary>
    public int? Call { get; init; }
    /// <summary><c>script-host-call</c>: the binding name and the member in its declared spelling.</summary>
    public string? Object { get; init; }
    public string? Member { get; init; }
    /// <summary><c>script-host-result</c>: the value of a function (null for a sub or a failure).</summary>
    public ScriptValue? Result { get; init; }
    /// <summary><c>script-host-result</c>: the error number of a failed call.</summary>
    public int? ErrorNumber { get; init; }
    /// <summary>Event names (<c>script-raised</c>, <c>script-event-*</c>) in their declared spelling.</summary>
    public string? Event { get; init; }
    public ScriptEventSource? Source { get; init; }
    /// <summary><c>script-event-taken</c>: handler or wait-for; <c>script-event-removed</c>: rebinding or end.</summary>
    public string? By { get; init; }
    /// <summary><c>script-paused</c>: breakpoint or step.</summary>
    public string? Reason { get; init; }
    /// <summary><c>script-error</c>: the error; <c>script-ended</c>: the execution's error or null.</summary>
    public ScriptExecutionError? Error { get; init; }
    public bool? Handled { get; init; }
    public IReadOnlyList<ScriptCallFrame>? CallStack { get; init; }
}

/// <summary>One item of the trace of an <c>advance</c> (§9.3 "Trace order"): a runtime event or a script event.</summary>
public readonly record struct ScriptTraceItem(AgentEvent? RuntimeEvent, ScriptEvent? ScriptEvent);

/// <summary>What one <c>advance</c> returned (§9.3): the runtime events of the frame, the script events, and both in trace order.
/// Script events produced between two <c>advance</c> calls (by <c>run</c>, <c>cancel</c>, <c>dispose</c>) come first.
/// <see cref="ReachedTarget"/> is <c>reachedTarget</c> of §9.3: false when the per-advance budget stopped the advance before the target
/// (<i>Partial advance</i>; the next <c>advance</c> continues exactly there) or the debugger suspended an instance.</summary>
public sealed record ScriptAdvanceResult(IReadOnlyList<AgentEvent> RuntimeEvents, IReadOnlyList<ScriptEvent> ScriptEvents, IReadOnlyList<ScriptTraceItem> Trace,
    bool ReachedTarget);

/// <summary>A <c>RaiseEvent</c> of a script (§9.5): delivered synchronously to the host's listener.</summary>
public sealed class ScriptRaisedEventArgs(ScriptHostExecution execution, string name, IReadOnlyList<ScriptValue> arguments) : EventArgs
{
    public ScriptHostExecution Execution { get; } = execution;
    /// <summary>The event name in its declared spelling.</summary>
    public string Name { get; } = name;
    public IReadOnlyList<ScriptValue> Arguments { get; } = arguments;
}

/// <summary>A script-owned character was loaded by <c>LoadCharacter</c> (§8.1).</summary>
public sealed class ScriptCharacterLoadedEventArgs(ScriptHostInstance instance, string id, CharacterAgent agent) : EventArgs
{
    public ScriptHostInstance Instance { get; } = instance;
    public string Id { get; } = id;
    public CharacterAgent Agent { get; } = agent;
}

/// <summary>
/// A variable as the debugger shows it (§16.6): its declared name and type, its <see cref="Category"/> (with the
/// <see cref="Passing"/> of a parameter), its declaration, and its value — a scalar <see cref="Value"/>, an object (<see cref="Object"/>:
/// the character name, resource id or binding name, with <see cref="ObjectKind"/> and the character's <see cref="Agent"/>; null for
/// <c>Nothing</c>), the fields of a record (<see cref="Children"/>), or an array (<see cref="Array"/>: its dimensions and element count;
/// read its elements in pages with <see cref="ScriptHostInstance.GetArrayElements"/>). <see cref="Children"/> of an array lists its first
/// 1,000 elements only in the views that ask for them (<see cref="ScriptHostInstance.Frames(ScriptHostExecution)"/> and
/// <see cref="ScriptHostInstance.ModuleVariables()"/>); it is null in the paged views. An immutable copy: it never changes.
/// </summary>
public sealed record ScriptDebugVariable(string Name, string Type, ScriptValue? Value, string? Object, IReadOnlyList<ScriptDebugVariable>? Children)
{
    /// <summary>Parameter, function result, local, <c>Static</c>, module variable, record field or array element.</summary>
    public ScriptVariableCategory Category { get; init; }
    /// <summary>How a parameter is passed; null for other categories.</summary>
    public ScriptParameterPassing? Passing { get; init; }
    /// <summary>A module variable declared <c>WithEvents</c>.</summary>
    public bool IsWithEvents { get; init; }
    /// <summary>The span of the declared name; null for array elements.</summary>
    public SourceSpan? Declaration { get; init; }
    /// <summary>The kind of the object an object variable holds; null for <c>Nothing</c> and for other values.</summary>
    public ScriptObjectKind? ObjectKind { get; init; }
    /// <summary>The agent of a character the variable holds, or null.</summary>
    public CharacterAgent? Agent { get; init; }
    /// <summary>Array metadata (§16.6) of an array variable, or null.</summary>
    public ScriptArrayInfo? Array { get; init; }
    internal Execution.ScriptArray? Storage { get; init; }
    internal ScriptHostInstance? Owner { get; init; }
}

/// <summary>One frame of a call stack with its variables (§16.6), innermost first.</summary>
public sealed record ScriptDebugFrame(string Procedure, int Statement, IReadOnlyList<ScriptDebugVariable> Variables);
