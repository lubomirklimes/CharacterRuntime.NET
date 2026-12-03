using System.Diagnostics;
using CharacterRuntime.Script.Tests.Execution;
using CharacterRuntime.Script.Values;
using Xunit;

namespace CharacterRuntime.Script.Tests.Hosting;

/// <summary>
/// The debugger and inspection contract of CharacterScript.md §16.6 on the public SDK: suspension reasons, pending pauses, execution
/// contexts and their frames, variable categories, array metadata and pages, and passive inspection changing nothing.
/// </summary>
public sealed class DebuggerInspectionTests
{
    const string Out = "Event Out(ByVal S As String)\n";

    static int Id(ScriptHostInstance instance, string statement)
    {
        int id = ExecutionTestSupport.StatementId(instance.Engine.Program, statement);
        Assert.True(id >= 0, statement);
        return id;
    }

    // ───────────────────────────── suspension points and reasons ─────────────────────────────

    [Fact]
    public void NoBranchStartsWhileTheInstanceIsSuspended()
    {
        using var rig = new Rig();
        var instance = rig.Create(Out + """
            Public Sub Main()
                Parallel
                Branch
                    RaiseEvent Out("b1")
                    Sleep 10
                    RaiseEvent Out("b1 late")
                Branch
                    RaiseEvent Out("b2")
                End Parallel
            End Sub
            """);
        instance.SetBreakpoints([Id(instance, "RaiseEvent Out(\"b1\")")]);
        rig.Run(instance);
        rig.Advance(0);
        Assert.True(instance.IsSuspended);
        Assert.Empty(rig.Raised);
        var contexts = instance.GetExecutionContexts();
        Assert.Equal([ScriptContextState.Waiting, ScriptContextState.Suspended, ScriptContextState.NotStarted], contexts.Select(c => c.State));
        Assert.Equal(ScriptContextWait.Branches, contexts[0].Wait);
        instance.SetBreakpoints([]);
        instance.Resume();
        rig.Advance(20);
        // the same order as without the suspension: b1 runs to its Sleep, then b2 starts
        Assert.Equal(["Out b1 @0", "Out b2 @0", "Out b1 late @10"], rig.Raised);
    }

    [Fact]
    public void NestedParallelStartsResumeInnermostFirst()
    {
        using var rig = new Rig();
        var instance = rig.Create(Out + """
            Public Sub Main()
                Parallel
                Branch
                    Parallel
                    Branch
                        RaiseEvent Out("i1")
                        Sleep 5
                    Branch
                        RaiseEvent Out("i2")
                    End Parallel
                Branch
                    RaiseEvent Out("o2")
                End Parallel
            End Sub
            """);
        instance.SetBreakpoints([Id(instance, "RaiseEvent Out(\"i1\")")]);
        rig.Run(instance);
        rig.Advance(0);
        Assert.Empty(rig.Raised);
        Assert.Equal(5, instance.GetExecutionContexts().Count);
        instance.SetBreakpoints([]);
        instance.Resume();
        rig.Advance(10);
        Assert.Equal(["Out i1 @0", "Out i2 @0", "Out o2 @0"], rig.Raised);
    }

    [Fact]
    public void AnExplicitPauseHasReasonPauseAndBreakpointsWinAtTheSameStatement()
    {
        using var rig = new Rig();
        var instance = rig.Create(Out + "Public Sub Main()\n    Sleep 10\n    RaiseEvent Out(\"a\")\n    RaiseEvent Out(\"b\")\nEnd Sub\n");
        rig.Run(instance);
        rig.Advance(5);
        instance.Suspend();
        Assert.True(instance.IsSuspendPending);
        rig.Advance(100);
        Assert.Equal(ScriptSuspendReason.Pause, instance.SuspendReason);
        Assert.Equal("pause", rig.Of("script-paused").Single().Reason);
        Assert.False(instance.IsSuspendPending);
        // a breakpoint and a pending pause at the same statement: breakpoint, and the pause is satisfied
        instance.SetBreakpoints([Id(instance, "RaiseEvent Out(\"b\")")]);
        instance.Resume();
        instance.Suspend();
        Assert.True(instance.IsSuspendPending);
        rig.Advance(100);
        Assert.Equal(ScriptSuspendReason.Breakpoint, instance.SuspendReason);
        Assert.False(instance.IsSuspendPending);
        instance.Resume();
        rig.Advance(100);
        Assert.Equal(2, rig.Of("script-paused").Count());
    }

