using System.Text;
using System.Text.Json.Nodes;
using CharacterRuntime.Pack.Tests.Kit;
using Xunit;

namespace CharacterRuntime.Pack.Tests;

/// <summary>The manifest (CharacterPack.md §5, §6, §10.3, §14): syntax, members and values, duplicates, entries, undeclared and reserved
/// entries, variant rules, references, the order of the checks and the newer-minor rules.</summary>
public sealed class ManifestTests
{
    static TestPack Minimal(Action<TestPack> change) { var p = TestPack.Minimal(); change(p); return p; }
    static PackOpenResult Open(TestPack p, PackOptions? options = null) => CharacterPack.Open(p.Build(), options);
    static TestPack Raw(string json) => new(TestPack.BaseManifest()) { ManifestBytes = Encoding.UTF8.GetBytes(json) };

    /// <summary>Asserts that opening fails and that the diagnostics contain <paramref name="code"/> at <paramref name="pointer"/>.</summary>
    static void Fails(TestPack p, string code, string? pointer = null)
    {
        var result = Open(p);
        Assert.False(result.Succeeded, $"expected {code}");
        Assert.True(result.Diagnostics.Any(d => d.Code == code && (pointer == null || d.Path == pointer)),
            $"expected {code} at {pointer}; got: {string.Join(" | ", result.Diagnostics)}");
    }

    static void Member(TestPack p, string member, JsonNode? value) => p.Manifest[member] = value;
    static JsonObject Character(TestPack p) => (JsonObject)p.Manifest["characters"]![0]!;

    // ------------------------------------------------------------------ the model

    [Fact]
    public void TheMinimalManifestIsRead()
    {
        using var pack = TestPack.Minimal().OpenValid();
        var m = pack.Manifest;
        Assert.Equal(new PackVersion(1, 0), m.FormatVersion);
        Assert.False(m.IsNewerMinorVersion);
        Assert.Equal("org.example.test", m.Id);
        Assert.Equal("1.0.0", m.Version);
        Assert.Equal("Test", m.Name.Resolve());
        Assert.Equal(["en"], m.Languages);
        var c = Assert.Single(pack.Characters);
        Assert.Equal(("robot", "characters/robot.acs", TestPack.Acs.Length, TestPack.Sha(TestPack.Acs), TestPack.AcsGuid, "/characters/0"),
            (c.Id, c.Path, (int)c.Size, c.Sha256, c.Guid, c.Pointer));
        Assert.Empty(pack.Scripts);
        Assert.Empty(pack.Resources);
        Assert.Null(m.RequiredScriptVersion);
        Assert.Empty(pack.Warnings);
    }

    [Fact]
    public void TheCompleteManifestIsRead()
    {
        var p = TestPack.Valid();
        p.Manifest["authors"] = new JsonArray(new JsonObject { ["name"] = "Ann", ["url"] = "https://example.org", ["email"] = "ann@example.org" });
        p.Manifest["copyright"] = "© 2026";
        p.Manifest["license"] = "MIT OR (Apache-2.0 WITH LLVM-exception)";
        p.Manifest["icon"] = "photo";
        p.Manifest["name"] = new JsonObject { ["en"] = "Test", ["cs-CZ"] = "Zkouška" };
        ((JsonObject)p.Manifest["scripts"]![0]!)["title"] = "Intro";
        ((JsonObject)p.Manifest["scripts"]![0]!)["hostCharacters"] = new JsonArray("Merlin");
        ((JsonObject)p.Manifest["scripts"]![0]!)["hostObjects"] = new JsonArray(new JsonObject { ["name"] = "App", ["interface"] = "IApp" });
        ((JsonObject)p.Manifest["scripts"]![1]!)["hostCharacters"] = new JsonArray("Merlin");
        ((JsonObject)p.Manifest["scripts"]![1]!)["hostObjects"] = new JsonArray(new JsonObject { ["name"] = "App", ["interface"] = "iapp" });
        Character(p)["name"] = "Robot"; Character(p)["description"] = ""; Character(p)["languages"] = new JsonArray("en", "cs"); Character(p)["preview"] = "photo";
        using var pack = p.OpenValid();
        var m = pack.Manifest;
        Assert.Equal(["en", "cs"], m.Languages);
        Assert.Equal(new PackVersion(1, 0), m.RequiredScriptVersion);
        Assert.Equal(("robot", "intro", "preview", "photo", "license"), (m.DefaultCharacter, m.DefaultScript, m.Preview, m.Icon, m.LicenseText));
        Assert.Equal(new PackAuthor("Ann", "https://example.org", "ann@example.org"), Assert.Single(m.Authors));
        Assert.Equal("© 2026", m.Copyright);
        Assert.Equal("Zkouška", m.Name.Resolve(["cs-CZ"]));
        Assert.Equal("Test", m.Name.Resolve(["cs"]));
        Assert.Equal("Test", m.Name.Resolve(["de"]));
        Assert.Equal("Zkouška", m.Description!.Resolve(["cs-CZ"]));
        Assert.Equal(2, pack.Scripts.Count);
        Assert.Equal(["Main"], pack.Scripts[0].Entries);
        Assert.Equal("cs", pack.Scripts[1].Language);
        Assert.Equal(new PackHostObject("App", "IApp"), Assert.Single(pack.Scripts[0].HostObjects));
        Assert.Equal(8, pack.Resources.Count);
        Assert.Equal(TestPack.Mp3Ms(20), pack.Resources.Single(r => r.Id == "speech").DurationMs);
        Assert.Equal(["en", "cs"], pack.Characters[0].Languages);
    }

