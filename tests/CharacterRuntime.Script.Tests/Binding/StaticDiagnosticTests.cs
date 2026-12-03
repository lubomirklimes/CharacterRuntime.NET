using Xunit;
using static CharacterRuntime.Script.Tests.Binding.BindingTestSupport;

namespace CharacterRuntime.Script.Tests.Binding;

/// <summary>Every static diagnostic code of CharacterScript.md §16.3, each with a script that produces it.</summary>
public sealed class StaticDiagnosticTests
{
    const string N = "\n";
    const string Proc = "Sub P(X As Long)\nEnd Sub\n";
    const string Owl = "Dim Owl As Character\n";

    public static TheoryData<string, string> Cases => new()
    {
        { "missing-type", "Dim A, B As Long\nPublic Sub Main()\nA = 1: B = 1\nEnd Sub" },
        { "missing-type", "Sub P(X)\nEnd Sub" },
        { "missing-type", "Function F() \nEnd Function" },
        { "missing-type", "Const C = 1" },
        { "duplicate-declaration", "Dim A As Long\nDim A As Long" },
        { "duplicate-declaration", "Sub A()\nEnd Sub\nDim A As Long" },
        { "duplicate-declaration", "Public Sub Main()\nDim X As Long\nDim X As Long\nX = 1\nEnd Sub" },
        { "duplicate-declaration", "Sub P(A As Long, A As Long)\nEnd Sub" },
        { "duplicate-declaration", "Type T\nX As Long\nX As Long\nEnd Type" },
        { "duplicate-declaration", "Public Sub Main()\nOn Error GoTo L\nL:\nL:\nEnd Sub" },
        { "shadowed-name", "Dim A As Long\nPublic Sub Main()\nDim A As Long\nA = 1\nEnd Sub" },
        { "shadowed-name", "Dim A As Long\nSub P(A As Long)\nEnd Sub" },
        { "duplicate-declaration", "Dim Len As Long" },
        { "duplicate-declaration", "Public Sub Main()\nDim Pi As Double\nEnd Sub" },
        { "duplicate-declaration", "Const Pi As Double = 3.14" },
        { "duplicate-declaration", "Type Character\nX As Long\nEnd Type" },
        { "unknown-name", "Public Sub Main()\nX = 1\nEnd Sub" },
        { "unknown-name", "Public Sub Main()\nNowhere 1\nEnd Sub" },
        { "unknown-name", "Public Sub Main()\nRaiseEvent Done()\nEnd Sub" },
        { "unknown-name", "Public Sub Main()\nDim Y As Long\nY = Z + 1\nEnd Sub" },
        { "unknown-member", Owl + "Public Sub Main()\nOwl.Fly\nEnd Sub" },
        { "unknown-member", "Type T\nX As Long\nEnd Type\nPublic Sub Main()\nDim V As T\nV.Y = 1\nEnd Sub" },
        { "unknown-member", "Public Sub Main()\nErr.Reset\nEnd Sub" },
        { "unknown-member", "Dim WithEvents Owl As Character\nPrivate Sub Owl_Clack()\nEnd Sub" },
        { "unknown-member", "Dim WithEvents Owl As Character\nPublic Sub Main()\nWait For Owl.Clack\nEnd Sub" },
        { "unknown-type", "Dim A As Long\nDim B As A" },
        { "unknown-type", "Sub P()\nEnd Sub\nDim B As P" },
        { "type-mismatch", "Public Sub Main()\nDim S As String\nS = 1\nEnd Sub" },
        { "type-mismatch", "Public Sub Main()\nDim S As Long\nS = \"1\"\nEnd Sub" },
        { "type-mismatch", "Public Sub Main()\nDim B As Boolean\nB = 1\nEnd Sub" },
        { "type-mismatch", "Public Sub Main()\nIf 1 Then Sleep 1\nEnd Sub" },
        { "type-mismatch", "Public Sub Main()\nDim S As String\nS = \"a\" + 1\nEnd Sub" },
        { "type-mismatch", "Public Sub Main()\nDim B As Boolean\nB = True < False\nEnd Sub" },
        { "type-mismatch", "Public Sub Main()\nDim B As Boolean\nB = True And 1\nEnd Sub" },
        { "type-mismatch", Owl + "Public Sub Main()\nDim B As Boolean\nB = Owl = Owl\nEnd Sub" },
        { "type-mismatch", "Type T\nX As Long\nEnd Type\nPublic Sub Main()\nDim A As T, B As T, C As Boolean\nC = A = B\nEnd Sub" },
        { "type-mismatch", Owl + "Dim R As Resource\nPublic Sub Main()\nDim B As Boolean\nB = Owl Is R\nEnd Sub" },
        { "type-mismatch", "Public Sub Main()\nDim X As Long\nX = Len(5)\nEnd Sub" },
        { "type-mismatch", "Public Sub Main()\nDim X As Long\nFor X = 1 To \"3\"\nNext\nEnd Sub" },
        { "type-mismatch", "Dim X As Long\nPublic Sub Main()\nFor X = 1 To 3\nNext\nEnd Sub" },
        { "type-mismatch", "Public Sub Main()\nDim S As String\nFor S = 1 To 3\nNext\nEnd Sub" },
        { "type-mismatch", "Public Sub Main()\nSelect Case True\nCase Is < False\nEnd Select\nEnd Sub" },
        { "type-mismatch", "Public Sub Main()\nSelect Case 1\nCase \"a\"\nEnd Select\nEnd Sub" },
        { "type-mismatch", Owl + "Public Sub Main()\nSet Owl = HostObject(\"editor\")\nEnd Sub" },
        { "type-mismatch", "Sub P()\nEnd Sub\nPublic Sub Main()\nDim X As Long\nX = P\nEnd Sub" },
        { "type-mismatch", "Public Sub Main()\nDim X As Long\nX(1) = 2\nEnd Sub" },
        { "type-mismatch", "Public Sub Main()\nDim X As Long\nWith X\nEnd With\nEnd Sub" },
        { "type-mismatch", "Type T\nX As Long\nEnd Type\nFunction F() As T\nEnd Function\nPublic Sub Main()\nWith F()\nEnd With\nEnd Sub" },
        { "type-mismatch", "Dim Owl As Character\nPublic Sub Main()\nWait For Owl.Click\nEnd Sub" },
        { "type-mismatch", "Dim WithEvents X As Long" },
        { "type-mismatch", "Dim WithEvents R As Resource" },
        { "type-mismatch", "Event E(ByVal O As Character)" },
        { "type-mismatch", "Const C As Character = 1" },
        { "type-mismatch", "Sub P(Optional O As Character = 1)\nEnd Sub" },
        { "type-mismatch", "Public Sub Main()\nDim X As Long\nUnload X\nEnd Sub" },
        { "type-mismatch", "Public Sub Main()\nDim X As Long\nReDim X(3)\nEnd Sub" },
        { "type-mismatch", "Public Sub Main()\nDim X As Long\nErase X\nEnd Sub" },
        { "type-mismatch", "Public Sub Main()\nDim A() As Long\nReDim A(3) As Integer\nEnd Sub" },
        { "type-mismatch", "Public Sub Main()\nDim A() As Long, B() As Integer\nA = B\nEnd Sub" },
        { "too-many-arguments", "Dim WithEvents Bee As Character\nPublic Sub Main()\nDim N As Long\nWait For Bee.Click(N)\nEnd Sub" },
        { "type-mismatch", "Public Sub Main()\nDim X As Long\nX = Err\nEnd Sub" },
        { "type-mismatch", "Public Sub Main()\nDim X As Double\nX = -\"a\"\nEnd Sub" },
        { "type-mismatch", "Public Sub Main()\nDim X As Long\nX = Not \"a\"\nEnd Sub" },
        { "type-mismatch", "Public Sub Main()\nDim A(2) As Long, X As Long\nX = A\nEnd Sub" },
        { "byref-type-mismatch", Proc + "Public Sub Main()\nDim I As Integer\nP I\nEnd Sub" },
        { "byref-type-mismatch", "Sub P(A() As Long)\nEnd Sub\nPublic Sub Main()\nDim B() As Integer\nP B\nEnd Sub" },
        { "byref-type-mismatch", "Sub P(A() As Long)\nEnd Sub\nPublic Sub Main()\nDim B As Long\nP B\nEnd Sub" },
        { "array-byval", "Sub P(ByVal A() As Long)\nEnd Sub" },
        { "record-byval", "Type T\nX As Long\nEnd Type\nSub P(ByVal V As T)\nEnd Sub" },
        { "array-fixed", "Dim A(3) As Long\nDim B() As Long\nPublic Sub Main()\nA = B\nEnd Sub" },
        { "redim-fixed", "Dim A(3) As Long\nPublic Sub Main()\nReDim A(5)\nEnd Sub" },
        { "index-count", "Dim A(3) As Long\nPublic Sub Main()\nA(1, 2) = 0\nEnd Sub" },
        { "index-count", "Type T\nC(1 To 4) As Long\nEnd Type\nPublic Sub Main()\nDim V As T\nV.C(1, 1) = 0\nEnd Sub" },
        { "recursive-type", "Type A\nX As B\nEnd Type\nType B\nY As A\nEnd Type" },
        { "recursive-type", "Type A\nX(1) As A\nEnd Type" },
        { "set-required", Owl + "Public Sub Main()\nOwl = Nothing\nEnd Sub" },
        { "set-not-allowed", "Public Sub Main()\nDim X As Long\nSet X = 1\nEnd Sub" },
        { "set-not-allowed", Owl + "Public Sub Main()\nSet Owl.Left = 1\nEnd Sub" },
        { "read-only", "Const C As Long = 1\nPublic Sub Main()\nC = 2\nEnd Sub" },
        { "read-only", Owl + "Public Sub Main()\nOwl.Name = \"x\"\nEnd Sub" },
        { "read-only", "Public Sub Main()\nErr.Number = 5\nEnd Sub" },
        { "read-only", "Public Sub Main()\nPi = 3\nEnd Sub" },
        { "loop-variable-assigned", "Public Sub Main()\nDim I As Long\nFor I = 1 To 3\nI = 2\nNext\nEnd Sub" },
        { "loop-variable-assigned", "Sub Bump(N As Long)\nN = N + 1\nEnd Sub\nPublic Sub Main()\nDim I As Long\nFor I = 1 To 3\nBump I\nNext\nEnd Sub" },
        { "loop-variable-assigned", "Sub Bump(N As Long)\nTwice N\nEnd Sub\nSub Twice(M As Long)\nM = M * 2\nEnd Sub\nPublic Sub Main()\nDim I As Long\nFor I = 1 To 3\nBump I\nNext\nEnd Sub" },
        { "loop-variable-assigned", "Public Sub Main()\nDim I As Long\nFor I = 1 To 3\nFor I = 1 To 2\nNext\nNext\nEnd Sub" },
        { "invalid-exit", "Public Sub Main()\nExit Do\nEnd Sub" },
        { "invalid-exit", "Public Sub Main()\nExit Function\nEnd Sub" },
        { "invalid-exit", "Function F() As Long\nExit Sub\nEnd Function" },
        { "invalid-exit", "Public Sub Main()\nWhile True\nExit Do\nWend\nEnd Sub" },
        { "invalid-exit", "Public Sub Main()\nDo\nParallel\nBranch\nExit Do\nBranch\nSleep 1\nEnd Parallel\nLoop\nEnd Sub" },
        { "invalid-exit", "Public Sub Main()\nParallel\nBranch\nExit Sub\nBranch\nSleep 1\nEnd Parallel\nEnd Sub" },
        { "invalid-entry", "Public Function F() As Long\nEnd Function" },
        { "invalid-entry", "Public Sub Main(C As Character)\nEnd Sub" },
        { "invalid-entry", "Public Sub Main(A() As Long)\nEnd Sub" },
        { "unknown-label", "Public Sub Main()\nOn Error GoTo Nowhere\nEnd Sub" },
        { "unknown-label", "Public Sub Main()\nOn Error GoTo L\nIf True Then\nL:\nEnd If\nEnd Sub" },
        { "unknown-label", "Public Sub Main()\nOn Error GoTo L\nParallel\nBranch\nL:\nSleep 1\nBranch\nSleep 1\nEnd Parallel\nEnd Sub" },
        { "missing-argument", Proc + "Public Sub Main()\nP\nEnd Sub" },
        { "missing-argument", Owl + "Public Sub Main()\nOwl.Play\nEnd Sub" },
        { "missing-argument", "Public Sub Main()\nDim S As String\nS = Left$(S)\nEnd Sub" },
        { "missing-argument", "Public Sub Main()\nErr.Raise\nEnd Sub" },
        { "unknown-argument", Proc + "Public Sub Main()\nP Y:=1\nEnd Sub" },
        { "unknown-argument", "Public Sub Main()\nDim S As String\nS = Left$(S, Length:=1)\nEnd Sub" },
        { "unknown-argument", "Public Sub Main()\nRandomize Seed:=1\nEnd Sub" },
        { "unknown-argument", "Public Sub Main()\nErr.Raise Number:=5\nEnd Sub" },
        { "duplicate-argument", Proc + "Public Sub Main()\nP 1, X:=2\nEnd Sub" },
        { "duplicate-argument", Owl + "Public Sub Main()\nOwl.Play Animation:=\"a\", Animation:=\"b\"\nEnd Sub" },
        { "too-many-arguments", Proc + "Public Sub Main()\nP 1, 2\nEnd Sub" },
        { "too-many-arguments", Owl + "Public Sub Main()\nOwl.Stop 1\nEnd Sub" },
        { "too-many-arguments", "Public Sub Main()\nDim X As Double\nX = Sqr(1, 2)\nEnd Sub" },
        { "too-many-arguments", "Public Sub Main()\nDim X As Double\nX = Pi(1)\nEnd Sub" },
        { "dynamic-name", Owl + "Public Sub Main()\nDim N As String\nN = \"owl\"\nSet Owl = LoadCharacter(N)\nEnd Sub" },
        { "dynamic-name", "Public Sub Main()\nDim S As String, N As String\nS = LoadResString(N)\nEnd Sub" },
        { "with-required", Owl + "Public Sub Main()\n.Show\nEnd Sub" },
        { "with-required", "Public Sub Main()\nDim X As Long\nX = .Left\nEnd Sub" },
        { "handler-signature", "Dim WithEvents Owl As Character\nPrivate Sub Owl_Click(X As Long)\nEnd Sub" },
        { "handler-signature", "Dim WithEvents Owl As Character\nPublic Sub Owl_Click()\nEnd Sub" },
        { "handler-signature", "Dim WithEvents Owl As Character\nPrivate Function Owl_Click() As Long\nEnd Function" },
        { "event-observed-twice", "Dim WithEvents Owl As Character\nPrivate Sub Owl_Click()\nEnd Sub\nPublic Sub Main()\nWait For Owl.Click\nEnd Sub" },
        { "event-observed-twice", "Dim WithEvents Owl As Character\nPublic Sub Main()\nParallel\nBranch\nWait For Owl.Click\nBranch\nWait For Owl.Click\nEnd Parallel\nEnd Sub" },
        { "character-conflict", Owl + "Public Sub Main()\nParallel\nBranch\nOwl.Show\nBranch\nOwl.Hide\nEnd Parallel\nEnd Sub" },
        { "character-conflict", Owl + "Sub Greet()\nOwl.Speak \"Hi\"\nEnd Sub\nPublic Sub Main()\nParallel\nBranch\nGreet\nBranch\nOwl.Left = 3\nEnd Parallel\nEnd Sub" },
        { "character-conflict", Owl + "Sub Greet(C As Character)\nC.Speak \"Hi\"\nEnd Sub\nPublic Sub Main()\nParallel\nBranch\nGreet Owl\nBranch\nOwl.DismissBalloon\nEnd Parallel\nEnd Sub" },
        { "branch-assignment", "Dim N As Long\nPublic Sub Main()\nParallel\nBranch\nN = 1\nBranch\nN = 2\nEnd Parallel\nEnd Sub" },
        { "branch-assignment", "Public Sub Main()\nDim A(3) As Long\nParallel\nBranch\nA(1) = 1\nBranch\nErase A\nEnd Parallel\nEnd Sub" },
        { "branch-assignment", "Sub Count()\nStatic N As Long\nN = N + 1\nEnd Sub\nPublic Sub Main()\nParallel\nBranch\nCount\nBranch\nCount\nEnd Parallel\nEnd Sub" },
        { "branch-assignment", "Sub Bump(X As Long)\nX = X + 1\nEnd Sub\nPublic Sub Main()\nDim N As Long\nParallel\nBranch\nBump N\nBranch\nN = 5\nEnd Parallel\nEnd Sub" },
        { "invalid-in-branch", "Public Sub Main()\nParallel\nBranch\nDoEvents\nBranch\nSleep 1\nEnd Parallel\nEnd Sub" },
        { "invalid-in-branch", "Sub Quit()\nEnd\nEnd Sub\nPublic Sub Main()\nParallel\nBranch\nQuit\nBranch\nSleep 1\nEnd Parallel\nEnd Sub" },
        { "invalid-doevents", "Dim WithEvents Owl As Character\nPrivate Sub Owl_Click()\nDoEvents\nEnd Sub" },
        { "invalid-doevents", "Dim WithEvents Owl As Character\nSub Pump()\nDoEvents\nEnd Sub\nPrivate Sub Owl_Click()\nPump\nEnd Sub" },
        { "constant-required", "Dim N As Long\nConst C As Long = N" },
        { "constant-required", "Public Sub Main()\nDim N As Long\nDim A(N) As Long\nA(0) = 1\nEnd Sub" },
        { "constant-required", "Sub P(Optional X As Long = Rnd)\nEnd Sub" },
        { "constant-required", "Const C As String = UCase$(\"a\")" },
        { "constant-error", "Const C As Integer = 200 * 200" },
        { "constant-error", "Const C As Byte = 256" },
        { "constant-error", "Const A As Long = B\nConst B As Long = A" },
        { "constant-error", "Dim A(5 To 1) As Long" },
        { "constant-error", "Sub P(Optional ByVal X As Byte = 300)\nEnd Sub" },
        { "constant-error", "Const S As String = Chr$(-1)" },
        { "limit-exceeded", "Dim A(1, 1, 1, 1, 1, 1, 1, 1, 1) As Long" },
        { "limit-exceeded", "Dim A(1000000) As Long" },
        { "limit-exceeded", "Dim A(999999) As Long\nDim B(1) As Long" },
        { "limit-exceeded", "Type T\nA(999999) As Long\nB(1) As Long\nEnd Type" },
        { "limit-exceeded", "Sub P(A As Long, B As Long, C As Long, D As Long, E As Long, F As Long, G As Long, H As Long, I As Long, J As Long, K As Long, L As Long, M As Long, N As Long, O As Long, Q As Long, R As Long)\nEnd Sub" },
        { "limit-exceeded", "Public Sub Main()\nParallel\nBranch\nBranch\nBranch\nBranch\nBranch\nBranch\nBranch\nBranch\nBranch\nEnd Parallel\nEnd Sub" },
        { "limit-exceeded", "Dim E As CodeEditor\nPublic Sub Main()\nE.Run 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17\nEnd Sub" },
    };

