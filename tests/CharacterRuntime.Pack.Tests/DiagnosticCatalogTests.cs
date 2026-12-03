using System.Text.Json.Nodes;
using CharacterRuntime.Pack.Tests.Kit;
using Xunit;

namespace CharacterRuntime.Pack.Tests;

/// <summary>Every code of CharacterPack.md §15: one scenario that produces it through the public API, with its fixed severity. The
/// detailed tests of each code are in the other classes; this catalogue proves that none is missing.</summary>
public sealed class DiagnosticCatalogTests
{
    static IReadOnlyList<PackDiagnostic> Open(TestPack p, PackOptions? options = null) => p.Open(options).Diagnostics;
    static IReadOnlyList<PackDiagnostic> Open(byte[] bytes, PackOptions? options = null) => CharacterPack.Open(bytes, options).Diagnostics;
    static IReadOnlyList<PackDiagnostic> Validate(TestPack p, PackValidationLevel level, IPackScriptChecker? checker = null)
    {
        using var pack = p.OpenValid();
        return pack.Validate(level, checker).Diagnostics;
    }
    static TestPack Minimal(Action<TestPack> change) { var p = TestPack.Minimal(); change(p); return p; }
    static TestPack Scripted(string text, string[]? entries = null, Action<JsonObject>? configure = null)
        => Minimal(p => p.Script("s", text, entries: entries, configure: configure));
    static TestZipLayout Layout(Action<TestZip> change) { var z = TestPack.Minimal().ToZip(); change(z); return z.Build(); }

    static readonly Dictionary<string, Func<IReadOnlyList<PackDiagnostic>>> Scenarios = new()
    {
        ["archive-structure"] = () => Open(Layout(z => z.Trailing = [0]).Bytes),
        ["unsupported-archive-feature"] = () => Open(Layout(z => z.Items[1].ExtraFlags = 1).Bytes),
        ["entry-limit"] = () => Open(TestPack.Minimal(), new PackOptions { Limits = new PackLimits { MaxEntries = 1 } }),
        ["size-limit"] = () => Open(TestPack.Minimal(), new PackOptions { Limits = new PackLimits { MaxEntryBytes = 10 } }),
        ["invalid-path"] = () => Open(Layout(z => z.Items[1].Name = "X.acs").Bytes),
        ["invalid-entry"] = () => Open(Layout(z => { z.Items[1].VersionMadeBy = 0x0314; z.Items[1].ExternalAttributes = 0x10000000; }).Bytes),
        ["symlink"] = () => Open(Layout(z => { z.Items[1].VersionMadeBy = 0x0314; z.Items[1].ExternalAttributes = 0xA1FF0000; }).Bytes),
        ["duplicate-entry"] = () => Open(Layout(z => z.Add("characters/robot.acs", [1])).Bytes),
        ["overlapping-entries"] = () =>
        {
            var l = Layout(z => z.Items[1].Deflate = false);
            uint over = l.ReadU32(l.Central[1] + TestZipLayout.CentralCompressed) + 1;
            foreach (int at in new[] { l.Local[1] + TestZipLayout.LocalCompressed, l.Local[1] + TestZipLayout.LocalUncompressed,
                l.Central[1] + TestZipLayout.CentralCompressed, l.Central[1] + TestZipLayout.CentralUncompressed })
                l.U32(at, over);
            return Open(l.Bytes);
        },
        ["decompression"] = () =>
        {
            var l = Layout(_ => { });
            l.U32(l.Central[0] + TestZipLayout.CentralCrc, 1);
            l.U32(l.Local[0] + 14, 1);
            return Open(l.Bytes);
        },
        ["integrity"] = () => Validate(Minimal(p => p.Manifest["characters"]![0]!["sha256"] = TestPack.Sha([1])), PackValidationLevel.Content),
        ["missing-manifest"] = () => Open(Layout(z => z.Items.RemoveAt(0)).Bytes),
        ["manifest-syntax"] = () => Open(new TestPack(TestPack.BaseManifest()) { ManifestBytes = "{,}"u8.ToArray() }),
        ["unsupported-version"] = () => Open(Minimal(p => p.Manifest["characterpack"] = "2.0")),
        ["manifest-invalid"] = () => Open(Minimal(p => p.Manifest["id"] = "X")),
        ["unknown-member"] = () => Open(Minimal(p => { p.Manifest["characterpack"] = "1.1"; p.Manifest["x"] = 1; })),
        ["duplicate-id"] = () => Open(Minimal(p => p.Character("robot", TestPack.Acs, "characters/b.acs"))),
        ["duplicate-path"] = () => Open(Minimal(p => p.Array("characters").Add(TestPack.Entry("b", "characters/robot.acs", TestPack.Acs)))),
        ["missing-entry"] = () => Open(Minimal(p => p.Array("characters").Add(TestPack.Entry("b", "characters/b.acs", TestPack.Acs)))),
        ["size-mismatch"] = () => Open(Minimal(p => p.Manifest["characters"]![0]!["size"] = 1)),
        ["undeclared-entry"] = () => Open(Minimal(p => p.File("x.txt", [1]))),
        ["unknown-id"] = () => Open(Minimal(p => p.Manifest["defaultCharacter"] = "nobody")),
        ["invalid-reference"] = () => Open(Minimal(p => { p.Resource("w", "audio/wav", TestPack.Wav); p.Manifest["preview"] = "w"; })),
        ["unsupported-media-type"] = () => Open(Minimal(p => p.Resource("r", "image/gif", [1]))),
        ["content-type-mismatch"] = () => Validate(Minimal(p => p.Resource("r", "image/png", [1])), PackValidationLevel.Content),
        ["empty-package"] = () => Open(new TestPack(TestPack.BaseManifest())),
        ["character-invalid"] = () => Validate(Minimal(p => p.Character("b", [1, 2, 3])), PackValidationLevel.Content),
        ["character-mismatch"] = () => Validate(Minimal(p => p.Manifest["characters"]![0]!["guid"] = "00000000-0000-0000-0000-000000000000"), PackValidationLevel.Content),
        ["script-invalid"] = () => Validate(Scripted("Public Sub Main()\nError bad-token"), PackValidationLevel.Content, FakeChecker.V10),
        ["script-reference"] = () => Validate(Scripted("Public Sub Main()\nLoadCharacter(\"ghost\")"), PackValidationLevel.Deep, FakeChecker.V10),
        ["script-entries"] = () => Validate(Scripted("Public Sub Other()"), PackValidationLevel.Content, FakeChecker.V10),
        ["script-version"] = () => Validate(Scripted("Version 1.1\nPublic Sub Main()"), PackValidationLevel.Content, new FakeChecker(new PackVersion(1, 1))),
        ["script-requirements"] = () => Validate(Scripted("Public Sub Main()\nHostCharacter(\"Merlin\")"), PackValidationLevel.Deep, FakeChecker.V10),
        ["script-variant-mismatch"] = () =>
        {
            var p = new TestPack(TestPack.BaseManifest("en,cs"));
            p.Character("robot", TestPack.Acs);
            p.Script("s", "Public Sub Main(A)", "en");
            p.Script("s", "Public Sub Main()", "cs");
            return Validate(p, PackValidationLevel.Deep, FakeChecker.V10);
        },
        ["script-unsupported"] = () =>
        {
            using var pack = Minimal(p => p.Manifest["requires"] = new JsonObject { ["characterScript"] = "1.5" }).OpenValid();
            return [pack.CheckScriptSupport(new PackVersion(1, 0))!];
        },
        ["script-unchecked"] = () => Validate(Scripted("Public Sub Main()"), PackValidationLevel.Content),
        ["path-collision"] = () => Open(Layout(z => z.Add("characters", [1])).Bytes),
        ["reserved-path"] = () => Open(Minimal(p => p.File("signatures/a", [1]))),
        ["audio-duration-mismatch"] = () => Validate(Minimal(p => p.Resource("a", "audio/mpeg", TestPack.Mp3(10), durationMs: 5000)), PackValidationLevel.Deep),
    };

