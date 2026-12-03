using CharacterRuntime.Script.Execution;
using CharacterRuntime.Script.Values;
using Xunit;
using static CharacterRuntime.Script.Tests.Execution.ExecutionTestSupport;

namespace CharacterRuntime.Script.Tests.Execution;

/// <summary><c>Parallel</c> blocks, events, <c>Wait For</c>, <c>DoEvents</c> and the debugger (CharacterScript.md §9.4, §9.5, §16.2).</summary>
public sealed class ConcurrencyTests
{
    [Fact]
    public void Parallel_BranchesInterleaveBySleep_SourceOrderAtSameTime()
    {
        var r = EvalMain("""
            Parallel
            Branch
                RaiseEvent Out("a0")
                Sleep 20
                RaiseEvent Out("a20")
            Branch
                RaiseEvent Out("b0")
                Sleep 10
                RaiseEvent Out("b10")
                Sleep 10
                RaiseEvent Out("b20")
            End Parallel
            RaiseEvent Out("end")
            """);
        r.Completed();
        Assert.Equal(["a0", "b0", "b10", "a20", "b20", "end"], r.Out());
    }

    [Fact]
    public void ParallelAny_FirstFinisherWins_OthersCancelled()
    {
        var host = new TestHost();
        var (instance, e) = Start(OutEvent + """
            Dim Owl As Character
            Public Sub Main()
                Set Owl = LoadCharacter("owl")
                Parallel Any
                Branch
                    Owl.Play "Waiting"
                    RaiseEvent Out("never")
                Branch
                    Sleep 100
                    RaiseEvent Out("timeout")
                End Parallel
                RaiseEvent Out("after")
            End Sub
            """, host);
        var play = host.Pending.Single();
        host.Advance(instance, 100);
        Assert.Equal(["Out timeout", "Out after"], host.Out);
        Assert.Equal(ScriptOperationState.Abandoned, play.Operation.State);
        var cancelled = Assert.Single(host.CancelledBranches);
        Assert.Equal(0, cancelled.Index);
        Assert.Equal(ScriptExecutionStatus.Completed, e.Status);
        Assert.Empty(host.Errors);
    }

    [Fact]
    public void Parallel_FailureCancelsOthers_RaisedAtParallel_Catchable()
    {
        string body = OutEvent + """
            Public Sub Main()
                On Error Resume Next
                Parallel
                Branch
                    Sleep 50
                    RaiseEvent Out("never")
                Branch
                    Sleep 10
                    Err.Raise 20001
                Branch
                    Sleep 10
                    Err.Raise 20002
                End Parallel
                RaiseEvent Out(CStr(Err.Number))
            End Sub
            """;
        var r = Eval(body);
        r.Completed();
        Assert.Equal(["20001"], r.Out());
        // the second failure of the same round is reported unhandled and discarded; the first is handled at Parallel
        Assert.Equal([(20002, false), (20001, true)], r.Errors.Select(x => (x.Number, x.Handled)));
        var program = Program("Version 1.0\n" + body);
        Assert.Equal(StatementId(program, "Err.Raise 20001"), r.Errors[1].Statement);
    }

    [Fact]
    public void Parallel_BranchHasOwnErr_AndHandlesItsErrors()
    {
        var r = EvalMain("""
            Parallel
            Branch
                On Error Resume Next
                Err.Raise 20005
                Sleep 10
                RaiseEvent Out("a " & CStr(Err.Number))
            Branch
                Sleep 5
                RaiseEvent Out("b " & CStr(Err.Number))
            End Parallel
            RaiseEvent Out("main " & CStr(Err.Number))
            """);
        r.Completed();
        Assert.Equal(["b 0", "a 20005", "main 0"], r.Out());
    }

    [Fact]
    public void Parallel_AliasedByRefWrites_Error1032BeforeAnyBranch()
    {
        var r = EvalMain("""
            Dim V As Long, W As Long
            On Error Resume Next
            Both V, V
            RaiseEvent Out(CStr(Err.Number) & " " & CStr(V))
            Err.Clear
            Both V, W
            RaiseEvent Out(CStr(Err.Number) & " " & CStr(V) & CStr(W))
            """, """
            Sub Both(A As Long, B As Long)
                Parallel
                Branch
                    A = 1
                Branch
                    B = 2
                End Parallel
            End Sub
            """);
        r.Completed();
        Assert.Equal(["1032 0", "0 12"], r.Out());
    }

