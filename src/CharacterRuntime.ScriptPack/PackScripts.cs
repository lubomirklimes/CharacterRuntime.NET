using CharacterRuntime.Pack;
using CharacterRuntime.Script;
using CharacterRuntime.Script.Syntax;

namespace CharacterRuntime.ScriptPack;

/// <summary>
/// Running scripts from an opened package (CharacterPack.md §12.2): the bridge reads a script variant, refuses a package that requires a
/// newer CharacterScript level (<c>script-unsupported</c>, CP §14, without parsing), parses the verified text and builds the
/// CharacterScript resolver (CharacterScript.md §8.1, §10.3) over the package: <c>LoadCharacter</c> opens the package's characters
/// (<see cref="CharacterPack.OpenCharacter"/>), <c>LoadResource</c> and <c>LoadResString</c> read its resources
/// (<see cref="CharacterPack.ReadResource"/>) with the language selection of CP §9 for the running variant's language.
/// </summary>
public static class PackScripts
{
    /// <summary>The CharacterScript level this bridge runs (CS §3.1).</summary>
    public static PackVersion SupportedVersion { get; } = new(CharacterScript.SupportedMajor, CharacterScript.SupportedMinor);

    /// <summary>
    /// The resolver of a script running from <paramref name="pack"/> (CP §12.2). <paramref name="languages"/> is the language preference
    /// list of the running variant (CP §9, <i>Scripts from a package</i>): for a variant in language L, <c>[L]</c> only; for the
    /// language-neutral variant, the host's preferences (null: the package's <c>languages</c>). An unknown or unopenable character resolves to nothing (CS §8.1: error 1031); an
    /// unknown resource, or one of a media type this reader does not support, to nothing (CS §10.3: error 1040). A resource's bytes are
    /// read and verified at its first use; an entry that fails its integrity or content check is error 1042 then (CP §10.2).
    /// </summary>
    public static ScriptResolver CreateResolver(CharacterPack pack, IReadOnlyList<string>? languages = null)
    {
        ArgumentNullException.ThrowIfNull(pack);
        var preferences = languages?.ToArray();
        return new ScriptResolver
        {
            Characters = id => pack.OpenCharacter(id) is { Error: null, Source: { } source } ? source : null,
            Resources = id =>
            {
                if (pack.SelectResource(id, preferences) is not { } entry) return null;
                return new ScriptResource(entry.Id, entry.Type, () => Read(pack, id, preferences), entry.Language,
                    IsMpeg(entry.Type) ? entry.DurationMs ?? 0 : null);
            },
        };
    }

    static bool IsMpeg(string type) => string.Equals(type, "audio/mpeg", StringComparison.OrdinalIgnoreCase);

    static ReadOnlyMemory<byte> Read(CharacterPack pack, string id, string[]? preferences)
    {
        PackResourceResult result;
        try { result = pack.ReadResource(id, preferences); }
        // CP §12: entries already returned stay valid after close; a resource first used after close cannot be read (CS §10.3: 1042).
        catch (ObjectDisposedException) { throw new ScriptResourceException($"Resource \"{id}\" was first used after its package was closed."); }
        if (result.Error is { } error) throw new ScriptResourceException(error.ToString());
        return result.Bytes;
    }

    /// <summary>
    /// Reads, checks and parses the variant of script <paramref name="id"/> that CP §9 selects for <paramref name="languages"/>, and builds
    /// its resolver. Errors (<see cref="PackScriptLoadResult.Error"/>): <c>script-unsupported</c> (the package requires a CharacterScript
    /// level above <see cref="SupportedVersion"/>; the script is not read or parsed), the read errors of
    /// <see cref="CharacterPack.ReadScript"/> (<c>unknown-id</c>, <c>decompression</c>, <c>integrity</c>), and <c>script-invalid</c>
    /// carrying the first CharacterScript parse error (CP §12.2), whose diagnostics are in <see cref="PackScriptLoadResult.Diagnostics"/>.
    /// </summary>
    public static PackScriptLoadResult LoadScript(CharacterPack pack, string id, IReadOnlyList<string>? languages = null, ScriptLimits? limits = null)
        => LoadScript(pack, id, languages, limits, SupportedVersion);

    internal static PackScriptLoadResult LoadScript(CharacterPack pack, string id, IReadOnlyList<string>? languages, ScriptLimits? limits, PackVersion supported)
    {
        ArgumentNullException.ThrowIfNull(pack); ArgumentNullException.ThrowIfNull(id);
        if (pack.CheckScriptSupport(supported) is { } unsupported) return new(null, null, null, null, [], unsupported);
        var read = pack.ReadScript(id, languages);
        if (read.Error is { } readError || read.Entry is not { } entry) return new(read.Entry, read.Language, null, null, [], read.Error);
        var parsed = CharacterScript.Parse(read.Bytes.Span, limits);
        if (!parsed.Success || parsed.Tree is not { } tree)
        {
            var first = parsed.Diagnostics.First(d => d.IsError);
            return new(entry, read.Language, null, null, parsed.Diagnostics, new PackDiagnostic(PackCodes.ScriptInvalid, PackCodes.SeverityOf(PackCodes.ScriptInvalid), entry.Path,
                first.Message, first.Code, first.Span.StartLine, first.Span.StartColumn));
        }
        // CP §9, Scripts from a package: a variant in language L resolves with [L] only, so it gets the variants deep validation describes
        // for it (CP §12.1); the language-neutral variant uses the host's preferences (null: the package's languages).
        IReadOnlyList<string>? preferences = read.Language is { } language ? [language] : languages;
        return new(entry, read.Language, tree, CreateResolver(pack, preferences), parsed.Diagnostics, null)
        {
            CharacterDescriptions = DescribeCharacters(pack), ResourceDescriptions = DescribeResources(pack, read.Language),
        };
    }

