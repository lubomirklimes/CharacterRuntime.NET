using System.Text;
using CharacterRuntime.Script.Syntax;
using Xunit;
using static CharacterRuntime.Script.Tests.Syntax.SyntaxTestSupport;

namespace CharacterRuntime.Script.Tests.Syntax;

/// <summary>Every parse diagnostic code of CharacterScript.md §16.3, its position, and error recovery.</summary>
public sealed class ParseDiagnosticTests
{
    static string InMain(string statements) => "Public Sub InMain()\n" + statements + "\nEnd Sub\n";

    public static TheoryData<string, string> Cases => new()
    {
        { InMain("Dim X As Long\nX = 1 ~ 2"), "invalid-character" },
        { InMain("Dim X As String\nX = \"é\" & é"), "invalid-character" },
        { InMain("Dim X As String\nX = \"abc"), "unterminated-string" },
        { InMain("Dim X As Double\nX = 1.2.3"), "invalid-number" },
        { InMain("Dim X As Double\nX = 12abc"), "invalid-number" },
        { InMain("Dim X As Double\nX = 1E999"), "invalid-number" },
        { InMain("Dim X As Long\nX = &H123456789"), "invalid-number" },
        { InMain("Dim X As Long\nX = &HG"), "invalid-number" },
        { InMain("Dim X As Long\nX = &O77777777777"), "invalid-number" },
        { InMain("Dim X As Long\nX% = 1"), "type-suffix" },
        { InMain("Dim X As Long\nX = 1#"), "type-suffix" },
        { InMain("Dim X As String\nX = Foo$"), "type-suffix" },
        { InMain("Dim X As Long\nX = 1 +"), "unexpected-token" },
        { InMain("Dim " + new string('A', 256) + " As Long"), "unexpected-token" },
        { InMain("Dim Next As Long"), "reserved-word" },
        { InMain("GoSub There"), "not-supported" },
        { InMain("Dim X As Variant"), "not-supported" },
        { InMain("Dim O As New Character"), "not-supported" },
        { InMain("Resume"), "not-supported" },
        { InMain("Dim S As String * 5"), "not-supported" },
        { "Public X As Long\n", "not-supported" },
        { "Option Base 1\n", "not-supported" },
        { "Public Type T\nX As Long\nEnd Type\n", "not-supported" },
        { "Event E(X As Long)\n", "not-supported" },
        { "Event E(Optional ByVal X As Long)\n", "not-supported" },
        { InMain("Dim X As Double\nX = Rnd(1)"), "not-supported" },
        { InMain("Dim B As Boolean\nB = \"a\" Like \"b\""), "not-supported" },
        { InMain("Start: Sleep 1"), "label-not-alone" },
        { InMain("Dim C As Character\nC.Play(\"Wave\", True)"), "call-parentheses" },
        { InMain("If True Then If False Then Sleep 1"), "nested-single-line-if" },
        { InMain("If True Then\nSleep 1"), "block-mismatch" },
        { InMain("Sleep 1\nEnd If"), "block-mismatch" },
        { InMain("Dim I As Long, J As Long\nFor I = 1 To 2\nFor J = 1 To 2\nNext I\nNext J"), "block-mismatch" },
        { InMain("If True Then\nElse\nElseIf False Then\nEnd If"), "block-mismatch" },
        { "Public Sub InMain()\nSleep 1\n", "block-mismatch" },
        { "End Sub\n", "block-mismatch" },
    };

    [Theory, MemberData(nameof(Cases))]
    public void ReportsTheCode(string body, string code)
    {
        var result = Parse(body);
        Assert.Contains(code, result.Diagnostics.Select(d => d.Code));
        Assert.All(result.Diagnostics, d => Assert.Equal(ScriptDiagnosticCategory.Parse, d.Category));
        Assert.All(result.Diagnostics, d => Assert.True(d.IsError));
        Assert.False(result.Success);
        if (result.Tree is { } tree) Assert.Equal(PrefixedText(body), tree.ToFullString());
    }

    static string PrefixedText(string body) => "Version 1.0\n" + body;

