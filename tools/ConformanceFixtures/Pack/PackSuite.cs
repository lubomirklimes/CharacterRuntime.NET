using System.Text;
using static CharacterRuntime.Conformance.Canonical;
using Map = System.Collections.Generic.SortedDictionary<string, object?>;

namespace CharacterRuntime.Conformance.Fixtures.Pack;

/// <summary>
/// The CharacterPack conformance suite P01–P07 (Integration.md §7.3; protocol <c>characterpack-conformance/1</c>, coordinator decision
/// §D). Every archive is written by <see cref="ZipWriter"/> from the definitions here, and every expected result is derived by hand from
/// CharacterPack.md (CP) — the package digest with the CF §3 serializer over the manifest this code wrote, entry hashes over the bytes
/// this code generated, codes from the rule each fixture violates. No pack reader is involved. When a runner is supplied to
/// <see cref="Files"/>, every fixture is also executed and must reproduce its hand-derived expectation.
/// </summary>
public static partial class PackSuite
{
    public const string Format = "characterpack-conformance/1", Label = "characterpack", Root = "pack/";

    public sealed record Definition(string Id, string Group, string Kind, string Title, string[] Rules, Map Input, object? Expected);

    /// <summary>Executes one fixture input (kind, input, named-input reader) and returns the actual canonical result.</summary>
    public delegate object? Runner(string kind, Map input, Func<string, byte[]> inputs);

    static readonly List<Definition> list = [];
    static readonly SortedDictionary<string, byte[]> archives = new(StringComparer.Ordinal);
    static IReadOnlyDictionary<string, byte[]> characters = null!;

