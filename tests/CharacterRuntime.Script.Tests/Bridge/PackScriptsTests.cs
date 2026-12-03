using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using CharacterRuntime.Core;
using CharacterRuntime.Pack;
using CharacterRuntime.Script.Tests.Hosting;
using CharacterRuntime.ScriptPack;
using Xunit;

namespace CharacterRuntime.Script.Tests.Bridge;

/// <summary>
/// The pack bridge's run path (CharacterPack.md §12.2, CharacterScript.md §8.1, §10.3): a complete synthetic package — a character, a
/// script in two languages, localized text, WAV and MP3 speech, manifest and hashes — opened, validated deep and run headless on a manual
/// clock; <c>script-unsupported</c> without parsing; the manifest's host requirements; resource failures at first use.
/// </summary>
public sealed class PackScriptsTests
{
    const string Script = """
        Version 1.0
        Event Said(ByVal Text As String)
        Dim G As Character
        Dim Host As Character
        Public Sub Main()
            Set Host = HostCharacter("helper")
            Set G = LoadCharacter("guide")
            G.Show
            RaiseEvent Said(PREFIX & LoadResString("greeting"))
            G.Speak "Hi", Audio:=LoadResource("hi-wav")
            G.Speak "Hi", Audio:=LoadResource("hi-mp3")
            G.Play "Wave"
            RaiseEvent Said("done")
        End Sub
        """;

