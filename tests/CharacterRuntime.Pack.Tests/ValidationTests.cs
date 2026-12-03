using System.Text.Json.Nodes;
using CharacterRuntime.Acs;
using CharacterRuntime.Pack.Tests.Kit;
using CharacterRuntime.Tests.Legacy;
using Xunit;

namespace CharacterRuntime.Pack.Tests;

/// <summary>The validation levels (CharacterPack.md §12.1) and the script checker port (§12.2), with a fake checker.</summary>
public sealed class ValidationTests
{
    static string[] Codes(PackValidationReport report) => report.Diagnostics.Select(d => $"{d.Code} {d.Path}").ToArray();

    /// <summary>A package with one character and one language-neutral script.</summary>
    static TestPack WithScript(string text, string[]? entries = null, Action<JsonObject>? configure = null, string languages = "en")
    {
        var p = new TestPack(TestPack.BaseManifest(languages));
        p.Character("robot", TestPack.Acs, configure: e => e["guid"] = TestPack.AcsGuid);
        p.Resource("hello", "audio/wav", TestPack.Wav);
        p.Script("main", text, entries: entries, configure: configure);
        return p;
    }

    // ------------------------------------------------------------------ levels

    [Fact]
    public void TheValidPackageIsValidAtEveryLevelWithAChecker()
    {
        using var pack = TestPack.Valid().OpenValid();
        foreach (var level in Enum.GetValues<PackValidationLevel>())
        {
            var report = pack.Validate(level, FakeChecker.V10);
            Assert.Equal(PackValidationResult.Valid, report.Result);
            Assert.Empty(report.Diagnostics);
            Assert.Equal(0, report.TotalDiagnostics);
            Assert.False(report.IsTruncated);
        }
    }

    [Fact]
    public void StructureValidationReadsNothing()
    {
        var checker = FakeChecker.V10;
        using var pack = TestPack.Valid().OpenValid();
        Assert.Equal(PackValidationResult.Valid, pack.Validate(PackValidationLevel.Structure, checker).Result);
        Assert.Equal(1, pack.InflatedEntries);
        Assert.Empty(checker.Requests);
        // Structure reports the warnings of opening.
        var p = TestPack.Minimal();
        p.Manifest["characterpack"] = "1.1";
        p.Manifest["later"] = 1;
        using var newer = p.OpenValid();
        Assert.Equal(["unknown-member /later"], Codes(newer.Validate(PackValidationLevel.Structure)));
        Assert.Equal(PackValidationResult.Valid, newer.Validate(PackValidationLevel.Structure).Result);
    }

    [Fact]
    public void WithoutACheckerScriptsAreUnchecked()
    {
        using var pack = TestPack.Valid().OpenValid();
        var report = pack.Validate(PackValidationLevel.Content);
        Assert.Equal(PackValidationResult.ValidUnchecked, report.Result);
        Assert.Equal(["script-unchecked scripts/en/intro.charscript", "script-unchecked scripts/cs/intro.charscript"], Codes(report));
        Assert.All(report.Diagnostics, d => Assert.Equal(PackSeverity.Warning, d.Severity));
        Assert.Equal(PackValidationResult.ValidUnchecked, pack.Validate(PackValidationLevel.Deep).Result);
        // Packages without scripts need no checker.
        using var minimal = TestPack.Minimal().OpenValid();
        Assert.Equal(PackValidationResult.Valid, minimal.Validate(PackValidationLevel.Deep).Result);
    }

    [Fact]
    public void ACheckerOlderThanRequiresLeavesScriptsUnchecked()
    {
        var p = TestPack.Valid();
        p.Manifest["requires"] = new JsonObject { ["characterScript"] = "1.2" };
        using var pack = p.OpenValid();
        var old = new FakeChecker(new PackVersion(1, 1));
        var report = pack.Validate(PackValidationLevel.Content, old);
        Assert.Equal(PackValidationResult.ValidUnchecked, report.Result);
        Assert.Empty(old.Requests);
        Assert.Contains("1.1", report.Diagnostics[0].Message);
        Assert.Contains("1.2", report.Diagnostics[0].Message);
        Assert.Equal(PackValidationResult.Valid, pack.Validate(PackValidationLevel.Content, new FakeChecker(new PackVersion(1, 2))).Result);
        Assert.Equal(PackValidationResult.Valid, pack.Validate(PackValidationLevel.Content, new FakeChecker(new PackVersion(2, 0))).Result);
    }

