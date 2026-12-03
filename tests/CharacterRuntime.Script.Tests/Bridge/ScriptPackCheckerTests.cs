using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using CharacterRuntime.Pack;
using CharacterRuntime.ScriptPack;
using Xunit;

namespace CharacterRuntime.Script.Tests.Bridge;

/// <summary>
/// The pack bridge's script checker (CharacterPack.md §12.2, CharacterScript.md §14): parse at the <c>content</c> level, validate against the
/// package environment at the <c>deep</c> level, facts for the manifest comparisons, and the mapping the pack applies to the result.
/// </summary>
public sealed class ScriptPackCheckerTests
{
    const string CodeEditor = """
        {"interface": "CodeEditor", "members": [{"name": "HighlightLine", "kind": "sub", "parameters": [{"name": "Line", "type": "Long"}]}]}
        """;

    static readonly PackScriptEntry Entry = new() { Id = "main", Path = "scripts/main.charscript", Size = 0, Sha256 = new string('0', 64), Pointer = "/scripts/0", Entries = ["Main"] };

    static ScriptCheckResult Check(string source, PackValidationLevel level, ScriptCheckEnvironment? environment = null, ScriptPackChecker? checker = null)
        => Check(Encoding.UTF8.GetBytes(source), level, environment, checker);
    static ScriptCheckResult Check(byte[] bytes, PackValidationLevel level, ScriptCheckEnvironment? environment = null, ScriptPackChecker? checker = null)
        => (checker ?? new ScriptPackChecker()).Check(new ScriptCheckRequest
        {
            Bytes = bytes, Text = Encoding.UTF8.GetString(bytes), Script = Entry, Level = level,
            Environment = level == PackValidationLevel.Deep ? environment ?? Environment() : null,
        });
    static ScriptCheckEnvironment Environment(params string[] interfaces)
        => new([new ScriptCheckCharacter("guide", ["Greet", "Wave"], ["Hearing"])], [new ScriptCheckResource("intro", "en", "text/plain", null)], interfaces);

    const string Valid = """
        Version 1.0
        Dim Guide As Character
        Dim Tool As CodeEditor

        Public Sub Main(ByVal Count As Long, Optional Name As String = "x")
            Set Guide = LoadCharacter("guide")
            Guide.Play "Wave"
            RaiseEvent Said(LoadResString("intro"))
            Set Tool = HostObject("editor")
            Tool.HighlightLine Count
        End Sub

        Public Sub Second()
            Dim Host As Character
            Set Host = HostCharacter("helper")
            Host.Play "Anything"
        End Sub

        Event Said(ByVal Text As String)
        """;

    [Fact]
    public void TheCheckerDeclaresTheImplementedVersionOrTheOneItIsGiven()
    {
        Assert.Equal(new PackVersion(CharacterScript.SupportedMajor, CharacterScript.SupportedMinor), new ScriptPackChecker().SupportedVersion);
        Assert.Equal(new PackVersion(0, 9), new ScriptPackChecker(new PackVersion(0, 9)).SupportedVersion);
    }

    [Fact]
    public void ContentParsesAndReportsTheFacts()
    {
        var result = Check(Valid, PackValidationLevel.Content);
        Assert.Empty(result.Diagnostics);      // parsing only: host members are not looked at
        var facts = Assert.IsType<ScriptCheckFacts>(result.Facts);
        Assert.Equal(new PackVersion(1, 0), facts.Version);
        Assert.Equal(["Main", "Second"], facts.PublicSubs.Select(p => p.Name));
        Assert.Equal([new ScriptCheckParameter("Count", "Long", ByRef: false, Optional: false, IsArray: false), new ScriptCheckParameter("Name", "String", ByRef: true, Optional: true, IsArray: false)],
            facts.PublicSubs[0].Parameters);
        Assert.Empty(facts.PublicSubs[1].Parameters);
        Assert.Equal(["guide"], facts.LoadCharacterIds);
        Assert.Empty(facts.LoadResourceIds);
        Assert.Equal(["intro"], facts.LoadResStringIds);
        Assert.Equal(["helper"], facts.HostCharacters);
        Assert.Equal([new PackHostObject("editor", "CodeEditor")], facts.HostObjects);
    }

    [Fact]
    public void AParseErrorHasNoFacts()
    {
        var result = Check("Version 1.0\nPublic Sub Main()\n    x = = 1\nEnd Sub\n", PackValidationLevel.Content);
        Assert.Null(result.Facts);
        var d = Assert.Single(result.Diagnostics);
        Assert.Equal(("unexpected-token", PackSeverity.Error, 3), (d.Code, d.Severity, d.Line));
        // The bytes decide the encoding (CS §4.1): invalid UTF-8 is invalid-encoding at the first invalid byte.
        var encoding = Assert.Single(Check([.. "Version 1.0\n'"u8, 0xFF], PackValidationLevel.Content).Diagnostics);
        Assert.Equal(("invalid-encoding", 2, 2), (encoding.Code, encoding.Line, encoding.Column));
        // A version the parser refuses is a CharacterScript error; the pack maps it to script-invalid.
        var version = Check("Version 2.0\nPublic Sub Main()\nEnd Sub\n", PackValidationLevel.Content);
        Assert.Equal("unsupported-version", Assert.Single(version.Diagnostics).Code);
        Assert.Null(version.Facts);
    }