    [Fact]
    public void TheDigestIsTheCanonicalManifestHashWhateverTheLayout()
    {
        string canonical = """{"characterpack":"1.0","characters":[],"id":"a","name":"N","requires":{"characterScript":"1.0"},"scripts":[{"entries":["Main"],"id":"s","path":"s.charscript","sha256":"SHA","size":SIZE}],"version":"1.0.0"}""";
        byte[] script = "Public Sub Main()\nEnd Sub\n"u8.ToArray();
        canonical = canonical.Replace("SHA", TestPack.Sha(script)).Replace("SIZE", script.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        string expected = TestPack.Sha(Encoding.UTF8.GetBytes(canonical));
        // The same value with members in another order, whitespace and escapes.
        string layout = "{\n  \"version\" : \"1.0.0\",\r\n\t\"id\":\"\\u0061\", \"name\": \"N\", \"characterpack\": \"1.0\",\n \"requires\": {\"characterScript\":\"1.0\"},"
            + $" \"scripts\": [ {{ \"size\": {script.Length}, \"sha256\": \"{TestPack.Sha(script)}\", \"path\": \"s.charscript\", \"id\": \"s\", \"entries\": [\"Main\"] }} ], \"characters\": [ ]\n}}\n";
        foreach (string text in new[] { canonical, layout })
        {
            var p = new TestPack(TestPack.BaseManifest()) { ManifestBytes = Encoding.UTF8.GetBytes(text) };
            p.File("s.charscript", script);
            using var pack = p.OpenValid();
            Assert.Equal(expected, pack.Digest);
        }
    }

    [Fact]
    public void TheDigestChangesWithAnyValue()
    {
        using var a = TestPack.Minimal().OpenValid();
        using var b = Minimal(p => p.Manifest["version"] = "1.0.1").OpenValid();
        Assert.NotEqual(a.Digest, b.Digest);
        Assert.Matches("^[0-9a-f]{64}$", a.Digest);
    }

    // ------------------------------------------------------------------ manifest entry and syntax

    [Fact]
    public void APackageWithoutTheManifestAtItsRootIsRefused()
    {
        var p = TestPack.Minimal();
        p.Zip = z => z.Items.RemoveAt(0);
        Fails(p, "missing-manifest");
        p.Zip = z => z.Items[0].Name = "data/characterpack.json";
        Fails(p, "missing-manifest");
    }

    [Fact]
    public void AManifestOverTheSizeLimitIsASyntaxErrorBeforeInflation()
    {
        var p = TestPack.Minimal();
        int length = p.ManifestJson().Length;
        Assert.Equal("manifest-syntax", Open(p, new PackOptions { Limits = new PackLimits { MaxManifestBytes = length - 1 } }).Error?.Code);
        Assert.True(Open(p, new PackOptions { Limits = new PackLimits { MaxManifestBytes = length } }).Succeeded);
    }

    [Fact]
    public void ACorruptManifestIsADecompressionError()
    {
        var p = TestPack.Minimal();
        var layout = p.ToZip().Build();
        layout.Bytes[layout.Local[0] + 30 + "characterpack.json".Length + 3] ^= 0x40;
        Assert.Equal("decompression", CharacterPack.Open(layout.Bytes).Error?.Code);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("{")]
    [InlineData("{}{}")]
    [InlineData("{} x")]
    [InlineData("{\"a\":1,}")]
    [InlineData("[1,]")]
    [InlineData("{\"a\" 1}")]
    [InlineData("{'a':1}")]
    [InlineData("{\"a\":1 /* c */}")]
    [InlineData("// c\n{}")]
    [InlineData("{\"a\":NaN}")]
    [InlineData("{\"a\":Infinity}")]
    [InlineData("{\"a\":1.5}")]
    [InlineData("{\"a\":1e3}")]
    [InlineData("{\"a\":1E3}")]
    [InlineData("{\"a\":1.0}")]
    [InlineData("{\"a\":-0.0}")]
    [InlineData("{\"a\":01}")]
    [InlineData("{\"a\":-01}")]
    [InlineData("{\"a\":+1}")]
    [InlineData("{\"a\":-}")]
    [InlineData("{\"a\":9223372036854775808}")]
    [InlineData("{\"a\":-9223372036854775809}")]
    [InlineData("{\"a\":\"\\ud800\"}")]
    [InlineData("{\"a\":\"\\udc00\"}")]
    [InlineData("{\"a\":\"\\ud800\\u0041\"}")]
    [InlineData("{\"a\":\"\\ud800x\"}")]
    [InlineData("{\"a\":\"\\x41\"}")]
    [InlineData("{\"a\":\"\\u12\"}")]
    [InlineData("{\"a\":\"\\u12G4\"}")]
    [InlineData("{\"a\":\"tab\there\"}")]
    [InlineData("{\"a\":\"\n\"}")]
    [InlineData("{\"a\":tru}")]
    [InlineData("{\"a\":True}")]
    [InlineData("{\"a\":nul}")]
    [InlineData("{\"a\":1,\"a\":2}")]
    [InlineData("{\"a\":{\"b\":1,\"b\":1}}")]
    [InlineData("{\"characterpack\":\"1.0\",\"characterpack\":\"1.0\"}")]
    public void InvalidJsonIsAManifestSyntaxError(string json) => Assert.Equal("manifest-syntax", Open(Raw(json)).Error?.Code);

    [Fact]
    public void BytesThatAreNotStrictUtf8AreManifestSyntaxErrors()
    {
        foreach (byte[] bytes in new byte[][]
        {
            [0xEF, 0xBB, 0xBF, (byte)'{', (byte)'}'],
            [(byte)'{', (byte)'"', 0xC3, (byte)'"', (byte)':', (byte)'1', (byte)'}'],
            [(byte)'{', (byte)'"', 0xED, 0xA0, 0x80, (byte)'"', (byte)':', (byte)'1', (byte)'}'],
            [(byte)'{', (byte)'"', 0xC0, 0xAF, (byte)'"', (byte)':', (byte)'1', (byte)'}'],
            [(byte)'{', (byte)'"', 0xF8, 0x88, 0x80, 0x80, 0x80, (byte)'"', (byte)':', (byte)'1', (byte)'}'],
            [0xFE, 0xFF, 0, (byte)'{', 0, (byte)'}'],
        })
            Assert.Equal("manifest-syntax", Open(new TestPack(TestPack.BaseManifest()) { ManifestBytes = bytes }).Error?.Code);
    }

    [Fact]
    public void NestingIsLimited()
    {
        static string Nested(int depth) => "{\"characterpack\":\"1.0\",\"x\":" + string.Concat(Enumerable.Repeat("[", depth - 1)) + string.Concat(Enumerable.Repeat("]", depth - 1)) + "}";
        // The manifest object is depth 1: 16 levels are syntax, the 17th is not.
        Assert.Equal("manifest-invalid", Open(Raw(Nested(16))).Error?.Code);
        Assert.Equal("manifest-syntax", Open(Raw(Nested(17))).Error?.Code);
        Assert.Equal("manifest-syntax", Open(Raw(Nested(100_000))).Error?.Code);
        Assert.Equal("manifest-syntax", Open(Raw(Nested(4)), new PackOptions { Limits = new PackLimits { MaxJsonDepth = 3 } }).Error?.Code);
    }

    [Fact]
    public void ValidJsonFormsAreAccepted()
    {
        // Escapes, surrogate pairs, the integer range and any whitespace are syntax; the members they spell are what matters.
        var p = Raw("""
             { "characterpack" : "1.0", "id" : "org.example.test", "version" : "1.0.0", "name" : "\ud83d\ude00 \u00e9\"\\\/\b\f\n\r\t",
               "characters" : [ { "id" : "robot", "path" : "characters/robot.acs", "size" : SIZE, "sha256" : "SHA" } ] }
            """.Replace("SIZE", TestPack.Acs.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)).Replace("SHA", TestPack.Sha(TestPack.Acs)));
        p.File("characters/robot.acs", TestPack.Acs);
        using var pack = p.OpenValid();
        Assert.Equal("😀 é\"\\/\b\f\n\r\t", pack.Manifest.Name.Resolve());
        Assert.Equal("manifest-invalid", Open(Raw("{\"characterpack\":\"1.0\",\"a\":-9223372036854775808,\"b\":9223372036854775807}")).Error?.Code);
    }

