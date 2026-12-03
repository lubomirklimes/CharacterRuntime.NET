using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace CharacterPlayer.Wpf.Tests;

/// <summary>Builds .charpack bytes in memory (ZipArchive, manifest, SHA-256) from the synthetic runtime character, as the pack bridge's own
/// tests do: character "guide", script "main" in en and cs (no host requirements), script "hosted" (requires host character "helper"),
/// and the text resource "greeting" in en ("Hello") and cs ("Ahoj").</summary>
static class TestPackage
{
    public const string Id = "org.example.player";

    /// <summary>Loads the package's character, raises <c>Said</c> with the localized greeting, then waves.</summary>
    public const string Main = """
        Version 1.0
        Event Said(ByVal Text As String)
        Dim G As Character

        Public Sub Main()
            Set G = LoadCharacter("guide")
            G.Show
            RaiseEvent Said(LoadResString("greeting"))
            G.Play "Wave"
        End Sub
        """;

    /// <summary>Plays on the bound Host character "helper" until it is stopped.</summary>
    public const string Hosted = """
        Version 1.0
        Dim H As Character

        Public Sub Main()
            Set H = HostCharacter("helper")
            H.Play "Forever"
        End Sub
        """;

    sealed record Entry(string Kind, string Path, byte[] Data, JsonObject Item);

    /// <param name="damageCharacter">Stores character bytes that do not match the manifest's hash (the entry fails when opened).</param>
    public static byte[] Bytes(bool damageCharacter = false, string main = Main)
    {
        var entries = new List<Entry>();
        void Add(string kind, string path, byte[] data, params (string, JsonNode?)[] members)
        {
            var item = new JsonObject();
            foreach (var (k, v) in members) item[k] = v;
            item["path"] = path; item["size"] = data.Length; item["sha256"] = Convert.ToHexStringLower(SHA256.HashData(data));
            entries.Add(new(kind, path, data, item));
        }
        Add("characters", "characters/guide.acs", CharacterRuntime.Tests.RuntimeCharacter.Bytes(), ("id", "guide"), ("name", "Guide"));
        foreach (string language in new[] { "en", "cs" })
            Add("scripts", $"scripts/main.{language}.charscript", Encoding.UTF8.GetBytes(main), ("id", "main"), ("language", language), ("entries", new JsonArray("Main")), ("title", "Greeting"));
        Add("scripts", "scripts/hosted.charscript", Encoding.UTF8.GetBytes(Hosted), ("id", "hosted"), ("entries", new JsonArray("Main")), ("hostCharacters", new JsonArray("helper")));
        Add("resources", "resources/greeting.en.txt", Encoding.UTF8.GetBytes("Hello"), ("id", "greeting"), ("language", "en"), ("type", "text/plain"));
        Add("resources", "resources/greeting.cs.txt", Encoding.UTF8.GetBytes("Ahoj"), ("id", "greeting"), ("language", "cs"), ("type", "text/plain"));
        var manifest = new JsonObject
        {
            ["characterpack"] = "1.0", ["id"] = Id, ["version"] = "1.2.0", ["name"] = "Player test", ["description"] = "A synthetic package",
            ["languages"] = new JsonArray("en", "cs"), ["requires"] = new JsonObject { ["characterScript"] = "1.0" },
        };
        foreach (string kind in new[] { "characters", "scripts", "resources" })
            manifest[kind] = new JsonArray([.. entries.Where(e => e.Kind == kind).Select(e => (JsonNode)e.Item)]);
        var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write("characterpack.json", Encoding.UTF8.GetBytes(manifest.ToJsonString()));
            foreach (var e in entries) Write(e.Path, damageCharacter && e.Kind == "characters" ? [.. e.Data.Take(e.Data.Length - 1), (byte)(e.Data[^1] ^ 0xFF)] : e.Data);
            void Write(string path, byte[] data) { using var s = zip.CreateEntry(path, CompressionLevel.Optimal).Open(); s.Write(data); }
        }
        return output.ToArray();
    }
}