    public static (IReadOnlyDictionary<string, byte[]> Inputs, IReadOnlyList<Definition> Definitions) Build()
    {
        lock (list)
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
            list.Clear(); archives.Clear();
            characters = FixtureCharacters.All();
            Manifests(); Languages(); Structure(); Security(); Ambiguity(); Integrity(); Levels(); Content(); ScriptResources();
            var duplicate = list.GroupBy(d => d.Id).FirstOrDefault(g => g.Count() > 1);
            if (duplicate != null) throw new InvalidOperationException("Duplicate fixture id " + duplicate.Key);
            foreach (var d in list)
                if (d.Input.GetValueOrDefault("archive") is string a && !archives.ContainsKey(a)) throw new InvalidOperationException($"{d.Id}: unknown archive {a}");
            return (new SortedDictionary<string, byte[]>(archives, StringComparer.Ordinal), list.OrderBy(d => d.Id, StringComparer.Ordinal).ToArray());
        }
    }

    /// <summary>Every file of the pack suite by its path relative to the conformance repository (<c>pack/…</c>). With a
    /// <paramref name="runner"/>, each fixture is executed and a result that differs from the hand-derived expectation is an error.</summary>
    public static IReadOnlyDictionary<string, string> Files(Runner? runner = null)
    {
        var (inputs, definitions) = Build();
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, bytes) in inputs) files[Root + "inputs/" + name + ".b64"] = FixtureInputs.ToBase64Text(bytes);
        var manifest = new List<object?>(); var lines = new StringBuilder(); var problems = new List<string>();
        foreach (var d in definitions)
        {
            if (runner != null)
            {
                object? actual = runner(d.Kind, d.Input, name => inputs[name]);
                if (FirstDifference(d.Expected, actual) is { } difference) problems.Add(d.Id + ": " + difference);
            }
            string hash = Hash(d.Expected), path = $"{Root}fixtures/{d.Group}/{d.Id}.json";
            files[path] = Pretty(Obj(("format", Format), ("id", d.Id), ("group", d.Group), ("kind", d.Kind), ("title", d.Title),
                ("rules", ListOf(d.Rules)), ("label", Label), ("input", d.Input), ("expected", d.Expected), ("expectedSha256", hash)));
            manifest.Add(Obj(("id", d.Id), ("file", path), ("sha256", hash))); lines.Append(d.Id).Append(' ').Append(hash).Append('\n');
        }
        if (problems.Count > 0) throw new InvalidOperationException("Pack fixtures differ from the runner:\n" + string.Join("\n", problems));
        files[Root + "manifest.json"] = Pretty(Obj(("format", Format), ("suiteSha256", Sha256(Encoding.UTF8.GetBytes(lines.ToString()))),
            ("fixtures", manifest),
            ("inputs", inputs.Select(i => (object?)Obj(("name", i.Key), ("file", Root + "inputs/" + i.Key + ".b64"), ("sha256", Sha256(i.Value)), ("length", (long)i.Value.Length))).ToList())));
        return files;
    }

    // ================================================================== definition helpers
    static void Add(string id, string kind, string title, string[] rules, Map input, object? expected)
        => list.Add(new(id, id[..3], kind, title, rules, input, expected));

    static string Archive(string name, byte[] bytes)
    {
        if (archives.TryGetValue(name, out var existing) && !existing.AsSpan().SequenceEqual(bytes)) throw new InvalidOperationException("Archive redefined: " + name);
        archives[name] = bytes; return name;
    }
    static Map ArchiveInput(string archive, Map[]? mutations = null, Map? limits = null)
    {
        var m = Obj(("archive", archive), ("archiveSha256", Sha256(archives[archive])));
        if (mutations is { Length: > 0 }) m["mutations"] = mutations.Cast<object?>().ToList();
        if (limits != null) m["limits"] = limits;
        return m;
    }
    static void Open(string id, string title, string[] rules, string archive, object? expected, Map[]? mutations = null, Map? limits = null)
        => Add(id, "pack-open", title, rules, ArchiveInput(archive, mutations, limits), expected);
    static void Read(string id, string title, string[] rules, string archive, (Map Read, object? Result)[] reads, Map[]? mutations = null)
    {
        var input = ArchiveInput(archive, mutations); input["reads"] = reads.Select(r => (object?)r.Read).ToList();
        Add(id, "pack-read", title, rules, input, Obj(("reads", reads.Select(r => r.Result).ToList())));
    }
    static void ReadFails(string id, string title, string[] rules, string archive, Map read, string openError, Map[]? mutations = null)
    {
        var input = ArchiveInput(archive, mutations); input["reads"] = List(read);
        Add(id, "pack-read", title, rules, input, Error(openError));
    }
    static void Validate(string id, string title, string[] rules, string archive, string level, object checker, string result, Map[] diagnostics,
        List<object?>? interfaces = null, Map[]? mutations = null)
    {
        var input = ArchiveInput(archive, mutations); input["level"] = level; input["scriptChecker"] = checker;
        if (interfaces != null) input["interfaces"] = interfaces;
        var sorted = diagnostics.OrderBy(d => (string)d["path"]!, StringComparer.Ordinal).ThenBy(d => (string)d["code"]!, StringComparer.Ordinal).Cast<object?>().ToList();
        Add(id, "pack-validate", title, rules, input, Obj(("result", result), ("diagnostics", sorted)));
    }

    static readonly Map Checker10 = Obj(("supportedVersion", "1.0"));
    const string NoChecker = "none";
    static Map Error(string code) => Obj(("error", code));
    static Map E(string code, string path) => Obj(("code", code), ("severity", "error"), ("path", path));
    static Map W(string code, string path) => Obj(("code", code), ("severity", "warning"), ("path", path));
    /// <summary>A <c>script-invalid</c> diagnostic with the CharacterScript code it carries (CF §14.4).</summary>
    static Map Invalid(string path, string scriptCode) => Obj(("code", "script-invalid"), ("severity", "error"), ("path", path), ("scriptCode", scriptCode));
    static Map R(string kind, string id, params string[] languages)
    {
        var m = Obj(("kind", kind), ("id", id));
        if (languages.Length > 0) m["languages"] = ListOf(languages);
        return m;
    }
    static Map Got(string id, string? language, string type, byte[] bytes) => Obj(("id", id), ("language", language), ("type", type), ("sha256", Sha256(bytes)));

    // mutations (CF §4)
    static Map Set(long offset, string hex) => Obj(("op", "set"), ("offset", offset), ("hex", hex));
    static Map U16(long offset, long value) => Obj(("op", "u16"), ("offset", offset), ("value", value));
    static Map U32(long offset, long value) => Obj(("op", "u32"), ("offset", offset), ("value", value));
    static Map Truncate(long length) => Obj(("op", "truncate"), ("length", length));
    static Map Append(string hex) => Obj(("op", "append"), ("hex", hex));
    static Map Insert(long offset, string hex) => Obj(("op", "insert"), ("offset", offset), ("hex", hex));
    static string Hex(string ascii) => Convert.ToHexStringLower(Encoding.ASCII.GetBytes(ascii));

    // ================================================================== manifests and entries
    const string ScriptType = "text/x-charscript";
    static byte[] Char(string name) => characters[name];
    const string GuideGuid = "a5b2c3d4-0000-4000-8000-00000000ca5e";

    static JObj Entry(string id, string path, byte[] data) => new JObj().Add("id", id).Add("path", path).Add("size", data.Length).Add("sha256", Sha256(data));
    static JObj Character(string id, string path, byte[] data, string? guid = null)
    { var c = Entry(id, path, data); if (guid != null) c.Add("guid", guid); return c; }
    static JObj Script(string id, string? language, string path, byte[] data, params string[] entries)
    {
        var s = new JObj().Add("id", id);
        if (language != null) s.Add("language", language);
        s.Add("path", path).Add("size", data.Length).Add("sha256", Sha256(data)).Add("entries", entries.Cast<object?>().ToList());
        return s;
    }
    static JObj Resource(string id, string? language, string type, string path, byte[] data, int? durationMs = null)
    {
        var r = new JObj().Add("id", id);
        if (language != null) r.Add("language", language);
        r.Add("type", type).Add("path", path).Add("size", data.Length).Add("sha256", Sha256(data));
        if (durationMs != null) r.Add("durationMs", durationMs.Value);
        return r;
    }
    static JObj Manifest(string id, object name, List<object?> characters, List<object?>? scripts = null, List<object?>? resources = null,
        List<object?>? languages = null, string format = "1.0")
    {
        var m = new JObj().Add("characterpack", format).Add("id", id).Add("version", "1.0.0").Add("name", name);
        if (languages != null) m.Add("languages", languages);
        if (scripts != null) m.Add("requires", new JObj().Add("characterScript", "1.0"));
        m.Add("characters", characters);
        if (scripts != null) m.Add("scripts", scripts);
        if (resources != null) m.Add("resources", resources);
        return m;
    }
    static List<object?> Items(params object?[] items) => [.. items];

    static ZipEntry Z(string name, byte[] data, ushort method = 0, int descriptor = 0, DeflateStyle style = DeflateStyle.Fixed, uint attributes = 0, ushort madeBy = 20)
        => new() { Name = name, Data = data, Method = method, Descriptor = descriptor, Style = style, ExternalAttributes = attributes, VersionMadeBy = madeBy };
    static ZipEntry ManifestEntry(JObj manifest, bool escape = false, ushort method = 8)
        => Z("characterpack.json", PackMedia.Utf8(manifest.ToText(escape)), method);
    static ZipEntry ManifestEntry(string text, ushort method = 8) => Z("characterpack.json", PackMedia.Utf8(text), method);

    /// <summary>The pack-open result (Conformance protocol §D): digest of the canonical manifest, entries in manifest order.</summary>
    static Map Opened(JObj manifest, params Map[] warnings)
    {
        static List<object?> Of(JObj m, string key) => m.Has(key) ? (List<object?>)m[key]! : [];
        return Obj(("digest", Hash(manifest.ToCanonical())),
            ("characters", Of(manifest, "characters").Cast<JObj>().Select(c => (object?)Obj(("id", c["id"]), ("path", c["path"]), ("size", (long)(int)c["size"]!))).ToList()),
            ("scripts", Of(manifest, "scripts").Cast<JObj>().Select(s => (object?)Obj(("id", s["id"]), ("language", s.Has("language") ? s["language"] : null),
                ("entries", ((List<object?>)s["entries"]!).ToList()))).ToList()),
            ("resources", Of(manifest, "resources").Cast<JObj>().Select(r => (object?)Obj(("id", r["id"]), ("language", r.Has("language") ? r["language"] : null),
                ("type", r["type"]), ("size", (long)(int)r["size"]!), ("durationMs", r.Has("durationMs") ? (long)(int)r["durationMs"]! : null))).ToList()),
            ("warnings", warnings.OrderBy(w => (string)w["path"]!, StringComparer.Ordinal).ThenBy(w => (string)w["code"]!, StringComparer.Ordinal).Cast<object?>().ToList()));
    }
    static Map Warn(string code, string path) => Obj(("code", code), ("path", path));
}