    // ------------------------------------------------------------------ version (§14)

    [Theory]
    [InlineData("[]", "")]
    [InlineData("\"x\"", "")]
    [InlineData("{}", "/characterpack")]
    [InlineData("{\"characterpack\":1}", "/characterpack")]
    [InlineData("{\"characterpack\":\"1\"}", "/characterpack")]
    [InlineData("{\"characterpack\":\"1.0.0\"}", "/characterpack")]
    [InlineData("{\"characterpack\":\"1.0000\"}", "/characterpack")]
    [InlineData("{\"characterpack\":\"v1.0\"}", "/characterpack")]
    [InlineData("{\"characterpack\":\" 1.0\"}", "/characterpack")]
    public void TheFormatVersionMustBeAMajorMinorString(string json, string pointer)
    {
        var result = Open(Raw(json));
        Assert.Equal(("manifest-invalid", pointer), (result.Error?.Code, result.Error?.Path));
        Assert.Single(result.Diagnostics);
    }

    [Theory]
    [InlineData("2.0")]
    [InlineData("0.9")]
    [InlineData("10.0")]
    [InlineData("999.999")]
    public void OtherMajorVersionsAreUnsupported(string version)
    {
        var result = Open(Raw($"{{\"characterpack\":\"{version}\",\"unknown\":[1,2,3]}}"));
        Assert.Equal("unsupported-version", result.Error?.Code);
        // Nothing else of the manifest is read.
        Assert.Single(result.Diagnostics);
    }

    [Fact]
    public void VersionsHaveNoLeadingZeros()
    {
        // DECISIONS §L.2: other readers compare "1.00" and "1.0" as strings or as decimals; only one spelling is allowed.
        foreach (string v in new[] { "1.00", "01.0", "001.000", "01.00", "1.01" })
        {
            Fails(Minimal(p => p.Manifest["characterpack"] = v), "manifest-invalid", "/characterpack");
            Fails(Minimal(p => p.Manifest["requires"] = new JsonObject { ["characterScript"] = v }), "manifest-invalid", "/requires/characterScript");
        }
        using var pack = Minimal(p => p.Manifest["requires"] = new JsonObject { ["characterScript"] = "1.10" }).OpenValid();
        Assert.Equal(new PackVersion(1, 10), pack.Manifest.RequiredScriptVersion);
        Assert.True(PackVersion.TryParse("0.0", out var zero) && zero == new PackVersion(0, 0));
        Assert.True(PackVersion.TryParse("100.909", out var big) && big == new PackVersion(100, 909));
        Assert.False(PackVersion.TryParse("00.1", out _));
        Assert.False(PackVersion.TryParse("1.000", out _));
    }

    [Fact]
    public void ANewerMinorVersionIsReadWithWarnings()
    {
        var p = TestPack.Minimal();
        p.Manifest["characterpack"] = "1.7";
        p.Manifest["future"] = new JsonObject { ["x"] = 1 };
        Character(p)["future"] = true;
        p.Resource("clip", "video/mp4", [0, 0, 0, 0x18], path: "res/clip.mp4");
        p.Resource("hello", "text/plain", "hi"u8.ToArray());
        p.Manifest["preview"] = "clip";
        p.File("extra/data.bin", [1, 2, 3]);
        p.File("signatures/sig.json", "{}"u8.ToArray());
        var result = Open(p);
        Assert.True(result.Succeeded, result.Error?.ToString());
        using var pack = result.Pack!;
        Assert.True(pack.Manifest.IsNewerMinorVersion);
        Assert.Equal(
            ["unknown-member /future", "unknown-member /characters/0/future", "unsupported-media-type /resources/0/type", "undeclared-entry extra/data.bin", "undeclared-entry signatures/sig.json"],
            result.Warnings.Select(w => $"{w.Code} {w.Path}"));
        Assert.All(result.Warnings, w => Assert.Equal(PackSeverity.Warning, w.Severity));
        Assert.Equal(["hello"], pack.Resources.Select(r => r.Id));
        Assert.Equal("unsupported-media-type", pack.ReadResource("clip").Error?.Code);
        Assert.True(pack.ReadResource("hello").Succeeded);
        Assert.Equal(PackValidationResult.Valid, pack.Validate(PackValidationLevel.Content).Result);
    }

    [Fact]
    public void ANewerMinorVersionStillChecksEverythingItKnows()
    {
        Fails(Minimal(p => { p.Manifest["characterpack"] = "1.1"; p.Manifest["id"] = "Bad"; }), "manifest-invalid", "/id");
        Fails(Minimal(p => { p.Manifest["characterpack"] = "1.1"; p.File("x.bin", [1]); Character(p)["size"] = 1; }), "size-mismatch");
        // Corrupt undeclared entries and unavailable resources of a newer minor version fail content validation (inflation, CRC-32, SHA-256).
        var q = TestPack.Minimal();
        q.Manifest["characterpack"] = "1.1";
        q.Resource("clip", "video/mp4", [1, 2, 3], path: "res/clip.mp4");
        ((JsonObject)q.Manifest["resources"]![0]!)["sha256"] = TestPack.Sha([9]);
        using var pack = q.OpenValid();
        var report = pack.Validate(PackValidationLevel.Content);
        Assert.Equal("integrity", Assert.Single(report.Diagnostics, d => d.IsError).Code);
    }

    // ------------------------------------------------------------------ members and values

    [Theory]
    [InlineData("id")]
    [InlineData("version")]
    [InlineData("name")]
    [InlineData("characters")]
    public void RequiredMembersMustBePresent(string member)
        => Fails(Minimal(p => p.Manifest.Remove(member)), "manifest-invalid", "/" + member);

    [Fact]
    public void UnknownMembersAreErrorsInThisVersion()
    {
        Fails(Minimal(p => p.Manifest["Name"] = "x"), "manifest-invalid", "/Name");
        Fails(Minimal(p => p.Manifest["a/b~c"] = "x"), "manifest-invalid", "/a~1b~0c");
        Fails(Minimal(p => Character(p)["extra"] = 1), "manifest-invalid", "/characters/0/extra");
        Fails(Minimal(p => p.Manifest["requires"] = new JsonObject { ["characterScript"] = "1.0", ["other"] = "1.0" }), "manifest-invalid", "/requires/other");
        Fails(Minimal(p => p.Manifest["authors"] = new JsonArray(new JsonObject { ["name"] = "a", ["role"] = "b" })), "manifest-invalid", "/authors/0/role");
    }

    [Theory]
    [InlineData("org.example.test")]
    [InlineData("a")]
    [InlineData("a-1.b2.c-3-")]
    public void ValidPackageIds(string id) => Assert.True(Open(Minimal(p => p.Manifest["id"] = id)).Succeeded);

