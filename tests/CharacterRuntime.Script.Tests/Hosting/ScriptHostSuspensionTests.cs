using CharacterRuntime.Script.Tests.Execution;
using Xunit;

namespace CharacterRuntime.Script.Tests.Hosting;

/// <summary>
/// <c>reachedTarget</c> while the debugger suspends execution (CharacterScript.md §9.3 <i>Paused execution</i>): an advance in which an
/// instance is, or becomes, suspended returns with T where the instance was suspended and <c>reachedTarget</c> false — also when that T
/// equals the target — and no advance moves T while the instance stays suspended. Logical time is never changed to report the target.
/// </summary>
public sealed class ScriptHostSuspensionTests
{
    const string Out = "Event Out(ByVal S As String)\n";

    static int Id(ScriptHostInstance instance, string statement)
    {
        int id = ExecutionTestSupport.StatementId(instance.Engine.Program, statement);
        Assert.True(id >= 0, statement);
        return id;
    }

    static void Frozen(Rig rig, double target, double t)
    {
        int steps = rig.Steps.Count;
        var result = rig.Advance(target);
        Assert.False(result.ReachedTarget);
        Assert.Empty(result.Trace);
        Assert.Equal(t, rig.Host.ProcessedTime);
        Assert.Equal(t, rig.Clock.NowMs);
        Assert.Equal(steps, rig.Steps.Count);           // no agent of the script host advanced
    }

    [Fact]
    public void ABreakpointBeforeTheTargetStopsTheAdvanceThere()
    {
        using var rig = new Rig();
        var instance = rig.Create(Out + "Public Sub Main()\n    Sleep 50\n    RaiseEvent Out(\"x\")\n    Sleep 100\n    RaiseEvent Out(\"y\")\nEnd Sub\n");
        instance.SetBreakpoints([Id(instance, "RaiseEvent Out(\"x\")")]);
        var execution = rig.Run(instance);
        var result = rig.Advance(100);
        Assert.False(result.ReachedTarget);
        Assert.True(instance.IsSuspended && rig.Host.IsSuspended);
        Assert.Equal(50, rig.Host.ProcessedTime);
        Frozen(rig, 100, 50);                           // repeated advances while suspended
        Frozen(rig, 50, 50);                            // even with target = T
        Frozen(rig, 400, 50);
        instance.SetBreakpoints([]);
        instance.Resume();
        Assert.True(rig.Advance(100).ReachedTarget);    // resuming continues from T
        Assert.Equal(["Out x @50"], rig.Raised);
        Assert.True(rig.Advance(150).ReachedTarget);
        Assert.Equal(["Out x @50", "Out y @150"], rig.Raised);
        Assert.Equal(ScriptExecutionState.Completed, execution.State);
    }

    [Fact]
    public void ABreakpointExactlyAtTheTargetTimeIsNotReachingTheTarget()
    {
        using var rig = new Rig();
        var instance = rig.Create(Out + "Public Sub Main()\n    Sleep 100\n    RaiseEvent Out(\"x\")\nEnd Sub\n");
        instance.SetBreakpoints([Id(instance, "RaiseEvent")]);
        rig.Run(instance);
        var result = rig.Advance(100);
        Assert.True(instance.IsSuspended);
        Assert.Equal(100, rig.Host.ProcessedTime);
        Assert.False(result.ReachedTarget);             // §9.3 Paused execution: false although T = target
        Frozen(rig, 100, 100);
        instance.Resume();
        Assert.True(rig.Advance(100).ReachedTarget);
        Assert.Equal(["Out x @100"], rig.Raised);
    }

    [Fact]
    public void ASuspensionAtTheFirstSettleOfAnAdvanceAtTIsNotReachingTheTarget()
    {
        using var rig = new Rig();
        var instance = rig.Create(Out + "Public Sub Main()\n    RaiseEvent Out(\"x\")\nEnd Sub\n");
        instance.Suspend();
        rig.Run(instance);
        Assert.False(rig.Advance(0).ReachedTarget);
        Assert.True(instance.IsSuspended);
        Frozen(rig, 0, 0);
        instance.Resume();
        Assert.True(rig.Advance(0).ReachedTarget);
        Assert.Equal(["Out x @0"], rig.Raised);
    }

