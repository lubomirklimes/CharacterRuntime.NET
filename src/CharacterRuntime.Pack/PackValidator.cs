using System.Globalization;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterRuntime.Pack;

/// <summary>The validation levels of CharacterPack.md §12.1 and the mapping of script checker results of §12.2.</summary>
internal sealed class PackValidator(CharacterPack pack, PackValidationLevel level, IPackScriptChecker? checker, IReadOnlyList<string> interfaces)
{
    readonly List<PackDiagnostic> found = [];
    /// <summary>Deep character findings, MP3 findings and script checker findings, reported after every entry's read findings in the
    /// order of the levels (§12.1). Diagnostics and facts are kept; entry bytes never are: each entry is read, checked and released
    /// before the next one is read (§13), so at most one entry's bytes are live at a time.</summary>
    readonly List<PackDiagnostic> deepCharacters = [], deepResources = [], checkedScripts = [];
    bool uncheckedParts;
    /// <summary>Animation and state names of the characters whose ACS opened (the deep script environment).</summary>
    readonly List<ScriptCheckCharacter> opened = [];
    readonly Dictionary<PackScriptEntry, ScriptCheckFacts> facts = [];

    void Add(PackDiagnostic diagnostic) => found.Add(diagnostic);

    public PackValidationReport Run()
    {
        found.AddRange(pack.Warnings);
        if (level >= PackValidationLevel.Content)
        {
            Characters();
            Scripts();
            Resources();
            found.AddRange(deepCharacters);
            found.AddRange(deepResources);
            found.AddRange(checkedScripts);
            if (level == PackValidationLevel.Deep) VariantParameters();
        }
        return PackValidationReport.Create(found, uncheckedParts);
    }