    [Theory]
    [InlineData("")]
    [InlineData("Org.example")]
    [InlineData("org..example")]
    [InlineData(".org")]
    [InlineData("org.")]
    [InlineData("1org")]
    [InlineData("org.-x")]
    [InlineData("org_example")]
    [InlineData("org example")]
    public void InvalidPackageIds(string id) => Fails(Minimal(p => p.Manifest["id"] = id), "manifest-invalid", "/id");

    [Fact]
    public void PackageIdsAreAtMost128Characters()
    {
        string id = string.Join('.', Enumerable.Repeat(new string('a', 63), 2)) + "." + "x";
        Assert.Equal(129, id.Length);
        Fails(Minimal(p => p.Manifest["id"] = id), "manifest-invalid", "/id");
        Assert.True(Open(Minimal(p => p.Manifest["id"] = id[..^2])).Succeeded);
        Fails(Minimal(p => p.Manifest["id"] = new string('a', 65)), "manifest-invalid", "/id");
    }

    [Theory]
    [InlineData("0.0.0")]
    [InlineData("1.2.3-alpha.1")]
    [InlineData("1.2.3-0.a-b.0x")]
    [InlineData("1.2.3+build.007")]
    [InlineData("1.2.3-rc.1+exp.sha.5114f85")]
    public void ValidVersions(string version) => Assert.True(Open(Minimal(p => p.Manifest["version"] = version)).Succeeded);

    [Theory]
    [InlineData("1.0")]
    [InlineData("1")]
    [InlineData("01.0.0")]
    [InlineData("1.00.0")]
    [InlineData("1.0.0-")]
    [InlineData("1.0.0-01")]
    [InlineData("1.0.0-a..b")]
    [InlineData("1.0.0+")]
    [InlineData("1.0.0+a_b")]
    [InlineData("v1.0.0")]
    [InlineData(" 1.0.0")]
    public void InvalidVersions(string version) => Fails(Minimal(p => p.Manifest["version"] = version), "manifest-invalid", "/version");

    [Fact]
    public void VersionsAreAtMost64Characters()
    {
        string version = "1.0.0-" + new string('a', 58);
        Assert.Equal(64, version.Length);
        Assert.True(Open(Minimal(p => p.Manifest["version"] = version)).Succeeded);
        Fails(Minimal(p => p.Manifest["version"] = version + "a"), "manifest-invalid", "/version");
    }

    [Fact]
    public void TextLengthsCountUnicodeScalarValues()
    {
        Assert.True(Open(Minimal(p => p.Manifest["name"] = string.Concat(Enumerable.Repeat("😀", 200)))).Succeeded);
        Fails(Minimal(p => p.Manifest["name"] = string.Concat(Enumerable.Repeat("😀", 201))), "manifest-invalid", "/name");
        Fails(Minimal(p => p.Manifest["name"] = ""), "manifest-invalid", "/name");
        Assert.True(Open(Minimal(p => p.Manifest["description"] = "")).Succeeded);
        Fails(Minimal(p => p.Manifest["description"] = new string('d', 4001)), "manifest-invalid", "/description");
        Fails(Minimal(p => p.Manifest["copyright"] = new string('c', 501)), "manifest-invalid", "/copyright");
        Fails(Minimal(p => Character(p)["name"] = new string('n', 201)), "manifest-invalid", "/characters/0/name");
    }

    [Fact]
    public void LocalizedTextObjects()
    {
        Assert.True(Open(Minimal(p => p.Manifest["name"] = new JsonObject { ["EN"] = "x", ["de-AT"] = "y" })).Succeeded);
        Fails(Minimal(p => p.Manifest["name"] = new JsonObject()), "manifest-invalid", "/name");
        Fails(Minimal(p => p.Manifest["name"] = new JsonObject { ["de"] = "x" }), "manifest-invalid", "/name");
        Fails(Minimal(p => p.Manifest["name"] = new JsonObject { ["en"] = "x", ["und"] = "y" }), "manifest-invalid", "/name/und");
        Fails(Minimal(p => p.Manifest["name"] = new JsonObject { ["en"] = "x", ["e n"] = "y" }), "manifest-invalid", "/name/e n");
        Fails(Minimal(p => p.Manifest["name"] = new JsonObject { ["en"] = "x", ["EN"] = "y" }), "manifest-invalid", "/name/EN");
        Fails(Minimal(p => p.Manifest["name"] = new JsonObject { ["en"] = 1 }), "manifest-invalid", "/name/en");
        Fails(Minimal(p => p.Manifest["name"] = new JsonObject { ["en"] = "" }), "manifest-invalid", "/name/en");
        Fails(Minimal(p => p.Manifest["name"] = 1), "manifest-invalid", "/name");
        Fails(Minimal(p => p.Manifest["name"] = new JsonArray("x")), "manifest-invalid", "/name");
        // Without languages there is no first language to require: only the string form is allowed.
        var q = TestPack.Minimal();
        q.Manifest.Remove("languages");
        q.Manifest["name"] = new JsonObject { ["en"] = "x" };
        Fails(q, "manifest-invalid", "/name");
    }

    [Fact]
    public void WithoutLanguagesThePackageIsUndetermined()
    {
        var p = TestPack.Minimal();
        p.Manifest.Remove("languages");
        using var pack = p.OpenValid();
        Assert.Equal(["und"], pack.Manifest.Languages);
    }

    [Fact]
    public void PackageLanguages()
    {
        Fails(Minimal(p => p.Manifest["languages"] = new JsonArray()), "manifest-invalid", "/languages");
        Fails(Minimal(p => p.Manifest["languages"] = new JsonArray("en", "zh-min-nan")), "manifest-invalid");
        Fails(Minimal(p => p.Manifest["languages"] = new JsonArray("art-lojban")), "manifest-invalid");
        Fails(Minimal(p => p.Manifest["languages"] = "en"), "manifest-invalid", "/languages");
        Fails(Minimal(p => p.Manifest["languages"] = new JsonArray("en", "und")), "manifest-invalid", "/languages/1");
        Fails(Minimal(p => p.Manifest["languages"] = new JsonArray("en", "UND")), "manifest-invalid", "/languages/1");
        Fails(Minimal(p => p.Manifest["languages"] = new JsonArray("en", "EN")), "manifest-invalid", "/languages/1");
        Fails(Minimal(p => p.Manifest["languages"] = new JsonArray("en_US")), "manifest-invalid", "/languages/0");
        Fails(Minimal(p => p.Manifest["languages"] = new JsonArray("x-klingon")), "manifest-invalid", "/languages/0");
        Fails(Minimal(p => p.Manifest["languages"] = new JsonArray(1)), "manifest-invalid", "/languages/0");
        Fails(Minimal(p => p.Manifest["languages"] = new JsonArray(Enumerable.Range(0, 65).Select(i => (JsonNode)$"en-x-a{i}").ToArray())), "manifest-invalid", "/languages");
        Assert.True(Open(Minimal(p => p.Manifest["languages"] = new JsonArray(Enumerable.Range(0, 64).Select(i => (JsonNode)$"en-x-a{i}").ToArray()))).Succeeded);
        Assert.True(Open(Minimal(p => p.Manifest["languages"] = new JsonArray("zh-Hant-TW", "sr-Latn", "es-419", "de-CH-1996"))).Succeeded);
    }

