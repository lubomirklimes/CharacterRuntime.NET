using CharacterRuntime.Core;
using CharacterRuntime.Pack;
using CharacterRuntime.Script;
using CharacterRuntime.ScriptPack;
using static CharacterRuntime.Conformance.Canonical;
using Input = System.Collections.Generic.IReadOnlyDictionary<string, object?>;

namespace CharacterRuntime.Conformance;

/// <summary>
/// The fixture kinds of the CharacterPack suite (Conformance.md §14): <c>pack-open</c>, <c>pack-read</c> and <c>pack-validate</c> through
/// the public CharacterPack API (CP §12), with the pack bridge's script checker (<see cref="ScriptPackChecker"/>, CP §12.2) for
/// <c>pack-validate</c>, and <c>pack-script-resources</c> through the pack bridge (<see cref="PackScripts"/>, CP §12.2). Expected failures are results (<c>{"error": code}</c>, diagnostics); the runner adds no behavior.
/// </summary>
static class PackKinds
{
    public static bool Handles(string kind) => kind is "pack-open" or "pack-read" or "pack-validate" or "pack-script-resources";

    public static object? Execute(string kind, Input input, Func<string, byte[]> named) => kind switch
    {
        "pack-open" => Open(input, named),
        "pack-read" => Read(input, named),
        "pack-validate" => Validate(input, named),
        "pack-script-resources" => ScriptResources(input, named),
        _ => throw new ConformanceException("fixture-kind", "Unknown fixture kind: " + kind),
    };

    // ---------------------------------------------------------------- pack-open (CF §14.2)
    static object? Open(Input input, Func<string, byte[]> named)
    {
        ScriptKinds.Members(input, "pack-open", "archive", "archiveSha256", "mutations", "limits");
        var opened = OpenArchive(input, named);
        if (opened.Pack is not { } pack) return Error(opened.Error!);
        using (pack)
        {
            return Obj(("digest", pack.Digest),
                ("characters", pack.Characters.Select(c => (object?)Obj(("id", c.Id), ("path", c.Path), ("size", c.Size))).ToList()),
                ("scripts", pack.Scripts.Select(s => (object?)Obj(("id", s.Id), ("language", s.Language), ("entries", ListOf(s.Entries)))).ToList()),
                ("resources", pack.Resources.Select(r => (object?)Obj(("id", r.Id), ("language", r.Language), ("type", r.Type), ("size", r.Size),
                    ("durationMs", r.DurationMs is int ms ? (long)ms : null))).ToList()),
                ("warnings", opened.Warnings.OrderBy(w => w.Path, StringComparer.Ordinal).ThenBy(w => w.Code, StringComparer.Ordinal)
                    .Select(w => (object?)Obj(("code", w.Code), ("path", w.Path))).ToList()));
        }
    }

    // ---------------------------------------------------------------- pack-read (CF §14.3)
    static object? Read(Input input, Func<string, byte[]> named)
    {
        ScriptKinds.Members(input, "pack-read", "archive", "archiveSha256", "mutations", "limits", "reads");
        var reads = In.List(input, "reads").Select(r => r as Input ?? throw new ConformanceException("fixture", "A read is an object.")).ToArray();
        var opened = OpenArchive(input, named);
        if (opened.Pack is not { } pack) return Error(opened.Error!);
        using (pack)
            return Obj(("reads", reads.Select(r => ReadOne(pack, r)).ToList()));
    }

    static object? ReadOne(CharacterPack pack, Input read)
    {
        foreach (string key in read.Keys)
            if (key is not ("kind" or "id" or "languages")) throw new ConformanceException("fixture", $"'{key}' is not a member of a read.");
        string id = In.Text(read, "id");
        IReadOnlyList<string>? languages = read.ContainsKey("languages")
            ? [.. In.List(read, "languages").Select(l => l as string ?? throw new ConformanceException("fixture", "'languages' lists language tags."))] : null;
        switch (In.Text(read, "kind"))
        {
            case "character":
            {
                if (languages != null) throw new ConformanceException("fixture", "A character read has no languages.");
                var c = pack.OpenCharacter(id);
                if (c.Error != null) return Error(c.Error);
                using (c.Source as IDisposable)
                    return Got(id, null, c.Format switch { CharacterFormat.Acs2 => "acs2", CharacterFormat.Acs15 => "acs15", _ => throw new InvalidOperationException("Unknown character format.") },
                        c.Entry!.Sha256);   // the entry is verified against this hash (CP §10.2)
            }
            case "script":
            {
                var s = pack.ReadScript(id, languages);
                return s.Error != null ? Error(s.Error) : Got(id, s.Language, "text/x-charscript", Sha256(s.Bytes.Span));
            }
            case "resource":
            {
                var r = pack.ReadResource(id, languages);
                return r.Error != null ? Error(r.Error) : Got(id, r.Language, r.Type!, Sha256(r.Bytes.Span));
            }
            default: throw new ConformanceException("fixture", "A read's kind is character, script or resource.");
        }
    }

