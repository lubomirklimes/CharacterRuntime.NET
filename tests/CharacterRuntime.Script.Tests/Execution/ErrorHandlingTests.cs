using CharacterRuntime.Script.Execution;
using Xunit;
using static CharacterRuntime.Script.Tests.Execution.ExecutionTestSupport;

namespace CharacterRuntime.Script.Tests.Execution;

/// <summary><c>On Error</c>, <c>Resume</c>, <c>Err</c>, propagation and the <c>script-error</c> reports (CharacterScript.md §12).</summary>
public sealed class ErrorHandlingTests
{
    static int Id(string body, string statement) => StatementId(Program("Version 1.0\n" + body), statement);

    [Fact]
    public void Unhandled_FailsExecution_WithStatementAndReport()
    {
        string body = OutEvent + "Public Sub Main()\n    RaiseEvent Out(\"a\")\n    Dim X As Long\n    X = 1 \\ X\n    RaiseEvent Out(\"b\")\nEnd Sub\n";
        var r = Eval(body);
        int id = Id(body, "X = 1 \\ X");
        Assert.Equal("failed", r.Status);
        Assert.Equal((11, id), r.Error);
        Assert.Equal([new ScriptEvalErrorEvent(11, id, false)], r.Errors);
        Assert.Equal(["a"], r.Out());
    }

    [Fact]
    public void ResumeNext_SetsErrAndContinues_HandledReported()
    {
        string body = OutEvent + """
            Public Sub Main()
                Dim X As Long
                On Error Resume Next
                X = 1 \ 0
                RaiseEvent Out(CStr(Err.Number) & " " & CStr(X))
                On Error GoTo 0
                RaiseEvent Out(CStr(Err.Number))
            End Sub
            """;
        var r = Eval(body);
        r.Completed();
        Assert.Equal(["11 0", "0"], r.Out());
        Assert.Equal([new ScriptEvalErrorEvent(11, Id(body, "X = 1 \\ 0"), true)], r.Errors);
    }

    [Fact]
    public void GoToHandler_ResumeNextAfterCallInExpression()
    {
        // §12.4 example: the resumption statement is the call statement in the catching procedure; the target is not written
        var r = EvalMain("""
            Dim Ratio As Double
            Ratio = 7
            On Error GoTo Failed
            Ratio = Average(0)
            RaiseEvent Out("Average is " & CStr(Ratio))
            Exit Sub
            Failed:
            RaiseEvent Out("handler " & CStr(Err.Number))
            Resume Next
            """, """
            Function Average(ByVal N As Long) As Double
                Average = 10 \ N
            End Function
            """);
        r.Completed();
        Assert.Equal(["handler 11", "Average is 7"], r.Out());
        Assert.Single(r.Errors);
        Assert.True(r.Errors[0].Handled);
    }

    [Fact]
    public void ResumeLabel_ContinuesAtLabel_AndClearsErr()
    {
        var r = EvalMain("""
            Dim Tries As Long
            On Error GoTo Retry
            Again:
            Tries = Tries + 1
            If Tries < 3 Then Err.Raise 20001, "me", "custom"
            RaiseEvent Out("done " & CStr(Tries) & " " & CStr(Err.Number))
            Exit Sub
            Retry:
            RaiseEvent Out(CStr(Err.Number) & " " & Err.Source & " " & Err.Description)
            Resume Again
            """);
        r.Completed();
        Assert.Equal(["20001 me custom", "20001 me custom", "done 3 0"], r.Out());
    }

    [Fact]
    public void BlockHeaderError_ResumesAfterWholeBlock()
    {
        // §12.2: an error in a block header makes the whole block the resumption statement
        var r = EvalMain("""
            Dim Z As Long
            On Error Resume Next
            If 1 \ Z = 0 Then
                RaiseEvent Out("then")
            Else
                RaiseEvent Out("else")
            End If
            RaiseEvent Out("after if")
            Dim I As Long
            For I = 1 To 3
                RaiseEvent Out("body " & CStr(I))
                If I = 2 Then Z = 1 \ Z
            Next
            RaiseEvent Out("after for " & CStr(I))
            Do While 1 \ Z = 0
                RaiseEvent Out("never")
            Loop
            Select Case 1 \ Z
                Case Else
                    RaiseEvent Out("never")
            End Select
            RaiseEvent Out("end")
            """);
        r.Completed();
        // the error inside the For body resumes inside the loop (the statement in the body is the resumption statement)
        Assert.Equal(["after if", "body 1", "body 2", "body 3", "after for 4", "end"], r.Out());
    }

    [Fact]
    public void ErrorInsideHandler_PropagatesToCaller()
    {
        var r = EvalMain("""
            On Error GoTo Outer
            Inner
            RaiseEvent Out("after inner")
            Exit Sub
            Outer:
            RaiseEvent Out("outer " & CStr(Err.Number))
            Resume Next
            """, """
            Sub Inner()
                On Error GoTo H
                Err.Raise 20001
                Exit Sub
            H:
                RaiseEvent Out("inner " & CStr(Err.Number))
                Err.Raise 20002
            End Sub
            """);
        r.Completed();
        Assert.Equal(["inner 20001", "outer 20002", "after inner"], r.Out());
        Assert.Equal([true, true], r.Errors.Select(e => e.Handled));
        Assert.Equal([20001, 20002], r.Errors.Select(e => e.Number));
    }