    [Fact]
    public void Authors()
    {
        Fails(Minimal(p => p.Manifest["authors"] = new JsonObject()), "manifest-invalid", "/authors");
        Fails(Minimal(p => p.Manifest["authors"] = new JsonArray("Ann")), "manifest-invalid", "/authors/0");
        Fails(Minimal(p => p.Manifest["authors"] = new JsonArray(new JsonObject { ["url"] = "https://a.b" })), "manifest-invalid", "/authors/0/name");
        Fails(Minimal(p => p.Manifest["authors"] = new JsonArray(new JsonObject { ["name"] = "a", ["url"] = "http://a.b" })), "manifest-invalid", "/authors/0/url");
        Fails(Minimal(p => p.Manifest["authors"] = new JsonArray(new JsonObject { ["name"] = "a", ["url"] = "https://" })), "manifest-invalid", "/authors/0/url");
        Fails(Minimal(p => p.Manifest["authors"] = new JsonArray(new JsonObject { ["name"] = "a", ["email"] = 5 })), "manifest-invalid", "/authors/0/email");
        Fails(Minimal(p => p.Manifest["authors"] = new JsonArray(Enumerable.Range(0, 33).Select(_ => (JsonNode)new JsonObject { ["name"] = "a" }).ToArray())), "manifest-invalid", "/authors");
        Assert.True(Open(Minimal(p => p.Manifest["authors"] = new JsonArray())).Succeeded);
    }

    [Theory]
    [InlineData("MIT", true)]
    [InlineData("MIT+", true)]
    [InlineData("GPL-2.0-only OR MIT", true)]
    [InlineData("(MIT AND BSD-3-Clause) or Apache-2.0", true)]
    [InlineData("GPL-2.0-or-later WITH Classpath-exception-2.0", true)]
    [InlineData("LicenseRef-Custom", true)]
    [InlineData("DocumentRef-spdx:LicenseRef-x", true)]
    [InlineData("", false)]
    [InlineData("MIT OR", false)]
    [InlineData("(MIT", false)]
    [InlineData("MIT)", false)]
    [InlineData("MIT Apache-2.0", false)]
    [InlineData("MIT And Apache-2.0", false)]
    [InlineData("MIT WITH", false)]
    [InlineData("M!T", false)]
    public void Licenses(string license, bool valid)
    {
        var result = Open(Minimal(p => p.Manifest["license"] = license));
        Assert.Equal(valid, result.Succeeded);
        if (!valid) Assert.Equal(("manifest-invalid", "/license"), (result.Error!.Code, result.Error.Path));
    }

    [Fact]
    public void ReferenceMembersMustBeIds()
    {
        foreach (string member in new[] { "preview", "icon", "licenseText", "defaultCharacter", "defaultScript" })
        {
            Fails(Minimal(p => p.Manifest[member] = "Robot"), "manifest-invalid", "/" + member);
            Fails(Minimal(p => p.Manifest[member] = 1), "manifest-invalid", "/" + member);
        }
    }

    [Fact]
    public void Requires()
    {
        Fails(Minimal(p => p.Manifest["requires"] = "1.0"), "manifest-invalid", "/requires");
        Fails(Minimal(p => p.Manifest["requires"] = new JsonObject()), "manifest-invalid", "/requires/characterScript");
        Fails(Minimal(p => p.Manifest["requires"] = new JsonObject { ["characterScript"] = "1" }), "manifest-invalid", "/requires/characterScript");
        using var pack = Minimal(p => p.Manifest["requires"] = new JsonObject { ["characterScript"] = "1.12" }).OpenValid();
        Assert.Equal(new PackVersion(1, 12), pack.Manifest.RequiredScriptVersion);
        // Scripts need requires.
        var q = TestPack.Minimal();
        q.Script("s", "Public Sub Main()\nEnd Sub");
        q.Manifest.Remove("requires");
        Fails(q, "manifest-invalid", "/requires");
    }

    [Fact]
    public void EntryCommonMembers()
    {
        foreach (string member in new[] { "id", "path", "size", "sha256" })
            Fails(Minimal(p => Character(p).Remove(member)), "manifest-invalid", "/characters/0/" + member);
        Fails(Minimal(p => Character(p)["id"] = "Robot"), "manifest-invalid", "/characters/0/id");
        Fails(Minimal(p => Character(p)["id"] = "r" + new string('a', 64)), "manifest-invalid", "/characters/0/id");
        Fails(Minimal(p => Character(p)["path"] = "characterpack.json"), "manifest-invalid", "/characters/0/path");
        Fails(Minimal(p => Character(p)["path"] = "Characters/robot.acs"), "manifest-invalid", "/characters/0/path");
        Fails(Minimal(p => Character(p)["size"] = -1), "manifest-invalid", "/characters/0/size");
        Fails(Minimal(p => Character(p)["size"] = PackLimits.DefaultEntryBytes + 1), "manifest-invalid", "/characters/0/size");
        Fails(Minimal(p => Character(p)["size"] = "1"), "manifest-invalid", "/characters/0/size");
        Fails(Minimal(p => Character(p)["sha256"] = TestPack.Sha(TestPack.Acs).ToUpperInvariant()), "manifest-invalid", "/characters/0/sha256");
        Fails(Minimal(p => Character(p)["sha256"] = TestPack.Sha(TestPack.Acs)[1..]), "manifest-invalid", "/characters/0/sha256");
        Fails(Minimal(p => p.Manifest["characters"] = new JsonArray("robot")), "manifest-invalid", "/characters/0");
        Fails(Minimal(p => p.Manifest["characters"] = new JsonObject()), "manifest-invalid", "/characters");
    }

    [Fact]
    public void CharacterMembers()
    {
        Fails(Minimal(p => Character(p)["guid"] = TestPack.AcsGuid.ToUpperInvariant()), "manifest-invalid", "/characters/0/guid");
        Fails(Minimal(p => Character(p)["guid"] = "{" + TestPack.AcsGuid + "}"), "manifest-invalid", "/characters/0/guid");
        Fails(Minimal(p => Character(p)["guid"] = TestPack.AcsGuid.Replace("-", "")), "manifest-invalid", "/characters/0/guid");
        Fails(Minimal(p => Character(p)["languages"] = new JsonArray("und")), "manifest-invalid", "/characters/0/languages/0");
        Fails(Minimal(p => Character(p)["languages"] = new JsonArray("en_GB")), "manifest-invalid", "/characters/0/languages/0");
        Fails(Minimal(p => Character(p)["preview"] = "Bad"), "manifest-invalid", "/characters/0/preview");
        // A character's languages need not be package languages (they describe the voice).
        Assert.True(Open(Minimal(p => Character(p)["languages"] = new JsonArray("ja"))).Succeeded);
    }