    static SortedDictionary<string, object?> Got(string id, string? language, string type, string sha256)
        => Obj(("id", id), ("language", language), ("type", type), ("sha256", sha256));

    // ---------------------------------------------------------------- pack-validate (CF §14.4)
    static object? Validate(Input input, Func<string, byte[]> named)
    {
        ScriptKinds.Members(input, "pack-validate", "archive", "archiveSha256", "mutations", "limits", "level", "scriptChecker", "interfaces");
        var level = In.Text(input, "level") switch
        {
            "structure" => PackValidationLevel.Structure,
            "content" => PackValidationLevel.Content,
            "deep" => PackValidationLevel.Deep,
            _ => throw new ConformanceException("fixture", "'level' is structure, content or deep."),
        };
        IPackScriptChecker? checker = input.GetValueOrDefault("scriptChecker") switch
        {
            "none" => null,
            Input c when c.Count == 1 && PackVersion.TryParse(In.TextOrNull(c, "supportedVersion"), out var version) => new ScriptPackChecker(version),
            _ => throw new ConformanceException("fixture", "'scriptChecker' is \"none\" or {\"supportedVersion\": \"M.m\"}."),
        };
        IReadOnlyList<string> interfaces = [.. In.ListOrEmpty(input, "interfaces").Select(i => i is Input ? Serialize(i)
            : throw new ConformanceException("fixture", "'interfaces' lists interface descriptions (objects)."))];
        var opened = OpenArchive(input, named);
        PackValidationReport report;
        using (opened.Pack) report = opened.Validate(level, checker, interfaces);
        return Obj(("result", report.Result switch
            {
                PackValidationResult.Valid => "valid",
                PackValidationResult.Invalid => "invalid",
                PackValidationResult.ValidUnchecked => "valid-unchecked",
                _ => throw new InvalidOperationException("Unknown validation result."),
            }),
            ("diagnostics", report.Diagnostics
                .Select(d => (d.Code, d.Severity, d.Path, ScriptCode: d.Code == PackCodes.ScriptInvalid ? d.Detail : null))
                .OrderBy(d => d.Path, StringComparer.Ordinal).ThenBy(d => d.Code, StringComparer.Ordinal).ThenBy(d => d.ScriptCode, StringComparer.Ordinal)
                .Select(d =>
                {
                    var o = Obj(("code", d.Code), ("severity", d.Severity == PackSeverity.Error ? "error" : "warning"), ("path", d.Path));
                    if (d.ScriptCode != null) o["scriptCode"] = d.ScriptCode;   // the CharacterScript code of script-invalid (CF §14.4)
                    return (object?)o;
                }).ToList()));
    }

