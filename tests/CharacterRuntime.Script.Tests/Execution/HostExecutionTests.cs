using CharacterRuntime.Script.Execution;
using CharacterRuntime.Script.Values;
using Xunit;
using static CharacterRuntime.Script.Tests.Execution.ExecutionTestSupport;

namespace CharacterRuntime.Script.Tests.Execution;

/// <summary>Objects, blocking points, cancellation, limits and End (CharacterScript.md §8, §9.2, §9.3, §9.6, §9.7, §10.2).</summary>
public sealed class HostExecutionTests
{
    const string Owl = OutEvent + "Dim Owl As Character\n";

    [Fact]
    public void Request_BlocksUntilTerminal_ThenContinues()
    {
        var host = new TestHost();
        var (instance, e) = Start(Owl + """
            Public Sub Main()
                Set Owl = LoadCharacter("owl")
                Owl.Play "Wave"
                RaiseEvent Out("after")
            End Sub
            """, host);
        var call = Assert.Single(host.Pending);
        Assert.Equal("Play", call.Member);
        Assert.Equal([ScriptValue.FromString("Wave"), ScriptValue.FromBoolean(false)], call.Arguments.Cast<ScriptValue>());
        Assert.Empty(host.Raised);
        Assert.False(instance.IsIdle);
        host.Advance(instance, 50);
        Assert.Empty(host.Raised);
        call.Operation.Complete();
        host.Advance(instance, 50);
        Assert.Equal(["Out after"], host.Out);
        Assert.Equal(ScriptExecutionStatus.Completed, e.Status);
        Assert.True(instance.IsIdle);
    }

    [Fact]
    public void RequestFailure_IsCatchableError_WithCharacterSource()
    {
        var host = new TestHost { OnInvoke = c => c.Member == "Play" ? ScriptOperation.Error(1001, c.Target.SourceName, "unknown-animation") : null };
        var (_, e) = Start(Owl + """
            Public Sub Main()
                Set Owl = LoadCharacter("owl")
                On Error Resume Next
                Owl.Play "Wave"
                RaiseEvent Out(CStr(Err.Number) & " " & Err.Source)
            End Sub
            """, host);
        Assert.Equal(ScriptExecutionStatus.Completed, e.Status);
        Assert.Equal(["Out 1001 Owl"], host.Out);
    }

    [Fact]
    public void PendingFailure_RaisedWhenStatementResumes()
    {
        var host = new TestHost();
        var (instance, e) = Start(Owl + """
            Public Sub Main()
                Set Owl = LoadCharacter("owl")
                Owl.Play "Wave"
                RaiseEvent Out("never")
            End Sub
            """, host);
        host.Pending.Single().Operation.Fail(1020, "Owl");
        host.Advance(instance, 0);
        Assert.Equal(ScriptExecutionStatus.Failed, e.Status);
        Assert.Equal(1020, e.Error!.Number);
        Assert.Equal("Owl", e.Error.Source);
        Assert.Empty(host.Raised);
    }

    [Fact]
    public void NothingTarget_Is91()
    {
        var host = new TestHost();
        var (_, e) = Start(Owl + "Public Sub Main()\n    Owl.Show\nEnd Sub\n", host);
        Assert.Equal(91, e.Error!.Number);
    }

    [Fact]
    public void HostFunction_ResultConvertedOr1060_PropertyReadWrite()
    {
        var results = new Queue<ScriptValue?>([ScriptValue.FromInteger(41), ScriptValue.FromString("x"), null]);
        var host = new TestHost { OnInvoke = c => c.Member == "LineCount" ? ScriptOperation.Done(results.Dequeue()) : ScriptOperation.Done() };
        var (_, e) = Start(OutEvent + """
            Dim Editor As CodeEditor
            Public Sub Main()
                Set Editor = HostObject("editor")
                RaiseEvent Out(CStr(Editor.LineCount() + 1))
                Editor.ReadOnly = True
                RaiseEvent Out(CStr(Editor.ReadOnly) & " " & CStr(Editor.CurrentLine))
                On Error Resume Next
                RaiseEvent Out(CStr(Editor.LineCount()))
                RaiseEvent Out(CStr(Err.Number) & " " & Err.Source)
                Err.Clear
                RaiseEvent Out(CStr(Editor.LineCount()))
                RaiseEvent Out(CStr(Err.Number))
            End Sub
            """, host);
        Assert.Equal(ScriptExecutionStatus.Completed, e.Status);
        Assert.Equal(["Out 42", "Out True 0", "Out 1060 editor", "Out 1060"], host.Out);
    }