    [Fact]
    public void ScriptMembers()
    {
        static TestPack WithScript(Action<JsonObject> change)
        {
            var p = TestPack.Minimal();
            p.Script("s", "Public Sub Main()\nEnd Sub", configure: change);
            return p;
        }
        Assert.True(Open(WithScript(_ => { })).Succeeded);
        Fails(WithScript(e => e.Remove("entries")), "manifest-invalid", "/scripts/0/entries");
        Fails(WithScript(e => e["entries"] = new JsonArray()), "manifest-invalid", "/scripts/0/entries");
        Fails(WithScript(e => e["entries"] = new JsonArray("1Main")), "manifest-invalid", "/scripts/0/entries/0");
        Fails(WithScript(e => e["entries"] = new JsonArray("Main_" + new string('x', 251))), "manifest-invalid", "/scripts/0/entries/0");
        Fails(WithScript(e => e["entries"] = new JsonArray("Main", "MAIN")), "manifest-invalid", "/scripts/0/entries/1");
        Fails(WithScript(e => e["entries"] = new JsonArray(Enumerable.Range(0, 257).Select(i => (JsonNode)$"E{i}").ToArray())), "manifest-invalid", "/scripts/0/entries");
        Fails(WithScript(e => e["language"] = "english language"), "manifest-invalid", "/scripts/0/language");
        Fails(WithScript(e => e["title"] = ""), "manifest-invalid", "/scripts/0/title");
        Fails(WithScript(e => e["hostCharacters"] = new JsonArray("")), "manifest-invalid", "/scripts/0/hostCharacters/0");
        Fails(WithScript(e => e["hostCharacters"] = new JsonArray(new string('m', 65))), "manifest-invalid", "/scripts/0/hostCharacters/0");
        Fails(WithScript(e => e["hostCharacters"] = new JsonArray("Merlin", "Merlin")), "manifest-invalid", "/scripts/0/hostCharacters/1");
        Assert.True(Open(WithScript(e => e["hostCharacters"] = new JsonArray("Merlin", "merlin"))).Succeeded);
        Fails(WithScript(e => e["hostObjects"] = new JsonArray("App")), "manifest-invalid", "/scripts/0/hostObjects/0");
        Fails(WithScript(e => e["hostObjects"] = new JsonArray(new JsonObject { ["name"] = "App" })), "manifest-invalid", "/scripts/0/hostObjects/0/interface");
        Fails(WithScript(e => e["hostObjects"] = new JsonArray(new JsonObject { ["interface"] = "IApp" })), "manifest-invalid", "/scripts/0/hostObjects/0/name");
        Fails(WithScript(e => e["hostObjects"] = new JsonArray(new JsonObject { ["name"] = "App", ["interface"] = "I-App" })), "manifest-invalid", "/scripts/0/hostObjects/0/interface");
        Fails(WithScript(e => e["hostObjects"] = new JsonArray(new JsonObject { ["name"] = "App", ["interface"] = "IApp", ["x"] = 1 })), "manifest-invalid", "/scripts/0/hostObjects/0/x");
        Fails(WithScript(e => e["hostObjects"] = new JsonArray(new JsonObject { ["name"] = "App", ["interface"] = "IApp" }, new JsonObject { ["name"] = "App", ["interface"] = "IOther" })),
            "manifest-invalid", "/scripts/0/hostObjects/1/name");
    }

    [Fact]
    public void ResourceMembers()
    {
        static TestPack WithResource(string type, byte[] data, Action<JsonObject> change)
        {
            var p = TestPack.Minimal();
            p.Resource("r", type, data, configure: change);
            return p;
        }
        Fails(WithResource("image/png", TestPack.Png, e => e.Remove("type")), "manifest-invalid", "/resources/0/type");
        Fails(WithResource("image/png", TestPack.Png, e => e["type"] = 1), "manifest-invalid", "/resources/0/type");
        Fails(WithResource("image/gif", [0x47, 0x49, 0x46], _ => { }), "unsupported-media-type", "/resources/0/type");
        Fails(WithResource("IMAGE/PNG", TestPack.Png, _ => { }), "unsupported-media-type", "/resources/0/type");
        Fails(WithResource("image/png; q=1", TestPack.Png, _ => { }), "unsupported-media-type", "/resources/0/type");
        Fails(WithResource("audio/mpeg", TestPack.Mp3(3), _ => { }), "manifest-invalid", "/resources/0/durationMs");
        Fails(WithResource("audio/wav", TestPack.Wav, e => e["durationMs"] = 50), "manifest-invalid", "/resources/0/durationMs");
        Fails(WithResource("audio/mpeg", TestPack.Mp3(3), e => e["durationMs"] = 0), "manifest-invalid", "/resources/0/durationMs");
        Fails(WithResource("audio/mpeg", TestPack.Mp3(3), e => e["durationMs"] = 600_001), "manifest-invalid", "/resources/0/durationMs");
        Fails(WithResource("audio/mpeg", TestPack.Mp3(3), e => e["durationMs"] = "78"), "manifest-invalid", "/resources/0/durationMs");
        Assert.True(Open(WithResource("audio/mpeg", TestPack.Mp3(3), e => e["durationMs"] = 600_000)).Succeeded);
        Fails(WithResource("text/plain", "x"u8.ToArray(), e => e["description"] = new string('d', 4001)), "manifest-invalid", "/resources/0/description");
    }

    [Fact]
    public void EntryCountsAreLimited()
    {
        var p = TestPack.Minimal();
        p.Character("second", TestPack.Acs);
        p.Script("s", "Public Sub Main()\nEnd Sub");
        p.Script("t", "Public Sub Main()\nEnd Sub");
        p.Resource("a", "text/plain", "a"u8.ToArray());
        p.Resource("b", "text/plain", "b"u8.ToArray());
        var limits = new PackLimits { MaxCharacters = 1, MaxScripts = 1, MaxResources = 1 };
        var result = Open(p, new PackOptions { Limits = limits });
        Assert.Equal(["/characters", "/scripts", "/resources"], result.Diagnostics.Where(d => d.Code == "manifest-invalid").Select(d => d.Path));
        Assert.True(Open(p, new PackOptions { Limits = limits with { MaxCharacters = 2, MaxScripts = 2, MaxResources = 2 } }).Succeeded);
    }

    [Fact]
    public void APackageNeedsACharacterOrAScript()
    {
        var p = new TestPack(TestPack.BaseManifest());
        Fails(p, "empty-package", "/characters");
        p.Resource("r", "text/plain", "x"u8.ToArray());
        Fails(p, "empty-package");
        var q = new TestPack(TestPack.BaseManifest());
        q.Script("s", "Public Sub Main()\nEnd Sub");
        Assert.True(Open(q).Succeeded);
    }