    [Fact]
    public void ContentRequestsCarryTheVerifiedScriptAndNoEnvironment()
    {
        var checker = FakeChecker.V10;
        using var pack = TestPack.Valid().OpenValid();
        pack.Validate(PackValidationLevel.Content, checker);
        Assert.Equal(2, checker.Requests.Count);
        var en = checker.Requests[0];
        Assert.Equal(PackValidationLevel.Content, en.Level);
        Assert.Null(en.Environment);
        Assert.Equal("en", en.Script.Language);
        Assert.Equal(TestPack.MainScript, en.Text);
        Assert.Equal(TestPack.MainScript, System.Text.Encoding.UTF8.GetString(en.Bytes.Span));
    }

    [Fact]
    public void DeepRequestsCarryThePackageEnvironment()
    {
        var p = TestPack.Valid();
        p.Script("tool", "Public Sub Main()\nEnd Sub");   // a language-neutral script
        var checker = FakeChecker.V10;
        using var pack = p.OpenValid();
        string[] interfaces = ["{\"interface\": \"IApp\", \"members\": []}"];
        Assert.Equal(PackValidationResult.Valid, pack.Validate(PackValidationLevel.Deep, checker, interfaces).Result);
        var cs = checker.Requests.Single(r => r.Script.Language == "cs");
        Assert.Equal(PackValidationLevel.Deep, cs.Level);
        var env = cs.Environment!;
        Assert.Same(interfaces, env.InterfaceDescriptions);
        var robot = Assert.Single(env.Characters);
        Assert.Equal("robot", robot.Id);
        Assert.Contains("Greet", robot.Animations);
        Assert.Contains("SPEAKING", robot.States);
        // A variant with a language sees one variant per resource id, as §9 selects it for that language.
        Assert.Equal(7, env.Resources.Count);
        Assert.Equal("cs", env.Resources.Single(r => r.Id == "hello").Language);
        Assert.Equal(TestPack.Mp3Ms(20), env.Resources.Single(r => r.Id == "speech").DurationMs);
        Assert.Equal("audio/wav", env.Resources.Single(r => r.Id == "hello").Type);
        // A language-neutral script sees every variant.
        var neutral = checker.Requests.Single(r => r.Script.Id == "tool").Environment!;
        Assert.Equal(8, neutral.Resources.Count);
        Assert.Equal(["cs", "en"], neutral.Resources.Where(r => r.Id == "hello").Select(r => r.Language!).Order());
        // Without descriptions the list is empty.
        var second = FakeChecker.V10;
        pack.Validate(PackValidationLevel.Deep, second);
        Assert.Empty(second.Requests[0].Environment!.InterfaceDescriptions);
    }

    [Fact]
    public void TheEnvironmentListsOnlyCharactersThatDecoded()
    {
        var p = WithScript("Public Sub Main()\n LoadCharacter(\"broken\")\nEnd Sub");
        p.Character("broken", [0xC3, 0xAB, 0xCD, 0xAB, 0]);
        var checker = FakeChecker.V10;
        using var pack = p.OpenValid();
        var report = pack.Validate(PackValidationLevel.Deep, checker);
        Assert.Equal(["character-invalid characters/broken.acs", "script-reference scripts/main.charscript"], Codes(report));
        Assert.Equal(["robot"], checker.Requests[0].Environment!.Characters.Select(c => c.Id));
    }

    // ------------------------------------------------------------------ characters

    [Fact]
    public void ContentAppliesTheDecodeLimitsAndDeepDecodesEverything()
    {
        var p = TestPack.Minimal();
        p.Character("small", TestPack.Acs, "characters/small.acs");
        p.Character("legacy", Acs15Fixtures.File(Acs15Fixtures.Plain131()));
        p.Character("damaged", Acs15Fixtures.File(Acs15Fixtures.Damaged131()));
        // DECISIONS §L.3: content opens every character under the host's decode limits, exactly as OpenCharacter does.
        foreach (var limits in new[] { new DecodeLimits { MaxDimension = 4 }, new DecodeLimits { MaxImages = 1 } })
        {
            using var pack = p.OpenValid(new PackOptions { CharacterLimits = limits });
            var expected = pack.Characters.Select(c => pack.OpenCharacter(c.Id).Error).OfType<PackDiagnostic>().Select(d => $"{d.Code} {d.Path} {d.Detail}").ToArray();
            Assert.NotEmpty(expected);
            var content = pack.Validate(PackValidationLevel.Content);
            Assert.Equal(PackValidationResult.Invalid, content.Result);
            Assert.Equal(expected, content.Diagnostics.Select(d => $"{d.Code} {d.Path} {d.Detail}"));
            Assert.Equal(expected, pack.Validate(PackValidationLevel.Deep).Diagnostics.Select(d => $"{d.Code} {d.Path} {d.Detail}").Take(expected.Length));
        }
        using (var images = p.OpenValid(new PackOptions { CharacterLimits = new DecodeLimits { MaxImages = 1 } }))
            Assert.Contains(images.Validate(PackValidationLevel.Content).Diagnostics, d => d.Path == "characters/robot.acs" && d.Detail == "image-limit");
        // With the default policy only the damaged ACS 1.5 animations fail, with the legacy reader's category as detail.
        using var plain = p.OpenValid();
        Assert.Equal(PackValidationResult.Valid, plain.Validate(PackValidationLevel.Content).Result);
        var report = plain.Validate(PackValidationLevel.Deep);
        Assert.Equal(["character-invalid characters/damaged.acs"], Codes(report));
        Assert.StartsWith("legacy-", report.Diagnostics[0].Detail);
        // Opening the damaged character for playback still works (its other animations play); only validation refuses it.
        Assert.True(plain.OpenCharacter("damaged").Succeeded);
    }

