using System.Diagnostics;
using System.Text;
using Xunit;
using Xunit.Abstractions;

namespace CharacterRuntime.Script.Tests.Binding;

/// <summary>The semantic model of CharacterScript.md §16.7 on the public SDK (the conformance group S17 covers the canonical results).</summary>
public sealed class SemanticModelTests(ITestOutputHelper output)
{
    static ScriptSemanticModel Analyze(string text, ScriptEnvironment? environment = null)
    {
        var parsed = CharacterScript.Parse(text);
        Assert.NotNull(parsed.Tree);
        return CharacterScript.Analyze(parsed.Tree!, environment);
    }

    static int At(ScriptSemanticModel model, string marker, int delta = 0)
    {
        int i = model.Tree.Text.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(i >= 0, marker);
        return i + delta;
    }

    const string Sample = """
        Version 1.0
        Dim Owl As Character
        Dim Count As Long
        Public Sub Main()
            Dim Local1 As String
            Set Owl = LoadCharacter("owl")
            count = Twice(3)
            Owl.Speak Mid$("abc", 2), Balloon:=True
        End Sub
        Private Function Twice(ByVal V As Long) As Long
            Twice = V * 2
        End Function
        """;

    [Fact]
    public void AModelBelongsToItsTreeAndAnEditedTextNeedsANewOne()
    {
        var first = Analyze(Sample);
        var second = Analyze(Sample.Replace("Dim Count As Long", "Dim Total As Long", StringComparison.Ordinal));
        Assert.Contains(first.Symbols, s => s.Name == "Count");
        Assert.DoesNotContain(second.Symbols, s => s.Name == "Count");
        // the old model still describes its own snapshot
        Assert.Equal("Count", first.SymbolAt(At(first, "count = "))!.Name);
        Assert.Null(second.SymbolAt(At(second, "count = ")));
        Assert.True(first.IsComplete && second.IsComplete);
        Assert.Contains(second.Diagnostics, d => d.Code == "unknown-name");
    }

    [Fact]
    public void QueriesAreSafeFromSeveralThreads()
    {
        var model = Analyze(Sample);
        var offsets = Enumerable.Range(0, model.Tree.Text.Length).ToArray();
        var expected = offsets.Select(o => model.SymbolAt(o)?.Name).ToArray();
        Parallel.For(0, 8, worker =>
        {
            for (int i = 0; i < offsets.Length; i++)
            {
                Assert.Equal(expected[i], model.SymbolAt(offsets[i])?.Name);
                _ = model.VisibleAt(offsets[i]);
                _ = model.SignatureAt(offsets[i]);
            }
        });
    }

    [Fact]
    public void SignaturesFindTheInnermostCallAndNamedArgumentsCountAsArguments()
    {
        var model = Analyze(Sample);
        var inner = model.SignatureAt(At(model, "\"abc\""))!;
        Assert.Equal("Mid$", inner.Callee.Name);
        Assert.Equal(0, inner.ArgumentIndex);
        var named = model.SignatureAt(At(model, "Balloon:="))!;
        Assert.Equal("Speak", named.Callee.Name);
        Assert.Equal(1, named.ArgumentIndex);
        Assert.Equal("Function Twice(ByVal V As Long) As Long", model.SymbolAt(At(model, "Twice(3)"))!.Signature);
    }

    [Fact]
    public void UndescribedInterfacesHaveNoMembers()
    {
        var model = Analyze("Version 1.0\nDim Ed As Editor\nPublic Sub Main()\nEnd Sub\n");
        Assert.Null(model.Members("Editor"));
        Assert.NotNull(model.Members("character"));                       // type names ignore case
        Assert.Equal("Editor", model.Symbols.Single(s => s.Name == "Ed").Type);
    }

    [Fact]
    public void AnalysisOfALargeDocumentIsFastAndQueriesReuseIt()
    {
        var text = new StringBuilder("Version 1.0\nDim Total As Long\n");
        for (int p = 0; p < 300; p++)
        {
            text.Append($"Private Sub P{p}(ByVal N As Long)\n    Dim I As Long\n    Dim S As String\n");
            for (int k = 0; k < 6; k++) text.Append($"    For I = 1 To N\n        Total = Total + I * {k}\n    Next\n");
            text.Append("    S = CStr(Total)\nEnd Sub\n");
        }
        string source = text.ToString();
        var parsed = CharacterScript.Parse(source);
        Assert.True(parsed.Success);
        _ = CharacterScript.Analyze(parsed.Tree!);                       // warm up
        var watch = Stopwatch.StartNew();
        var model = CharacterScript.Analyze(parsed.Tree!);
        long analyze = watch.ElapsedMilliseconds;
        watch.Restart();
        int found = 0;
        for (int i = 0; i < 1000; i++) found += model.VisibleAt(source.Length * i / 1000).Count + (model.SymbolAt(source.Length * i / 1000) is null ? 0 : 1);
        long queries = watch.ElapsedMilliseconds;
        output.WriteLine($"{source.Split('\n').Length} lines: analyze {analyze} ms, 1,000 visible+symbol queries {queries} ms");
        Assert.True(found > 0);
        Assert.True(analyze < 2000 && queries < 2000);
    }
}