    /// <summary>The package's characters as CP §12.1 describes them to the validator: ids with animation and state names.</summary>
    static ScriptCharacterDescription[] DescribeCharacters(CharacterPack pack) => [.. pack.Characters.Select(c => pack.OpenCharacter(c.Id) is { Error: null, Source: { } source }
        ? new ScriptCharacterDescription(c.Id, [.. source.Character.Animations.Select(a => a.Name)], [.. source.Character.States.Keys])
        : new ScriptCharacterDescription(c.Id, [], []) { IsInvalid = true })];

    /// <summary>The resources visible to a script variant (CP §12.1).</summary>
    static ScriptResourceDescription[] DescribeResources(CharacterPack pack, string? language)
    {
        IEnumerable<PackResourceEntry> visible = language == null
            ? pack.Resources
            : pack.Resources.Select(r => r.Id).Distinct(StringComparer.Ordinal).Select(id => pack.SelectResource(id, [language])!);
        return [.. visible.Select(r => new ScriptResourceDescription(r.Id, r.Type, r.Language, r.DurationMs))];
    }
}

/// <summary>A script variant loaded from a package by <see cref="PackScripts.LoadScript(CharacterPack, string, IReadOnlyList{string}?, ScriptLimits?)"/>.</summary>
/// <param name="Entry">The selected variant's manifest entry (null when no script has the id or the package was refused).</param>
/// <param name="Language">The variant's language, or null for the language-neutral variant.</param>
/// <param name="Tree">The parsed script (null on error).</param>
/// <param name="Resolver">The resolver over the package for this variant (null on error).</param>
/// <param name="Diagnostics">The CharacterScript parse diagnostics (warnings when the load succeeded).</param>
/// <param name="Error">The CharacterPack diagnostic that refused the load, or null.</param>
public sealed record PackScriptLoadResult(PackScriptEntry? Entry, string? Language, ScriptSyntaxTree? Tree, ScriptResolver? Resolver,
    IReadOnlyList<ScriptDiagnostic> Diagnostics, PackDiagnostic? Error)
{
    /// <summary>The package's characters with their animation and state names from the ACS headers (CP §12.1); a character that cannot
    /// be opened is described as invalid. Set by <see cref="PackScripts.LoadScript(CharacterPack, string, IReadOnlyList{string}?, ScriptLimits?)"/>.</summary>
    public IReadOnlyList<ScriptCharacterDescription>? CharacterDescriptions { get; init; }
    /// <summary>The resources visible to this variant (CP §12.1): for a variant in language L the variant of each id that CP §9 selects
    /// for L; for the language-neutral variant every resource variant.</summary>
    public IReadOnlyList<ScriptResourceDescription>? ResourceDescriptions { get; init; }

    public bool Succeeded => Error is null && Tree is not null;

    /// <summary>
    /// Creates an instance of the loaded script on <paramref name="host"/> with the host's <paramref name="bindings"/> and this variant's
    /// resolver (any resolver in <paramref name="bindings"/> is replaced). The manifest's host requirements (CP §5.4
    /// <c>hostCharacters</c>, <c>hostObjects</c>) are checked first: a name the host does not bind, or a host object bound with another
    /// interface, refuses the instance with <c>script-requirements</c> (CP §15). The binding then validates the script against an
    /// environment made of the package (its characters with animations and states, the resources visible to this variant) and the host's
    /// bindings: an unresolved <c>LoadCharacter</c> or <c>LoadResource</c> id, or an unknown animation or state, is a diagnostic and no
    /// instance is created (CS §9.7, §14).
    /// </summary>
    public ScriptCreateResult CreateInstance(ScriptHost host, ScriptBindings? bindings = null, ScriptInstanceOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (!Succeeded) throw new InvalidOperationException("The script was not loaded: " + Error);
        bindings ??= new ScriptBindings();
        var entry = Entry!;
        // binding names are data matched exactly (CS §4.2, §10.1; CP §5.4); interface names are identifiers compared ignoring ASCII case
        bool requirementsMet = entry.HostCharacters.All(name => bindings.Characters.Keys.Any(k => string.Equals(k, name, StringComparison.Ordinal)))
            && entry.HostObjects.All(required => bindings.HostObjects.Any(p => string.Equals(p.Key, required.Name, StringComparison.Ordinal)
                && string.Equals(p.Value.Interface.Name, required.Interface, StringComparison.OrdinalIgnoreCase)));
        if (!requirementsMet) return new ScriptCreateResult(null, Diagnostics, [PackCodes.ScriptRequirements]);
        var withResolver = new ScriptBindings
        {
            Resolver = Resolver, CharacterDescriptions = CharacterDescriptions, ResourceDescriptions = ResourceDescriptions,
        };
        foreach (var (name, agent) in bindings.Characters) withResolver.Characters[name] = agent;
        foreach (var (name, target) in bindings.HostObjects) withResolver.HostObjects[name] = target;
        foreach (var description in bindings.Interfaces) withResolver.Interfaces.Add(description);
        return host.CreateInstance(Tree!, withResolver, options);
    }
}
