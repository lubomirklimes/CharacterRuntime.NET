using CharacterRuntime.Script.Values;
using Xunit;

namespace CharacterRuntime.Script.Tests.Hosting;

/// <summary>Names and text at the host boundary (CharacterScript.md §4.2 <i>Names and case</i>, §6.1, §10): identifiers and interface
/// names are ASCII and compare ignoring ASCII case only — no Unicode case folding (dotless ı, long ſ, the Kelvin sign) ever matches an
/// ASCII name; binding names and ids are data matched exactly, any Unicode allowed; strings from the host are scalar sequences.</summary>
public sealed class NamesAndTextTests
{
    [Theory]
    [InlineData("""{"interface": "Edıtor", "members": []}""")]
    [InlineData("""{"interface": "Editor", "members": [{"name": "Lıne", "kind": "sub", "parameters": []}]}""")]
    [InlineData("""{"interface": "Editor", "events": [{"name": "RanK", "parameters": []}]}""")]
    [InlineData("""{"interface": "Editor", "members": [{"name": "Go", "kind": "sub", "parameters": [{"name": "ſpeed", "type": "Long"}]}]}""")]
    [InlineData("""{"interface": "Editor", "members": [{"name": "Go", "kind": "sub", "parameters": []}, {"name": "GO", "kind": "sub", "parameters": []}]}""")]
    public void InterfaceNamesAreIdentifiers(string json)
    {
        Assert.Null(ScriptInterfaceDescription.FromJson(json, out var diagnostics));
        Assert.Contains(diagnostics, d => d.Code == "interface-invalid");
    }

    [Fact]
    public void HostMembersMatchIgnoringAsciiCaseOnly()
    {
        var calc = new ScriptHostObject(Rig.Interface(Rig.CalcJson));
        calc.Method("ADD", c => c.Complete(ScriptValue.FromLong(1))).Property("count", () => ScriptValue.FromLong(0), _ => { });
        Assert.Throws<ArgumentException>(() => calc.Method("Ａdd", c => c.Complete()));      // fullwidth A
        Assert.Throws<ArgumentException>(() => calc.Method("Hınt", c => c.Complete()));     // dotless i
        Assert.Throws<ArgumentException>(() => calc.RaiseEvent("RANK", ScriptValue.FromLong(1)));
        calc.RaiseEvent("rAnG", ScriptValue.FromLong(1));
    }

    [Fact]
    public void EntryAndArgumentNamesMatchIgnoringAsciiCaseOnly()
    {
        using var rig = new Rig();
        var instance = rig.Create("""
            Event Out(ByVal S As String)
            Public Sub Main(ByVal Size As String)
                RaiseEvent Out(Size)
            End Sub
            """);
        Assert.Equal(["unknown-entry"], instance.Run("MAİN", [ScriptValue.FromString("x")]).Refusals);       // İ
        Assert.Equal(["unknown-entry"], instance.Run("maın", [ScriptValue.FromString("x")]).Refusals);       // ı
        Assert.Equal(["argument-missing", "argument-unknown"],
            instance.Run("main", null, new Dictionary<string, ScriptValue> { ["ſize"] = ScriptValue.FromString("x") }).Refusals);  // ſ
        Assert.True(instance.Run("mAiN", null, new Dictionary<string, ScriptValue> { ["sIZE"] = ScriptValue.FromString("Žluťoučký 😀") }).Succeeded);
        rig.Advance(0);
        Assert.Equal(["Out Žluťoučký 😀 @0"], rig.Raised);
    }

    [Fact]
    public void BindingNamesAreUnicodeAndMatchedExactly()
    {
        using var rig = new Rig();
        var bindings = new ScriptBindings();
        bindings.Characters["Sová 🦉"] = rig.Agent();
        var instance = rig.Create("""
            Event Out(ByVal S As String)
            Public Sub Main()
                Dim A As Character
                Set A = HostCharacter("Sová 🦉")
                RaiseEvent Out(A.Name & " " & CStr(Len(A.Name)))
            End Sub
            """, bindings);
        rig.Run(instance);
        rig.Advance(0);
        Assert.Equal(["Out Sová 🦉 6 @0"], rig.Raised);

        // another case of a non-ASCII letter, or of an ASCII one, is another name
        foreach (string name in new[] { "SOVÁ 🦉", "sová 🦉" })
        {
            var parsed = CharacterScript.Parse($"Version 1.0\nPublic Sub Main()\n    Dim A As Character\n    Set A = HostCharacter(\"{name}\")\nEnd Sub\n");
            var created = rig.Host.CreateInstance(parsed.Tree!, bindings);
            Assert.False(created.Succeeded);
            Assert.Equal(["host-object-missing"], created.Refusals);
        }
    }

    [Fact]
    public void ResourceIdsAndMediaTypesAreScalarSequences()
    {
        Assert.Throws<ArgumentException>(() => new ScriptResource("bad\uD800", "text/plain", () => default));
        Assert.Throws<ArgumentException>(() => new ScriptResource("ok", "text/plain\uDC00", () => default));
        Assert.Throws<ArgumentException>(() => new ScriptResource("\uDC00\uD800", "text/plain", () => default));
        _ = new ScriptResource("pozdrav-😀", "text/plain", () => default);
    }

    [Fact]
    public void ResourcePropertiesLongerThanTheStringLimitAre1060()
    {
        using var rig = new Rig();
        string longId = new('x', 70_000);
        var bindings = new ScriptBindings
        {
            Resolver = new ScriptResolver { Resources = id => new ScriptResource(id == "r" ? longId : "pozdrav-😀", "text/plain", () => "hi"u8.ToArray()) },
        };
        var instance = rig.Create("""
            Event Out(ByVal S As String)
            Public Sub Main()
                On Error Resume Next
                Dim R As Resource
                Set R = LoadResource("r")
                Dim N As Long
                N = Len(R.Name)
                RaiseEvent Out(CStr(N) & " " & CStr(Err.Number))
                Err.Clear
                Set R = LoadResource("s")
                RaiseEvent Out(R.Name & " " & CStr(Len(R.Name)) & " " & R.MediaType & " " & CStr(Err.Number))
            End Sub
            """, bindings);
        rig.Run(instance);
        rig.Advance(0);
        Assert.Equal(["Out 0 1060 @0", "Out pozdrav-😀 9 text/plain 0 @0"], rig.Raised);
    }

    [Fact]
    public void HostStringsWithUnpairedSurrogatesAreRefusedAtTheBoundary()
    {
        Assert.Throws<ArgumentException>(() => ScriptValue.FromString("a\uD83D"));
        Assert.Throws<ArgumentException>(() => ScriptValue.FromString("\uDE00a"));
        Assert.Equal(2, ScriptValue.FromString("😀").AsString.Length);
        // the source given as a string: an unpaired surrogate is invalid-encoding, also inside a string literal or a comment
        var parsed = CharacterScript.Parse("Version 1.0\nPublic Sub Main()\n    ' \uD800\nEnd Sub\n");
        Assert.False(parsed.Success);
        Assert.Contains(parsed.Diagnostics, d => d.Code == "invalid-encoding");
    }
}