    [Fact]
    public void CharacterHeadersAreCheckedAtContentLevel()
    {
        var p = TestPack.Minimal();
        p.Character("text", "hello"u8.ToArray());
        p.Character("cut", TestPack.Acs[..200]);
        p.Character("other", TestPack.Acs, "characters/other.acs", e => e["guid"] = "a5b2c3d4-0000-4000-8000-00000000600b");
        p.Character("cfb", Acs15Fixtures.File(Acs15Fixtures.Plain131())[..1024]);
        using var pack = p.OpenValid();
        var report = pack.Validate(PackValidationLevel.Content);
        Assert.Equal(["character-invalid characters/text.acs", "character-invalid characters/cut.acs", "character-mismatch characters/other.acs",
            "character-invalid characters/cfb.acs"], Codes(report));
        Assert.Equal("signature", report.Diagnostics[0].Detail);
        Assert.NotNull(report.Diagnostics[1].Detail);
        Assert.NotNull(report.Diagnostics[3].Detail);
    }

    // ------------------------------------------------------------------ mapping of checker results

    [Fact]
    public void ScriptErrorsAreScriptInvalidWithTheirCode()
    {
        using var pack = WithScript("Public Sub Main()\nError syntax-error\nEnd Sub").OpenValid();
        var report = pack.Validate(PackValidationLevel.Content, FakeChecker.V10);
        var d = Assert.Single(report.Diagnostics);
        Assert.Equal(("script-invalid", "scripts/main.charscript", "syntax-error", 2, 1, PackSeverity.Error), (d.Code, d.Path, d.Detail, d.Line, d.Column, d.Severity));
        Assert.Equal(PackValidationResult.Invalid, report.Result);
    }

    [Fact]
    public void UnresolvedIdsAreScriptReferenceErrors()
    {
        using var pack = WithScript("Public Sub Main()\n  LoadCharacter(\"ghost\")\n  LoadResString(\"nothing\")\n  LoadResource(\"hello\")\nEnd Sub").OpenValid();
        Assert.Equal(PackValidationResult.Valid, pack.Validate(PackValidationLevel.Content, FakeChecker.V10).Result);
        var report = pack.Validate(PackValidationLevel.Deep, FakeChecker.V10);
        Assert.Equal(["script-reference scripts/main.charscript", "script-reference scripts/main.charscript"], Codes(report));
        Assert.Equal(["character-unresolved", "resource-unresolved"], report.Diagnostics.Select(d => d.Detail));
        Assert.Equal((2, 1), (report.Diagnostics[0].Line, report.Diagnostics[0].Column));
    }

    [Fact]
    public void ScriptWarningsPassThrough()
    {
        using var pack = WithScript("Public Sub Main()\nWarning unused-variable\nEnd Sub").OpenValid();
        var report = pack.Validate(PackValidationLevel.Content, FakeChecker.V10);
        Assert.Equal(PackValidationResult.Valid, report.Result);
        var d = Assert.Single(report.Diagnostics);
        Assert.Equal(("unused-variable", PackSeverity.Warning, "unused-variable", 2), (d.Code, d.Severity, d.Detail, d.Line));
    }

    [Theory]
    [InlineData("Warning unchecked-name")]
    [InlineData("Warning unchecked-member")]
    public void UncheckedPartsMakeTheResultValidUnchecked(string line)
    {
        using var pack = WithScript($"Public Sub Main()\n{line}\nEnd Sub").OpenValid();
        Assert.Equal(PackValidationResult.ValidUnchecked, pack.Validate(PackValidationLevel.Content, FakeChecker.V10).Result);
    }