    [Fact]
    public void MissingAndUnsupportedVersion()
    {
        Assert.Equal(["missing-version"], ParseCodes("Public Sub InMain()\nEnd Sub\n", addVersion: false));
        Assert.Equal(["missing-version"], ParseCodes("", addVersion: false));
        Assert.Equal(["unsupported-version"], ParseCodes("Version 2.0\nPublic Sub InMain()\nEnd Sub\n", addVersion: false));
        Assert.Equal(["unsupported-version"], ParseCodes("Version 1.1\n", addVersion: false));
        Assert.Empty(ParseCodes("' comment first\nVersion 1.0\n", addVersion: false));
        Assert.Empty(ParseCodes("version 1.0\n", addVersion: false));
    }

    [Theory]
    [InlineData("Version 0.0")]
    [InlineData("Version 0.9")]
    [InlineData("Version 00.5")]
    [InlineData("Version 2.0")]
    [InlineData("Version 1.1")]
    [InlineData("Version 1.00000000000000000001")]
    [InlineData("Version 100000000000000000001.0")]
    public void UnsupportedVersions(string line)
    {
        var result = CharacterScript.Parse(line + "\nPublic Sub Main()\nX = ~\nEnd Sub\n");
        var d = Assert.Single(result.Diagnostics);
        Assert.Equal("unsupported-version", d.Code);
        Assert.Equal((1, 9), (d.Span.StartLine, d.Span.StartColumn));   // the version number (§16.3)
        Assert.Null(result.Tree);
    }

    [Theory]
    [InlineData("Version 1.0", 1, 0)]
    [InlineData("Version 01.00", 1, 0)]
    [InlineData("Version 0000000000001.0000000000000", 1, 0)]
    public void SupportedVersions(string line, int major, int minor)
    {
        var tree = Assert.IsType<ScriptSyntaxTree>(CharacterScript.Parse(line + "\n").Tree);
        Assert.Empty(tree.Diagnostics);
        Assert.Equal((major, minor), (tree.Root.Version!.Major, tree.Root.Version.Minor));
    }

    [Theory]
    [InlineData("Version 1")]
    [InlineData("Version 1.")]
    [InlineData("Version .5")]
    [InlineData("Version 1.0E0")]
    [InlineData("Version \"1.0\"")]
    [InlineData("Version")]
    [InlineData("Version -1.0")]
    public void MalformedVersionLines(string line) => Assert.Equal(["unexpected-token"], ParseCodes(line + "\n", addVersion: false));

    [Fact]
    public void LoneCarriageReturnIsInvalidEverywhere()
    {
        Assert.Equal(["invalid-character"], ParseCodes(InMain("Dim S As String\nS = \"a\rb\"")));
        Assert.Equal(["invalid-character"], ParseCodes(InMain("Sleep 1 ' a\rb")));
        Assert.Equal(["invalid-character"], ParseCodes(InMain("Rem a\rb")));
        var d = Assert.Single(Parse(InMain("Sleep 1 ' a\rb")).Diagnostics);
        Assert.Equal((3, 12), (d.Span.StartLine, d.Span.StartColumn));
    }

    [Fact]
    public void LongIdentifiersAndContinuations()
    {
        Assert.Empty(ParseCodes(InMain("Dim " + new string('A', 255) + " As Long")));
        Assert.Equal(["unexpected-token"], ParseCodes(InMain("Dim " + new string('A', 256) + " As Long")));
        string Continued(int n) => "Dim X As Long\nX = 1" + string.Concat(Enumerable.Repeat(" _\n+ 1", n));
        Assert.Empty(ParseCodes(InMain(Continued(24))));
        var d = Assert.Single(Parse(InMain(Continued(25))).Diagnostics);
        Assert.Equal("line-too-long", d.Code);
        Assert.Equal((28, 1), (d.Span.StartLine, d.Span.StartColumn));   // column 1 of the line with the 25th continuation
        // a comment cannot be continued: the next line is a statement of its own
        Assert.Equal(["unexpected-token"], ParseCodes(InMain("Sleep 1 ' comment _\n+ 1")));
        // line length counts UTF-8 bytes of the physical line without its line end, reported at column 1
        var limits = ScriptLimits.Default with { MaxLineBytes = 20 };
        Assert.Empty(ParseCodes(InMain("Sleep 1 ' 1234567890").Replace("\n", "\r\n"), limits: limits));
        var tooLong = Assert.Single(Parse(InMain("Sleep 1 ' 12345678901"), limits: limits).Diagnostics);
        Assert.Equal(("line-too-long", 3, 1), (tooLong.Code, tooLong.Span.StartLine, tooLong.Span.StartColumn));
    }

