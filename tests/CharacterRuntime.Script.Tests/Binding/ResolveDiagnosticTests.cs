using Xunit;
using static CharacterRuntime.Script.Tests.Binding.BindingTestSupport;

namespace CharacterRuntime.Script.Tests.Binding;

/// <summary>Resolution against an environment (CharacterScript.md §16.3 resolve codes) and interface descriptions (host codes).</summary>
public sealed class ResolveDiagnosticTests
{
    const string Owl = "Dim Owl As Character\n";
    const string Editor = "Dim WithEvents Editor As CodeEditor\n";

    static ScriptEnvironment With(Func<ScriptEnvironment, ScriptEnvironment> change) => change(ExampleEnvironment);

    public static TheoryData<string, string> Cases => new()
    {
        { "character-unresolved", Owl + "Public Sub Main()\nSet Owl = LoadCharacter(\"nobody\")\nEnd Sub" },
        { "unknown-animation", Owl + "Public Sub Main()\nSet Owl = LoadCharacter(\"owl\")\nOwl.Play \"Dacne\"\nEnd Sub" },
        { "unknown-animation", Owl + "Const A As String = \"Da\"\nPublic Sub Main()\nSet Owl = LoadCharacter(\"owl\")\nOwl.Play A & \"cne\"\nEnd Sub" },
        { "unknown-animation", "Public Sub Main()\nDim C(2) As Character\nSet C(1) = LoadCharacter(\"owl\")\nWith C(1)\n.Play \"Nope\"\nEnd With\nEnd Sub" },
        { "unknown-state", Owl + "Public Sub Main()\nSet Owl = LoadCharacter(\"owl\")\nOwl.PlayState \"Flying\"\nEnd Sub" },
        { "resource-unresolved", "Public Sub Main()\nDim R As Resource\nSet R = LoadResource(\"missing\")\nEnd Sub" },
        { "resource-unresolved", "Public Sub Main()\nDim S As String\nS = LoadResString(\"missing\")\nEnd Sub" },
        { "resource-type", "Public Sub Main()\nDim S As String\nS = LoadResString(\"intro-audio\")\nEnd Sub" },
        { "resource-type", Owl + "Public Sub Main()\nDim R As Resource\nSet R = LoadResource(\"welcome-text\")\nOwl.Speak \"Hi\", Audio:=R\nEnd Sub" },
        { "host-object-missing", Editor + "Public Sub Main()\nSet Editor = HostObject(\"terminal\")\nEnd Sub" },
        { "host-object-missing", Owl + "Public Sub Main()\nSet Owl = HostCharacter(\"narrator\")\nEnd Sub" },

        { "type-mismatch", Editor + "Public Sub Main()\nDim N As Long\nWait For Editor.RunFinished(N)\nEnd Sub" },
        { "unknown-member", Editor + "Public Sub Main()\nEditor.Compile\nEnd Sub" },
        { "unknown-member", Editor + "Private Sub Editor_Saved()\nEnd Sub" },
        { "read-only", Editor + "Public Sub Main()\nEditor.CurrentLine = 3\nEnd Sub" },
        { "handler-signature", Editor + "Private Sub Editor_LineChanged(ByVal Line As Integer)\nEnd Sub" },
        { "handler-signature", Editor + "Private Sub Editor_LineChanged(Line As Long)\nEnd Sub" },
        { "type-mismatch", Editor + "Public Sub Main()\nEditor.HighlightLine \"one\"\nEnd Sub" },
        { "missing-argument", Editor + "Public Sub Main()\nEditor.ShowHint\nEnd Sub" },
    };

    [Theory, MemberData(nameof(Cases))]
    public void Reports(string code, string script) => Assert.Contains(code, Codes(script, ExampleEnvironment));

    [Fact]
    public void ResolveCodesHaveTheResolveCategory()
    {
        var d = Assert.Single(Diagnostics(Owl + "Public Sub Main()\nSet Owl = LoadCharacter(\"nobody\")\nEnd Sub", ExampleEnvironment));
        Assert.Equal(ScriptDiagnosticCategory.Resolve, d.Category);
        Assert.Equal((4, 25), (d.Span.StartLine, d.Span.StartColumn));
    }

    [Fact]
    public void InvalidAndUnplayableNames()
    {
        var env = With(e => new ScriptEnvironment
        {
            Characters = [new("owl", ["Wave", "Fly"], ["Idling", "Hiding"]) { UnavailableAnimations = ["Fly"], UnusableStates = ["Hiding"] }, new("broken", [], []) { IsInvalid = true }],
            Resources = e.Resources, Interfaces = e.Interfaces, HostCharacters = e.HostCharacters, HostObjects = e.HostObjects,
        });
        Assert.Contains("character-invalid", Codes(Owl + "Public Sub Main()\nSet Owl = LoadCharacter(\"broken\")\nEnd Sub", env));
        Assert.Contains("unavailable-animation", Codes(Owl + "Public Sub Main()\nSet Owl = LoadCharacter(\"owl\")\nOwl.Play \"fly\"\nEnd Sub", env));
        Assert.Contains("state-unusable", Codes(Owl + "Public Sub Main()\nSet Owl = LoadCharacter(\"owl\")\nOwl.PlayState \"Hiding\"\nEnd Sub", env));
        Assert.Empty(Codes(Owl + "Public Sub Main()\nSet Owl = LoadCharacter(\"owl\")\nOwl.Play \"WAVE\"\nEnd Sub", env));
    }