    [Fact]
    public void HostMembersWithoutInterfacesAreUnchecked()
    {
        static void Declare(JsonObject e) => e["hostObjects"] = new JsonArray(new JsonObject { ["name"] = "App", ["interface"] = "IApp" });
        using var pack = WithScript("Public Sub Main()\n  Set a = HostObject(\"App\", IApp)\nEnd Sub", configure: Declare).OpenValid();
        Assert.Equal(PackValidationResult.ValidUnchecked, pack.Validate(PackValidationLevel.Deep, FakeChecker.V10).Result);
        Assert.Equal(PackValidationResult.Valid, pack.Validate(PackValidationLevel.Deep, FakeChecker.V10, ["{\"interface\": \"IApp\"}"]).Result);
        // An error outweighs unchecked parts.
        using var bad = WithScript("Public Sub Main()\n  Set a = HostObject(\"App\", IApp)\nError x\nEnd Sub", configure: Declare).OpenValid();
        Assert.Equal(PackValidationResult.Invalid, bad.Validate(PackValidationLevel.Deep, FakeChecker.V10).Result);
    }

    [Theory]
    [InlineData("1.0", "1.0", false)]
    [InlineData("1.0", "1.2", false)]
    [InlineData("1.2", "1.2", false)]
    [InlineData("1.3", "1.2", true)]
    [InlineData("2.0", "2.1", false)]
    [InlineData("0.9", "1.0", true)]
    [InlineData("2.0", "1.9", true)]
    [InlineData(null, "1.0", false)]
    public void TheScriptVersionMustNotExceedRequires(string? version, string requires, bool error)
    {
        string text = (version != null ? $"Version {version}\n" : "") + "Public Sub Main()\nEnd Sub";
        var p = WithScript(text);
        p.Manifest["requires"] = new JsonObject { ["characterScript"] = requires };
        using var pack = p.OpenValid();
        var report = pack.Validate(PackValidationLevel.Content, new FakeChecker(new PackVersion(9, 9)));
        string[] expected = error ? ["script-version scripts/main.charscript"] : [];
        Assert.Equal(expected, Codes(report));
    }

    [Fact]
    public void PublicSubsMustBeTheDeclaredEntries()
    {
        static string[] Check(string text, string[] entries)
        {
            using var pack = WithScript(text, entries).OpenValid();
            return Codes(pack.Validate(PackValidationLevel.Content, FakeChecker.V10));
        }
        Assert.Empty(Check("Public Sub main()\nEnd Sub\nPublic Sub Other(ByVal A As Long)\nEnd Sub", ["Main", "OTHER"]));
        Assert.Equal(["script-entries scripts/main.charscript"], Check("Public Sub Main()\nEnd Sub", ["Main", "Other"]));
        Assert.Equal(["script-entries scripts/main.charscript"], Check("Public Sub Main()\nEnd Sub\nPublic Sub Extra()\nEnd Sub", ["Main"]));
        Assert.Equal(["script-entries scripts/main.charscript"], Check("Sub Main()\nEnd Sub", ["Main"]));
        // Without facts (the script could not be parsed far enough) nothing is compared.
        Assert.Equal(["script-invalid scripts/main.charscript"], Check("NoFacts\nError syntax-error", ["Main"]));
    }

    [Fact]
    public void HostRequirementsAreComparedAtDeepLevel()
    {
        static string[] Check(string text, Action<JsonObject> declare, PackValidationLevel level = PackValidationLevel.Deep)
        {
            using var pack = WithScript(text, configure: declare).OpenValid();
            return Codes(pack.Validate(level, FakeChecker.V10, ["{\"interface\": \"IApp\"}", "{\"interface\": \"IOther\"}"]));
        }
        const string uses = "Public Sub Main()\n  HostCharacter(\"Merlin\")\n  HostObject(\"App\", IApp)\nEnd Sub";
        static void Both(JsonObject e)
        {
            e["hostCharacters"] = new JsonArray("Merlin");
            e["hostObjects"] = new JsonArray(new JsonObject { ["name"] = "App", ["interface"] = "iapp" });
        }
        Assert.Empty(Check(uses, Both));
        Assert.Empty(Check(uses, _ => { }, PackValidationLevel.Content));
        Assert.Equal(["script-requirements scripts/main.charscript", "script-requirements scripts/main.charscript"], Check(uses, _ => { }));
        Assert.Equal(["script-requirements scripts/main.charscript"], Check(uses, e => { Both(e); e["hostCharacters"] = new JsonArray("merlin"); }));
        Assert.Equal(["script-requirements scripts/main.charscript"],
            Check(uses, e => { Both(e); e["hostObjects"] = new JsonArray(new JsonObject { ["name"] = "App", ["interface"] = "IOther" }); }));
        // Declared but unused is a difference too.
        Assert.Equal(["script-requirements scripts/main.charscript"],
            Check("Public Sub Main()\n  HostObject(\"App\", IApp)\nEnd Sub", Both));
    }