    [Fact]
    public void HostCall_PendingCompletesLater_ArgumentsAndDefaults()
    {
        var host = new TestHost();
        var (instance, e) = Start(OutEvent + """
            Dim Editor As CodeEditor
            Public Sub Main()
                Set Editor = HostObject("editor")
                Editor.ShowHint "hi"
                Editor.HighlightLine 3.6
                RaiseEvent Out("done")
            End Sub
            """, host);
        var first = Assert.Single(host.Pending);
        Assert.Equal([ScriptValue.FromString("hi"), ScriptValue.FromInteger(5)], first.Arguments.Cast<ScriptValue>());
        first.Operation.Complete();
        host.Advance(instance, 0);
        var second = host.Pending.Single();
        Assert.Equal([ScriptValue.FromLong(4)], second.Arguments.Cast<ScriptValue>());
        second.Operation.Fail(20001, "editor", "busy");
        host.Advance(instance, 0);
        Assert.Equal(20001, e.Error!.Number);
        Assert.Equal("busy", e.Error.Description);
    }

    [Fact]
    public void PropertyWrite_InvalidValueIsError5()
    {
        var host = new TestHost();
        var (_, e) = Start(Owl + "Public Sub Main()\n    Set Owl = LoadCharacter(\"owl\")\n    Owl.Scale = 0\nEnd Sub\n", host);
        Assert.Equal(5, e.Error!.Number);
    }

    [Fact]
    public void Cancel_WhileWaiting_AbandonsOperation_ReleasesFrame_NotAnError()
    {
        var host = new TestHost();
        var (instance, e) = Start(Owl + """
            Public Sub Main()
                On Error GoTo H
                Set Owl = LoadCharacter("owl")
                Work
                Exit Sub
            H:
                RaiseEvent Out("handler")
            End Sub
            Sub Work()
                Dim L(1 To 10) As String
                L(1) = "abc"
                Owl.Play "Wave"
            End Sub
            """, host);
        var call = host.Pending.Single();
        bool abandoned = false;
        call.Operation.Abandoned = () => abandoned = true;
        Assert.Equal(11, instance.Account.Cells);
        Assert.Equal(3, instance.Account.StringData);
        Assert.True(e.Cancel());
        Assert.True(abandoned);
        Assert.Equal(ScriptOperationState.Abandoned, call.Operation.State);
        Assert.Equal(ScriptExecutionStatus.Cancelled, e.Status);
        Assert.Empty(host.Raised);
        Assert.Empty(host.Errors);
        Assert.Equal(1, instance.Account.Cells);
        Assert.Equal(0, instance.Account.StringData);
        Assert.True(instance.IsIdle);
        Assert.False(e.Cancel());
        call.Operation.Complete();   // a late completion is ignored
        host.Advance(instance, 0);
        Assert.Contains(e, host.Finished);
    }

    [Fact]
    public void Cancel_DuringSleepWithElementReference_ReleasesLock()
    {
        var host = new TestHost();
        var instance = Instance(OutEvent + """
            Dim A() As Long
            Public Sub Main()
                ReDim A(1 To 3)
                Hold A(2)
            End Sub
            Sub Hold(E As Long)
                Sleep 1000
                E = 1
            End Sub
            Public Sub Grow()
                ReDim A(1 To 5)
                RaiseEvent Out(CStr(UBound(A)))
            End Sub
            """, host);
        var e = instance.Run("Main", null, null, out _)!;
        host.Advance(instance, 10);
        e.Cancel();
        instance.Run("Grow", null, null, out _);
        host.Advance(instance, 10);
        Assert.Equal(["Out 5"], host.Out);
    }

    [Fact]
    public void Cancel_RunningStatementFromHostCallback_HonouredAtNextStatement()
    {
        var host = new TestHost();
        ScriptExecution? execution = null;
        host.OnRaise = (_, _) => execution!.Cancel();
        var instance = Instance(OutEvent + "Public Sub Main()\n    RaiseEvent Out(\"a\")\n    RaiseEvent Out(\"b\")\nEnd Sub\n", host);
        execution = instance.Run("Main", null, null, out _);
        host.Advance(instance, 0);
        Assert.Equal(["Out a"], host.Out);
        Assert.Equal(ScriptExecutionStatus.Cancelled, execution!.Status);
    }

    [Fact]
    public void RunRefusals_BusyAndEnded()
    {
        var host = new TestHost();
        var instance = Instance(OutEvent + "Public Sub Main()\n    Sleep 10\nEnd Sub\nPublic Sub Stop1()\n    End\nEnd Sub\n", host);
        Assert.NotNull(instance.Run("Main", null, null, out _));
        Assert.Null(instance.Run("Main", null, null, out var refusals));
        Assert.Equal(["instance-busy"], refusals);
        host.Advance(instance, 10);
        var stop = instance.Run("Stop1", null, null, out _)!;
        host.Advance(instance, 10);
        Assert.Equal(ScriptExecutionStatus.Ended, stop.Status);
        Assert.True(instance.IsEnded);
        Assert.Equal(1, host.Ended);
        Assert.Null(instance.Run("Main", null, null, out refusals));
        Assert.Equal(["instance-ended"], refusals);
    }

    [Fact]
    public void InfiniteLoop_StatementsPerTime_Is1050_Uncatchable()
    {
        var r = EvalMain("""
            On Error Resume Next
            Do
            Loop
            """);
        Assert.Equal("failed", r.Status);
        Assert.Equal(1050, r.Error!.Value.Number);
        Assert.Equal([false], r.Errors.Select(e => e.Handled));
    }

