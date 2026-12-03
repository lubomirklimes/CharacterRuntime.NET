using CharacterRuntime.Pack;
using CharacterRuntime.Script;

namespace CharacterRuntime.ScriptPack;

/// <summary>
/// The pack bridge's script checker (CharacterPack.md §12.2, CharacterScript.md §14): implements the Pack module's port
/// <see cref="IPackScriptChecker"/> with the CharacterScript <c>parse</c>, <c>validate</c> and <c>inspect</c> operations (CS §10.1).
/// At the <c>content</c> level a script is parsed; at the <c>deep</c> level it is validated against the package environment (characters
/// with their animation and state names, the resources visible to the variant, and the host interface descriptions the caller supplied).
/// The pack maps the result (CP §12.2): this checker reports CharacterScript diagnostics and facts unchanged.
/// </summary>
public sealed class ScriptPackChecker : IPackScriptChecker
{
    /// <summary>A checker for the CharacterScript version this SDK implements (CS §3.1).</summary>
    public ScriptPackChecker() : this(new PackVersion(CharacterScript.SupportedMajor, CharacterScript.SupportedMinor)) { }

    /// <summary>A checker that declares <paramref name="supportedVersion"/> (conformance models older and newer checkers with it,
    /// Conformance.md §14.4); the analysis is always this SDK's.</summary>
    internal ScriptPackChecker(PackVersion supportedVersion) => SupportedVersion = supportedVersion;

    /// <inheritdoc/>
    public PackVersion SupportedVersion { get; }

    /// <inheritdoc/>
    public ScriptCheckResult Check(ScriptCheckRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var parsed = CharacterScript.Parse(request.Bytes.Span);
        // A script that does not parse has no reliable facts (CP §12.2: "null when the script could not be parsed far enough").
        if (parsed.Tree is not { } tree || tree.HasErrors) return new ScriptCheckResult(Map(parsed.Diagnostics), null);
        var facts = Facts(CharacterScript.Inspect(tree));
        if (request.Level != PackValidationLevel.Deep) return new ScriptCheckResult(Map(parsed.Diagnostics), facts);
        var (environment, interfaceProblems) = Environment(request.Environment);
        var diagnostics = Map(CharacterScript.Validate(tree, environment));
        return new ScriptCheckResult([.. interfaceProblems, .. diagnostics], facts);
    }

    /// <summary>The deep-check environment (CP §12.1): host bindings are not part of it — the pack compares the script's host
    /// requirements with the manifest itself (<c>script-requirements</c>), so they are left unchecked here.</summary>
    static (ScriptEnvironment, IReadOnlyList<ScriptCheckDiagnostic>) Environment(ScriptCheckEnvironment? environment)
    {
        if (environment == null) return (new ScriptEnvironment(), []);
        var problems = new List<ScriptCheckDiagnostic>();
        var interfaces = new List<ScriptInterfaceDescription>();
        foreach (string json in environment.InterfaceDescriptions)
        {
            var description = ScriptInterfaceDescription.FromJson(json, out var diagnostics);
            if (description != null) interfaces.Add(description);
            problems.AddRange(Map(diagnostics));
        }
        return (new ScriptEnvironment
        {
            Characters = [.. environment.Characters.Select(c => new ScriptCharacterDescription(c.Id, c.Animations, c.States))],
            Resources = [.. environment.Resources.Select(r => new ScriptResourceDescription(r.Id, r.Type, r.Language, r.DurationMs))],
            // Without descriptions host members are unchecked (unchecked-member), never valid (CS §10.2, CP §12.1).
            Interfaces = environment.InterfaceDescriptions.Count == 0 ? null : interfaces,
        }, problems);
    }

    static ScriptCheckDiagnostic[] Map(IEnumerable<ScriptDiagnostic> diagnostics) => [.. diagnostics.Select(d => new ScriptCheckDiagnostic(d.Code,
        d.IsError ? PackSeverity.Error : PackSeverity.Warning, d.Span.StartLine, d.Span.StartColumn, d.Message))];

    static ScriptCheckFacts Facts(ScriptFacts facts) => new()
    {
        Version = facts.VersionMajor is int major && facts.VersionMinor is int minor ? new PackVersion(major, minor) : null,
        // Entry points take scalar parameters only (CS §3.2; an array parameter is invalid-entry), so IsArray is always false.
        PublicSubs = [.. facts.Entries.Select(e => new ScriptCheckProcedure(e.Name,
            [.. e.Parameters.Select(p => new ScriptCheckParameter(p.Name, p.Type.ToString(), p.IsByRef, p.IsOptional, IsArray: false))]))],
        LoadCharacterIds = facts.CharacterIds,
        LoadResourceIds = facts.ResourceIds,
        LoadResStringIds = facts.ResStringIds,
        HostCharacters = facts.HostCharacters,
        HostObjects = [.. facts.HostObjects.Select(h => new PackHostObject(h.Name, h.Interface))],
    };
}