    // ------------------------------------------------------------------ duplicates, entries, undeclared and reserved entries

    [Fact]
    public void DuplicateIds()
    {
        Fails(Minimal(p => p.Character("robot", TestPack.Acs, "characters/robot2.acs")), "duplicate-id", "/characters/1/id");
        var s = TestPack.Minimal();
        s.Manifest["languages"] = new JsonArray("en", "cs");
        s.Script("s", "Public Sub Main()\nEnd Sub", "en");
        s.Script("s", "Public Sub Main()\nEnd Sub", "EN", path: "scripts/en2.charscript");
        Fails(s, "duplicate-id", "/scripts/1/id");
        var r = TestPack.Minimal();
        r.Resource("x", "text/plain", "a"u8.ToArray());
        r.Resource("x", "text/plain", "b"u8.ToArray(), path: "res/x2.txt");
        Fails(r, "duplicate-id", "/resources/1/id");
        // Ids are unique per kind and per language: the same id in another kind or language is fine.
        var ok = TestPack.Minimal();
        ok.Manifest["languages"] = new JsonArray("en", "cs");
        ok.Resource("robot", "text/plain", "a"u8.ToArray());
        ok.Resource("x", "text/plain", "a"u8.ToArray(), "en");
        ok.Resource("x", "text/plain", "b"u8.ToArray(), "cs");
        ok.Resource("x", "text/plain", "c"u8.ToArray());
        ok.Script("robot", "Public Sub Main()\nEnd Sub");
        Assert.True(Open(ok).Succeeded, Open(ok).Error?.ToString());
    }

    [Fact]
    public void DuplicatePaths()
    {
        var p = TestPack.Minimal();
        p.Array("resources").Add(TestPack.Entry("same", "characters/robot.acs", TestPack.Acs).Also(e => e["type"] = "text/plain"));
        Fails(p, "duplicate-path", "/resources/0/path");
    }

    [Fact]
    public void DeclaredEntriesMustExistWithTheirSize()
    {
        var p = TestPack.Minimal();
        p.Array("resources").Add(TestPack.Entry("gone", "res/gone.txt", "x"u8.ToArray()).Also(e => e["type"] = "text/plain"));
        Fails(p, "missing-entry", "/resources/0/path");
        Fails(Minimal(q => Character(q)["size"] = TestPack.Acs.Length + 1), "size-mismatch", "/characters/0/size");
        Fails(Minimal(q => Character(q)["size"] = 0), "size-mismatch", "/characters/0/size");
        // A directory entry is not a file.
        var d = TestPack.Minimal();
        d.Array("resources").Add(TestPack.Entry("dir", "res", []).Also(e => e["type"] = "text/plain"));
        d.Zip = z => z.Add("res/", [], false);
        Fails(d, "missing-entry", "/resources/0/path");
    }

    [Fact]
    public void UndeclaredEntriesAreErrors()
    {
        Fails(Minimal(p => p.File("notes.txt", "x"u8.ToArray())), "undeclared-entry", "notes.txt");
        // Directory entries are not undeclared files.
        Assert.True(Open(Minimal(p => p.Zip = z => z.Add("res/", [], false))).Succeeded);
    }

    [Fact]
    public void EntriesNamedByInvalidItemsAreStillDeclared()
    {
        // P04-validate-manifest-failure: the character's id is invalid, its archive entry is not undeclared.
        var result = Open(Minimal(p => Character(p)["id"] = "Robot"));
        Assert.Equal(["manifest-invalid /characters/0/id"], result.Diagnostics.Select(d => $"{d.Code} {d.Path}"));
        Assert.Equal(PackValidationResult.Invalid, result.Validate(PackValidationLevel.Structure).Result);
        Assert.Single(result.Validate(PackValidationLevel.Structure).Diagnostics);
        // The same for other member errors and every kind of item; an item without a valid path declares nothing.
        Assert.DoesNotContain(Open(Minimal(p => Character(p)["sha256"] = "x")).Diagnostics, d => d.Code == "undeclared-entry");
        Assert.DoesNotContain(Open(Minimal(p => p.Script("s", "Public Sub Main()", configure: e => e["entries"] = new JsonArray()))).Diagnostics, d => d.Code == "undeclared-entry");
        Assert.DoesNotContain(Open(Minimal(p => p.Resource("r", "image/gif", [1]))).Diagnostics, d => d.Code == "undeclared-entry");
        Assert.Contains(Open(Minimal(p => Character(p)["path"] = "Characters/robot.acs")).Diagnostics, d => d.Code == "undeclared-entry" && d.Path == "characters/robot.acs");
    }