    [Fact]
    public void StatementsPerTime_CounterResetsWhenTimeAdvances()
    {
        // 30 × (1,000 iterations ≈ 2,000 statements) between Sleeps: far below 100,000 per time, above it in total
        var r = EvalMain("""
            Dim I As Long, J As Long
            For J = 1 To 30
                For I = 1 To 2000
                Next
                Sleep 1
            Next
            RaiseEvent Out("done")
            """, limits: new ScriptLimits { MaxStatementsPerTime = 5000 });
        r.Completed();
        r = EvalMain("""
            Dim I As Long
            For I = 1 To 6000
            Next
            """, limits: new ScriptLimits { MaxStatementsPerTime = 5000 });
        Assert.Equal(1050, r.Error!.Value.Number);
    }

    [Fact]
    public void SleepZeroLoop_StopsAtAdvanceBudget_ThenFailsAtPerTimeLimit()
    {
        // the advance budget never fails anything (decision N.3): each advance stops; the per-time count of the execution fails it
        var host = new TestHost();
        var instance = Instance(OutEvent + "Public Sub Main()\n    Do\n        Sleep 0\n    Loop\nEnd Sub\n", host);
        instance.Budget.Limit = 1000;   // the per-advance budget is a setting of the host (CS §17), not an instance limit
        var e = instance.Run("Main", null, null, out _)!;
        Assert.False(host.Advance(instance, 0));
        Assert.Equal(ScriptExecutionStatus.Running, e.Status);
        Assert.True(instance.IsStoppedByBudget);
        Assert.Equal(1000, instance.Budget.Used);
        int calls = host.AdvanceFully(instance, 0);
        Assert.Equal(ScriptExecutionStatus.Failed, e.Status);
        Assert.Equal(1050, e.Error!.Number);
        Assert.Equal(100, calls);   // 100,000 units per time in advances of 1,000
    }

    [Fact]
    public void RequestsPerExecution_Limit1050()
    {
        var host = new TestHost { OnInvoke = _ => ScriptOperation.Done() };
        var (_, e) = Start(Owl + """
            Public Sub Main()
                Set Owl = LoadCharacter("owl")
                Owl.Show
                Owl.Hide
                On Error Resume Next
                Owl.Show
                RaiseEvent Out(CStr(Err.Number))
            End Sub
            """, host, limits: new ScriptLimits { MaxRequestsPerExecution = 2 });
        Assert.Equal(["Out 1050"], host.Out);
        Assert.Equal(2, host.Calls.Count);
        Assert.Equal(ScriptExecutionStatus.Completed, e.Status);
    }

    [Fact]
    public void Unload_ClearsEveryReference()
    {
        var host = new TestHost { OnInvoke = _ => ScriptOperation.Done() };
        var (_, e) = Start(Owl + """
            Dim Copies(1) As Character
            Public Sub Main()
                Dim Mine As Character
                Set Owl = LoadCharacter("owl")
                Set Mine = Owl
                Set Copies(1) = Owl
                Unload Mine
                RaiseEvent Out(CStr(Owl Is Nothing) & CStr(Mine Is Nothing) & CStr(Copies(1) Is Nothing))
                On Error Resume Next
                Unload Owl
                RaiseEvent Out(CStr(Err.Number))
            End Sub
            """, host);
        Assert.Equal(ScriptExecutionStatus.Completed, e.Status);
        Assert.Equal(["Out TrueTrueTrue", "Out 91"], host.Out);
    }

    [Fact]
    public void RaiseEvent_ReportsObservationAndCallsListener()
    {
        var host = new TestHost();
        Start("Event Finished(ByVal Score As Long, ByVal Who As String)\nPublic Sub Main()\n    RaiseEvent Finished(42, \"me\")\nEnd Sub\n", host);
        var raised = Assert.Single(host.Observations.OfType<ScriptRaised>());
        Assert.Equal("Finished", raised.Event);
        Assert.Equal([ScriptValue.FromLong(42), ScriptValue.FromString("me")], raised.Arguments);
        Assert.Equal(["Finished 42, me"], host.Out);
    }

    [Fact]
    public void Dispose_CancelsAndReleasesEverything()
    {
        var host = new TestHost();
        var (instance, e) = Start(Owl + "Public Sub Main()\n    Set Owl = LoadCharacter(\"owl\")\n    Owl.Play \"Wave\"\nEnd Sub\n", host);
        instance.Dispose();
        Assert.Equal(ScriptExecutionStatus.Cancelled, e.Status);
        Assert.Equal(ScriptOperationState.Abandoned, host.Calls.Single().Operation.State);
        Assert.True(instance.IsDisposed);
        Assert.Equal(0, instance.Account.Cells);
        Assert.False(instance.Settle());
        Assert.Throws<ObjectDisposedException>(() => instance.Run("Main", null, null, out _));
    }
}
