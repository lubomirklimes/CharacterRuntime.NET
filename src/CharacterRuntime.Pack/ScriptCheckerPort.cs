namespace CharacterRuntime.Pack;

/// <summary>The validation levels of CharacterPack.md §12.1.</summary>
public enum PackValidationLevel
{
    /// <summary>Everything <c>open</c> checks (§10.1, §10.3, §14).</summary>
    Structure,
    /// <summary>+ every entry read as in §10.2, every ACS header decoded, every script parsed (through the script checker).</summary>
    Content,
    /// <summary>+ every ACS decoded completely, every script validated against the package environment, the MP3 duration estimate.</summary>
    Deep,
}

/// <summary>The script checker port of CharacterPack.md §12.2. The Pack module defines it and never depends on the CharacterScript module;
/// the pack bridge of the integration layer implements it with the CharacterScript <c>parse</c> and <c>validate</c> operations.</summary>
public interface IPackScriptChecker
{
    /// <summary>The highest CharacterScript <c>major.minor</c> the checker implements.</summary>
    PackVersion SupportedVersion { get; }
    /// <summary>Analyses one script variant. Never throws for problems in the script: they are diagnostics of the result.</summary>
    ScriptCheckResult Check(ScriptCheckRequest request);
}

/// <summary>One script variant to check (plain data, §12.2).</summary>
public sealed record ScriptCheckRequest
{
    /// <summary>The verified bytes of the <c>.charscript</c> entry (§10.2). The parser decides their encoding (CharacterScript.md §4.1:
    /// UTF-8, a leading BOM ignored, invalid UTF-8 is <c>invalid-encoding</c>).</summary>
    public required ReadOnlyMemory<byte> Bytes { get; init; }
    /// <summary>The bytes decoded as UTF-8 without a leading BOM (invalid sequences replaced by U+FFFD).</summary>
    public required string Text { get; init; }
    /// <summary>The script entry: id, language, <c>entries</c>, <c>hostCharacters</c>, <c>hostObjects</c>.</summary>
    public required PackScriptEntry Script { get; init; }
    /// <summary><see cref="PackValidationLevel.Content"/> (parse) or <see cref="PackValidationLevel.Deep"/> (parse and validate).</summary>
    public required PackValidationLevel Level { get; init; }
    /// <summary>For <see cref="PackValidationLevel.Deep"/>: the package environment of this variant; null for content.</summary>
    public ScriptCheckEnvironment? Environment { get; init; }
}

/// <summary>The environment of a deep check (§12.1, §12.2): the package's characters, the resources this script variant can receive
/// (§9) and the host interface descriptions the caller supplied.</summary>
/// <param name="Resources">For a variant with a language: for each resource id, the variant §9 selects for that language. For a
/// language-neutral script variant, which a host may run with any language: every variant of every resource id.</param>
/// <param name="InterfaceDescriptions">Interface descriptions (CharacterScript.md §10.2) as JSON texts, passed through unchanged; empty
/// when the caller supplied none (host members are then unchecked).</param>
public sealed record ScriptCheckEnvironment(IReadOnlyList<ScriptCheckCharacter> Characters, IReadOnlyList<ScriptCheckResource> Resources,
    IReadOnlyList<string> InterfaceDescriptions);

/// <summary>A character of the package with the animation and state names of its ACS header.</summary>
public sealed record ScriptCheckCharacter(string Id, IReadOnlyList<string> Animations, IReadOnlyList<string> States);

/// <summary>A resource variant visible to the script: id, resolved language (null for neutral), media type, declared duration.</summary>
public sealed record ScriptCheckResource(string Id, string? Language, string Type, int? DurationMs);

/// <summary>The result of <see cref="IPackScriptChecker.Check"/> (plain data, §12.2).</summary>
/// <param name="Diagnostics">The CharacterScript diagnostics (CharacterScript.md §16.3).</param>
/// <param name="Facts">What the pack compares with the manifest; null when the script could not be parsed far enough to know them.</param>
public sealed record ScriptCheckResult(IReadOnlyList<ScriptCheckDiagnostic> Diagnostics, ScriptCheckFacts? Facts);

/// <summary>One CharacterScript diagnostic: code, severity and the 1-based line and column of the start of its span.</summary>
public sealed record ScriptCheckDiagnostic(string Code, PackSeverity Severity, int Line, int Column, string Message);

/// <summary>The facts of one script (§12.2).</summary>
public sealed record ScriptCheckFacts
{
    /// <summary>The <c>Version</c> header; null when the script has none.</summary>
    public PackVersion? Version { get; init; }
    /// <summary>The <c>Public Sub</c> procedures (the entry points, CharacterScript.md §3.2) with their parameters.</summary>
    public IReadOnlyList<ScriptCheckProcedure> PublicSubs { get; init; } = [];
    public IReadOnlyList<string> LoadCharacterIds { get; init; } = [];
    public IReadOnlyList<string> LoadResourceIds { get; init; } = [];
    public IReadOnlyList<string> LoadResStringIds { get; init; } = [];
    /// <summary>The <c>HostCharacter</c> names the script uses.</summary>
    public IReadOnlyList<string> HostCharacters { get; init; } = [];
    /// <summary>The <c>HostObject</c> names with the interface types of the variables they are assigned to.</summary>
    public IReadOnlyList<PackHostObject> HostObjects { get; init; } = [];
}

/// <summary>A procedure and its parameters.</summary>
public sealed record ScriptCheckProcedure(string Name, IReadOnlyList<ScriptCheckParameter> Parameters);

/// <summary>A parameter: name, declared type name (as CharacterScript spells it, compared ignoring case), passing mode, whether it is
/// optional and whether it is an array parameter.</summary>
public sealed record ScriptCheckParameter(string Name, string Type, bool ByRef, bool Optional, bool IsArray);