    public static TheoryData<string> AllCodes => new(PackCodes.All);

    [Theory]
    [MemberData(nameof(AllCodes))]
    public void EveryCodeIsProducedWithItsFixedSeverity(string code)
    {
        Assert.True(Scenarios.ContainsKey(code), $"no scenario for {code}");
        var diagnostics = Scenarios[code]();
        var found = diagnostics.FirstOrDefault(d => d.Code == code);
        Assert.True(found != null, $"{code} not produced; got {string.Join(" | ", diagnostics)}");
        Assert.Equal(PackCodes.SeverityOf(code), found.Severity);
        Assert.False(string.IsNullOrWhiteSpace(found.Message));
    }

    [Fact]
    public void TheCatalogueIsComplete()
    {
        Assert.Equal(39, PackCodes.All.Count);
        Assert.Equal(PackCodes.All.Count, PackCodes.All.Distinct().Count());
        Assert.Equal(PackCodes.All.Order(), Scenarios.Keys.Order());
    }

    [Fact]
    public void SeveritiesAreFixedByCode()
    {
        string[] warnings = ["unknown-member", "script-variant-mismatch", "script-unchecked", "audio-duration-mismatch"];
        foreach (string code in PackCodes.All)
            Assert.Equal(warnings.Contains(code) ? PackSeverity.Warning : PackSeverity.Error, PackCodes.SeverityOf(code));
        // Passed-through CharacterScript warnings keep their code and are warnings.
        Assert.Equal(PackSeverity.Warning, PackCodes.SeverityOf("unused-variable"));
        Assert.Equal(PackSeverity.Error, PackDiagnostic.Create("integrity", "x", "m").Severity);
        Assert.Contains("integrity (error) at 'x'", PackDiagnostic.Create("integrity", "x", "m").ToString());
    }

    [Fact]
    public void PathsAreEntryPathsOrJsonPointers()
    {
        foreach (var (code, scenario) in Scenarios)
            foreach (var d in scenario())
                Assert.True(d.Path == "" || d.Path.StartsWith('/') || PackPaths.IsValid(d.Path.TrimEnd('/')) || d.Code is "invalid-path" or "path-collision"
                    || d.Path == PackPaths.Manifest, $"{code}: path '{d.Path}'");
    }
}