    [Theory, MemberData(nameof(Cases))]
    public void Reports(string code, string script) => Assert.Contains(code, Codes(script));

    public static TheoryData<string, string> Warnings => new()
    {
        { "unreachable-code", "Public Sub Main()\nExit Sub\nSleep 1\nEnd Sub" },
        { "unreachable-code", "Public Sub Main()\nEnd\nSleep 1\nEnd Sub" },
        { "unused-variable", "Public Sub Main()\nDim X As Long\nEnd Sub" },
        { "unused-variable", "Dim X As Long" },
        { "unchecked-member", "Dim E As CodeEditor\nPublic Sub Main()\nE.HighlightLine 3\nEnd Sub" },
        { "unchecked-member", "Dim WithEvents E As CodeEditor\nPrivate Sub E_Changed()\nEnd Sub" },
        { "state-preempted", Owl + "Public Sub Main()\nOwl.PlayState \"Idling\"\nOwl.Play \"Wave\"\nEnd Sub" },
        { "state-preempted", Owl + "Public Sub Main()\nDim N As Long\nOwl.PlayState \"Idling\"\nN = 1\nOwl.DismissBalloon\nOwl.Speak \"x\"\nEnd Sub" },
    };

    [Theory, MemberData(nameof(Warnings))]
    public void Warns(string code, string script)
    {
        var diagnostics = Diagnostics(script);
        var d = Assert.Single(diagnostics, x => x.Code == code);
        Assert.Equal(ScriptDiagnosticSeverity.Warning, d.Severity);
        Assert.DoesNotContain(diagnostics, x => x.IsError);
    }

