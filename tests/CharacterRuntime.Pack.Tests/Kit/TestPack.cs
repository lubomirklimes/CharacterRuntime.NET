using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using CharacterRuntime.Tests;
using Xunit;

namespace CharacterRuntime.Pack.Tests.Kit;

/// <summary>Builds packages for tests: a manifest (System.Text.Json nodes, written as compact UTF-8) plus files, through
/// <see cref="TestZip"/>. <see cref="Valid"/> is a complete package that passes every validation level with the fake checker.</summary>
internal sealed class TestPack
{
    public JsonObject Manifest { get; set; }
    public List<(string Path, byte[] Data, bool Deflate)> Files { get; } = [];
    public Action<TestZip>? Zip { get; set; }
    /// <summary>Raw manifest bytes instead of serializing <see cref="Manifest"/>.</summary>
    public byte[]? ManifestBytes { get; set; }

    public TestPack(JsonObject manifest) { Manifest = manifest; }

    public static string Sha(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));
    static readonly JsonSerializerOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static readonly byte[] Acs = RuntimeCharacter.Bytes();
    public const string AcsGuid = "a5b2c3d4-0000-4000-8000-00000000600a";
    public static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R', 1, 2, 3];
    public static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 16, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0];
    public static readonly byte[] Wav = RuntimeCharacter.Pcm(50);

    /// <summary>An MPEG audio stream of <paramref name="frames"/> frames (MPEG-1 Layer III, 128 kbit/s, 44.1 kHz: 417-byte frames of 1,152
    /// samples) with an optional ID3v2 tag before and ID3v1 tag after. <paramref name="header"/> replaces the frame header.</summary>
    public static byte[] Mp3(int frames, bool id3v2 = false, bool id3v1 = false, byte[]? header = null, int frameLength = 417)
    {
        var s = new List<byte>();
        if (id3v2) { s.AddRange("ID3"u8.ToArray()); s.AddRange([3, 0, 0, 0, 0, 0, 20]); s.AddRange(new byte[20]); }
        for (int i = 0; i < frames; i++) { s.AddRange(header ?? [0xFF, 0xFB, 0x90, 0x00]); s.AddRange(new byte[frameLength - 4]); }
        if (id3v1) { s.AddRange("TAG"u8.ToArray()); s.AddRange(new byte[125]); }
        return s.ToArray();
    }
    /// <summary>Duration estimate of <see cref="Mp3"/>: ⌊frames × 1152 × 1000 ÷ 44100⌋.</summary>
    public static int Mp3Ms(int frames) => (int)((long)frames * 1152 * 1000 / 44100);

    public static JsonObject Entry(string id, string path, byte[] data) => new() { ["id"] = id, ["path"] = path, ["size"] = data.Length, ["sha256"] = Sha(data) };

    public TestPack File(string path, byte[] data, bool deflate = true) { Files.Add((path, data, deflate)); return this; }

    public JsonArray Array(string member) => Manifest[member] as JsonArray ?? (JsonArray)(Manifest[member] = new JsonArray());

    public TestPack Character(string id, byte[] data, string? path = null, Action<JsonObject>? configure = null)
    {
        path ??= $"characters/{id}.acs";
        var e = Entry(id, path, data); configure?.Invoke(e); Array("characters").Add(e); return File(path, data);
    }

    public TestPack Script(string id, string text, string? language = null, string[]? entries = null, string? path = null, Action<JsonObject>? configure = null)
    {
        byte[] data = Encoding.UTF8.GetBytes(text);
        path ??= language == null ? $"scripts/{id}.charscript" : $"scripts/{language.ToLowerInvariant()}/{id}.charscript";
        var e = Entry(id, path, data);
        if (language != null) e["language"] = language;
        e["entries"] = new JsonArray((entries ?? ["Main"]).Select(x => (JsonNode)x!).ToArray());
        configure?.Invoke(e);
        Array("scripts").Add(e);
        Manifest["requires"] ??= new JsonObject { ["characterScript"] = "1.0" };
        return File(path, data);
    }

    public TestPack Resource(string id, string type, byte[] data, string? language = null, string? path = null, int? durationMs = null, Action<JsonObject>? configure = null)
    {
        string extension = type switch
        {
            "image/png" => "png", "image/jpeg" => "jpg", "audio/wav" => "wav", "audio/mpeg" => "mp3", "text/plain" => "txt", "text/markdown" => "md",
            "application/json" => "json", _ => "bin",
        };
        path ??= language == null ? $"res/{id}.{extension}" : $"res/{language.ToLowerInvariant()}/{id}.{extension}";
        var e = Entry(id, path, data);
        if (language != null) e["language"] = language;
        e["type"] = type;
        if (durationMs != null) e["durationMs"] = durationMs;
        configure?.Invoke(e);
        Array("resources").Add(e);
        return File(path, data);
    }

    public static JsonObject BaseManifest(string? languages = "en")
    {
        var m = new JsonObject { ["characterpack"] = "1.0", ["id"] = "org.example.test", ["version"] = "1.0.0", ["name"] = "Test" };
        if (languages != null) m["languages"] = new JsonArray(languages.Split(',').Select(l => (JsonNode)l!).ToArray());
        m["characters"] = new JsonArray();
        return m;
    }

    /// <summary>One character only.</summary>
    public static TestPack Minimal()
    {
        var p = new TestPack(BaseManifest());
        p.Character("robot", Acs, configure: e => e["guid"] = AcsGuid);
        return p;
    }

    public const string MainScript = "Version 1.0\nPublic Sub Main()\n    LoadCharacter(\"robot\")\n    LoadResource(\"hello\")\nEnd Sub\n";

    /// <summary>A package with every kind of entry: a character, two script variants, resources of every media type with language variants.</summary>
    public static TestPack Valid()
    {
        var p = new TestPack(BaseManifest("en,cs"));
        p.Manifest["defaultCharacter"] = "robot";
        p.Manifest["defaultScript"] = "intro";
        p.Manifest["preview"] = "preview";
        p.Manifest["licenseText"] = "license";
        p.Manifest["description"] = new JsonObject { ["en"] = "A test", ["cs"] = "Zkouška" };
        p.Character("robot", Acs, configure: e => { e["guid"] = AcsGuid; e["icon"] = "preview"; });
        p.Script("intro", MainScript, "en");
        p.Script("intro", MainScript.Replace("Main()", "MAIN()"), "cs");
        p.Resource("preview", "image/png", Png, path: "images/preview.png");
        p.Resource("photo", "image/jpeg", Jpeg);
        p.Resource("hello", "audio/wav", Wav, "en");
        p.Resource("hello", "audio/wav", RuntimeCharacter.Pcm(60), "cs");
        p.Resource("speech", "audio/mpeg", Mp3(20, id3v2: true, id3v1: true), durationMs: Mp3Ms(20));
        p.Resource("license", "text/markdown", "# License\nČeština"u8.ToArray());
        p.Resource("words", "text/plain", "hello"u8.ToArray(), "en");
        p.Resource("data", "application/json", "{\"a\":[1,2.5e3,{\"b\":null}]}"u8.ToArray());
        return p;
    }

    public byte[] ManifestJson() => ManifestBytes ?? Encoding.UTF8.GetBytes(Manifest.ToJsonString(Options));

    public TestZip ToZip()
    {
        var zip = new TestZip();
        zip.Add("characterpack.json", ManifestJson());
        foreach (var (path, data, deflate) in Files) zip.Add(path, data, deflate);
        Zip?.Invoke(zip);
        return zip;
    }

    public byte[] Build() => ToZip().Build().Bytes;

    public PackOpenResult Open(PackOptions? options = null) => CharacterPack.Open(Build(), options);

    public CharacterPack OpenValid(PackOptions? options = null)
    {
        var result = Open(options);
        Assert.True(result.Succeeded, result.Error?.ToString());
        return result.Pack!;
    }
}