    [Fact]
    public void VariantsMustHaveTheSameParameters()
    {
        static string[] Check(string en, string cs)
        {
            var p = new TestPack(TestPack.BaseManifest("en,cs"));
            p.Character("robot", TestPack.Acs);
            p.Script("s", en, "en", ["Main", "Other"]);
            p.Script("s", cs, "cs", ["Main", "Other"]);
            using var pack = p.OpenValid();
            Assert.DoesNotContain(Codes(pack.Validate(PackValidationLevel.Content, FakeChecker.V10)), c => c.StartsWith("script-variant", StringComparison.Ordinal));
            return Codes(pack.Validate(PackValidationLevel.Deep, FakeChecker.V10));
        }
        const string other = "\nPublic Sub Other()\nEnd Sub";
        Assert.Empty(Check("Public Sub Main(ByVal A As Long, Optional B As String)" + other, "Public Sub MAIN(ByVal a As LONG, Optional b As string)" + other));
        foreach (string cs in new[]
        {
            "Public Sub Main(ByVal A As Integer, Optional B As String)", "Public Sub Main(ByRef A As Long, Optional B As String)",
            "Public Sub Main(ByVal A As Long, B As String)", "Public Sub Main(ByVal A As Long)", "Public Sub Main(ByVal A() As Long, Optional B As String)",
            "Public Sub Main(ByVal X As Long, Optional B As String)",
        })
            Assert.Equal(["script-variant-mismatch scripts/cs/s.charscript"], Check("Public Sub Main(ByVal A As Long, Optional B As String)" + other, cs + other));
        var report = Check("Public Sub Main(ByVal A As Long)" + other, "Public Sub Main()" + other);
        Assert.Single(report);
    }

    [Fact]
    public void AVariantMismatchIsAWarning()
    {
        var p = new TestPack(TestPack.BaseManifest("en,cs"));
        p.Character("robot", TestPack.Acs);
        p.Script("s", "Public Sub Main(ByVal A As Long)", "en");
        p.Script("s", "Public Sub Main()", "cs");
        using var pack = p.OpenValid();
        var report = pack.Validate(PackValidationLevel.Deep, FakeChecker.V10);
        Assert.Equal(PackValidationResult.Valid, report.Result);
        Assert.Equal(PackSeverity.Warning, Assert.Single(report.Diagnostics).Severity);
    }

    [Fact]
    public void ScriptsThatFailToReadAreNotChecked()
    {
        var p = WithScript("Public Sub Main()\nEnd Sub");
        p.Manifest["scripts"]![0]!["sha256"] = TestPack.Sha([0]);
        var checker = FakeChecker.V10;
        using var pack = p.OpenValid();
        Assert.Equal(["integrity scripts/main.charscript"], Codes(pack.Validate(PackValidationLevel.Deep, checker)));
        Assert.Empty(checker.Requests);
    }

    // ------------------------------------------------------------------ report

    [Fact]
    public void ReportsListAtMost1000Diagnostics()
    {
        var p = TestPack.Minimal();
        for (int i = 0; i < 1200; i++) p.File($"stray/{i}.txt", [], deflate: false);
        var result = p.Open();
        Assert.False(result.Succeeded);
        Assert.Equal(1200, result.Diagnostics.Count);
        var report = result.Validate(PackValidationLevel.Content);
        Assert.Equal(PackValidationResult.Invalid, report.Result);
        Assert.Equal(1000, report.Diagnostics.Count);
        Assert.Equal(1200, report.TotalDiagnostics);
        Assert.True(report.IsTruncated);
        Assert.Equal("stray/0.txt", report.Diagnostics[0].Path);
    }

    [Fact]
    public void TheResultCountsDiagnosticsBeyondTheListedOnes()
    {
        // 1000 warnings first, then one error: the listed diagnostics are warnings only, the result is still invalid.
        var p = TestPack.Minimal();
        p.Manifest["characterpack"] = "1.1";
        for (int i = 0; i < 1000; i++) p.Manifest[$"m{i}"] = i;
        p.Manifest["characters"]![0]!["size"] = 1;
        var result = p.Open();
        var report = result.Validate(PackValidationLevel.Structure);
        Assert.Equal(PackValidationResult.Invalid, report.Result);
        Assert.All(report.Diagnostics, d => Assert.Equal("unknown-member", d.Code));
        Assert.Equal(1001, report.TotalDiagnostics);
    }
}