    [Theory]
    [InlineData("Owl.PlayState \"Idling\"\nSleep 10\nOwl.Play \"Wave\"")]
    [InlineData("Owl.PlayState \"Idling\"\nOwl.Stop\nOwl.Play \"Wave\"")]
    [InlineData("Owl.PlayState \"Idling\"\nFox.Play \"Wave\"\nOwl.Play \"Wave\"")]
    [InlineData("Owl.PlayState \"Idling\"\nIf True Then Owl.Play \"Wave\"")]
    public void StatePreemptedNeedsNoBlockingStatementBetween(string statements)
    {
        var diagnostics = Diagnostics(Owl + "Dim Fox As Character\nPublic Sub Main()\n" + statements + "\nEnd Sub");
        Assert.DoesNotContain(diagnostics, d => d.Code == "state-preempted");
    }

    [Fact]
    public void DiagnosticsCarryCategorySeverityAndStatementId()
    {
        var d = Assert.Single(Diagnostics("Public Sub Main()\nSleep 1\nX = 1\nEnd Sub"));
        Assert.Equal("unknown-name", d.Code);
        Assert.Equal(ScriptDiagnosticCategory.Static, d.Category);
        Assert.Equal(ScriptDiagnosticSeverity.Error, d.Severity);
        Assert.Equal(1, d.StatementId);
        Assert.Equal((4, 1), (d.Span.StartLine, d.Span.StartColumn));
    }