    [Fact]
    public void Parallel_SameCharacterThroughTwoVariables_Error1030()
    {
        var host = new TestHost();
        var (instance, e) = Start(OutEvent + """
            Dim A As Character, B As Character
            Public Sub Main()
                Set A = LoadCharacter("owl")
                Set B = LoadCharacter("owl")
                A.Show
                Parallel
                Branch
                    A.Play "Wave"
                Branch
                    B.Play "Wave"
                End Parallel
            End Sub
            """, host);
        // A.Show (pending) first
        host.Pending.Single().Operation.Complete();
        host.Advance(instance, 0);
        Assert.Equal(ScriptExecutionStatus.Failed, e.Status);
        Assert.Equal(1030, e.Error!.Number);
        Assert.Single(e.Error.Branch);
        // the first branch's request was cancelled with its branch
        Assert.Equal(ScriptOperationState.Abandoned, host.Calls[1].Operation.State);
    }

    [Fact]
    public void Parallel_NestedAndRndSharedInInterleavingOrder()
    {
        var generator = new ScriptRandom(3);
        var draws = Enumerable.Range(0, 3).Select(_ => TestHost.Text(generator.NextSingle())).ToList();
        var r = EvalMain("""
            Parallel
            Branch
                Sleep 10
                RaiseEvent Out("a " & CStr(Rnd))
            Branch
                Parallel
                Branch
                    RaiseEvent Out("b1 " & CStr(Rnd))
                Branch
                    Sleep 20
                    RaiseEvent Out("b2 " & CStr(Rnd))
                End Parallel
            End Parallel
            """, seed: 3);
        r.Completed();
        Assert.Equal(["b1 " + draws[0], "a " + draws[1], "b2 " + draws[2]], r.Out());
    }

    [Fact]
    public void Parallel_CancellationCancelsEveryBranch()
    {
        var host = new TestHost();
        var (instance, e) = Start(OutEvent + """
            Public Sub Main()
                Parallel
                Branch
                    Sleep 100
                Branch
                    Parallel
                    Branch
                        Sleep 100
                    Branch
                        Sleep 200
                    End Parallel
                End Parallel
            End Sub
            """, host);
        Assert.True(e.Cancel());
        Assert.Equal(ScriptExecutionStatus.Cancelled, e.Status);
        Assert.Empty(instance.Branches());
        host.Advance(instance, 300);
        Assert.True(instance.IsIdle);
    }

    // ───────────── events ─────────────

    const string Clicks = OutEvent + """
        Dim WithEvents Owl As Character
        Public Sub Main()
            Set Owl = LoadCharacter("owl")
        End Sub
        Public Sub Busy()
            Sleep 100
            RaiseEvent Out("busy done")
        End Sub
        Private Sub Owl_Click()
            RaiseEvent Out("click")
        End Sub
        """;

    [Fact]
    public void Handler_RunsWhenIdle_EventsQueuedWhileBusy()
    {
        var host = new TestHost();
        var (instance, _) = Start(Clicks, host);
        var owl = host.Character("owl");
        instance.DeliverEvent(owl, "Click", []);
        host.Advance(instance, 0);
        Assert.Equal(["Out click"], host.Out);
        instance.Run("Busy", null, null, out _);
        host.Advance(instance, 10);
        instance.DeliverEvent(owl, "Click", []);
        instance.DeliverEvent(owl, "DoubleClick", []);   // not observed: ignored
        host.Advance(instance, 50);
        Assert.Single(instance.Queue);
        host.Advance(instance, 100);
        Assert.Equal(["Out click", "Out busy done", "Out click"], host.Out);
        Assert.Equal(2, host.Observations.OfType<ScriptEventTaken>().Count(t => t.ByHandler));
    }

    [Fact]
    public void QueueCapacity_DropsAndReports()
    {
        var host = new TestHost();
        var (instance, _) = Start(Clicks, host);
        instance.Run("Busy", null, null, out _);
        host.Advance(instance, 0);
        for (int i = 0; i < 66; i++) instance.DeliverEvent(host.Character("owl"), "Click", []);
        Assert.Equal(64, instance.Queue.Count);
        Assert.Equal(2, host.Observations.OfType<ScriptEventQueued>().Count(q => q.Dropped));
    }

