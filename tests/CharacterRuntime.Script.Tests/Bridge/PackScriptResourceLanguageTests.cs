using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using CharacterRuntime.Pack;
using CharacterRuntime.ScriptPack;
using Xunit;

namespace CharacterRuntime.Script.Tests.Bridge;

/// <summary>
/// The resource language of a script running from a package (CharacterPack.md §9, <i>Scripts from a package</i>): a variant in language L
/// resolves <c>LoadResource</c> and <c>LoadResString</c> with <c>[L]</c> only (then the neutral variant, then the package's languages),
/// whatever the host prefers, and gets exactly the variants deep validation describes for it (§12.1); the language-neutral variant uses
/// the host's preferences, or the package's languages. The conformance fixtures P07 test the same through the conformance runner.
/// </summary>
public sealed class PackScriptResourceLanguageTests
{
    const string Script = "Version 1.0\nPublic Sub Main()\n    Dim T As String\n    T = LoadResString(\"greeting\")\nEnd Sub\n";

    /// <summary>MPEG-1 Layer III, 32 kHz, 32 kbit/s, mono: 144-byte frames of 36 ms (CP §8.1).</summary>
    static byte[] Mp3(int frames) => [.. Enumerable.Range(0, frames).SelectMany(_ => new byte[] { 0xFF, 0xFB, 0x18, 0xC0 }.Concat(new byte[140]))];