    [Fact]
    public void EveryCompletedStepSuspendsAgainAndReportsTheTargetNotReached()
    {
        using var rig = new Rig();
        var instance = rig.Create(Out + """
            Public Sub Main()
                Dim X As Long
                X = 1
                Helper X
                RaiseEvent Out(CStr(X))
                Sleep 10
                RaiseEvent Out("late")
            End Sub
            Sub Helper(V As Long)
                V = V * 2
                V = V + 1
            End Sub
            """);
        instance.SetBreakpoints([Id(instance, "Helper X")]);
        var execution = rig.Run(instance);
        Assert.False(rig.Advance(0).ReachedTarget);
        Assert.Equal(Id(instance, "Helper X"), instance.SuspendedStatement);
        instance.StepInto();
        Assert.False(rig.Advance(0).ReachedTarget);
        Assert.Equal(Id(instance, "V = V * 2"), instance.SuspendedStatement);
        instance.StepOver();
        Assert.False(rig.Advance(0).ReachedTarget);
        Assert.Equal(Id(instance, "V = V + 1"), instance.SuspendedStatement);
        instance.StepOut();
        Assert.False(rig.Advance(0).ReachedTarget);
        Assert.Equal(Id(instance, "RaiseEvent Out(CStr(X))"), instance.SuspendedStatement);
        instance.StepOver();
        Assert.False(rig.Advance(0).ReachedTarget);
        Assert.Equal(Id(instance, "Sleep 10"), instance.SuspendedStatement);
        Assert.Equal(["Out 3 @0"], rig.Raised);
        // stepping over a blocking point: the execution waits (not suspended) and pauses after it, at its logical time
        instance.StepOver();
        Assert.True(rig.Advance(5).ReachedTarget);
        Assert.False(instance.IsSuspended);
        Assert.False(rig.Advance(20).ReachedTarget);
        Assert.Equal(10, rig.Host.ProcessedTime);
        Assert.Equal(Id(instance, "RaiseEvent Out(\"late\")"), instance.SuspendedStatement);
        instance.Resume();
        Assert.True(rig.Advance(20).ReachedTarget);
        Assert.Equal(["Out 3 @0", "Out late @10"], rig.Raised);
        Assert.Equal(ScriptExecutionState.Completed, execution.State);
    }

    [Fact]
    public void OneSuspendedInstanceFreezesEveryInstanceOfTheScriptHost()
    {
        using var rig = new Rig();
        var one = rig.Create(Out + "Public Sub Main()\n    Sleep 40\n    RaiseEvent Out(\"one\")\nEnd Sub\n");
        var two = rig.Create(Out + "Public Sub Main()\n    RaiseEvent Out(\"two\")\n    Sleep 30\n    RaiseEvent Out(\"two late\")\nEnd Sub\n");
        one.SetBreakpoints([Id(one, "RaiseEvent")]);
        rig.Run(one); rig.Run(two);
        Assert.False(rig.Advance(40).ReachedTarget);    // suspended at the target time; two ran at 30 as usual
        Assert.Equal(40, rig.Host.ProcessedTime);
        Assert.Equal(["Out two @0", "Out two late @30"], rig.Raised);
        Assert.True(rig.Host.IsSuspended && !two.IsSuspended);
        Frozen(rig, 40, 40);
        one.Resume();
        Assert.True(rig.Advance(40).ReachedTarget);
        Assert.Equal(["Out two @0", "Out two late @30", "Out one @40"], rig.Raised);

        // the other instance suspended in the same settle: that settle finishes for the first one (it runs as usual)
        var three = rig.Create(Out + "Public Sub Main()\n    RaiseEvent Out(\"three\")\nEnd Sub\n");
        var four = rig.Create(Out + "Public Sub Main()\n    RaiseEvent Out(\"four\")\nEnd Sub\n");
        four.Suspend();
        rig.Run(three); rig.Run(four);
        Assert.False(rig.Advance(60).ReachedTarget);
        Assert.Equal(40, rig.Host.ProcessedTime);
        Assert.Equal("Out three @40", rig.Raised[^1]);
        four.Resume();
        Assert.True(rig.Advance(60).ReachedTarget);
        Assert.Equal("Out four @40", rig.Raised[^1]);
    }

    [Fact]
    public void ABreakpointInAParallelBranchSuspendsTheInstance()
    {
        using var rig = new Rig();
        var instance = rig.Create(Out + """
            Public Sub Main()
                Parallel
                Branch
                    Sleep 20
                    RaiseEvent Out("b1")
                Branch
                    Sleep 40
                    RaiseEvent Out("b2")
                End Parallel
                RaiseEvent Out("end")
            End Sub
            """);
        instance.SetBreakpoints([Id(instance, "RaiseEvent Out(\"b1\")")]);
        var execution = rig.Run(instance);
        Assert.False(rig.Advance(20).ReachedTarget);
        Assert.Equal(20, rig.Host.ProcessedTime);
        Assert.True(instance.IsSuspended);
        Frozen(rig, 100, 20);
        instance.SetBreakpoints([]);
        instance.Resume();
        Assert.True(rig.Advance(100).ReachedTarget);
        Assert.Equal(["Out b1 @20", "Out b2 @40", "Out end @40"], rig.Raised);
        Assert.Equal(ScriptExecutionState.Completed, execution.State);
    }
}