    [Fact]
    public void WaitFor_TakesOldestAndCaptures_EarlyEventsPreserved_RebindingRemoves()
    {
        var host = new TestHost();
        var instance = Instance(OutEvent + """
            Dim WithEvents Editor As CodeEditor
            Public Sub Main()
                Dim L As Long
                Set Editor = HostObject("editor")
                Sleep 10
                Wait For Editor.LineChanged(L)
                RaiseEvent Out(CStr(L))
                Wait For Editor.LineChanged(L)
                RaiseEvent Out(CStr(L))
                Set Editor = HostObject("editor")
                Wait For Editor.LineChanged(L)
                RaiseEvent Out(CStr(L))
            End Sub
            """, host);
        var e = instance.Run("Main", null, null, out _)!;
        host.Advance(instance, 0);
        var editor = host.HostObjects["editor"];
        instance.DeliverEvent(editor, "LineChanged", [ScriptValue.FromLong(1)]);
        instance.DeliverEvent(editor, "LineChanged", [ScriptValue.FromLong(2)]);
        instance.DeliverEvent(editor, "LineChanged", [ScriptValue.FromLong(3)]);
        host.Advance(instance, 10);
        Assert.Equal(["Out 1", "Out 2"], host.Out);
        Assert.Single(host.Observations.OfType<ScriptEventRemoved>(), x => !x.ByEnd);
        instance.DeliverEvent(editor, "LineChanged", [ScriptValue.FromLong(4)]);
        host.Advance(instance, 10);
        Assert.Equal(["Out 1", "Out 2", "Out 4"], host.Out);
        Assert.Equal(ScriptExecutionStatus.Completed, e.Status);
    }

    [Fact]
    public void DoEvents_RunsQueuedHandlers_FailureDoesNotFailCaller()
    {
        var host = new TestHost();
        var instance = Instance(OutEvent + """
            Dim WithEvents Owl As Character
            Dim N As Long
            Public Sub Main()
                Set Owl = LoadCharacter("owl")
                Sleep 10
                DoEvents
                RaiseEvent Out("after " & CStr(N))
            End Sub
            Private Sub Owl_Click()
                N = N + 1
                If N = 1 Then Err.Raise 20001
                RaiseEvent Out("click " & CStr(N))
            End Sub
            """, host);
        var e = instance.Run("Main", null, null, out _)!;
        host.Advance(instance, 0);
        instance.DeliverEvent(host.Character("owl"), "Click", []);
        instance.DeliverEvent(host.Character("owl"), "Click", []);
        host.Advance(instance, 10);
        Assert.Equal(["Out click 2", "Out after 2"], host.Out);
        Assert.Equal(ScriptExecutionStatus.Completed, e.Status);
        Assert.Equal([(20001, false)], host.Errors.Select(x => (x.Number, x.Handled)));
        Assert.Equal(3, host.Finished.Count);
    }

    [Fact]
    public void End_ClearsQueue_RemovedByEnd()
    {
        var host = new TestHost();
        var instance = Instance(OutEvent + """
            Dim WithEvents Owl As Character
            Public Sub Main()
                Set Owl = LoadCharacter("owl")
                Sleep 10
                End
            End Sub
            Private Sub Owl_Click()
            End Sub
            """, host);
        var e = instance.Run("Main", null, null, out _)!;
        host.Advance(instance, 0);
        instance.DeliverEvent(host.Character("owl"), "Click", []);
        host.Advance(instance, 10);
        Assert.Equal(ScriptExecutionStatus.Ended, e.Status);
        Assert.Empty(instance.Queue);
        Assert.Single(host.Observations.OfType<ScriptEventRemoved>(), x => x.ByEnd);
    }

    // ───────────── debugger ─────────────

    const string Debuggee = OutEvent + """
        Public Sub Main()
            Dim X As Long
            X = 1
            Helper X
            RaiseEvent Out(CStr(X))
            Sleep 10
            RaiseEvent Out("late")
        End Sub
        Sub Helper(V As Long)
            Dim Twice As Long
            Twice = V * 2
            V = Twice
        End Sub
        """;

