using System.Text;

namespace CharacterRuntime.Conformance;

/// <summary>
/// One portable conformance fixture (conformance/specifications/Conformance.md §4): an input, and the expected canonical result with its
/// hash. <see cref="Kind"/> selects the operation; <see cref="Group"/> is the catalogue group (C1–C17, Conformance.md §10; S01–S16 and
/// P01–P06, §15). <see cref="Suite"/> is the suite the fixture's <c>format</c> names (§12).
/// </summary>
public sealed record ConformanceFixture(string Id, string Group, string Kind, string Title, IReadOnlyList<string> Rules, string Label,
    SortedDictionary<string, object?> Input, object? Expected, string ExpectedSha256)
{
    /// <summary>The protocol identifier written into every fixture and the manifest.</summary>
    public const string Format = "characterruntime-conformance/1";

    /// <summary>The format identifier of a runner's result file (Conformance.md §8).</summary>
    public const string ResultFormat = "characterruntime-conformance-result/1";

    /// <summary>The suite of the fixture (from its <c>format</c>); the runtime suite unless parsed from a script or pack fixture.</summary>
    public ConformanceSuite Suite { get; init; } = ConformanceSuite.Runtime;

    /// <summary>Parses a fixture of any suite (its <c>format</c> selects the suite, Conformance.md §4, §12.2).</summary>
    public static ConformanceFixture Parse(ReadOnlySpan<byte> utf8)
    {
        if (Canonical.Parse(utf8) is not SortedDictionary<string, object?> o) throw new ConformanceException("fixture", "A fixture is a JSON object.");
        string Text(string key) => o.GetValueOrDefault(key) as string ?? throw new ConformanceException("fixture", $"Fixture member '{key}' is missing.");
        var suite = ConformanceSuite.OfFormat(Text("format")) ?? throw new ConformanceException("fixture-format", $"Unsupported fixture format '{Text("format")}'.");
        var rules = (o.GetValueOrDefault("rules") as IEnumerable<object?> ?? []).Select(r => (string)r!).ToArray();
        if (o.GetValueOrDefault("input") is not SortedDictionary<string, object?> input) throw new ConformanceException("fixture", "Fixture member 'input' is missing.");
        if (!o.ContainsKey("expected")) throw new ConformanceException("fixture", "Fixture member 'expected' is missing.");
        return new(Text("id"), Text("group"), Text("kind"), Text("title"), rules, Text("label"), input, o["expected"], Text("expectedSha256")) { Suite = suite };
    }

    /// <summary>The fixture file text (readable form; LF line ends; UTF-8 without a byte-order mark when written).</summary>
    public string ToJson() => Canonical.Pretty(Canonical.Obj(("format", Suite.FixtureFormat), ("id", Id), ("group", Group), ("kind", Kind), ("title", Title),
        ("rules", Canonical.ListOf(Rules)), ("label", Label), ("input", Input), ("expected", Expected), ("expectedSha256", ExpectedSha256)));
}

/// <summary>The outcome of one fixture on this implementation.</summary>
/// <param name="Difference">Where the actual result first differs from the expected one (null when it passes).</param>
public sealed record FixtureResult(string Id, string Group, bool Pass, string ExpectedSha256, string ActualSha256, object? Actual, string? Difference);

/// <summary>The outcome of a suite: per-fixture hashes and one digest over all of them, and one per baseline of the manifest.</summary>
public sealed record SuiteResult(IReadOnlyList<FixtureResult> Fixtures, string Implementation, string Platform)
{
    /// <summary>The baselines of the manifest (Conformance.md §4.1); each is reported with its own digests (§8).</summary>
    public IReadOnlyList<SuiteBaseline> Baselines { get; init; } = [];
    /// <summary>The suite that was run: it names the result file's format; only the runtime suite has baselines (§12.4).</summary>
    public ConformanceSuite Suite { get; init; } = ConformanceSuite.Runtime;
    /// <summary>SHA-256 over the lines "&lt;id&gt; &lt;hash&gt;\n" in ordinal id order (the suite digest form, Conformance.md §8).</summary>
    internal static string Digest(IEnumerable<(string Id, string Sha256)> lines) => Canonical.Sha256(Encoding.UTF8.GetBytes(string.Concat(
        lines.OrderBy(f => f.Id, StringComparer.Ordinal).Select(f => f.Id + " " + f.Sha256 + "\n"))));
    public int Passed => Fixtures.Count(f => f.Pass);
    public int Failed => Fixtures.Count - Passed;
    /// <summary>SHA-256 over the lines "&lt;id&gt; &lt;actual sha256&gt;\n" in ordinal id order: equal on two platforms exactly when
    /// every fixture produced the same canonical result. Platform and implementation names are not part of it.</summary>
    public string SuiteSha256 => Canonical.Sha256(Encoding.UTF8.GetBytes(string.Concat(
        Fixtures.OrderBy(f => f.Id, StringComparer.Ordinal).Select(f => f.Id + " " + f.ActualSha256 + "\n"))));
    /// <summary>The same digest over the expected hashes (what a conforming implementation must reproduce).</summary>
    public string ExpectedSuiteSha256 => Canonical.Sha256(Encoding.UTF8.GetBytes(string.Concat(
        Fixtures.OrderBy(f => f.Id, StringComparer.Ordinal).Select(f => f.Id + " " + f.ExpectedSha256 + "\n"))));
    public IReadOnlyDictionary<string, (int Passed, int Total)> ByGroup => Fixtures.GroupBy(f => f.Group)
        .ToDictionary(g => g.Key, g => (g.Count(f => f.Pass), g.Count()));