    [Fact]
    public void Propagation_InnermostEnabledHandlerCatches()
    {
        var r = EvalMain("""
            On Error GoTo H
            A
            RaiseEvent Out("main continues " & CStr(Err.Number))
            Exit Sub
            H:
            RaiseEvent Out("main handler")
            Resume Next
            """, """
            Sub A()
                On Error GoTo HA
                B
                RaiseEvent Out("a continues")
                Exit Sub
            HA:
                RaiseEvent Out("a handler " & CStr(Err.Number))
                Resume Next
            End Sub
            Sub B()
                Err.Raise 1000 + 5
                RaiseEvent Out("never")
            End Sub
            """);
        r.Completed();
        // Exit Sub of A after Resume Next: no handler active, Err already cleared by Resume
        Assert.Equal(["a handler 1005", "a continues", "main continues 0"], r.Out());
    }

    [Fact]
    public void ExitSub_ClearsErrOnlyWhenHandlerActive()
    {
        // decision F.9
        var r = EvalMain("""
            ResumeNextLeavesErr
            RaiseEvent Out(CStr(Err.Number))
            HandlerExit
            RaiseEvent Out(CStr(Err.Number))
            HandlerFallsThrough
            RaiseEvent Out(CStr(Err.Number))
            """, """
            Sub ResumeNextLeavesErr()
                On Error Resume Next
                Err.Raise 20005
                Exit Sub
            End Sub
            Sub HandlerExit()
                On Error GoTo H
                Err.Raise 20006
                Exit Sub
            H:
                Exit Sub
            End Sub
            Sub HandlerFallsThrough()
                On Error GoTo H
                Err.Raise 20007
                Exit Sub
            H:
            End Sub
            """);
        r.Completed();
        Assert.Equal(["20005", "0", "0"], r.Out());
    }

    [Fact]
    public void OnErrorStatements_ClearErr()
    {
        var r = EvalMain("""
            On Error Resume Next
            Err.Raise 20001
            RaiseEvent Out(CStr(Err.Number))
            On Error Resume Next
            RaiseEvent Out(CStr(Err.Number))
            Err.Raise 20002
            Err.Clear
            RaiseEvent Out(CStr(Err.Number) & "|" & Err.Source & "|")
            """);
        r.Completed();
        Assert.Equal(["20001", "0", "0||"], r.Out());
    }

    [Fact]
    public void ResumeOutsideHandler_IsError20_ErrRaiseRange()
    {
        var r = EvalMain("Resume Next\nH:");
        Assert.Equal(20, r.Error!.Value.Number);
        r = EvalMain("Err.Raise 0");
        Assert.Equal(5, r.Error!.Value.Number);
        r = EvalMain("Err.Raise 65536");
        Assert.Equal(5, r.Error!.Value.Number);
        r = EvalMain("Err.Raise 65535");
        Assert.Equal(65535, r.Error!.Value.Number);
    }

    [Fact]
    public void ByRefWritesBeforeErrorRemain()
    {
        var r = EvalMain("""
            Dim V As Long
            On Error Resume Next
            WriteThenFail V
            RaiseEvent Out(CStr(V) & " " & CStr(Err.Number))
            """, """
            Sub WriteThenFail(P As Long)
                P = 3
                Err.Raise 20009
                P = 4
            End Sub
            """);
        r.Completed();
        Assert.Equal(["3 20009"], r.Out());
    }

    [Fact]
    public void RecursiveActivations_HaveOwnHandlerState()
    {
        var r = EvalMain("""
            RaiseEvent Out(CStr(Level(3)))
            """, """
            Function Level(ByVal N As Long) As Long
                If N = 0 Then Err.Raise 20000 + N
                On Error GoTo H
                Level = Level(N - 1) + 1
                Exit Function
            H:
                Level = 100 * N
            End Function
            """);
        r.Completed();
        // Level(1) catches the error of Level(0): 100; Level(2) = 101, Level(3) = 102
        Assert.Equal(["102"], r.Out());
    }

    [Fact]
    public void ErrorStatementIsInnermostStatement_CallStackInReport()
    {
        var host = new TestHost();
        var (_, e) = Start("""
            Public Sub Main()
                Helper
            End Sub
            Sub Helper()
                Err.Raise 20123
            End Sub
            """, host);
        Assert.Equal(ScriptExecutionStatus.Failed, e.Status);
        var error = Assert.Single(host.Observations.OfType<ScriptErrorRaised>());
        Assert.False(error.Handled);
        Assert.Equal(["Helper", "Main"], error.Error.CallStack.Select(s => s.Procedure));
        Assert.Equal(e.Error!.Statement, error.Error.CallStack[0].Statement);
        Assert.Equal(20123, e.Error.Number);
    }
}
