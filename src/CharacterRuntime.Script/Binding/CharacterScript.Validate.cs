using CharacterRuntime.Script.Binding;
using CharacterRuntime.Script.Syntax;
using CharacterRuntime.Script.Values;

namespace CharacterRuntime.Script;

public static partial class CharacterScript
{
    /// <summary>
    /// Static validation (CharacterScript.md §10.1 <c>validate</c>, §16.3): the parse diagnostics of the tree followed by the static
    /// diagnostics and, with an <paramref name="environment"/>, the resolution of characters, resources, host bindings and interfaces.
    /// A tree with parse errors is not bound (its parse diagnostics are returned). Without interface descriptions host members are
    /// reported as <c>unchecked-member</c> warnings, never as valid. Sorted by line, column and code; at most 100.
    /// </summary>
    public static IReadOnlyList<ScriptDiagnostic> Validate(ScriptSyntaxTree tree, ScriptEnvironment? environment = null)
    {
        ArgumentNullException.ThrowIfNull(tree);
        if (tree.HasErrors) return tree.Diagnostics;
        Binder.Bind(tree, environment, out var diagnostics);
        return ScriptDiagnosticCodes.Normalize(tree.Diagnostics.Concat(diagnostics));
    }

    /// <summary>
    /// The facts of a script that tools compare without running it (CharacterPack.md §12.2): the version, the entry points with their
    /// parameters, the ids of <c>LoadCharacter</c>, <c>LoadResource</c> and <c>LoadResString</c>, the <c>HostCharacter</c> names, the
    /// <c>HostObject</c> names with the interface types of their targets, the declared events and the observed event kinds. Names
    /// that are not constant expressions are not facts (they are <c>dynamic-name</c> errors of <see cref="Validate"/>).
    /// </summary>
    public static ScriptFacts Inspect(ScriptSyntaxTree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        var program = Binder.Bind(tree, null, out _, out var facts);
        _ = program;
        return facts;
    }

    /// <summary>Binds a tree for execution (interpreter, <c>createInstance</c>): the bound program and every diagnostic (parse, static,
    /// resolve). The program is executable only when <see cref="BoundProgram.IsExecutable"/>.</summary>
    internal static BoundProgram Bind(ScriptSyntaxTree tree, ScriptEnvironment? environment, out IReadOnlyList<ScriptDiagnostic> diagnostics)
    {
        var program = Binder.Bind(tree, environment, out var bound);
        diagnostics = ScriptDiagnosticCodes.Normalize(tree.Diagnostics.Concat(bound));
        return program;
    }
}

/// <summary>Facts of a script (CharacterPack.md §12.2), see <see cref="CharacterScript.Inspect"/>. Lists keep the order of first
/// appearance and contain each value once.</summary>
public sealed class ScriptFacts
{
    internal ScriptFacts() { }
    /// <summary>The <c>Version</c> line (§3.1); null when it is missing.</summary>
    public int? VersionMajor { get; internal init; }
    public int? VersionMinor { get; internal init; }
    /// <summary>The <c>Public Sub</c> entry points (§3.2) in source order.</summary>
    public IReadOnlyList<ScriptEntryFact> Entries { get; internal init; } = [];
    public IReadOnlyList<string> CharacterIds { get; internal init; } = [];
    public IReadOnlyList<string> ResourceIds { get; internal init; } = [];
    public IReadOnlyList<string> ResStringIds { get; internal init; } = [];
    public IReadOnlyList<string> HostCharacters { get; internal init; } = [];
    /// <summary><c>HostObject</c> binding names with the interface the script declares for them.</summary>
    public IReadOnlyList<ScriptHostObjectDescription> HostObjects { get; internal init; } = [];
    /// <summary>The events the script raises (<c>Event</c> declarations, §9.5).</summary>
    public IReadOnlyList<ScriptEventFact> Events { get; internal init; } = [];
    /// <summary>The observed event kinds (§9.5): handled or taken by <c>Wait For</c>.</summary>
    public IReadOnlyList<ScriptObservedEventFact> ObservedEvents { get; internal init; } = [];
}

/// <summary>An entry point and its parameters (§3.2).</summary>
public sealed record ScriptEntryFact(string Name, IReadOnlyList<ScriptParameterFact> Parameters);

/// <summary>A scalar parameter of an entry point or an event; <see cref="Default"/> is the converted default of an optional parameter.</summary>
public sealed record ScriptParameterFact(string Name, ScriptScalarType Type, bool IsByRef = false, bool IsOptional = false, ScriptValue? Default = null);

/// <summary>An event declared with <c>Event</c> (§9.5).</summary>
public sealed record ScriptEventFact(string Name, IReadOnlyList<ScriptParameterFact> Parameters);

/// <summary>An observed event kind: the <c>WithEvents</c> variable, the event, and whether a handler exists (else a <c>Wait For</c> takes it).</summary>
public sealed record ScriptObservedEventFact(string Variable, string Event, bool HasHandler);