    [Fact]
    public void SuspendWhileSuspendedDoesNothing()
    {
        using var rig = new Rig();
        var instance = rig.Create(Out + "Public Sub Main()\n    RaiseEvent Out(\"a\")\n    RaiseEvent Out(\"b\")\nEnd Sub\n");
        instance.SetBreakpoints([Id(instance, "RaiseEvent Out(\"a\")")]);
        rig.Run(instance);
        rig.Advance(0);
        instance.Suspend();
        Assert.False(instance.IsSuspendPending);
        instance.SetBreakpoints([]);
        instance.Resume();
        Assert.True(rig.Advance(0).ReachedTarget);
        Assert.Equal(["Out a @0", "Out b @0"], rig.Raised);
    }

    // ───────────────────────────── withdrawing a pending pause ─────────────────────────────

    [Fact]
    public void CancelSuspendWithdrawsOnlyAPendingPause()
    {
        using var rig = new Rig();
        var instance = rig.Create(Out + "Public Sub Main()\n    Sleep 10\n    RaiseEvent Out(\"a\")\n    RaiseEvent Out(\"b\")\nEnd Sub\n");
        Assert.False(instance.CancelSuspend());                 // nothing pending
        rig.Run(instance);
        rig.Advance(5);
        instance.Suspend();
        double t = rig.Host.ProcessedTime;
        Assert.True(instance.CancelSuspend());
        Assert.False(instance.IsSuspendPending);
        Assert.Equal(t, rig.Host.ProcessedTime);                // nothing ran, no time passed
        Assert.Empty(rig.Raised);
        Assert.False(instance.CancelSuspend());
        // while suspended it never resumes
        instance.SetBreakpoints([Id(instance, "RaiseEvent Out(\"a\")")]);
        rig.Advance(100);
        Assert.True(instance.IsSuspended);
        Assert.False(instance.CancelSuspend());
        Assert.True(instance.IsSuspended);
        Assert.False(rig.Advance(100).ReachedTarget);
        instance.SetBreakpoints([]);
        instance.Resume();
        rig.Advance(100);
        Assert.Equal(["Out a @10", "Out b @10"], rig.Raised);
    }

    [Fact]
    public void CancelSuspendKeepsAnActiveStep()
    {
        using var rig = new Rig();
        var instance = rig.Create(Out + "Public Sub Main()\n    RaiseEvent Out(\"a\")\n    Sleep 10\n    RaiseEvent Out(\"b\")\nEnd Sub\n");
        instance.SetBreakpoints([Id(instance, "Sleep 10")]);
        rig.Run(instance);
        rig.Advance(0);
        instance.SetBreakpoints([]);
        instance.StepOver();                                      // the step target is the next statement, after the Sleep
        rig.Advance(5);
        instance.Suspend();
        Assert.True(instance.CancelSuspend());
        rig.Advance(100);
        Assert.Equal(ScriptSuspendReason.Step, instance.SuspendReason);
        Assert.Equal(Id(instance, "RaiseEvent Out(\"b\")"), instance.SuspendedStatement);
        Assert.Equal(10, rig.Host.ProcessedTime);
    }

