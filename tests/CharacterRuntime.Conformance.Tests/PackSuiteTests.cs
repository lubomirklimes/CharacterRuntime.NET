using System.IO.Compression;
using System.Text;
using CharacterRuntime.Conformance.Fixtures.Pack;
using Xunit;
using Map = System.Collections.Generic.IReadOnlyDictionary<string, object?>;

namespace CharacterRuntime.Conformance.Tests;

/// <summary>
/// Integrity of the generated CharacterPack conformance suite (Integration.md §7, groups P01–P07): the manifest digests agree with the
/// fixtures and inputs, every fixture is well formed, the generator is deterministic, every diagnostic code of CharacterPack.md §15 that a
/// pack kind can report is exercised, and the hand-written expectations of the valid archives agree with an independent ZIP reader
/// (System.IO.Compression) and with the manifests inside them. No runtime is involved.
/// </summary>
public sealed class PackSuiteTests
{
    static readonly Lazy<IReadOnlyDictionary<string, string>> files = new(() => PackSuite.Files());
    static Map Json(string path) => (Map)Canonical.Parse(files.Value[path])!;
    static IEnumerable<Map> Items(Map map, string key) => ((IEnumerable<object?>)map[key]!).Cast<Map>();
    static byte[] Input(string name) => Convert.FromBase64String(files.Value["pack/inputs/" + name + ".b64"].Replace("\n", "", StringComparison.Ordinal));
    static IEnumerable<Map> Fixtures() => Items(Json("pack/manifest.json"), "fixtures").Select(f => Json((string)f["file"]!));

    [Fact]
    public void TheManifestDigestsAgreeWithTheFixturesAndInputs()
    {
        var manifest = Json("pack/manifest.json");
        Assert.Equal(PackSuite.Format, manifest["format"]);
        var lines = new StringBuilder();
        var ids = new List<string>();
        foreach (var entry in Items(manifest, "fixtures"))
        {
            string id = (string)entry["id"]!, file = (string)entry["file"]!;
            var fixture = Json(file);
            Assert.Equal(id, fixture["id"]);
            Assert.Equal($"pack/fixtures/{fixture["group"]}/{id}.json", file);
            Assert.Equal(PackSuite.Format, fixture["format"]);
            Assert.Equal(PackSuite.Label, fixture["label"]);
            string hash = Canonical.Hash(fixture["expected"]);
            Assert.Equal(hash, fixture["expectedSha256"]);
            Assert.Equal(hash, entry["sha256"]);
            ids.Add(id);
        }
        Assert.Equal(ids.Order(StringComparer.Ordinal), ids);
        Assert.Equal(ids.Count, ids.Distinct().Count());
        foreach (string id in ids) lines.Append(id).Append(' ').Append(Json($"pack/fixtures/{id[..3]}/{id}.json")["expectedSha256"]).Append('\n');
        Assert.Equal(Canonical.Sha256(Encoding.UTF8.GetBytes(lines.ToString())), manifest["suiteSha256"]);

        var inputs = Items(manifest, "inputs").ToList();
        foreach (var input in inputs)
        {
            byte[] bytes = Input((string)input["name"]!);
            Assert.Equal($"pack/inputs/{input["name"]}.b64", input["file"]);
            Assert.Equal((long)bytes.Length, input["length"]);
            Assert.Equal(Canonical.Sha256(bytes), input["sha256"]);
        }
        // Nothing but the manifest, the listed fixtures and the listed inputs.
        Assert.Equal(1 + ids.Count + inputs.Count, files.Value.Count);
    }

    [Fact]
    public void EveryFixtureNamesAnExistingArchiveWithItsDigest()
    {
        var kinds = new HashSet<string> { "pack-open", "pack-read", "pack-validate", "pack-script-resources" };
        foreach (var fixture in Fixtures())
        {
            Assert.Contains((string)fixture["kind"]!, kinds);
            Assert.Matches("^P0[1-7]$", (string)fixture["group"]!);
            Assert.NotEmpty((IEnumerable<object?>)fixture["rules"]!);
            var input = (Map)fixture["input"]!;
            Assert.Equal(Canonical.Sha256(Input((string)input["archive"]!)), input["archiveSha256"]);
        }
    }

    [Fact]
    public void TheGeneratorIsDeterministic()
    {
        var again = PackSuite.Files();
        Assert.Equal(files.Value.Count, again.Count);
        foreach (var (path, text) in files.Value) Assert.True(again[path] == text, path);
    }

    [Fact]
    public void EveryGroupHasFixtures()
    {
        var groups = Fixtures().GroupBy(f => (string)f["group"]!).ToDictionary(g => g.Key, g => g.Count());
        for (int g = 1; g <= 7; g++) Assert.True(groups.GetValueOrDefault("P0" + g) >= 10, "P0" + g);
    }

