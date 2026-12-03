using CharacterRuntime.Script.Tests.Syntax;
using Xunit;
using static CharacterRuntime.Script.Tests.Execution.ExecutionTestSupport;

namespace CharacterRuntime.Script.Tests.Execution;

/// <summary>The language review resolutions of DECISIONS.md §M (M.1–M.3, M.6–M.8).</summary>
public sealed class ReviewResolutionTests
{
    [Theory]
    [InlineData("Optional ByVal c As Character = Nothing", "O")]
    [InlineData("Optional c As Character = Nothing", "O")]
    [InlineData("Optional ByVal c As Character = Nothing", "O Nothing")]
    [InlineData("Optional ByVal c As Resource = Nothing", "O")]
    [InlineData("Optional c As CodeEditor = Nothing", "O")]
    public void M1_OmittedObjectOptional_IsNothing(string parameter, string call)
    {
        var host = new TestHost();
        var (_, e) = Start(OutEvent + $"Sub O({parameter})\n    RaiseEvent Out(CStr(c Is Nothing))\nEnd Sub\nPublic Sub Main()\n    {call}\nEnd Sub\n", host);
        Assert.Equal(CharacterRuntime.Script.Execution.ScriptExecutionStatus.Completed, e.Status);
        Assert.Equal(["Out True"], host.Out);
    }

    [Fact]
    public void M1_EntryOptionalScalarDefault()
    {
        var r = Eval(OutEvent + "Public Sub Main(Optional ByVal n As Long = 3)\n    RaiseEvent Out(\"n=\" & n)\nEnd Sub\n");
        r.Completed();
        Assert.Equal(["n=3"], r.Out());
    }

    [Fact]
    public void M2_LoweredStringLength_AppliesToLiteralsAndFoldedConstants()
    {
        var limits = new ScriptLimits { MaxStringLength = 5 };
        var r = EvalMain("Dim S As String\nOn Error Resume Next\nS = \"abc\" & \"def\"\nRaiseEvent Out(CStr(Err.Number) & \"|\" & S)", limits: limits);
        r.Completed();
        Assert.Equal(["14|"], r.Out());
        r = EvalMain("Dim S As String\nOn Error Resume Next\nS = \"abcdef\"\nRaiseEvent Out(CStr(Err.Number))", limits: limits);
        Assert.Equal(["14"], r.Out());
        r = EvalMain("Dim S As String\nS = \"abcde\"\nRaiseEvent Out(S)", limits: limits);
        r.Completed();
        Assert.Equal(["abcde"], r.Out());
    }

    [Fact]
    public void M3_TrailingColonAllowed_LeadingColonUnexpected()
    {
        Assert.Empty(SyntaxTestSupport.ParseCodes("Public Sub Main()\n    Dim X As Long\n    X = 1:\n    X = 2: X = 3:\nEnd Sub\n"));
        Assert.Equal(["unexpected-token"], SyntaxTestSupport.ParseCodes("Public Sub Main()\n    Dim X As Long\n    : X = 1\nEnd Sub\n"));
        Assert.Equal(["unexpected-token"], SyntaxTestSupport.ParseCodes("Public Sub Main()\n    Dim X As Long\n    :: X = 1\nEnd Sub\n"));
        var r = EvalMain("Dim X As Long\nX = 1:\nRaiseEvent Out(CStr(X)):");
        r.Completed();
        Assert.Equal(["1"], r.Out());
    }

    [Fact]
    public void M6_LocksStayHeldWhileHandlerRuns_HandlerErrorPropagates()
    {
        var r = EvalMain("""
            ReDim A(1 To 3)
            On Error Resume Next
            Work
            RaiseEvent Out("caller " & CStr(Err.Number))
            Err.Clear
            ReDim A(1)
            RaiseEvent Out("free " & CStr(Err.Number) & " " & CStr(UBound(A)))
            """, """
            Type Cell
                V As Long
            End Type
            Dim A() As Cell
            Sub Work()
                On Error GoTo H
                With A(2)
                    .V = 1 \ 0
                End With
                Exit Sub
            H:
                ReDim A(5)
            End Sub
            """);
        r.Completed();
        // the handler runs while the With reference still locks A: ReDim is error 10 and propagates to the caller
        Assert.Equal(["caller 10", "free 0 1"], r.Out());
        Assert.Equal([(11, true), (10, true)], r.Errors.Select(e => (e.Number, e.Handled)));
    }

    [Fact]
    public void M7_BranchStartsWithClearedErr()
    {
        var r = EvalMain("""
            On Error Resume Next
            Err.Raise 20001
            Parallel
            Branch
                RaiseEvent Out("a " & CStr(Err.Number))
            Branch
                RaiseEvent Out("b " & CStr(Err.Number))
            End Parallel
            RaiseEvent Out("main " & CStr(Err.Number))
            """);
        r.Completed();
        Assert.Equal(["a 0", "b 0", "main 20001"], r.Out());
    }

    [Fact]
    public void M8_ArrayAssignmentToFixedArrayParameter_IsError10()
    {
        var r = EvalMain("""
            Dim F(1 To 2) As Long
            F(1) = 7
            On Error Resume Next
            Copy F
            RaiseEvent Out(CStr(Err.Number) & " " & CStr(UBound(F)) & " " & CStr(F(1)))
            """, """
            Sub Copy(V() As Long)
                Dim D() As Long
                ReDim D(1 To 5)
                V = D
            End Sub
            """);
        r.Completed();
        Assert.Equal(["10 2 7"], r.Out());
    }
}