    [Fact]
    public void APendingPauseOutlivesCompletionAndCancellationButNotDisposal()
    {
        using var rig = new Rig();
        var a = rig.Agent();
        var bindings = new ScriptBindings(); bindings.Characters["a"] = a;
        var instance = rig.Create("""
            Dim A As Character
            Public Sub Main()
                Set A = HostCharacter("a")
                A.Play "Greet"
            End Sub
            Public Sub Waits()
                Sleep 1000
            End Sub
            """, bindings);
        rig.Run(instance);
        rig.Advance(100);
        instance.Suspend();
        rig.Advance(1000);                                        // Main ends without another statement
        Assert.True(instance.IsIdle);
        Assert.True(instance.IsSuspendPending);
        var waits = rig.Run(instance, "Waits");
        // the pause takes effect at the first statement of the next execution
        rig.Advance(1000);
        Assert.True(instance.IsSuspended);
        Assert.Equal("Waits", instance.GetExecutionContexts().Single().Execution.Entry);
        instance.Resume();
        rig.Advance(1000);
        instance.Suspend();
        Assert.True(waits.Cancel());                              // cancelling the execution keeps the pause pending
        Assert.True(instance.IsSuspendPending);
        instance.Dispose();
        Assert.False(instance.IsSuspendPending);
    }

    // ───────────────────────────── contexts and frames ─────────────────────────────

    [Fact]
    public void ContextsAreSnapshotsAndFramesFollowTheLiveContext()
    {
        using var rig = new Rig();
        var instance = rig.Create(Out + """
            Dim Count As Long
            Public Sub Main()
                Dim Mine As Long
                Mine = 7
                Parallel
                Branch
                    Count = 1
                    Sleep 30
                Branch
                    Sleep 10
                    Helper 3
                End Parallel
            End Sub
            Sub Helper(ByVal N As Long)
                Sleep 50
            End Sub
            """);
        rig.Run(instance);
        rig.Advance(20);
        Assert.False(instance.IsSuspended);
        var contexts = instance.GetExecutionContexts();
        Assert.Equal(3, contexts.Count);
        var helper = contexts[2];
        Assert.Equal(ScriptContextKind.Branch, helper.Kind);
        Assert.Equal(ScriptContextWait.Sleep, helper.Wait);
        Assert.Equal(60, helper.WakeTimeMs);
        Assert.Equal("Helper", helper.Procedure);
        Assert.Equal(["Helper", "Main"], helper.CallStack.Select(f => f.Procedure));
        var frames = instance.Frames(helper);
        Assert.Equal(["Helper", "Main"], frames.Select(f => f.Procedure));
        var n = frames[0].Variables.Single();
        Assert.Equal(ScriptVariableCategory.Parameter, n.Category);
        Assert.Equal(ScriptParameterPassing.ByVal, n.Passing);
        Assert.Equal(ScriptValue.FromLong(3), n.Value);
        Assert.Equal(ScriptValue.FromLong(7), frames[1].Variables.Single(v => v.Name == "Mine").Value);
        Assert.False(helper.IsSuspension);
        Assert.True(helper.Is(helper.Execution, helper.Branch));
        // a snapshot does not change; the finished context has no frames
        rig.Advance(100);
        Assert.Equal(ScriptContextState.Waiting, helper.State);
        Assert.Empty(instance.Frames(helper));
        Assert.Empty(instance.GetExecutionContexts());
    }

    [Fact]
    public void ScriptPausedIdentifiesTheSuspendedContext()
    {
        using var rig = new Rig();
        var instance = rig.Create(Out + """
            Public Sub Main()
                Parallel
                Branch
                    Sleep 10
                Branch
                    Sleep 20
                    RaiseEvent Out("x")
                End Parallel
            End Sub
            """);
        instance.SetBreakpoints([Id(instance, "RaiseEvent Out(\"x\")")]);
        rig.Run(instance);
        rig.Advance(100);
        var paused = rig.Of("script-paused").Single();
        var suspended = instance.GetExecutionContexts().Single(c => c.IsSuspension);
        Assert.True(suspended.Is(paused.Execution, paused.Branch));
        Assert.Equal(ScriptContextState.Suspended, suspended.State);
        Assert.Equal(2, suspended.Parallel!.Position);
    }