    [Fact]
    public void ParallelConflictsAreReportedAtTheParallelStatementWithRelatedSpans()
    {
        var d = Assert.Single(Diagnostics(Owl + "Public Sub Main()\n  Parallel\n  Branch\n    Owl.Show\n  Branch\n    Owl.Hide\n  End Parallel\nEnd Sub"));
        Assert.Equal("character-conflict", d.Code);
        Assert.Equal((4, 3), (d.Span.StartLine, d.Span.StartColumn));
        Assert.Equal([6, 8], d.RelatedSpans.Select(s => s.StartLine));
    }

    [Fact]
    public void ValidateReturnsOnlyParseDiagnosticsForTreesWithParseErrors()
    {
        var tree = CharacterScript.Parse("Version 1.0\nPublic Sub Main()\nX = (\nY = 1\nEnd Sub\n").Tree!;
        Assert.Equal(tree.Diagnostics, CharacterScript.Validate(tree));
    }

    [Theory]
    [InlineData("Dim N As Long\nPublic Sub Main()\nParallel\nBranch\nN = 1\nBranch\nDim M As Long\nM = N\nEnd Parallel\nEnd Sub")]
    [InlineData("Public Sub Main()\nParallel\nBranch\nDim A As Long\nA = 1\nBranch\nDim B As Long\nB = 2\nEnd Parallel\nEnd Sub")]
    [InlineData("Dim Owl As Character\nPublic Sub Main()\nParallel\nBranch\nOwl.Play \"Wave\"\nBranch\nOwl.Stop\nDim X As Double\nX = Owl.Left\nEnd Parallel\nEnd Sub")]
    [InlineData("Sub Show(ByVal X As Long)\nEnd Sub\nPublic Sub Main()\nDim N As Long\nParallel\nBranch\nShow N\nBranch\nN = 1\nEnd Parallel\nEnd Sub")]
    [InlineData("Sub Look(X As Long)\nDim Y As Long\nY = X\nEnd Sub\nPublic Sub Main()\nDim N As Long\nParallel\nBranch\nLook N\nBranch\nN = 1\nEnd Parallel\nEnd Sub")]
    public void ParallelAllowsReadsControlOperationsAndBranchLocals(string script) => Assert.Empty(Codes(script));
}