    /// <summary>The result file (conformance/specifications/Conformance.md §8, §12.4). <paramref name="full"/> adds every actual result.</summary>
    public string ToJson(bool full = false)
    {
        var result = ToObject(full);
        if (Suite != ConformanceSuite.Runtime) result.Remove("baselines");   // the script and pack result files have no baselines (§12.4)
        return Canonical.Pretty(result);
    }

    SortedDictionary<string, object?> ToObject(bool full) => Canonical.Obj(
        ("format", Suite.ResultFormat),
        ("implementation", Implementation), ("platform", Platform),
        ("total", Fixtures.Count), ("passed", Passed), ("failed", Failed),
        ("suiteSha256", SuiteSha256), ("expectedSuiteSha256", ExpectedSuiteSha256),
        ("baselines", new SortedDictionary<string, object?>(Baselines.ToDictionary(b => b.Name, b =>
        {
            var members = Fixtures.Where(f => b.Groups.Contains(f.Group)).ToArray();
            return (object?)Canonical.Obj(("suiteSha256", Digest(members.Select(f => (f.Id, f.ActualSha256)))),
                ("expectedSuiteSha256", Digest(members.Select(f => (f.Id, f.ExpectedSha256)))), ("passed", members.Count(f => f.Pass)), ("total", members.Length));
        }), StringComparer.Ordinal)),
        ("groups", new SortedDictionary<string, object?>(ByGroup.ToDictionary(g => g.Key, g => (object?)Canonical.Obj(("passed", g.Value.Passed), ("total", g.Value.Total))), StringComparer.Ordinal)),
        ("fixtures", Fixtures.OrderBy(f => f.Id, StringComparer.Ordinal).Select(f =>
        {
            var o = Canonical.Obj(("id", f.Id), ("pass", f.Pass), ("sha256", f.ActualSha256));
            if (!f.Pass) { o["expectedSha256"] = f.ExpectedSha256; o["difference"] = f.Difference; }
            if (full || !f.Pass) o["actual"] = f.Actual;
            return (object?)o;
        }).ToList()));
}

/// <summary>A named, frozen subset of the suite (Conformance.md §4.1): the fixtures of <see cref="Groups"/>, their number and the suite
/// digest over their expected hashes. An implementation of that version of the specifications reproduces it while the suite grows.</summary>
public sealed record SuiteBaseline(string Name, IReadOnlyList<string> Groups, int Fixtures, string SuiteSha256)
{
    /// <summary>The group of a fixture id ("C01-…" → "C1"): ids begin with "C", two digits and "-".</summary>
    public static string GroupOf(string id) => id.Length > 3 && id[0] == 'C' && id[3] == '-' && int.TryParse(id.AsSpan(1, 2), out int n) ? "C" + n
        : throw new ConformanceException("manifest", "A fixture id does not name its group: " + id);
    internal SortedDictionary<string, object?> ToObject() => Canonical.Obj(("name", Name), ("groups", Canonical.ListOf(Groups)), ("fixtures", (long)Fixtures),
        ("suiteSha256", SuiteSha256));
}

