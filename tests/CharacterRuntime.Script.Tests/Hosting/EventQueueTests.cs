using CharacterRuntime.Script.Values;
using Xunit;

namespace CharacterRuntime.Script.Tests.Hosting;

/// <summary>The event queue (CharacterScript.md §9.5) as host input (§9.3): events are stamped T and moved into the instance at the next
/// settle round, where the capacity of 64 is checked and <c>script-event-dropped</c> is recorded, in delivery order; nothing is processed
/// reentrantly; cancellation, disposal, listener exceptions and the per-advance budget between two advances keep the host consistent.</summary>
public sealed class EventQueueTests
{
    const string Waiting = """
        Event Out(ByVal S As String)
        Dim WithEvents C As Calc
        Public Sub Main()
            Set C = HostObject("calc")
            Sleep 1000
        End Sub
        Private Sub C_Rang(ByVal N As Long)
            RaiseEvent Out("rang " & CStr(N))
        End Sub
        """;

    static (Rig Rig, ScriptHostInstance Instance, ScriptHostObject Calc, ScriptHostExecution Main) Start(string source = Waiting,
        Action<ScriptHostObject, ScriptHostCall>? add = null)
    {
        var rig = new Rig();
        var calc = new ScriptHostObject(Rig.Interface(Rig.CalcJson)).Property("Count", () => ScriptValue.FromLong(0), _ => { });
        calc.Method("Add", c => { if (add is null) c.Complete(ScriptValue.FromLong(0)); else add(calc, c); });
        var bindings = new ScriptBindings(); bindings.HostObjects["calc"] = calc;
        var instance = rig.Create(source, bindings);
        var main = rig.Run(instance);
        rig.Advance(0);
        return (rig, instance, calc, main);
    }

    static List<string> EventRecords(Rig rig) =>
        [.. rig.Events.Where(e => e.Type.StartsWith("script-event-", StringComparison.Ordinal))
            .Select(e => $"{e.Type[13..]} {e.Arguments![0].AsLong} @{e.TimeMs}")];

    [Fact]
    public void OverflowDropsInDeliveryOrderAtTheNextSettle()
    {
        var (rig, _, calc, _) = Start();
        using var _rig = rig;
        rig.Advance(5);
        for (int i = 1; i <= 70; i++) calc.RaiseEvent("Rang", ScriptValue.FromLong(i));
        Assert.Empty(EventRecords(rig));                // host input: nothing happens before the next advance
        rig.Advance(5);                                 // advance(T): the input is moved in at T
        var expected = Enumerable.Range(1, 64).Select(i => $"queued {i} @5").Concat(Enumerable.Range(65, 6).Select(i => $"dropped {i} @5")).ToList();
        Assert.Equal(expected, EventRecords(rig));
        for (int i = 0; i < 3; i++) rig.Advance(5);     // repeated updates at the same time are harmless
        Assert.Equal(expected, EventRecords(rig));
        rig.Advance(1000);                              // Main ends; the 64 handlers run in arrival order, one at a time
        Assert.Equal(Enumerable.Range(1, 64).Select(i => $"Out rang {i} @1000"), rig.Raised);
    }

    [Fact]
    public void EventsDeliveredInsideAHostCallAreQueuedAfterTheStatement()
    {
        var (rig, _, calc, main) = Start("""
            Event Out(ByVal S As String)
            Dim WithEvents C As Calc
            Public Sub Main()
                Dim N As Long
                Set C = HostObject("calc")
                N = C.Add(1, 2): RaiseEvent Out("after " & CStr(N))
                Wait For C.Rang(N)
                RaiseEvent Out("took " & CStr(N))
            End Sub
            """, (self, c) => { self.RaiseEvent("Rang", ScriptValue.FromLong(7)); c.Complete(ScriptValue.FromLong(3)); });
        using var _rig = rig;
        Assert.Equal(["Out after 3 @0", "Out took 7 @0"], rig.Raised);
        Assert.Equal(["queued 7 @0", "taken 7 @0"], EventRecords(rig));
        Assert.Equal(ScriptExecutionState.Completed, main.State);
    }

    [Fact]
    public void CancellationBeforeTheNextAdvanceKeepsTheInput()
    {
        var (rig, _, calc, main) = Start();
        using var _rig = rig;
        calc.RaiseEvent("Rang", ScriptValue.FromLong(1));
        Assert.True(main.Cancel());
        Assert.Equal(ScriptExecutionState.Cancelled, main.State);
        rig.Advance(0);
        // the instance is idle: the event is queued at T and its handler starts at once
        Assert.Equal(["queued 1 @0", "taken 1 @0"], EventRecords(rig));
        Assert.Equal(["Out rang 1 @0"], rig.Raised);
    }