    [Fact]
    public void SignaturesAreReserved()
    {
        Fails(Minimal(p => p.File("signatures/a.sig", [1])), "reserved-path", "signatures/a.sig");
        Fails(Minimal(p => p.Zip = z => z.Add("signatures/", [], false)), "reserved-path", "signatures/");
        Fails(Minimal(p => p.Resource("sig", "text/plain", "x"u8.ToArray(), path: "signatures/x.txt")), "reserved-path", "/resources/0/path");
        // In this version an entry under signatures/ is reported as reserved, not also as undeclared.
        var result = Open(Minimal(p => p.File("signatures/a.sig", [1])));
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == "undeclared-entry");
        // "signatures" without the slash is an ordinary name.
        Assert.True(Open(Minimal(p => p.Resource("sig", "text/plain", "x"u8.ToArray(), path: "signaturesx/x.txt"))).Succeeded);
    }

    // ------------------------------------------------------------------ variant rules

    [Fact]
    public void VariantLanguagesMustBePackageLanguages()
    {
        Fails(Minimal(p => p.Resource("r", "text/plain", "x"u8.ToArray(), "de")), "manifest-invalid", "/resources/0/language");
        Fails(Minimal(p => p.Resource("r", "text/plain", "x"u8.ToArray(), "und")), "manifest-invalid", "/resources/0/language");
        Fails(Minimal(p => p.Script("s", "Public Sub Main()\nEnd Sub", "en-US")), "manifest-invalid", "/scripts/0/language");
        // Compared ignoring case.
        Assert.True(Open(Minimal(p => p.Resource("r", "text/plain", "x"u8.ToArray(), "EN"))).Succeeded);
        // Without package languages no variant may have a language.
        var q = TestPack.Minimal();
        q.Manifest.Remove("languages");
        q.Resource("r", "text/plain", "x"u8.ToArray(), "en");
        Fails(q, "manifest-invalid", "/resources/0/language");
    }

    [Fact]
    public void ScriptVariantsDeclareTheSameInterface()
    {
        static TestPack Variants(Action<JsonObject> second)
        {
            var p = TestPack.Minimal();
            p.Manifest["languages"] = new JsonArray("en", "cs");
            p.Script("s", "Public Sub Main()\nEnd Sub", "en", configure: e => { e["hostCharacters"] = new JsonArray("Merlin"); e["hostObjects"] = new JsonArray(new JsonObject { ["name"] = "App", ["interface"] = "IApp" }); });
            p.Script("s", "Public Sub Main()\nEnd Sub", "cs", configure: e => { e["hostCharacters"] = new JsonArray("Merlin"); e["hostObjects"] = new JsonArray(new JsonObject { ["name"] = "App", ["interface"] = "IApp" }); second(e); });
            return p;
        }
        Assert.True(Open(Variants(_ => { })).Succeeded);
        Assert.True(Open(Variants(e => e["entries"] = new JsonArray("MAIN"))).Succeeded);
        Assert.True(Open(Variants(e => e["hostObjects"] = new JsonArray(new JsonObject { ["name"] = "App", ["interface"] = "iapp" }))).Succeeded);
        Fails(Variants(e => e["entries"] = new JsonArray("Main", "Other")), "manifest-invalid", "/scripts/1/entries");
        Fails(Variants(e => e["hostCharacters"] = new JsonArray("merlin")), "manifest-invalid", "/scripts/1/hostCharacters");
        Fails(Variants(e => e["hostObjects"] = new JsonArray()), "manifest-invalid", "/scripts/1/hostObjects");
        Fails(Variants(e => e["hostObjects"] = new JsonArray(new JsonObject { ["name"] = "app", ["interface"] = "IApp" })), "manifest-invalid", "/scripts/1/hostObjects");
    }

    [Fact]
    public void ResourceVariantsHaveOneType()
    {
        var p = TestPack.Minimal();
        p.Manifest["languages"] = new JsonArray("en", "cs");
        p.Resource("r", "text/plain", "x"u8.ToArray(), "en");
        p.Resource("r", "text/markdown", "x"u8.ToArray(), "cs");
        Fails(p, "manifest-invalid", "/resources/1/type");
    }

    // ------------------------------------------------------------------ references

    [Fact]
    public void References()
    {
        static TestPack WithResources(Action<TestPack> change)
        {
            var p = TestPack.Minimal();
            p.Resource("png", "image/png", TestPack.Png);
            p.Resource("wav", "audio/wav", TestPack.Wav);
            p.Resource("md", "text/markdown", "# x"u8.ToArray());
            p.Script("intro", "Public Sub Main()\nEnd Sub");
            change(p);
            return p;
        }
        Assert.True(Open(WithResources(p => { p.Manifest["preview"] = "png"; p.Manifest["icon"] = "png"; p.Manifest["licenseText"] = "md"; p.Manifest["defaultCharacter"] = "robot"; p.Manifest["defaultScript"] = "intro"; })).Succeeded);
        Fails(WithResources(p => p.Manifest["defaultCharacter"] = "nobody"), "unknown-id", "/defaultCharacter");
        // An id that only an item of another kind has is unknown for this kind (P01-default-character-names-script).
        Fails(WithResources(p => p.Manifest["defaultCharacter"] = "intro"), "unknown-id", "/defaultCharacter");
        Fails(WithResources(p => p.Manifest["defaultCharacter"] = "png"), "unknown-id", "/defaultCharacter");
        Fails(WithResources(p => p.Manifest["defaultScript"] = "robot"), "unknown-id", "/defaultScript");
        Fails(WithResources(p => p.Manifest["defaultScript"] = "outro"), "unknown-id", "/defaultScript");
        Fails(WithResources(p => p.Manifest["preview"] = "wav"), "invalid-reference", "/preview");
        Fails(WithResources(p => p.Manifest["icon"] = "md"), "invalid-reference", "/icon");
        Fails(WithResources(p => p.Manifest["icon"] = "robot"), "unknown-id", "/icon");
        Fails(WithResources(p => p.Manifest["licenseText"] = "intro"), "unknown-id", "/licenseText");
        Fails(WithResources(p => Character(p)["preview"] = "robot"), "unknown-id", "/characters/0/preview");
        // invalid-reference only when a resource with the id exists with a wrong media type.
        foreach (string member in new[] { "defaultCharacter", "defaultScript", "preview", "icon", "licenseText" })
        {
            string otherKind = member.StartsWith("default", StringComparison.Ordinal) ? "wav" : "intro";
            Assert.DoesNotContain(Open(WithResources(p => p.Manifest[member] = otherKind)).Diagnostics, d => d.Code == "invalid-reference");
        }
        Fails(WithResources(p => p.Manifest["licenseText"] = "png"), "invalid-reference", "/licenseText");
        Fails(WithResources(p => p.Manifest["licenseText"] = "none"), "unknown-id", "/licenseText");
        Fails(WithResources(p => Character(p)["preview"] = "wav"), "invalid-reference", "/characters/0/preview");
        Fails(WithResources(p => Character(p)["icon"] = "nothing"), "unknown-id", "/characters/0/icon");
    }

    // ------------------------------------------------------------------ order and completeness

    [Fact]
    public void DiagnosticsFollowTheOrderOfTheChecks()
    {
        var p = TestPack.Minimal();
        p.Manifest["defaultCharacter"] = "nobody";                       // references
        p.Resource("r", "text/plain", "x"u8.ToArray(), "de");             // variants
        p.File("stray.txt", [1]);                                         // undeclared
        p.Character("robot", TestPack.Acs, "characters/copy.acs");       // duplicates
        p.Array("resources").Add(TestPack.Entry("gone", "res/gone.txt", [1]).Also(e => e["type"] = "text/plain")); // entries
        p.Manifest["zzz"] = 1;                                            // members (last in the document)
        var result = Open(p);
        Assert.Equal(["manifest-invalid /zzz", "duplicate-id /characters/1/id", "missing-entry /resources/1/path", "undeclared-entry stray.txt",
            "manifest-invalid /resources/0/language", "unknown-id /defaultCharacter"], result.Diagnostics.Select(d => $"{d.Code} {d.Path}"));
        Assert.Equal("manifest-invalid", result.Error!.Code);
        Assert.Equal("/zzz", result.Error.Path);
    }

    [Fact]
    public void EveryMemberProblemIsReported()
    {
        var p = TestPack.Minimal();
        p.Manifest["id"] = "Bad"; p.Manifest["version"] = "x"; p.Manifest["name"] = ""; p.Manifest["license"] = "(";
        var result = Open(p);
        Assert.Equal(["/id", "/version", "/name", "/license"], result.Diagnostics.Select(d => d.Path));
        Assert.Equal(PackValidationResult.Invalid, result.Validate(PackValidationLevel.Structure).Result);
        Assert.Equal(4, result.Validate(PackValidationLevel.Structure).Diagnostics.Count);
    }
}

internal static class JsonNodeExtensions
{
    public static JsonObject Also(this JsonObject o, Action<JsonObject> change) { change(o); return o; }
}