/// <summary>The committed fixture set: <c>manifest.json</c> lists every fixture file and every input file with its SHA-256, and the
/// baselines (frozen subsets) the suite keeps.</summary>
public sealed record ConformanceManifest(IReadOnlyList<(string Id, string File, string Sha256)> Fixtures, IReadOnlyList<(string Name, string File, string Sha256, long Length)> Inputs)
{
    public IReadOnlyList<SuiteBaseline> Baselines { get; init; } = [];
    /// <summary>The suite of the manifest (its <c>format</c>).</summary>
    public ConformanceSuite Suite { get; init; } = ConformanceSuite.Runtime;
    /// <summary>The file of a named input (the manifest's <c>inputs</c>; Conformance.md §2, §12.1), or the runtime rule
    /// <c>inputs/&lt;name&gt;.b64</c> for a name the manifest does not list.</summary>
    public string InputFile(string name)
    {
        foreach (var input in Inputs) if (input.Name == name) return input.File;
        return FixtureInputs.PathOf(name);
    }
    /// <summary>The digest of a baseline's groups in this fixture list, and their number.</summary>
    public (string Sha256, int Count) DigestOf(IReadOnlyCollection<string> groups)
    {
        var members = Fixtures.Where(f => groups.Contains(SuiteBaseline.GroupOf(f.Id))).ToArray();
        return (SuiteResult.Digest(members.Select(f => (f.Id, f.Sha256))), members.Length);
    }
    /// <summary>The digest a conforming implementation reproduces (Conformance.md §8): SHA-256 of the lines
    /// "&lt;id&gt; &lt;expectedSha256&gt;\n" of every fixture in ordinal id order. Written into the manifest as <c>suiteSha256</c>.</summary>
    public string SuiteSha256 => Canonical.Sha256(System.Text.Encoding.UTF8.GetBytes(string.Concat(
        Fixtures.OrderBy(f => f.Id, StringComparer.Ordinal).Select(f => f.Id + " " + f.Sha256 + "\n"))));
    public const string FileName = "manifest.json";
    /// <summary>Parses the manifest of <paramref name="suite"/> (default: the runtime suite); its <c>format</c> must be the suite's.</summary>
    public static ConformanceManifest Parse(ReadOnlySpan<byte> utf8, ConformanceSuite? suite = null)
    {
        suite ??= ConformanceSuite.Runtime;
        if (Canonical.Parse(utf8) is not SortedDictionary<string, object?> o || o.GetValueOrDefault("format") as string != suite.FixtureFormat)
            throw new ConformanceException("manifest", "Not a conformance manifest of format " + suite.FixtureFormat + ".");
        static SortedDictionary<string, object?> Map(object? v) => (SortedDictionary<string, object?>)v!;
        var manifest = new ConformanceManifest(((IEnumerable<object?>)o["fixtures"]!).Select(Map).Select(f => ((string)f["id"]!, (string)f["file"]!, (string)f["sha256"]!)).ToArray(),
            ((IEnumerable<object?>)o["inputs"]!).Select(Map).Select(f => ((string)f["name"]!, (string)f["file"]!, (string)f["sha256"]!, (long)f["length"]!)).ToArray());
        if (o.GetValueOrDefault("suiteSha256") as string != manifest.SuiteSha256)
            throw new ConformanceException("manifest", "The manifest's suiteSha256 is missing or does not match its fixture list.");
        // Baselines (optional member): each must still match the fixture list — a changed or removed fixture of a frozen group is invalid.
        var baselines = (o.GetValueOrDefault("baselines") as IEnumerable<object?> ?? []).Select(Map).Select(b => new SuiteBaseline((string)b["name"]!,
            ((IEnumerable<object?>)b["groups"]!).Select(g => (string)g!).ToArray(), (int)(long)b["fixtures"]!, (string)b["suiteSha256"]!)).ToArray();
        foreach (var b in baselines)
            if (manifest.DigestOf(b.Groups) != (b.SuiteSha256, b.Fixtures))
                throw new ConformanceException("manifest", $"The baseline {b.Name} does not match the fixtures of its groups.");
        return manifest with { Baselines = baselines, Suite = suite };
    }
    public string ToJson()
    {
        var manifest = Canonical.Obj(("format", Suite.FixtureFormat), ("suiteSha256", SuiteSha256),
            ("baselines", Baselines.Select(b => (object?)b.ToObject()).ToList()),
            ("fixtures", Fixtures.Select(f => (object?)Canonical.Obj(("id", f.Id), ("file", f.File), ("sha256", f.Sha256))).ToList()),
            ("inputs", Inputs.Select(f => (object?)Canonical.Obj(("name", f.Name), ("file", f.File), ("sha256", f.Sha256), ("length", f.Length))).ToList()));
        if (Suite != ConformanceSuite.Runtime) manifest.Remove("baselines");   // the script and pack manifests have none (§12.1)
        return Canonical.Pretty(manifest);
    }
}
