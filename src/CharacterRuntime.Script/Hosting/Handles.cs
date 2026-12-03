using CharacterRuntime.Core;
using CharacterRuntime.Script.Binding;
using CharacterRuntime.Script.Execution;

namespace CharacterRuntime.Script;

/// <summary>A character as a script instance holds it (CharacterScript.md §8.1, §8.2): one handle per agent per instance, so <c>Is</c>,
/// leases and subscriptions compare agents; a new handle after <c>Unload</c> and a new <c>LoadCharacter</c>.</summary>
internal sealed class CharacterHandle(CharacterAgent agent, string name, bool hostBound) : ScriptObject
{
    public override ObjectKind Kind => ObjectKind.Character;
    /// <summary>The character's <c>Name</c> (§8.3): the binding name or the id passed to <c>LoadCharacter</c>; also <c>Err.Source</c>.</summary>
    public override string SourceName { get; } = name;
    public CharacterAgent Agent { get; } = agent;
    public bool HostBound { get; } = hostBound;
    public bool Unloaded { get; set; }
}

/// <summary>A resource as a script instance holds it (§10.3): one handle per id per instance.</summary>
internal sealed class ResourceHandle(ScriptResource resource) : ScriptObject
{
    public override ObjectKind Kind => ObjectKind.Resource;
    public override string SourceName => Resource.Id;
    public ScriptResource Resource { get; } = resource;
}

/// <summary>A bound host object as a script instance holds it (§10.2); <c>Err.Source</c> is the binding name.</summary>
internal sealed class HostObjectHandle(string binding, ScriptHostObject target) : ScriptObject
{
    public override ObjectKind Kind => ObjectKind.Host;
    public override string SourceName { get; } = binding;
    public ScriptHostObject Target { get; } = target;
}

/// <summary>A request a script submitted (§8.3, §9.6): the owner (instance, execution, branch), the operation the submitting statement
/// waits for, and whether a cancellation of it is the owner's own (its execution's cancellation, <c>Stop</c>, <c>StopAll</c> or
/// <c>Interrupt:=True</c> of the same execution), which completes the wait without error 1020.</summary>
internal sealed class RequestRecord(long sequence, AgentRequest request, CharacterHandle character, ScriptHostInstance instance,
    ScriptHostExecution execution, ScriptFiber branch, int statement, bool waitsForStart)
{
    public long Sequence { get; } = sequence;
    public AgentRequest Request { get; } = request;
    public CharacterHandle Character { get; } = character;
    public ScriptHostInstance Instance { get; } = instance;
    public ScriptHostExecution Execution { get; } = execution;
    public ScriptFiber Branch { get; } = branch;
    public int Statement { get; } = statement;
    /// <summary><c>PlayState</c>: the statement resumes when the request starts (or ends without starting).</summary>
    public bool WaitsForStart { get; } = waitsForStart;
    public ScriptOperation? Operation { get; set; }
    public bool OwnCancel { get; set; }
}