    [Fact]
    public void InspectionRefusesForeignAndDisposedTargets()
    {
        using var rig = new Rig();
        var one = rig.Create("Public Sub Main()\n    Sleep 10\nEnd Sub\n");
        var two = rig.Create("Dim A() As Long\nPublic Sub Main()\n    Sleep 10\nEnd Sub\n");
        rig.Run(one);
        rig.Advance(0);
        var context = one.GetExecutionContexts().Single();
        Assert.Throws<ArgumentException>(() => two.Frames(context));
        var array = two.ModuleVariables(includeElements: false).Single();
        Assert.Throws<ArgumentException>(() => one.GetArrayElements(array, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => two.GetArrayElements(array, -1, 1));
        one.Dispose();
        Assert.Throws<ObjectDisposedException>(() => one.GetExecutionContexts());
        Assert.Throws<ObjectDisposedException>(() => one.Frames(context));
    }

    // ───────────────────────────── variables and arrays ─────────────────────────────

    [Fact]
    public void LargeArraysGiveMetadataWithoutElementsAndBoundedPages()
    {
        using var rig = new Rig();
        var instance = rig.Create("""
            Dim Big() As Double
            Dim Small(2 To 3, -1 To 0) As Long
            Public Sub Main()
                ReDim Big(1 To 500000)
                Big(250000) = 2.5
                Small(3, 0) = 9
                Sleep 10
            End Sub
            """);
        rig.Run(instance);
        rig.Advance(0);
        var watch = Stopwatch.StartNew();
        var variables = instance.ModuleVariables(includeElements: false);
        watch.Stop();
        var big = variables[0];
        Assert.Null(big.Children);
        Assert.Equal(("Double", true, false, 1), (big.Array!.ElementType, big.Array.IsAllocated, big.Array.IsFixed, big.Array.Rank));
        Assert.Equal([new ScriptArrayBound(1, 500000)], big.Array.Bounds);
        Assert.Equal(500000, big.Array.Count);
        Assert.True(watch.ElapsedMilliseconds < 200, $"metadata took {watch.ElapsedMilliseconds} ms");
        var page = instance.GetArrayElements(big, 249999, 3);
        Assert.Equal(["(250000)", "(250001)", "(250002)"], page.Select(e => e.Name));
        Assert.Equal(ScriptValue.FromDouble(2.5), page[0].Value);
        Assert.Equal(ScriptVariableCategory.Element, page[0].Category);
        Assert.Equal(10_000, instance.GetArrayElements(big, 0, int.MaxValue).Count);
        Assert.Empty(instance.GetArrayElements(big, 500000, 10));
        var small = variables[1];
        Assert.Equal([new ScriptArrayBound(2, 3), new ScriptArrayBound(-1, 0)], small.Array!.Bounds);
        Assert.Equal(["(2, -1)", "(2, 0)", "(3, -1)", "(3, 0)"], instance.GetArrayElements(small, 0, 10).Select(e => e.Name));
        // the legacy view keeps its first 1,000 elements and now also has the metadata
        var legacy = instance.ModuleVariables()[0];
        Assert.Equal(1000, legacy.Children!.Count);
        Assert.Equal(500000, legacy.Array!.Count);
        // the storage changes: the metadata of the variable is a snapshot, the current one follows the array
        rig.Advance(20);
        Assert.Equal(500000, instance.GetArrayInfo(big).Count);
    }

    [Fact]
    public void VariablesAreClassified()
    {
        using var rig = new Rig();
        var instance = rig.Create(Out + """
            Dim WithEvents Owl As Character
            Dim Kept As Long
            Public Sub Main()
                Dim X As Long
                X = 4
                Kept = Twice(X, X)
            End Sub
            Function Twice(ByVal V As Long, R As Long) As Long
                Static Seen As Long
                Dim Tmp As Long
                Seen = Seen + 1
                Tmp = V * 2
                RaiseEvent Out("here")
                Twice = Tmp
            End Function
            """);
        instance.SetBreakpoints([Id(instance, "RaiseEvent Out(\"here\")")]);
        rig.Run(instance);
        rig.Advance(0);
        var context = instance.GetExecutionContexts().Single();
        var frame = instance.Frames(context)[0];
        Assert.Equal(["V", "R", "Twice", "Tmp", "Seen"], frame.Variables.Select(v => v.Name));
        Assert.Equal([ScriptVariableCategory.Parameter, ScriptVariableCategory.Parameter, ScriptVariableCategory.Result, ScriptVariableCategory.Local, ScriptVariableCategory.Static],
            frame.Variables.Select(v => v.Category));
        Assert.Equal(ScriptParameterPassing.ByRef, frame.Variables[1].Passing);
        Assert.Equal(ScriptValue.FromLong(4), frame.Variables[1].Value);      // the ByRef parameter shows its target's value
        Assert.Null(frame.Variables[3].Passing);
        Assert.NotNull(frame.Variables[3].Declaration);
        var module = instance.ModuleVariables(includeElements: false);
        Assert.True(module[0].IsWithEvents);
        Assert.Equal(ScriptVariableCategory.Module, module[1].Category);
        Assert.False(module[1].IsWithEvents);
    }

    // ───────────────────────────── non-interference ─────────────────────────────

    const string Busy = """
        Dim A As Character
        Dim B As Character
        Dim Values(1 To 50) As Single
        Event Out(ByVal S As String)
        Public Sub Main()
            Dim I As Long
            Set A = HostCharacter("a")
            Set B = HostCharacter("b")
            For I = 1 To 50
                Values(I) = Rnd
            Next
            Parallel
            Branch
                A.Play "Greet"
                RaiseEvent Out(CStr(Rnd))
            Branch
                Sleep 70
                B.Play "Wave"
                RaiseEvent Out(CStr(Values(7)))
            Branch
                Sleep 0
                RaiseEvent Out(CStr(Int(Rnd * 1000)))
            End Parallel
            A.Play "Wave"
            RaiseEvent Out("end " & CStr(Rnd))
        End Sub
        """;

    static List<string> Trace(bool inspect)
    {
        using var rig = new Rig();
        var bindings = new ScriptBindings();
        bindings.Characters["a"] = rig.Agent("a");
        bindings.Characters["b"] = rig.Agent("b");
        var instance = rig.Create(Busy, bindings, new ScriptInstanceOptions(Seed: 42));
        var trace = new List<string>();
        void Look()
        {
            if (!inspect || instance.IsDisposed) return;
            foreach (var c in instance.GetExecutionContexts())
                foreach (var f in instance.Frames(c))
                    foreach (var v in f.Variables)
                        if (v.Array is not null) instance.GetArrayElements(v, 0, 100);
            foreach (var v in instance.ModuleVariables(includeElements: false)) if (v.Array is not null) instance.GetArrayElements(v, 0, 100);
            _ = instance.ModuleVariables();
            _ = instance.IsSuspendPending;
        }
        instance.ScriptEventRaised += (_, e) => Look();
        instance.EventRaised += (_, e) => Look();
        rig.Run(instance);
        for (int t = 0; t <= 1200; t += 16)
        {
            var result = rig.Advance(t);
            foreach (var item in result.Trace)
                trace.Add(item.ScriptEvent is { } s ? $"{s.TimeMs} {s.Type} {s.Statement} {s.Request?.Id}" : rig.Agents.Agents.First(x => x.Id == item.RuntimeEvent!.AgentId).Name + " " + (item.RuntimeEvent! with { AgentId = 0, Trace = null }));
            Look();
        }
        trace.AddRange(rig.Raised);
        return trace;
    }

    [Fact]
    public void PassiveInspectionChangesNothing()
    {
        var plain = Trace(inspect: false);
        var inspected = Trace(inspect: true);
        Assert.True(plain.Count > 20);
        Assert.Equal(plain, inspected);
    }
}