    /// <summary>A package with the given languages, one script variant per entry of <paramref name="scripts"/> (id, language) and, for each
    /// language of <paramref name="resources"/> (null = neutral), a <c>greeting</c> text and a <c>voice</c> MP3 whose duration is
    /// 36 ms × (index + 1) × 5, so every variant has its own duration.</summary>
    static CharacterPack Package(string[] languages, (string Id, string? Language)[] scripts, string?[] resources)
    {
        var files = new List<(string Path, byte[] Data)>();
        JsonObject Item(string path, byte[] data, params (string, JsonNode?)[] members)
        {
            var item = new JsonObject();
            foreach (var (k, v) in members) item[k] = v;
            item["path"] = path; item["size"] = data.Length; item["sha256"] = Convert.ToHexStringLower(SHA256.HashData(data));
            files.Add((path, data));
            return item;
        }
        var characters = new JsonArray(Item("characters/guide.acs", CharacterRuntime.Tests.RuntimeCharacter.Bytes(), ("id", "guide")));
        var scriptItems = new JsonArray();
        foreach (var (id, language) in scripts)
        {
            var members = new List<(string, JsonNode?)> { ("id", id), ("entries", new JsonArray("Main")) };
            if (language != null) members.Add(("language", language));
            scriptItems.Add(Item($"scripts/{id}.{language?.ToLowerInvariant() ?? "neutral"}.charscript", Encoding.UTF8.GetBytes(Script), [.. members]));
        }
        var resourceItems = new JsonArray();
        for (int i = 0; i < resources.Length; i++)
        {
            string? language = resources[i];
            string name = language?.ToLowerInvariant() ?? "neutral";
            var text = new List<(string, JsonNode?)> { ("id", "greeting"), ("type", "text/plain") };
            var voice = new List<(string, JsonNode?)> { ("id", "voice"), ("type", "audio/mpeg"), ("durationMs", 36 * 5 * (i + 1)) };
            if (language != null) { text.Add(("language", language)); voice.Add(("language", language)); }
            resourceItems.Add(Item($"resources/greeting.{name}.txt", Encoding.UTF8.GetBytes("greeting " + name), [.. text]));
            resourceItems.Add(Item($"resources/voice.{name}.mp3", Mp3(5 * (i + 1)), [.. voice]));
        }
        var manifest = new JsonObject
        {
            ["characterpack"] = "1.0", ["id"] = "org.example.resource-languages", ["version"] = "1.0.0", ["name"] = "Resource languages",
            ["languages"] = new JsonArray([.. languages.Select(l => (JsonNode)l)]), ["requires"] = new JsonObject { ["characterScript"] = "1.0" },
            ["characters"] = characters, ["scripts"] = scriptItems, ["resources"] = resourceItems,
        };
        var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, data) in files.Prepend((PackPaths.Manifest, Encoding.UTF8.GetBytes(manifest.ToJsonString()))))
            {
                using var s = zip.CreateEntry(path, CompressionLevel.Optimal).Open();
                s.Write(data);
            }
        var opened = CharacterPack.Open(output.ToArray());
        Assert.True(opened.Succeeded, opened.Error?.ToString());
        return opened.Pack!;
    }

    /// <summary>The languages the bridge's resolver selects for greeting and voice, the voice's duration, and the descriptions the binding
    /// validates against.</summary>
    static (string? Greeting, string? Voice, int? DurationMs, ScriptResourceDescription[] Environment) Resolve(CharacterPack pack, string script, IReadOnlyList<string>? languages)
    {
        var loaded = PackScripts.LoadScript(pack, script, languages);
        Assert.True(loaded.Succeeded, loaded.Error?.ToString());
        var greeting = loaded.Resolver!.Resources!("greeting")!;
        var voice = loaded.Resolver.Resources("voice")!;
        return (greeting.Language, voice.Language, voice.DurationMs, [.. loaded.ResourceDescriptions!]);
    }

    public static TheoryData<string[]?> HostPreferences => new() { null, new[] { "cs" }, new[] { "cs", "en" }, new[] { "en" }, new[] { "de" }, new[] { "en", "cs" } };

    [Theory]
    [MemberData(nameof(HostPreferences))]
    public void ALocalizedScriptUsesOnlyItsOwnLanguageThenTheNeutralVariant(string[]? host)
    {
        // neutral and en resources, no cs: a cs script gets the neutral variants, never en (the host's or the package's first language)
        using var pack = Package(["en", "cs"], [("story", "cs")], [null, "en"]);
        var (greeting, voice, duration, environment) = Resolve(pack, "story", host);
        Assert.Null(greeting);
        Assert.Null(voice);
        Assert.Equal(180, duration);
        // validation and running agree (CP §9, §12.1)
        Assert.Equal([("greeting", null), ("voice", (string?)null)], environment.Select(e => (e.Id, e.Language)).Order());
        Assert.Equal(180, environment.Single(e => e.Id == "voice").DurationMs);
    }

    [Fact]
    public void AnExactMatchWins()
    {
        using var pack = Package(["en", "cs"], [("story", "cs")], [null, "en", "cs"]);
        var (greeting, voice, duration, environment) = Resolve(pack, "story", ["en"]);
        Assert.Equal(("cs", "cs", 540), (greeting, voice, duration));
        Assert.All(environment, e => Assert.Equal("cs", e.Language));
    }

    [Fact]
    public void ARegionalVariantShortensItsOwnTagOnly()
    {
        // cs-CZ → cs (RFC 4647 lookup, step 1); the host's en takes no part
        using var pack = Package(["en", "cs", "cs-CZ"], [("story", "cs-CZ")], [null, "en", "cs"]);
        var (greeting, voice, duration, _) = Resolve(pack, "story", ["en"]);
        Assert.Equal(("cs", "cs", 540), (greeting, voice, duration));
    }

    [Fact]
    public void WithoutANeutralVariantThePackageLanguagesDecideNotTheHost()
    {
        // step 3: the first of the package's languages that has a variant (de), as validation describes, although the host prefers en
        using var pack = Package(["de", "en", "cs"], [("story", "cs")], ["de", "en"]);
        foreach (var host in new[] { null, new[] { "en" } })
        {
            var (greeting, voice, duration, environment) = Resolve(pack, "story", host);
            Assert.Equal(("de", "de", 180), (greeting, voice, duration));
            Assert.Equal(["de", "de"], environment.Select(e => e.Language));
        }
    }

    [Fact]
    public void ANeutralScriptUsesTheHostsPreferencesOrThePackagesLanguages()
    {
        using var pack = Package(["en", "cs"], [("story", null)], [null, "en", "cs"]);
        Assert.Equal(("en", "en", 360), Pick(Resolve(pack, "story", null)));            // the package's languages: en first
        Assert.Equal(("cs", "cs", 540), Pick(Resolve(pack, "story", ["cs"])));
        Assert.Equal(((string?)null, (string?)null, 180), Pick(Resolve(pack, "story", ["de"])));
        Assert.Equal(("cs", "cs", 540), Pick(Resolve(pack, "story", ["de", "cs-CZ"])));
        // a neutral variant is validated against every resource variant (CP §12.1)
        Assert.Equal(6, Resolve(pack, "story", ["cs"]).Environment.Length);

        static (string?, string?, int?) Pick((string? G, string? V, int? D, ScriptResourceDescription[] _) r) => (r.G, r.V, r.D);
    }
}