    // ---------------------------------------------------------------- pack-script-resources (CF §14.5)
    static object? ScriptResources(Input input, Func<string, byte[]> named)
    {
        ScriptKinds.Members(input, "pack-script-resources", "archive", "archiveSha256", "mutations", "limits", "script", "languages", "resources", "run");
        string script = In.Text(input, "script");
        IReadOnlyList<string>? languages = input.ContainsKey("languages")
            ? [.. In.List(input, "languages").Select(l => l as string ?? throw new ConformanceException("fixture", "'languages' lists language tags."))] : null;
        string[] ids = [.. In.List(input, "resources").Select(i => i as string ?? throw new ConformanceException("fixture", "'resources' lists resource ids."))];
        var run = In.Map(input, "run");
        if (run != null && (run.Count != 1 || run.GetValueOrDefault("advance") is not long advance || advance < 0))
            throw new ConformanceException("fixture", "'run' is {\"advance\": milliseconds}.");
        var opened = OpenArchive(input, named);
        if (opened.Pack is not { } pack) return Error(opened.Error!);
        using (pack)
        {
            // The bridge loads the variant and builds its resolver and the environment it describes to the checker (CP §12.1, §12.2).
            var loaded = PackScripts.LoadScript(pack, script, languages);
            if (loaded.Error is { } error) return Error(error);
            var environment = loaded.ResourceDescriptions!
                .OrderBy(r => r.Id, StringComparer.Ordinal).ThenBy(r => r.Language != null).ThenBy(r => r.Language, StringComparer.Ordinal)
                .Select(r => (object?)Obj(("id", r.Id), ("language", r.Language), ("type", r.Type), ("durationMs", r.DurationMs is int ms ? (long)ms : null)))
                .ToList();
            var resources = ids.Select(id => loaded.Resolver!.Resources!(id) is { } r ? (object?)Obj(("id", r.Id), ("language", r.Language), ("type", r.MediaType),
                ("durationMs", r.DurationMs is int ms ? (long)ms : null), ("sha256", ReadHash(r))) : null).ToList();
            var result = Obj(("language", loaded.Language), ("environment", environment), ("resources", resources));
            if (run != null) result["run"] = RunScript(loaded, (long)run["advance"]!, named);
            return result;
        }
    }

    static string? ReadHash(ScriptResource resource)
    {
        try { return Sha256(resource.Read().Span); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
    }

    /// <summary>The run of CF §14.5: no agents, the bridge's <c>createInstance</c> with seed 0, <c>Main</c>, one advance; the script events
    /// and executions of CF §13.5, or the refusal.</summary>
    static object? RunScript(PackScriptLoadResult loaded, long advance, Func<string, byte[]> named)
    {
        var steps = Canonical.List(Obj(("op", "scriptCreate"), ("seed", 0L)), Obj(("op", "scriptRun"), ("entry", "Main")), Obj(("op", "advance"), ("target", advance)));
        var session = new ScriptRunSession(Obj(("agents", Canonical.List()), ("steps", steps)), named, "as-written",
            (host, bindings, options) => loaded.CreateInstance(host, bindings, options));
        var result = session.Run();
        foreach (var call in (IEnumerable<object?>)result["calls"]!)
            if (call is IReadOnlyDictionary<string, object?> c && c.GetValueOrDefault("refused") is { } refused) return Obj(("refused", refused));
        return Obj(("script", result["script"]), ("executions", result["executions"]));
    }

    // ---------------------------------------------------------------- common input members (CF §14.1)
    static PackOpenResult OpenArchive(Input input, Func<string, byte[]> named)
    {
        string name = In.Text(input, "archive");
        byte[] bytes = named(name);
        if (In.Text(input, "archiveSha256") != Sha256(bytes))
            throw new ConformanceException("input-hash", $"Input '{name}' does not have the SHA-256 the fixture names.");
        bytes = ConformanceRunner.Mutate(bytes, input.GetValueOrDefault("mutations") as IEnumerable<object?>);
        return CharacterPack.Open(bytes, new PackOptions { Limits = Limits(In.Map(input, "limits")) });
    }

    /// <summary>The lower limits of CP §13 a fixture may set: <c>packageSize</c>, <c>entries</c>, <c>entrySize</c>, <c>totalSize</c>.</summary>
    static PackLimits Limits(Input? members)
    {
        var limits = PackLimits.Default;
        if (members == null) return limits;
        foreach (var (key, value) in members)
        {
            if (value is not long n || n < 1) throw new ConformanceException("fixture", $"Pack limit '{key}' is not a positive integer.");
            limits = key switch
            {
                "packageSize" when n <= PackLimits.DefaultPackageBytes => limits with { MaxPackageBytes = n },
                "entries" when n <= PackLimits.DefaultEntries => limits with { MaxEntries = (int)n },
                "entrySize" when n <= PackLimits.DefaultEntryBytes => limits with { MaxEntryBytes = n },
                "totalSize" when n <= PackLimits.DefaultTotalBytes => limits with { MaxTotalBytes = n },
                _ => throw new ConformanceException("fixture", $"'{key}' = {n} is not a lower pack limit of CP §13."),
            };
        }
        return limits;
    }

    static SortedDictionary<string, object?> Error(PackDiagnostic error) => Obj(("error", error.Code));
}