    /// <summary>Every code of CharacterPack.md §15 reachable through pack-open, pack-read or pack-validate appears in some expectation.
    /// <c>script-unsupported</c> is reported by the bridge when a script is run (S16), not by a pack kind. <c>script-version</c> needs a
    /// script that parses with a <c>Version</c> above <c>requires.characterScript</c>, which a CharacterScript 1.0 parser cannot produce
    /// (CS §3.1: it refuses every version but 1.0; decision I.9 makes that refusal <c>script-invalid</c>).</summary>
    [Fact]
    public void EveryPackDiagnosticCodeIsExercised()
    {
        string[] codes =
        [
            "archive-structure", "unsupported-archive-feature", "entry-limit", "size-limit", "invalid-path", "invalid-entry", "symlink",
            "duplicate-entry", "overlapping-entries", "decompression", "integrity", "missing-manifest", "manifest-syntax", "unsupported-version",
            "manifest-invalid", "unknown-member", "duplicate-id", "duplicate-path", "missing-entry", "size-mismatch", "undeclared-entry",
            "unknown-id", "invalid-reference", "unsupported-media-type", "content-type-mismatch", "empty-package", "character-invalid",
            "character-mismatch", "script-invalid", "script-reference", "script-entries", "script-requirements",
            "script-variant-mismatch", "script-unchecked", "path-collision", "reserved-path", "audio-duration-mismatch",
        ];
        var seen = new HashSet<string>();
        foreach (var fixture in Fixtures()) Collect(fixture["expected"], seen);
        var missing = codes.Where(c => !seen.Contains(c)).ToList();
        Assert.True(missing.Count == 0, string.Join(", ", missing));
        foreach (string result in new[] { "valid", "invalid", "valid-unchecked" }) Assert.Contains(result, seen);
    }

    static void Collect(object? value, HashSet<string> seen)
    {
        switch (value)
        {
            case string s: seen.Add(s); break;
            case Map m: foreach (var v in m.Values) Collect(v, seen); break;
            case IEnumerable<object?> l: foreach (var v in l) Collect(v, seen); break;
        }
    }

    /// <summary>Hand expectations against an independent reader: every archive that a fixture expects to open reads with
    /// System.IO.Compression, its manifest items' entries are present with the declared size and SHA-256 (CharacterPack.md §5.3) match,
    /// the expected package digest is the CF hash of the parsed manifest (§11.2), and the expected characters, scripts and resources are
    /// the manifest's (§12).</summary>
    [Fact]
    public void ExpectedOpeningsAgreeWithAnIndependentZipReader()
    {
        int checkedArchives = 0;
        foreach (var fixture in Fixtures().Where(f => (string)f["kind"]! == "pack-open"))
        {
            var input = (Map)fixture["input"]!; var expected = (Map)fixture["expected"]!;
            // pack-damaged opens (entries are not read by open, CP §10.2) but its entries are damaged on purpose (P04).
            if (expected.ContainsKey("error") || input.ContainsKey("mutations") || (string)input["archive"]! == "pack-damaged") continue;
            using var zip = new ZipArchive(new MemoryStream(Input((string)input["archive"]!)), ZipArchiveMode.Read);
            byte[] Bytes(string name) { using var s = zip.GetEntry(name)!.Open(); var m = new MemoryStream(); s.CopyTo(m); return m.ToArray(); }
            var manifest = (Map)Canonical.Parse(Bytes("characterpack.json"))!;
            Assert.Equal(Canonical.Hash(manifest), expected["digest"]);
            var declared = new HashSet<string> { "characterpack.json" };
            foreach (string kind in new[] { "characters", "scripts", "resources" })
            {
                var listed = manifest.TryGetValue(kind, out var v) ? ((IEnumerable<object?>)v!).Cast<Map>().ToList() : [];
                foreach (var item in listed)
                {
                    string path = (string)item["path"]!; byte[] data = Bytes(path);
                    declared.Add(path);
                    Assert.Equal((long)data.Length, item["size"]);
                    Assert.Equal(Canonical.Sha256(data), item["sha256"]);
                }
                Assert.Equal(listed.Select(m => (string)m["id"]!).ToList(), Items(expected, kind).Select(m => (string)m["id"]!).ToList());
            }
            var undeclared = zip.Entries.Select(e => e.FullName).Where(n => !n.EndsWith('/') && !declared.Contains(n)).Order(StringComparer.Ordinal).ToList();
            var warned = Items(expected, "warnings").Where(w => (string)w["code"]! == "undeclared-entry").Select(w => (string)w["path"]!).Order(StringComparer.Ordinal).ToList();
            Assert.Equal(undeclared, warned);
            checkedArchives++;
        }
        Assert.True(checkedArchives >= 8, "checked " + checkedArchives);
    }
}