    [Fact]
    public void InterfaceMismatch()
    {
        var other = ScriptInterfaceDescription.FromJson("""{ "interface": "Terminal", "members": [], "events": [] }""", out _)!;
        var env = With(e => new ScriptEnvironment { Interfaces = [CodeEditor, other], HostObjects = [new("editor", "Terminal")] });
        Assert.Contains("interface-mismatch", Codes(Editor + "Public Sub Main()\nSet Editor = HostObject(\"editor\")\nEnd Sub", env));
    }

    [Fact]
    public void ComputedNamesAreUncheckedWarnings()
    {
        var diagnostics = Diagnostics(Owl + "Public Sub Main()\nDim N As String\nN = \"Wave\"\nSet Owl = LoadCharacter(\"owl\")\nOwl.Play N\nEnd Sub", ExampleEnvironment);
        var d = Assert.Single(diagnostics);
        Assert.Equal(("unchecked-name", ScriptDiagnosticSeverity.Warning), (d.Code, d.Severity));
    }

    [Theory]
    [InlineData("Sub Pick(C As Character)\nC.Play \"Nope\"\nEnd Sub\nPublic Sub Main()\nSet Owl = LoadCharacter(\"owl\")\nPick Owl\nEnd Sub")]
    [InlineData("Public Sub Main()\nSet Owl = HostCharacter(\"guide\")\nOwl.Play \"Nope\"\nEnd Sub")]
    [InlineData("Public Sub Main()\nIf Rnd < 0.5 Then Set Owl = LoadCharacter(\"owl\") Else Set Owl = HostCharacter(\"guide\")\nOwl.Play \"Nope\"\nEnd Sub")]
    public void NamesAreCheckedOnlyWhenTheCharacterIsKnown(string body) => Assert.Empty(Codes(Owl + body, ExampleEnvironment));

    [Fact]
    public void AnimationMissingInOneOfSeveralCandidatesIsNotAnError()
    {
        var env = new ScriptEnvironment { Characters = [new("owl", ["Wave"], []), new("fox", ["Jump"], [])] };
        Assert.Empty(Codes(Owl + "Public Sub Main()\nIf Rnd < 0.5 Then Set Owl = LoadCharacter(\"owl\") Else Set Owl = LoadCharacter(\"fox\")\nOwl.Play \"Wave\"\nEnd Sub", env));
        Assert.Contains("unknown-animation", Codes(Owl + "Public Sub Main()\nIf Rnd < 0.5 Then Set Owl = LoadCharacter(\"owl\") Else Set Owl = LoadCharacter(\"fox\")\nOwl.Play \"Sit\"\nEnd Sub", env));
    }

    [Fact]
    public void NothingIsResolvedWithoutTheEnvironmentMember()
    {
        Assert.Empty(Codes(Owl + "Public Sub Main()\nSet Owl = LoadCharacter(\"nobody\")\nOwl.Play \"Nope\"\nDim S As String\nS = LoadResString(\"x\")\nSet Owl = HostCharacter(\"x\")\nEnd Sub", new ScriptEnvironment()));
    }

    [Fact]
    public void UncheckedHostMembersAreNeverValid()
    {
        var tree = CharacterScript.Parse("Version 1.0\n" + Editor + "Public Sub Main()\nSet Editor = HostObject(\"editor\")\nEditor.HighlightLine 1\nEnd Sub\n").Tree!;
        Assert.Equal(["unchecked-member"], CharacterScript.Validate(tree).Select(d => d.Code));
        Assert.False(CharacterScript.Bind(tree, null, out _).IsExecutable);
        Assert.True(CharacterScript.Bind(tree, ExampleEnvironment, out _).IsExecutable);
    }

    [Theory]
    [InlineData("""{ "interface": "X", "members": [ { "name": "M", "kind": "sub", "parameters": [ { "name": "A", "type": "Long", "byRef": true } ] } ], "events": [] }""")]
    [InlineData("""{ "interface": "X", "members": [ { "name": "M", "kind": "sub", "parameters": [ { "name": "A", "type": "Character" } ] } ], "events": [] }""")]
    [InlineData("""{ "interface": "X", "members": [ { "name": "M", "kind": "sub", "parameters": [] }, { "name": "m", "kind": "sub", "parameters": [] } ], "events": [] }""")]
    [InlineData("""{ "interface": "X", "members": [], "events": [], "extra": 1 }""")]
    [InlineData("""{ "interface": "X", "members": [ { "name": "P", "kind": "property", "type": "Long", "access": "write" } ], "events": [] }""")]
    [InlineData("""not json""")]
    [InlineData("""{ "interface": "X", "interface": "Y", "members": [], "events": [] }""")]
    [InlineData("""{ "interface": "X", "members": [ { "name": "M", "kind": "sub", "kind": "function", "returns": "Long", "parameters": [] } ], "events": [] }""")]
    public void InvalidInterfaceDescriptions(string json)
    {
        Assert.Null(ScriptInterfaceDescription.FromJson(json, out var diagnostics));
        Assert.All(diagnostics, d => Assert.Equal(("interface-invalid", ScriptDiagnosticCategory.Host), (d.Code, d.Category)));
        Assert.NotEmpty(diagnostics);
    }

    [Fact]
    public void InterfaceWithSeventeenParametersIsInvalid()
    {
        var parameters = string.Join(", ", Enumerable.Range(1, 17).Select(i => $$"""{ "name": "P{{i}}", "type": "Long" }"""));
        Assert.Null(ScriptInterfaceDescription.FromJson($$"""{ "interface": "X", "members": [ { "name": "M", "kind": "sub", "parameters": [ {{parameters}} ] } ], "events": [] }""", out var diagnostics));
        Assert.Contains(diagnostics, d => d.Code == "interface-invalid");
    }
}