    [Fact]
    public void LineAndDocumentLimits()
    {
        var limits = ScriptLimits.Default with { MaxLineBytes = 40, MaxScriptBytes = 200 };
        Assert.Contains("line-too-long", ParseCodes(InMain("Sleep 1 ' " + new string('x', 40)), limits: limits));
        Assert.Empty(ParseCodes(InMain("Sleep 1 ' " + new string('x', 28)), limits: limits));
        Assert.Equal(["document-too-large"], ParseCodes(InMain(new string('\n', 200)), limits: limits));
        var multiByte = InMain("Sleep 1 ' " + new string('é', 16));     // 32 UTF-8 bytes of comment: 42 > 40
        Assert.Contains("line-too-long", ParseCodes(multiByte, limits: limits));
        var continued = new StringBuilder("Dim X As Long\nX = 1");
        for (int i = 0; i < 25; i++) continued.Append(" _\n+ 1");
        Assert.Contains("line-too-long", ParseCodes(InMain(continued.ToString())));
    }

    [Fact]
    public void NestingLimits()
    {
        var limits = ScriptLimits.Default with { MaxBlockNesting = 3, MaxParallelNesting = 1 };
        string Ifs(int n) => string.Concat(Enumerable.Repeat("If True Then\n", n)) + "Sleep 1\n" + string.Concat(Enumerable.Repeat("End If\n", n));
        Assert.Empty(ParseCodes(InMain(Ifs(3)), limits: limits));
        Assert.Equal(["nesting-too-deep"], ParseCodes(InMain(Ifs(4)), limits: limits));
        const string nested = "Parallel\nBranch\nParallel\nBranch\nSleep 1\nBranch\nSleep 2\nEnd Parallel\nBranch\nSleep 3\nEnd Parallel";
        Assert.Equal(["nesting-too-deep"], ParseCodes(InMain(nested), limits: limits));
        // hostile nesting does not exhaust the stack
        Assert.Contains("nesting-too-deep", ParseCodes(InMain(Ifs(5000))));
    }

    [Fact]
    public void ExpressionLimits()
    {
        var limits = ScriptLimits.Default with { MaxExpressionDepth = 4, MaxExpressionNodes = 7 };
        Assert.Empty(ParseCodes(InMain("Dim X As Long\nX = 1 + 2 + 3"), limits: limits));
        Assert.Equal(["expression-too-complex"], ParseCodes(InMain("Dim X As Long\nX = ((((1))))"), limits: limits));
        Assert.Equal(["expression-too-complex"], ParseCodes(InMain("Dim X As Long\nX = 1 + 2 + 3 + 4 + 5"), limits: limits));
        // hostile depth (spread over continuation lines so that no physical line is too long) does not exhaust the stack
        string open = string.Join(" _\n", Enumerable.Repeat(new string('(', 900), 10)), close = string.Join(" _\n", Enumerable.Repeat(new string(')', 900), 10));
        Assert.Equal(["expression-too-complex"], ParseCodes(InMain("Dim X As Long\nX = " + open + " _\n1 _\n" + close)));
    }

    [Fact]
    public void Encoding()
    {
        var invalid = CharacterScript.Parse(new byte[] { (byte)'V', 0xC3, 0x28 });
        Assert.Equal("invalid-encoding", Assert.Single(invalid.Diagnostics).Code);
        Assert.Null(invalid.Tree);
        Assert.Equal((1, 2), (invalid.Diagnostics[0].Span.StartLine, invalid.Diagnostics[0].Span.StartColumn));
        var surrogate = CharacterScript.Parse("Version 1.0\n'\uD800\n");
        Assert.Equal("invalid-encoding", Assert.Single(surrogate.Diagnostics).Code);
        var bom = CharacterScript.Parse([0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes("Version 1.0\n")]);
        Assert.True(bom.Success);
        Assert.True(CharacterScript.Parse("\uFEFFVersion 1.0\n").Success);
    }