    /// <summary>Content: every character read as in §10.2 and opened with the existing readers under the host's decode limits, as
    /// <see cref="CharacterPack.OpenCharacter"/> does (DECISIONS §L.3), and its GUID compared. Deep: every animation decoded and
    /// composed as the runtime prepares it (§12.1); animations an ACS 1.5 reader marks unavailable make the character invalid.</summary>
    void Characters()
    {
        foreach (var c in pack.Characters)
        {
            var result = pack.OpenCharacterEntry(c);
            if (result.Error != null) { Add(result.Error); continue; }
            var source = result.Source!;
            var character = source.Character;
            opened.Add(new ScriptCheckCharacter(c.Id, character.Animations.Select(x => x.Name).ToArray(), character.States.Keys.ToArray()));
            if (level != PackValidationLevel.Deep) continue;
            try
            {
                if (source.UnavailableAnimations.Count > 0)
                {
                    var damaged = ((Acs15CharacterSource)source).Document.Unavailable[0];
                    throw new AcsFormatException("legacy-" + damaged.Category, $"Animation '{damaged.Name}' ({damaged.StreamName}): {damaged.Message}");
                }
                for (int a = 0; a < character.Animations.Length; a++) source.Content.CheckAnimation(a, null, CancellationToken.None);
            }
            catch (AcsFormatException ex) { deepCharacters.Add(CharacterPack.CharacterFailure(c, ex)); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { deepCharacters.Add(CharacterPack.CharacterFailure(c, new AcsFormatException("malformed", ex.Message))); }
        }
    }

    /// <summary>Content: every resource read as in §10.2 with the content check of its media type. Deep: the MP3 frame walk and the
    /// duration estimate (§8.1). Then the entries this reader can only verify (§14).</summary>
    void Resources()
    {
        foreach (var r in pack.Resources)
        {
            byte[]? bytes = pack.ReadEntry(r, r.Type, out var error);
            if (bytes == null) { Add(error!); continue; }
            if (level != PackValidationLevel.Deep || r.Type != "audio/mpeg") continue;
            var walk = ContentChecks.Mp3.WalkFrames(bytes, out string? problem);
            if (walk == null) { deepResources.Add(PackDiagnostic.Create(PackCodes.ContentTypeMismatch, r.Path, "The MP3 frame walk fails: " + problem)); continue; }
            long estimate = walk.Value.EstimateMs;
            if (ContentChecks.Mp3.IsDurationMismatch(estimate, r.DurationMs!.Value))
                deepResources.Add(PackDiagnostic.Create(PackCodes.AudioDurationMismatch, r.Path,
                    $"The frame walk estimates {estimate.ToString(CultureInfo.InvariantCulture)} ms; durationMs is {r.DurationMs.Value.ToString(CultureInfo.InvariantCulture)}."));
        }
        // Resources of media types of a newer minor version: inflation, CRC-32 and SHA-256 only (§14).
        foreach (var r in pack.UnavailableResources)
            if (pack.ReadEntry(r, null, out var error) == null) Add(error!);
        // Undeclared entries of a newer minor version (§14): inflation and CRC-32 only. Directory entries have no data (both sizes 0).
        foreach (var zip in pack.UndeclaredEntries)
            if (pack.Inflate(zip, out var error) == null) Add(error!);
    }

    /// <summary>Every script read as in §10.2, then the script steps of §12.1 through the checker port (§12.2), or
    /// <c>script-unchecked</c> without a usable checker. Characters are opened first, so the deep environment is complete.</summary>
    void Scripts()
    {
        var required = pack.Manifest.RequiredScriptVersion;
        bool usable = checker != null && (required == null || checker.SupportedVersion >= required.Value);
        foreach (var s in pack.Scripts)
        {
            byte[]? bytes = pack.ReadEntry(s, null, out var error);
            if (bytes == null) { Add(error!); continue; }
            if (!usable)
            {
                checkedScripts.Add(PackDiagnostic.Create(PackCodes.ScriptUnchecked, s.Path, checker == null
                    ? "No script checker: the script was not parsed or validated."
                    : $"The script checker supports CharacterScript {checker.SupportedVersion}; the package requires {required}."));
                continue;
            }
            var request = new ScriptCheckRequest
            {
                Bytes = bytes, Text = CharacterPack.DecodeText(bytes), Script = s, Level = level == PackValidationLevel.Deep ? PackValidationLevel.Deep : PackValidationLevel.Content,
                Environment = level == PackValidationLevel.Deep ? Environment(s) : null,
            };
            Map(s, checker!.Check(request));
        }
    }

    ScriptCheckEnvironment Environment(PackScriptEntry script)
    {
        var characterList = opened.ToArray();
        IEnumerable<PackResourceEntry> visible = script.Language == null
            ? pack.Resources
            : pack.Resources.Select(r => r.Id).Distinct().Select(id => pack.SelectResource(id, [script.Language])!);
        var resourceList = visible.Select(r => new ScriptCheckResource(r.Id, r.Language, r.Type, r.DurationMs)).ToArray();
        return new ScriptCheckEnvironment(characterList, resourceList, interfaces);
    }

    void Map(PackScriptEntry s, ScriptCheckResult result)
    {
        foreach (var d in result.Diagnostics)
        {
            if (d.Severity == PackSeverity.Error)
            {
                string code = d.Code is "character-unresolved" or "resource-unresolved" ? PackCodes.ScriptReference : PackCodes.ScriptInvalid;
                checkedScripts.Add(PackDiagnostic.Create(code, s.Path, $"CharacterScript {d.Code} at {Position(d)}: {d.Message}", d.Code, d.Line, d.Column));
            }
            else
            {
                checkedScripts.Add(new PackDiagnostic(d.Code, PackSeverity.Warning, s.Path, $"CharacterScript warning at {Position(d)}: {d.Message}", d.Code, d.Line, d.Column));
                if (d.Code is "unchecked-member" or "unchecked-name") uncheckedParts = true;
            }
        }
        if (result.Facts is not { } f) return;
        facts[s] = f;
        if (f.Version is { } v && pack.Manifest.RequiredScriptVersion is { } r && (v.Major != r.Major || v > r))
            checkedScripts.Add(PackDiagnostic.Create(PackCodes.ScriptVersion, s.Path, $"The script's Version {v} is not at most requires.characterScript {r} with the same major."));
        var declared = s.Entries.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var actual = f.PublicSubs.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!declared.SetEquals(actual))
            checkedScripts.Add(PackDiagnostic.Create(PackCodes.ScriptEntries, s.Path,
                $"The script's Public Sub procedures ({List(actual)}) differ from the declared entries ({List(declared)})."));
        if (level != PackValidationLevel.Deep) return;
        bool hostCharacters = s.HostCharacters.ToHashSet(StringComparer.Ordinal).SetEquals(f.HostCharacters);
        static string Key(PackHostObject h) => h.Name + "\n" + h.Interface.ToLowerInvariant();
        bool hostObjects = s.HostObjects.Select(Key).ToHashSet(StringComparer.Ordinal).SetEquals(f.HostObjects.Select(Key));
        if (!hostCharacters)
            checkedScripts.Add(PackDiagnostic.Create(PackCodes.ScriptRequirements, s.Path, $"The script uses the host characters ({List(f.HostCharacters)}); the entry declares ({List(s.HostCharacters)})."));
        if (!hostObjects)
            checkedScripts.Add(PackDiagnostic.Create(PackCodes.ScriptRequirements, s.Path,
                $"The script uses the host objects ({List(f.HostObjects.Select(h => h.Name + " As " + h.Interface))}); the entry declares ({List(s.HostObjects.Select(h => h.Name + " As " + h.Interface))})."));
    }

    /// <summary><c>script-variant-mismatch</c>: the parameters of each entry differ between variants of one script id (§5.4).</summary>
    void VariantParameters()
    {
        foreach (var group in pack.Scripts.Where(facts.ContainsKey).GroupBy(s => s.Id))
        {
            var first = group.First();
            var reference = Signatures(facts[first]);
            foreach (var s in group.Skip(1))
            {
                var other = Signatures(facts[s]);
                var differing = reference.Keys.Intersect(other.Keys, StringComparer.OrdinalIgnoreCase)
                    .Where(name => reference[name] != other[name]).Order(StringComparer.OrdinalIgnoreCase).ToArray();
                if (differing.Length > 0)
                    Add(PackDiagnostic.Create(PackCodes.ScriptVariantMismatch, s.Path,
                        $"The parameters of {List(differing)} differ from the variant {first.Path}."));
            }
        }
    }

    static Dictionary<string, string> Signatures(ScriptCheckFacts facts)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in facts.PublicSubs)
            result.TryAdd(p.Name, string.Join(",", p.Parameters.Select(a =>
                $"{a.Name.ToLowerInvariant()}:{a.Type.ToLowerInvariant()}:{(a.ByRef ? "ref" : "val")}:{(a.Optional ? "opt" : "req")}:{(a.IsArray ? "array" : "scalar")}")));
        return result;
    }

    static string Position(ScriptCheckDiagnostic d) => $"{d.Line.ToString(CultureInfo.InvariantCulture)}:{d.Column.ToString(CultureInfo.InvariantCulture)}";
    static string List(IEnumerable<string> items) => string.Join(", ", items.Order(StringComparer.Ordinal));
}