    static string Sha(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));

    /// <summary>MPEG-1 Layer III, 32 kHz, 32 kbit/s, mono: 144-byte frames of 36 ms (CP §8.1).</summary>
    static byte[] Mp3(int frames) => [.. Enumerable.Range(0, frames).SelectMany(_ => new byte[] { 0xFF, 0xFB, 0x18, 0xC0 }.Concat(new byte[140]))];

    /// <summary>16-bit mono PCM at 8 kHz.</summary>
    static byte[] Wave(int ms)
    {
        int samples = ms * 8; var b = new byte[44 + samples * 2];
        void U32(int at, uint v) => BitConverter.TryWriteBytes(b.AsSpan(at), v);
        void U16(int at, ushort v) => BitConverter.TryWriteBytes(b.AsSpan(at), v);
        "RIFF"u8.CopyTo(b); U32(4, (uint)(36 + samples * 2)); "WAVE"u8.CopyTo(b.AsSpan(8)); "fmt "u8.CopyTo(b.AsSpan(12)); U32(16, 16);
        U16(20, 1); U16(22, 1); U32(24, 8000); U32(28, 16000); U16(32, 2); U16(34, 16); "data"u8.CopyTo(b.AsSpan(36)); U32(40, (uint)(samples * 2));
        return b;
    }

    sealed record Entry(string Path, byte[] Data, JsonObject Item);

    static byte[] Package(string requires = "1.0", Func<string, byte[], byte[]>? tamper = null, string script = Script)
    {
        var entries = new List<(string Kind, Entry Entry)>();
        void Add(string kind, string path, byte[] data, params (string, JsonNode?)[] members)
        {
            var item = new JsonObject();
            foreach (var (k, v) in members) item[k] = v;
            item["path"] = path; item["size"] = data.Length; item["sha256"] = Sha(data);
            entries.Add((kind, new Entry(path, data, item)));
        }
        Add("characters", "characters/guide.acs", CharacterRuntime.Tests.RuntimeCharacter.Bytes(), ("id", "guide"));
        foreach (var (language, prefix) in new[] { ("en", "\"en:\""), ("cs", "\"cs:\"") })
            Add("scripts", $"scripts/main.{language}.charscript", Encoding.UTF8.GetBytes(script.Replace("PREFIX", prefix)),
                ("id", "main"), ("language", language), ("entries", new JsonArray("Main")), ("hostCharacters", new JsonArray("helper")));
        Add("resources", "resources/greeting.en.txt", Encoding.UTF8.GetBytes("Hello"), ("id", "greeting"), ("language", "en"), ("type", "text/plain"));
        Add("resources", "resources/greeting.cs.txt", [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("Ahoj")], ("id", "greeting"), ("language", "cs"), ("type", "text/plain"));
        Add("resources", "resources/hi.wav", Wave(400), ("id", "hi-wav"), ("type", "audio/wav"));
        Add("resources", "resources/hi.mp3", Mp3(10), ("id", "hi-mp3"), ("type", "audio/mpeg"), ("durationMs", 360));
        var manifest = new JsonObject
        {
            ["characterpack"] = "1.0", ["id"] = "org.example.complete", ["version"] = "1.0.0", ["name"] = "Complete",
            ["languages"] = new JsonArray("en", "cs"),
            ["requires"] = new JsonObject { ["characterScript"] = requires },
        };
        foreach (var kind in new[] { "characters", "scripts", "resources" })
            manifest[kind] = new JsonArray([.. entries.Where(e => e.Kind == kind).Select(e => (JsonNode)e.Entry.Item)]);
        var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, data) in entries.Select(e => (e.Entry.Path, e.Entry.Data)).Prepend((PackPaths.Manifest, Encoding.UTF8.GetBytes(manifest.ToJsonString()))))
            {
                using var s = zip.CreateEntry(path, CompressionLevel.Optimal).Open();
                s.Write(tamper?.Invoke(path, data) ?? data);
            }
        return output.ToArray();
    }

    static CharacterPack Open(byte[] bytes)
    {
        var opened = CharacterPack.Open(bytes);
        Assert.True(opened.Succeeded, opened.Error?.ToString());
        return opened.Pack!;
    }

    static (List<string> Said, List<AgentEvent> Runtime, ScriptHostExecution Execution, Rig Rig) RunHeadless(CharacterPack pack, IReadOnlyList<string>? languages)
    {
        var loaded = PackScripts.LoadScript(pack, "main", languages);
        Assert.True(loaded.Succeeded, loaded.Error?.ToString());
        var rig = new Rig();
        var bindings = new ScriptBindings(); bindings.Characters["helper"] = rig.Agent("helper");
        var created = loaded.CreateInstance(rig.Host, bindings);
        Assert.True(created.Succeeded, string.Join(", ", created.Refusals));
        var said = new List<string>();
        created.Instance!.EventRaised += (_, e) => said.Add(e.Arguments[0].AsString + " @" + rig.Host.ProcessedTime.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var started = created.Instance.Run();
        Assert.True(started.Succeeded);
        var runtime = new List<AgentEvent>(rig.Advance(10_000).RuntimeEvents);
        return (said, runtime, started.Execution!, rig);
    }

    [Fact]
    public void ACompletePackageValidatesDeepAndRunsHeadless()
    {
        using var pack = Open(Package());
        var report = pack.Validate(PackValidationLevel.Deep, new ScriptPackChecker());
        Assert.True(report.Result == PackValidationResult.Valid, string.Join("\n", report.Diagnostics));

        var (said, runtime, execution, rig) = RunHeadless(pack, null);
        using (rig)
        {
            Assert.Equal(ScriptExecutionState.Completed, execution.State);
            Assert.True(execution.Error is null, execution.Error?.ToString());
            // Show (Appear: 2 frames) ends at 200; the WAV speech lasts its 400 ms of audio (200–600) and the request ends with the
            // release frame of the held Speaking animation (RT §4.1) at 700; the MP3 speech its declared 360 ms (700–1060), its request
            // at 1160; Wave has 2 frames.
            Assert.Equal(["en:Hello @200", "done @1360"], said);
            var speech = runtime.OfType<SpeechEndedEvent>().Select(e => e.TimeMs).ToArray();
            Assert.Equal([600.0, 1060.0], speech);
            Assert.Equal(2, rig.Agents.Agents.Count);               // the host-bound helper and the script's guide
        }
    }

    [Fact]
    public void TheVariantLanguageSelectsTheResources()
    {
        using var pack = Open(Package());
        var (said, _, execution, rig) = RunHeadless(pack, ["cs-CZ"]);
        using (rig)
        {
            Assert.Equal(ScriptExecutionState.Completed, execution.State);
            Assert.Equal("cs:Ahoj @200", said[0]);                    // the cs variant, its cs text, the byte-order mark removed
        }
        var loaded = PackScripts.LoadScript(pack, "main", ["cs"]);
        Assert.Equal("cs", loaded.Language);
        Assert.Equal("scripts/main.cs.charscript", loaded.Entry!.Path);
        var resource = loaded.Resolver!.Resources!("greeting");
        Assert.Equal(("cs", "text/plain"), (resource!.Language, resource.MediaType));
        Assert.Equal(360, loaded.Resolver.Resources("hi-mp3")!.DurationMs);
        Assert.Null(loaded.Resolver.Resources("missing"));
        Assert.Null(loaded.Resolver.Characters!("missing"));
        Assert.NotNull(loaded.Resolver.Characters("guide"));
    }

    [Fact]
    public void APackageThatRequiresANewerLanguageIsUnsupportedWithoutParsing()
    {
        using var pack = Open(Package(requires: "1.1"));
        var loaded = PackScripts.LoadScript(pack, "main");
        Assert.False(loaded.Succeeded);
        Assert.Equal(PackCodes.ScriptUnsupported, loaded.Error!.Code);
        Assert.Null(loaded.Entry);
        Assert.Empty(loaded.Diagnostics);
        Assert.Throws<InvalidOperationException>(() => loaded.CreateInstance(new Rig().Host));
    }

    [Fact]
    public void ReadAndParseErrorsAreReported()
    {
        using var pack = Open(Package());
        Assert.Equal(PackCodes.UnknownId, PackScripts.LoadScript(pack, "other").Error!.Code);

        using var broken = Open(Package(tamper: (path, data) => path.EndsWith(".charscript", StringComparison.Ordinal) ? [.. data[..^1], (byte)' '] : data));
        var loaded = PackScripts.LoadScript(broken, "main");
        // The entry's hash no longer matches: the read fails its integrity check before parsing.
        Assert.Equal(PackCodes.Integrity, loaded.Error!.Code);

        using var invalid = Open(Package(script: "Version 1.0\nPublic Sub Main(\n"));
        var parsed = PackScripts.LoadScript(invalid, "main");
        Assert.Equal(PackCodes.ScriptInvalid, parsed.Error!.Code);
        Assert.Equal("scripts/main.en.charscript", parsed.Error.Path);
        Assert.Equal(parsed.Diagnostics.First(d => d.IsError).Code, parsed.Error.Detail);
        Assert.Null(parsed.Tree);
    }

    [Fact]
    public void TheManifestsHostRequirementsAreChecked()
    {
        using var pack = Open(Package());
        var loaded = PackScripts.LoadScript(pack, "main");
        using var rig = new Rig();
        var refused = loaded.CreateInstance(rig.Host);
        Assert.Equal([PackCodes.ScriptRequirements], refused.Refusals);
        Assert.Empty(rig.Host.Instances);
    }

    [Fact]
    public void HostBindingNamesMustMatchTheManifestExactly()
    {
        using var pack = Open(Package());
        var loaded = PackScripts.LoadScript(pack, "main");
        using var rig = new Rig();
        var bindings = new ScriptBindings(); bindings.Characters["Helper"] = rig.Agent("Helper");
        var refused = loaded.CreateInstance(rig.Host, bindings);
        Assert.Equal([PackCodes.ScriptRequirements], refused.Refusals);
        Assert.Empty(rig.Host.Instances);
    }

    [Fact]
    public void AResourceThatFailsItsCheckIs1042AtFirstUse()
    {
        // The WAV entry is replaced after hashing: the package opens (entries are read lazily), the script fails at the Speak.
        using var pack = Open(Package(tamper: (path, data) => path == "resources/hi.wav" ? [.. data[..^2], 0xFF, 0xFF] : data));
        var (said, _, execution, rig) = RunHeadless(pack, null);
        using (rig)
        {
            Assert.Equal(["en:Hello @200"], said);
            Assert.Equal(ScriptExecutionState.Failed, execution.State);
            Assert.Equal(1042, execution.Error!.Number);
        }
    }

    [Fact]
    public void EntriesReadBeforeClosingStayValid()
    {
        var pack = Open(Package());
        var resolver = PackScripts.CreateResolver(pack, ["en"]);
        var early = resolver.Resources!("greeting")!;
        var late = resolver.Resources("greeting")!;           // a separate, unread resource object
        using var rig = new Rig();
        var bindings = new ScriptBindings { Resolver = new ScriptResolver { Resources = id => id == "a" ? early : late } };
        const string read = """
            Event Said(ByVal Text As String)
            Public Sub A()
                RaiseEvent Said(LoadResString("a"))
            End Sub
            Public Sub B()
                RaiseEvent Said(LoadResString("b"))
            End Sub
            """;
        var instance = rig.Create(read, bindings);
        rig.Run(instance, "A");
        rig.Advance(0);
        pack.Dispose();
        rig.Run(instance, "A");
        rig.Advance(1);
        Assert.Equal(["Said Hello @0", "Said Hello @0"], rig.Raised);   // each run is taken by the settle at T
        // A resource first used after closing cannot be read: 1042 (CS §10.3, CP §12).
        var execution = rig.Run(instance, "B");
        rig.Advance(2);
        Assert.Equal(1042, execution.Error!.Number);
    }

    [Theory]
    [InlineData("Set G = LoadCharacter(\"robot\")", "character-unresolved")]
    [InlineData("Set G = LoadCharacter(\"guide\")\n    G.Play \"Dance\"", "unknown-animation")]
    [InlineData("Set G = LoadCharacter(\"guide\")\n    G.PlayState \"FLYING\"", "unknown-state")]
    [InlineData("Dim R As Resource\n    Set R = LoadResource(\"nothing\")", "resource-unresolved")]
    [InlineData("RaiseEvent Said(LoadResString(\"nothing\"))", "resource-unresolved")]
    public void UnresolvedPackageNamesRefuseTheInstance(string statement, string code)
    {
        // CS §9.7, §14: resolution failures at createInstance are diagnostics; no instance is created.
        string script = "Version 1.0\nEvent Said(ByVal Text As String)\nDim G As Character\nDim Host As Character\nPublic Sub Main()\n    "
            + "Set Host = HostCharacter(\"helper\")\n    " + statement + "\nEnd Sub\n";
        using var pack = Open(Package(script: script));
        var loaded = PackScripts.LoadScript(pack, "main");
        Assert.True(loaded.Succeeded, loaded.Error?.ToString());
        using var rig = new Rig();
        var bindings = new ScriptBindings(); bindings.Characters["helper"] = rig.Agent("helper");
        var created = loaded.CreateInstance(rig.Host, bindings);
        Assert.False(created.Succeeded);
        Assert.Contains(code, created.Refusals);
        Assert.Contains(created.Diagnostics, d => d.Code == code && d.IsError);
        Assert.Empty(rig.Host.Instances);
    }

    [Fact]
    public void TheEnvironmentDescribesThePackageForTheVariant()
    {
        using var pack = Open(Package());
        var en = PackScripts.LoadScript(pack, "main", ["en"]);
        var guide = Assert.Single(en.CharacterDescriptions!);
        Assert.Equal("guide", guide.Id);
        Assert.Contains("Wave", guide.Animations);
        Assert.Contains("GREETINGS", guide.States);
        Assert.False(guide.IsInvalid);
        // The en variant sees the en greeting only; the neutral resources and the MP3's declared duration.
        Assert.Equal([("greeting", "en"), ("hi-wav", null), ("hi-mp3", null)], en.ResourceDescriptions!.Select(r => (r.Id, r.Language)));
        Assert.Equal(360, en.ResourceDescriptions!.Single(r => r.Id == "hi-mp3").DurationMs);
        var cs = PackScripts.LoadScript(pack, "main", ["cs"]);
        Assert.Equal("cs", cs.ResourceDescriptions!.Single(r => r.Id == "greeting").Language);
    }

    [Fact]
    public void AnUnreadableCharacterIsDescribedAsInvalid()
    {
        using var pack = Open(Package(tamper: (path, data) => path == "characters/guide.acs" ? [.. data[..^1], (byte)(data[^1] ^ 0xFF)] : data));
        var loaded = PackScripts.LoadScript(pack, "main");
        Assert.True(Assert.Single(loaded.CharacterDescriptions!).IsInvalid);
        using var rig = new Rig();
        var bindings = new ScriptBindings(); bindings.Characters["helper"] = rig.Agent("helper");
        Assert.False(loaded.CreateInstance(rig.Host, bindings).Succeeded);
    }
}