    [Fact]
    public void PositionsAreUtf16LineAndColumn()
    {
        var d = Assert.Single(Parse(InMain("Dim S As String\nS = \"😀\" ~")).Diagnostics);
        Assert.Equal("invalid-character", d.Code);
        Assert.Equal((4, 10), (d.Span.StartLine, d.Span.StartColumn));     // the emoji counts as two UTF-16 code units
        var text = "Version 1.0\r\n" + InMain("Sleep 1 ~");
        var crlf = Assert.Single(CharacterScript.Parse(text).Diagnostics);
        Assert.Equal((3, 9), (crlf.Span.StartLine, crlf.Span.StartColumn));
        Assert.Equal(text.IndexOf('~'), crlf.Span.Start);
    }

    [Fact]
    public void RecoveryContinuesWithTheNextLine()
    {
        var result = Parse(InMain("Dim X As Long\nX = 1 +\nX = ~\nGoSub A\nX = 2"));
        // at most one parse diagnostic per logical line (decision I.1): "X = ~" gives invalid-character only
        Assert.Equal(["unexpected-token", "invalid-character", "not-supported"], result.Diagnostics.Select(d => d.Code));
        var tree = result.Tree!;
        var main = (ProcedureDeclaration)tree.Root.Members[0];
        Assert.IsType<AssignmentStatement>(main.Body[^1]);
        Assert.Equal(3, main.Body.OfType<InvalidStatement>().Count());
    }

    static (string Code, int Line, int Column)[] Found(string body) =>
        [.. Parse(body).Diagnostics.Select(d => (d.Code, d.Span.StartLine, d.Span.StartColumn))];

    [Theory]
    [InlineData("Public Sub Main()\n    RaiseEvent Out(2 × 3)\nEnd Sub", "invalid-character", 3, 22)]
    [InlineData("Public Sub Main()\n    RaiseEvent Say(\"abc)\n    Sleep 1\nEnd Sub", "unterminated-string", 3, 20)]
    [InlineData("Public Sub Main()\n    Sleep 1 +\nEnd Sub", "unexpected-token", 3, 14)]
    [InlineData("Public Sub Main()\n    Sleep 1 _\n        ~ 2 ~\nEnd Sub", "invalid-character", 4, 9)]
    public void OneParseDiagnosticPerLogicalLine(string body, string code, int line, int column) =>
        Assert.Equal([(code, line, column)], Found(body));

    [Fact]
    public void AWrongBlockEndClosesTheInnermostBlock()
    {
        Assert.Equal([("block-mismatch", 6, 5)], Found("Public Sub Main()\n    Dim i As Long\n    For i = 1 To 2\n        Sleep i\n    Loop\nEnd Sub"));
        Assert.Equal([("block-mismatch", 5, 1)], Found("Public Sub Main()\nDim i As Long\nFor i = 1 To 2\nEnd If\nEnd Sub"));
        // Wend closes the If; Loop then closes the Do
        Assert.Equal([("block-mismatch", 6, 1)], Found("Public Sub Main()\nDo\nIf True Then\nSleep 1\nWend\nLoop\nEnd Sub"));
        // a missing end before End Sub is one diagnostic
        Assert.Equal([("block-mismatch", 5, 1)], Found("Public Sub Main()\nDo\nSleep 1\nEnd Sub"));
        // a block end with no open block
        Assert.Equal([("block-mismatch", 3, 1)], Found("Public Sub Main()\nLoop\nEnd Sub"));
    }

    [Fact]
    public void PublicTypeIsReportedOnceAtPublic()
    {
        var result = Parse("Public Type Point\n    X As Double\nEnd Type\nPublic Sub Main()\nEnd Sub\n");
        var d = Assert.Single(result.Diagnostics);
        Assert.Equal(("not-supported", 2, 1), (d.Code, d.Span.StartLine, d.Span.StartColumn));
        var type = Assert.IsType<TypeDeclaration>(result.Tree!.Root.Members[0]);
        Assert.False(type.IsPrivate);
        Assert.Single(type.Fields);
    }

    [Fact]
    public void DiagnosticsAreSortedAndCapped()
    {
        var body = new StringBuilder();
        for (int i = 0; i < 150; i++) body.Append("Sleep ~\n");
        var result = Parse(InMain(body.ToString()));
        Assert.Equal(100, result.Diagnostics.Count);
        Assert.Equal(result.Diagnostics.OrderBy(d => d.Span.Start), result.Diagnostics);
    }
}