    [Fact]
    public void DeepValidatesAgainstThePackageEnvironment()
    {
        // Without interface descriptions host members are unchecked (a warning, never valid).
        var withoutInterfaces = Check(Valid, PackValidationLevel.Deep);
        Assert.Equal([("unchecked-member", PackSeverity.Warning)], withoutInterfaces.Diagnostics.Select(d => (d.Code, d.Severity)));
        Assert.NotNull(withoutInterfaces.Facts);
        // With the description the member is checked and the script is clean.
        Assert.Empty(Check(Valid, PackValidationLevel.Deep, Environment(CodeEditor)).Diagnostics);

        const string bad = """
            Version 1.0
            Public Sub Main()
                Dim G As Character
                Set G = LoadCharacter("nobody")
                Set G = LoadCharacter("guide")
                G.Play "Dance"
                RaiseEvent Said(LoadResString("outro"))
            End Sub

            Event Said(ByVal Text As String)
            """;
        var result = Check(bad, PackValidationLevel.Deep, Environment(CodeEditor));
        Assert.Equal([("character-unresolved", 4), ("unknown-animation", 6), ("resource-unresolved", 7)], result.Diagnostics.Select(d => (d.Code, d.Line)));
        Assert.All(result.Diagnostics, d => Assert.Equal(PackSeverity.Error, d.Severity));
    }

    [Fact]
    public void AnInvalidInterfaceDescriptionIsAHostDiagnostic()
    {
        var result = Check(Valid, PackValidationLevel.Deep, Environment("""{"interface": "CodeEditor", "members": [{"name": "X", "kind": "macro"}]}"""));
        Assert.Contains(result.Diagnostics, d => d.Code == "interface-invalid" && d.Severity == PackSeverity.Error);
    }

    // ---------------------------------------------------------------- through CharacterPack.Validate (the mapping of CP §12.2)
    static byte[] Package(params (string Id, string Path, string Source, string[] Entries)[] scripts)
    {
        byte[] character = CharacterRuntime.Tests.RuntimeCharacter.Bytes();
        static string Sha(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));
        var files = new List<(string Path, byte[] Data)> { ("characters/guide.acs", character) };
        var scriptList = new JsonArray();
        foreach (var (id, path, source, entries) in scripts)
        {
            byte[] data = Encoding.UTF8.GetBytes(source);
            files.Add((path, data));
            scriptList.Add(new JsonObject { ["id"] = id, ["path"] = path, ["size"] = data.Length, ["sha256"] = Sha(data), ["entries"] = new JsonArray([.. entries.Select(e => (JsonNode)e)]) });
        }
        var manifest = new JsonObject
        {
            ["characterpack"] = "1.0", ["id"] = "org.example.bridge", ["version"] = "1.0.0", ["name"] = "Bridge",
            ["requires"] = new JsonObject { ["characterScript"] = "1.0" },
            ["characters"] = new JsonArray(new JsonObject { ["id"] = "guide", ["path"] = "characters/guide.acs", ["size"] = character.Length, ["sha256"] = Sha(character) }),
            ["scripts"] = scriptList,
        };
        var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, data) in files.Prepend((PackPaths.Manifest, Encoding.UTF8.GetBytes(manifest.ToJsonString()))))
            {
                using var s = zip.CreateEntry(path, CompressionLevel.Optimal).Open();
                s.Write(data);
            }
        return output.ToArray();
    }

    [Fact]
    public void ThePackMapsTheCheckerResult()
    {
        byte[] bytes = Package(
            ("good", "scripts/good.charscript", "Version 1.0\nPublic Sub Main()\n    Dim G As Character\n    Set G = LoadCharacter(\"guide\")\n    G.Play \"Wave\"\nEnd Sub\n", ["Main"]),
            ("ref", "scripts/ref.charscript", "Version 1.0\nPublic Sub Main()\n    Dim G As Character\n    Set G = LoadCharacter(\"robot\")\nEnd Sub\n", ["Main"]),
            ("static", "scripts/static.charscript", "Version 1.0\nPublic Sub Main()\n    Dim N As Long\n    N = \"text\"\nEnd Sub\n", ["Main"]),
            ("entries", "scripts/entries.charscript", "Version 1.0\nPublic Sub Start()\nEnd Sub\n", ["Main"]));
        var opened = CharacterPack.Open(bytes);
        Assert.True(opened.Succeeded, opened.Error?.ToString());
        using var pack = opened.Pack!;

        var content = pack.Validate(PackValidationLevel.Content, new ScriptPackChecker());
        Assert.Equal(PackValidationResult.Invalid, content.Result);
        Assert.Equal([("script-entries", "scripts/entries.charscript")], content.Diagnostics.Select(d => (d.Code, d.Path)));

        var deep = pack.Validate(PackValidationLevel.Deep, new ScriptPackChecker());
        var scriptDiagnostics = deep.Diagnostics.Where(d => d.Path.StartsWith("scripts/", StringComparison.Ordinal)).Select(d => (d.Code, d.Path, d.Detail))
            .OrderBy(d => d.Path, StringComparer.Ordinal).ThenBy(d => d.Code, StringComparer.Ordinal).ToArray();
        Assert.Equal([("script-entries", "scripts/entries.charscript", null), ("script-reference", "scripts/ref.charscript", "character-unresolved"),
            ("script-invalid", "scripts/static.charscript", "type-mismatch")], scriptDiagnostics);

        // An older checker (or none) leaves the scripts unchecked: at best valid-unchecked.
        var older = pack.Validate(PackValidationLevel.Content, new ScriptPackChecker(new PackVersion(0, 9)));
        Assert.Equal(4, older.Diagnostics.Count(d => d.Code == PackCodes.ScriptUnchecked));
        Assert.Equal(PackValidationResult.ValidUnchecked, older.Result);
    }
}