    [Fact]
    public void DisposalBeforeTheNextAdvanceDiscardsTheInput()
    {
        var (rig, instance, calc, main) = Start();
        using var _rig = rig;
        calc.RaiseEvent("Rang", ScriptValue.FromLong(1));
        instance.Dispose();
        var result = rig.Advance(10);
        Assert.True(result.ReachedTarget);
        Assert.Empty(EventRecords(rig));
        Assert.Empty(rig.Raised);
        Assert.Equal(ScriptExecutionState.Cancelled, main.State);
        Assert.Equal(0, calc.BindingCount);
    }

    [Fact]
    public void AFailingDroppedEventListenerPropagatesAfterTheSettleAndTheHostStaysConsistent()
    {
        var (rig, instance, calc, _) = Start();
        using var _rig = rig;
        int dropped = 0;
        instance.ScriptEventRaised += (_, e) => { if (e.Type == "script-event-dropped" && ++dropped == 1) throw new InvalidOperationException("listener"); };
        for (int i = 1; i <= 66; i++) calc.RaiseEvent("Rang", ScriptValue.FromLong(i));
        Assert.Throws<InvalidOperationException>(() => rig.Host.Advance(0));
        Assert.Equal(2, dropped);                       // the settle finished: both drops were recorded before the exception propagated
        var next = rig.Advance(1000);                   // the next advance returns the events not yet returned and runs on
        Assert.True(next.ReachedTarget);
        Assert.Equal(2, next.ScriptEvents.Count(e => e.Type == "script-event-dropped"));
        Assert.Equal(64, rig.Raised.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CancelOrDisposeWhileStoppedByTheBudget(bool dispose)
    {
        using var rig = new Rig();
        rig.Host.AdvanceBudget = 50;
        var instance = rig.Create("Event Out(ByVal S As String)\nPublic Sub Main()\n Dim i As Long\n Do\n i = i + 1\n Loop\nEnd Sub\n");
        var other = rig.Create("Event Out(ByVal S As String)\nPublic Sub Main()\n Sleep 5\n RaiseEvent Out(\"other\")\nEnd Sub\n");
        var spinning = rig.Run(instance);
        var sleeping = rig.Run(other);
        Assert.False(rig.Host.Advance(10).ReachedTarget);
        Assert.Equal(0, rig.Host.ProcessedTime);
        if (dispose) instance.Dispose(); else Assert.True(spinning.Cancel());
        Assert.Equal(ScriptExecutionState.Cancelled, spinning.State);
        int advances = 0;
        while (!rig.Advance(10).ReachedTarget) Assert.True(++advances < 10);
        Assert.Equal(ScriptExecutionState.Completed, sleeping.State);
        Assert.Equal(["Out other @5"], rig.Raised);
    }

    [Fact]
    public void ZeroDurationWaitsAndRecursionCannotEvadeThePerTimeLimit()
    {
        using var rig = new Rig();
        var bindings = new ScriptBindings(); bindings.Characters["a"] = rig.Agent();
        var yielding = rig.Run(rig.Create("Public Sub Main()\n Do\n Sleep 0\n Loop\nEnd Sub\n"));
        var waiting = rig.Run(rig.Create("Dim A As Character\nPublic Sub Main()\n Set A = HostCharacter(\"a\")\n Do\n A.Wait 0\n Loop\nEnd Sub\n", bindings));
        var recursing = rig.Run(rig.Create("Public Sub Main()\n R\nEnd Sub\nPrivate Sub R()\n On Error Resume Next\n R\n R\nEnd Sub\n"));
        var branches = rig.Run(rig.Create("Public Sub Main()\n Parallel\n Branch\n Do\n Sleep 0\n Loop\n Branch\n Do\n Sleep 0\n Loop\n End Parallel\nEnd Sub\n"));
        int advances = 0;
        while (!rig.Advance(0).ReachedTarget) Assert.True(++advances < 10);
        foreach (var x in new[] { yielding, waiting, recursing, branches })
        {
            Assert.Equal(ScriptExecutionState.Failed, x.State);
            Assert.Equal(1050, x.Error!.Number);
        }
    }
}
