using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using CharacterPlayer.Blazor.Services;
using CharacterRuntime.Blazor.Tests;
using CharacterRuntime.Core;
using CharacterRuntime.Pack;
using CharacterRuntime.Tests;

namespace CharacterPlayer.Blazor.Tests;

/// <summary>The browser player's runtime over a recording bridge (no browser, no audio hardware): a fixed seed, the deterministic fake
/// speech provider (or the browser speech provider over the bridge), and animation frames delivered by the test.</summary>
sealed class PlayerHarness : IAsyncDisposable
{
    public readonly RecordingBridge Bridge = new();
    public readonly PlayerRuntime Runtime;
    double timestamp = 1000;

    public PlayerHarness(bool browserSpeech = false)
    {
        Runtime = new PlayerRuntime(Bridge, browserSpeech ? null : new FakeSpeechProvider());
        Runtime.Session.Seed = () => 7;
    }

    public static async Task<PlayerHarness> StartAsync(bool browserSpeech = false)
    {
        var harness = new PlayerHarness(browserSpeech);
        await harness.Runtime.StartAsync();
        return harness;
    }

    public ScriptSession Script => Runtime.Script;
    public PlayerSession Session => Runtime.Session;

    /// <summary>Delivers <paramref name="count"/> animation frames <paramref name="stepMs"/> apart through the bridge's frame callback.</summary>
    public void Frames(int count = 1, double stepMs = 16)
    {
        for (int i = 0; i < count; i++) { Bridge.Frames!(timestamp); timestamp += stepMs; }
    }

    /// <summary>Delivers frames until <paramref name="done"/> (at most <paramref name="max"/> frames).</summary>
    public bool FramesUntil(Func<bool> done, int max = 3000, double stepMs = 16)
    {
        for (int i = 0; i < max; i++) { if (done()) return true; Frames(1, stepMs); }
        return done();
    }

    public async Task<CharacterItem> OpenCharacterAsync(string fileName = "Runtime.acs")
    {
        using var stream = new MemoryStream(RuntimeCharacter.Bytes());
        return await Session.OpenAsync(stream, fileName, 0);
    }

    /// <summary>Loads text into the Script panel as an opened file.</summary>
    public void Load(string text, string name = "test.charscript") => Script.Load(text, ScriptSourceKind.File, name);

    public ValueTask DisposeAsync() => Runtime.DisposeAsync();
}

/// <summary>Synthetic Packages built in memory (manifest, entries, sha256), as tests/CharacterRuntime.Script.Tests/Bridge does.</summary>
static class TestPackages
{
    /// <summary>Raises the greeting resource in the variant's language and shows the package character.</summary>
    public const string Greeting = """
        Version 1.0
        Event Said(ByVal Text As String)
        Dim G As Character
        Public Sub Main()
            Set G = LoadCharacter("guide")
            G.Show
            RaiseEvent Said(PREFIX & LoadResString("greeting"))
            G.Play "Wave"
        End Sub
        """;

    /// <summary>Needs the host character "helper" (declared in the manifest).</summary>
    public const string Helper = """
        Version 1.0
        Dim H As Character
        Public Sub Main()
            Set H = HostCharacter("helper")
            H.Play "Greet"
        End Sub
        """;

    static string Sha(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));

    /// <param name="tamper">Changes an entry's bytes after its hash was taken (an unavailable entry).</param>
    /// <param name="hostObjectScript">Adds a script that requires a host object.</param>
    public static byte[] Build(Func<string, byte[], byte[]>? tamper = null, bool hostObjectScript = false)
    {
        var entries = new List<(string Kind, string Path, byte[] Data, JsonObject Item)>();
        void Add(string kind, string path, byte[] data, params (string, JsonNode?)[] members)
        {
            var item = new JsonObject();
            foreach (var (k, v) in members) item[k] = v;
            item["path"] = path; item["size"] = data.Length; item["sha256"] = Sha(data);
            entries.Add((kind, path, data, item));
        }
        Add("characters", "characters/guide.acs", RuntimeCharacter.Bytes(), ("id", "guide"), ("name", "Guide"));
        foreach (var (language, prefix) in new[] { ("en", "\"en:\""), ("cs", "\"cs:\"") })
            Add("scripts", $"scripts/greeting.{language}.charscript", Encoding.UTF8.GetBytes(Greeting.Replace("PREFIX", prefix, StringComparison.Ordinal)),
                ("id", "greeting"), ("language", language), ("entries", new JsonArray("Main")), ("title", "Greeting"));
        Add("scripts", "scripts/helper.charscript", Encoding.UTF8.GetBytes(Helper), ("id", "helper"), ("entries", new JsonArray("Main")), ("hostCharacters", new JsonArray("helper")));
        if (hostObjectScript)
            Add("scripts", "scripts/quiz.charscript", Encoding.UTF8.GetBytes(Helper), ("id", "quiz"), ("entries", new JsonArray("Main")),
                ("hostObjects", new JsonArray(new JsonObject { ["name"] = "Quiz", ["interface"] = "IQuiz" })));
        Add("resources", "resources/greeting.en.txt", Encoding.UTF8.GetBytes("Hello"), ("id", "greeting"), ("language", "en"), ("type", "text/plain"));
        Add("resources", "resources/greeting.cs.txt", Encoding.UTF8.GetBytes("Ahoj"), ("id", "greeting"), ("language", "cs"), ("type", "text/plain"));
        var manifest = new JsonObject
        {
            ["characterpack"] = "1.0", ["id"] = "org.example.player", ["version"] = "1.2.0", ["name"] = "Player test",
            ["languages"] = new JsonArray("en", "cs"), ["requires"] = new JsonObject { ["characterScript"] = "1.0" },
        };
        foreach (var kind in new[] { "characters", "scripts", "resources" })
            manifest[kind] = new JsonArray([.. entries.Where(e => e.Kind == kind).Select(e => (JsonNode)e.Item)]);
        var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, data) in entries.Select(e => (e.Path, e.Data)).Prepend(("characterpack.json", Encoding.UTF8.GetBytes(manifest.ToJsonString()))))
            {
                using var s = zip.CreateEntry(path, CompressionLevel.Optimal).Open();
                s.Write(tamper?.Invoke(path, data) ?? data);
            }
        return output.ToArray();
    }
}
