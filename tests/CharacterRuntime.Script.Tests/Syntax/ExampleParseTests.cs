using CharacterRuntime.Script.Syntax;
using Xunit;
using static CharacterRuntime.Script.Tests.Syntax.SyntaxTestSupport;

namespace CharacterRuntime.Script.Tests.Syntax;

/// <summary>The 18 approved examples parse without diagnostics, reproduce their text exactly and have a stable canonical form.</summary>
public sealed class ExampleParseTests
{
    public static IEnumerable<object[]> Examples => ExampleNames();

    [Fact]
    public void AllEighteenExamplesArePresent() => Assert.Equal(18, ExampleNames().Count());

    [Theory, MemberData(nameof(Examples))]
    public void ExampleParsesWithoutDiagnostics(string name)
    {
        var result = CharacterScript.Parse(Example(name));
        Assert.True(result.Diagnostics.Count == 0, name + ": " + string.Join("\n", result.Diagnostics));
        Assert.True(result.Success);
    }

    [Theory, MemberData(nameof(Examples))]
    public void ExampleRoundTrips(string name)
    {
        string text = Example(name);
        var tree = CharacterScript.Parse(text).Tree!;
        Assert.Equal(text, tree.ToFullString());
        Assert.Equal(text, string.Concat(tree.Root.Tokens().Select(t => string.Concat(t.LeadingTrivia.Select(x => x.Text)) + t.Text)));
    }

    [Theory, MemberData(nameof(Examples))]
    public void ExampleStatementIdsAreThePreOrderIndex(string name)
    {
        var tree = CharacterScript.Parse(Example(name)).Tree!;
        for (int i = 0; i < tree.Statements.Count; i++) Assert.Equal(i, tree.Statements[i].StatementId);
        var starts = tree.Statements.Select(s => s.Span.Start).ToList();
        Assert.Equal(starts.Order().ToList(), starts);
    }

    [Theory, MemberData(nameof(Examples))]
    public void CanonicalFormIsIndependentOfLayoutTrivia(string name)
    {
        string text = Example(name);
        var a = CharacterScript.Parse(text).Tree!.ToCanonicalJson();
        var b = CharacterScript.Parse(text.Replace("\n", "\r\n")).Tree!.ToCanonicalJson();
        Assert.Equal(a, b);
        Assert.DoesNotContain("\"kind\":\"InvalidStatement\"", a);
    }
}