    [Fact]
    public void Breakpoint_PausesAndInspects_StepIntoOverOut()
    {
        var host = new TestHost();
        var instance = Instance(Debuggee, host);
        var program = instance.Program;
        int helperCall = StatementId(program, "Helper X");
        int twiceAssign = StatementId(program, "Twice = V * 2");
        instance.SetBreakpoints([helperCall]);
        var e = instance.Run("Main", null, null, out _)!;
        host.Advance(instance, 0);
        Assert.True(instance.IsSuspended);
        Assert.Equal(helperCall, instance.PausedStatement);
        var paused = Assert.Single(host.Observations.OfType<ScriptPaused>());
        Assert.Equal(SuspendReason.Breakpoint, paused.Reason);
        var frame = Assert.Single(instance.Frames(instance.PausedFiber!));
        Assert.Equal("Main", frame.Procedure);
        Assert.Equal(ScriptValue.FromLong(1), frame.Variables.Single(v => v.Name == "X").Scalar);

        // while suspended nothing runs
        host.Advance(instance, 5);
        Assert.Empty(host.Raised);

        instance.StepInto();
        host.Advance(instance, 0);
        // Dim has no run-time effect and no bound statement: the first statement of Helper is the assignment
        Assert.Equal(twiceAssign, instance.PausedStatement);
        Assert.Equal(["Helper", "Main"], instance.Frames(instance.PausedFiber!).Select(f => f.Procedure));
        instance.StepOver();
        host.Advance(instance, 0);
        Assert.Equal(StatementId(program, "V = Twice"), instance.PausedStatement);
        instance.StepOut();
        host.Advance(instance, 0);
        Assert.Equal(StatementId(program, "RaiseEvent Out(CStr(X))"), instance.PausedStatement);
        Assert.Equal(SuspendReason.Step, host.Observations.OfType<ScriptPaused>().Last().Reason);
        instance.StepOver();
        host.Advance(instance, 0);
        Assert.Equal(["Out 2"], host.Out);
        Assert.Equal(StatementId(program, "Sleep 10"), instance.PausedStatement);
        // stepping over a blocking point pauses after it, at its logical time
        instance.StepOver();
        host.Advance(instance, 20);
        Assert.Equal(StatementId(program, "RaiseEvent Out(\"late\")"), instance.PausedStatement);
        instance.Continue();
        host.Advance(instance, 20);
        Assert.Equal(ScriptExecutionStatus.Completed, e.Status);
        Assert.False(instance.IsSuspended);
    }

    [Fact]
    public void Debugger_ModuleVariablesAndCancelWhilePaused()
    {
        var host = new TestHost();
        var instance = Instance(OutEvent + """
            Type P
                X As Long
                Name As String
            End Type
            Dim Points(1 To 2) As P
            Dim Count As Long
            Public Sub Main()
                Count = 3
                Points(2).Name = "b"
                RaiseEvent Out("x")
            End Sub
            """, host);
        instance.SetBreakpoints([StatementId(instance.Program, "RaiseEvent Out(\"x\")")]);
        var e = instance.Run("Main", null, null, out _)!;
        host.Advance(instance, 0);
        var vars = instance.ModuleVariables();
        Assert.Equal(ScriptValue.FromLong(3), vars.Single(v => v.Name == "Count").Scalar);
        var points = vars.Single(v => v.Name == "Points");
        Assert.Equal(["(1)", "(2)"], points.Children!.Select(c => c.Name));
        Assert.Equal(ScriptValue.FromString("b"), points.Children![1].Children!.Single(f => f.Name == "Name").Scalar);
        e.Cancel();
        Assert.False(instance.IsSuspended);
        Assert.Equal(ScriptExecutionStatus.Cancelled, e.Status);
        Assert.Empty(host.Raised);
    }

    [Fact]
    public void Debugger_BreakpointInBranch_ShowsBranchPathAndCallStack()
    {
        var host = new TestHost();
        var instance = Instance(OutEvent + """
            Public Sub Main()
                Parallel
                Branch
                    Sleep 10
                Branch
                    Inner
                End Parallel
            End Sub
            Sub Inner()
                RaiseEvent Out("in")
            End Sub
            """, host);
        instance.SetBreakpoints([StatementId(instance.Program, "RaiseEvent Out(\"in\")")]);
        instance.Run("Main", null, null, out _);
        host.Advance(instance, 0);
        var paused = host.Observations.OfType<ScriptPaused>().Single();
        Assert.Equal(["Inner", "Main"], paused.CallStack.Select(s => s.Procedure));
        Assert.Single(instance.PausedFiber!.BranchPath);
        Assert.Equal(3, instance.Branches().Count);
        instance.Continue();
        host.Advance(instance, 10);
        Assert.True(instance.IsIdle);
    }
}
