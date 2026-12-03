using CharacterRuntime.Script.Binding;
using Xunit;
using static CharacterRuntime.Script.Tests.Binding.BindingTestSupport;

namespace CharacterRuntime.Script.Tests.Binding;

/// <summary>Positions and follow-on rules settled by the first conformance triage (decisions H.1, I.3, I.5, I.6, I.7; CS §16.3).</summary>
public sealed class TriageTests
{
    static (string Code, int Line, int Column)[] Found(string script, ScriptEnvironment? environment = null) =>
        [.. Diagnostics(script, environment).Select(d => (d.Code, d.Span.StartLine, d.Span.StartColumn))];

    [Fact]
    public void BuiltinNamesAreDuplicateDeclarations() =>
        Assert.Equal([("duplicate-declaration", 2, 7)], Found("Const Pi As Double = 3.14\nPublic Sub Main()\nEnd Sub"));

    [Fact]
    public void NineDimensionsAtTheDeclaredNameWithoutFollowOns() =>
        Assert.Equal([("limit-exceeded", 3, 5)], Found("Public Sub Main()\nDim a(1, 1, 1, 1, 1, 1, 1, 1, 1) As Byte\na(0, 0, 0, 0, 0, 0, 0, 0, 0) = 1\nEnd Sub"));

    [Fact]
    public void ReDimWithNineDimensionsIsNotAStaticError() =>
        Assert.Empty(Found("Public Sub Main()\nDim a() As Byte\nReDim a(1, 1, 1, 1, 1, 1, 1, 1, 1)\nEnd Sub"));

    [Fact]
    public void SeventeenParametersAtTheProcedureHeader()
    {
        var parameters = string.Join(", ", Enumerable.Range(1, 17).Select(i => $"ByVal P{i} As Long"));
        Assert.Equal([("limit-exceeded", 2, 1)], Found($"Private Sub Many({parameters})\nEnd Sub"));
    }

    [Fact]
    public void LoopVariableAssignedThroughByRefAtTheArgument() =>
        Assert.Equal([("loop-variable-assigned", 6, 12)],
            Found("Public Sub Main()\nDim i As Long\nFor i = 1 To 3\n    Show i\n    Inc i\nNext\nEnd Sub\nPrivate Sub Inc(N As Long)\nN = N + 1\nEnd Sub\nPrivate Sub Show(N As Long)\nDim M As Long\nM = N\nEnd Sub"
                .Replace("    Inc i", "    Inc    i")));

    [Fact]
    public void MissingTypeGivesNoUnusedVariable() =>
        Assert.Equal([("missing-type", 4, 5)], Found("Public Sub Main()\nDim b As Long\nDim a, c As Long\nb = c\nEnd Sub"));

    [Fact]
    public void RecursiveTypeAtEveryFieldOfTheCycle()
    {
        Assert.Equal([("recursive-type", 4, 5)], Found("Private Type Node\n    Value As Long\n    Child As Node\nEnd Type\nPublic Sub Main()\nEnd Sub"));
        Assert.Equal([("recursive-type", 3, 5), ("recursive-type", 6, 5)],
            Found("Private Type Outer\n    Inner As Middle\nEnd Type\nPrivate Type Middle\n    Back As Outer\nEnd Type\nPublic Sub Main()\nEnd Sub"));
        // a field whose record merely contains a cycle is not on it
        Assert.Equal([("recursive-type", 7, 5)],
            Found("Private Type User\n    N As Node\nEnd Type\nPrivate Type Node\n    Value As Long\n    Child As Node\nEnd Type\nPublic Sub Main()\nEnd Sub"));
        Assert.Equal([("recursive-type", 3, 5)], Found("Private Type A\n    X(1 To 2) As A\nEnd Type\nPublic Sub Main()\nEnd Sub"));
    }

    [Fact]
    public void RecordOverTheCellLimitAtTheTypeNameAndOversizeField() =>
        Assert.Equal([("limit-exceeded", 2, 14), ("limit-exceeded", 6, 14), ("limit-exceeded", 7, 5)],
            Found("Private Type Big\n    A(1 To 600000) As Byte\n    B(1 To 600000) As Byte\nEnd Type\nPrivate Type Wide\n    C(1000000) As Byte\nEnd Type\nPublic Sub Main()\nEnd Sub"));

    [Fact]
    public void UnknownTypeNamesAreHostInterfaceTypes()
    {
        const string script = "Dim T As Terminal\nPublic Sub Main()\nT.Run\nEnd Sub\nPrivate Function Make() As Pointt\nEnd Function\nSub P(X As Gadget)\nEnd Sub";
        // without interface descriptions: unchecked, also as a function result type (decision J.1, J.2)
        Assert.DoesNotContain(Found(script), d => d.Code is "unknown-type" or "unknown-interface");
        Assert.Contains(Found(script), d => d.Code == "unchecked-member");
        // with a list, even an empty one: unknown-type at every undescribed type name
        Assert.Equal([("unknown-type", 2, 10), ("unknown-type", 6, 28), ("unknown-type", 8, 12)],
            Found(script, new ScriptEnvironment { Interfaces = [] }).Where(d => d.Code == "unknown-type"));
        Assert.Equal([("unknown-type", 6, 28)], Found(script, ExampleEnvironment).Where(d => d.Code == "unknown-type" && d.Line == 6));
    }

    [Fact]
    public void UnknownInterfaceIsForAHostObjectBindingWithAnUndescribedInterface()
    {
        var environment = new ScriptEnvironment { Interfaces = [CodeEditor], HostObjects = [new("editor", "CodeEditor"), new("term", "Terminal")] };
        Assert.Empty(Found("Dim E As CodeEditor\nPublic Sub Main()\nSet E = HostObject(\"editor\")\nEnd Sub", environment));
        Assert.Equal([("unknown-interface", 4, 20)],
            Found("Dim E As CodeEditor\nPublic Sub Main()\nSet E = HostObject(\"term\")\nEnd Sub", environment));
    }

    [Theory]
    [InlineData("Dim D As Double\nD = CDbl(\"1,5\")")]
    [InlineData("Dim D As Double\nD = 1 / 0")]
    [InlineData("Dim I As Integer\nI = 200 * 200")]
    [InlineData("Dim B As Byte\nB = 256")]
    [InlineData("Dim S As String\nS = Chr$(-1)")]
    [InlineData("Dim L As Long\nL = -(-2147483647 - 1)")]
    public void FailingConstantExpressionsOutsideConstantsRunAndFailAtRunTime(string statements)
    {
        Assert.Empty(MainCodes(statements));
        var value = ((BoundAssignment)MainStatements(statements)[0]).Value;
        Assert.Null(value.Constant);
        Assert.IsNotType<BoundError>(value);
    }

    [Theory]
    [InlineData("Const C As Double = CDbl(\"1,5\")")]
    [InlineData("Dim A(1 To CInt(40000)) As Long")]
    [InlineData("Sub P(Optional ByVal X As Integer = 200 * 200)\nEnd Sub")]
    public void FailingConstantsBoundsAndDefaultsAreConstantErrors(string declarations) => Assert.Contains("constant-error", Codes(declarations));
}
