using System.Globalization;
using CharacterRuntime.Core;
using Xunit;

namespace CharacterRuntime.Script.Tests.Hosting;

/// <summary>The per-advance budget of CharacterScript.md §9.3 <i>Partial advance</i> and §17 (decision N.3): a script host setting;
/// running out fails nothing, the advance returns with T ≤ target and <c>reachedTarget</c> false, and the next advance continues exactly,
/// so the trace never depends on how the host splits time into advances.</summary>
public sealed class ScriptHostBudgetTests
{
    const string Busy = """
        Event Out(ByVal S As String)
        Dim A As Character
        Public Sub Main()
            Set A = HostCharacter("a")
            Dim i As Long, j As Long, s As String
            For i = 1 To 40
                s = s & CStr(i)
            Next
            Parallel
            Branch
                A.Play "Greet"
                RaiseEvent Out("played " & Len(s))
            Branch
                For j = 1 To 30
                    Sleep 7
                Next
                RaiseEvent Out("slept")
            End Parallel
            A.Wait 0
            A.Wait 0
            RaiseEvent Out("end")
        End Sub
        """;

    const string Spinner = """
        Event Out(ByVal S As String)
        Public Sub Main()
            Dim n As Long
            Do While n < 300
                n = n + 1
                If n Mod 20 = 0 Then RaiseEvent Out("tick " & n)
                If n Mod 50 = 0 Then Sleep 3
                If n Mod 70 = 0 Then DoEvents
            Loop
        End Sub
        """;

    /// <summary>Runs both scripts with <paramref name="budget"/>, advancing to every target (repeated until reached), and returns the
    /// trace of every advance in order (script events with statements, and runtime events).</summary>
    static List<string> Trace(int? budget, IEnumerable<double> targets, bool requestEventsOnly = false, List<(double T, double Target)>? partial = null)
    {
        using var rig = new Rig();
        if (budget is int b) rig.Host.AdvanceBudget = b;
        var bindings = new ScriptBindings(); bindings.Characters["a"] = rig.Agent();
        var busy = rig.Create(Busy, bindings);
        var spinner = rig.Create(Spinner);
        busy.Tracing = spinner.Tracing = true;
        rig.Run(busy); rig.Run(spinner);
        var lines = new List<string>();
        foreach (double target in targets)
        {
            while (true)
            {
                var result = rig.Host.Advance(target);
                foreach (var item in result.Trace)
                {
                    if (item.ScriptEvent is { } e)
                        lines.Add(string.Create(CultureInfo.InvariantCulture,
                            $"{e.Type} @{e.TimeMs} i{(ReferenceEquals(e.Instance, busy) ? 1 : 2)} x{e.Execution?.Id} s{e.Statement} b{(e.Branch is { } br ? string.Join(".", br) : "")} {e.Status} {e.Event}"));
                    else if (!requestEventsOnly || item.RuntimeEvent is RequestStartedEvent or RequestCompletedEvent or RequestCancelledEvent)
                        lines.Add(item.RuntimeEvent!.Describe());
                }
                if (result.ReachedTarget) break;
                Assert.True(rig.Host.ProcessedTime <= target);
                partial?.Add((rig.Host.ProcessedTime, target));
            }
            Assert.Equal(target, rig.Host.ProcessedTime);
        }
        lines.AddRange(rig.Raised);
        return lines;
    }

    static readonly double[] Targets = [0, 100, 250, 1000, 3000];

    [Fact]
    public void TinyBudgetsGiveTheSameTraceAsTheDefault()
    {
        var expected = Trace(null, Targets);
        Assert.Contains("Out end @300", expected);
        Assert.Contains("Out tick 300 @15", expected);
        foreach (int budget in new[] { 1, 2, 3, 5, 17, 250 })
        {
            var partial = new List<(double, double)>();
            Assert.Equal(expected, Trace(budget, Targets, partial: partial));
            Assert.NotEmpty(partial);
        }
    }

    [Fact]
    public void ArbitrarySplitsOfTimeAndBudgetGiveTheSameScriptTrace()
    {
        var expected = Trace(null, Targets, requestEventsOnly: true);
        foreach (var (budget, step) in new[] { (1, 1.0), (3, 7.0), (11, 33.0), (1_000_000, 10.0), (2, 70.0) })
        {
            var targets = new List<double> { 0 };
            for (double t = step; t < 3000; t += step) targets.Add(t);
            targets.Add(3000);
            Assert.Equal(expected, Trace(budget, targets, requestEventsOnly: true));
        }
    }

    [Fact]
    public void AnExhaustedBudgetStopsAtAStatementBoundaryWithoutMovingTime()
    {
        using var rig = new Rig();
        rig.Host.AdvanceBudget = 10;
        var instance = rig.Create("Event Out(ByVal S As String)\nPublic Sub Main()\n Dim i As Long\n For i = 1 To 100\n Next\n RaiseEvent Out(\"done\")\n Sleep 50\n RaiseEvent Out(\"later\")\nEnd Sub\n");
        var execution = rig.Run(instance);
        var first = rig.Host.Advance(1000);
        Assert.False(first.ReachedTarget);
        Assert.Equal(0, rig.Host.ProcessedTime);
        Assert.Equal(0, rig.Clock.NowMs);
        Assert.Equal(ScriptExecutionState.Running, execution.State);
        Assert.Empty(rig.Raised);
        int advances = 1;
        while (!rig.Host.Advance(1000).ReachedTarget) advances++;
        Assert.InRange(advances, 10, 12);
        Assert.Equal(["Out done @0", "Out later @50"], rig.Raised);
        Assert.Equal(ScriptExecutionState.Completed, execution.State);
        Assert.True(rig.Host.Advance(1000).ReachedTarget);
    }

    [Fact]
    public void TheBudgetIsAHostSettingNotAnInstanceLimit()
    {
        using var rig = new Rig();
        Assert.Equal(1_000_000, rig.Host.AdvanceBudget);
        Assert.Equal(ScriptHost.DefaultAdvanceBudget, rig.Host.AdvanceBudget);
        Assert.Throws<ArgumentOutOfRangeException>(() => rig.Host.AdvanceBudget = 0);
        rig.Create("Public Sub Main()\nEnd Sub\n", options: new ScriptInstanceOptions(0, new ScriptLimits { MaxStatementsPerTime = 10 }));
        Assert.Equal(1_000_000, rig.Host.AdvanceBudget);
        // the per-time limit stays per execution: a runaway execution fails with 1050, its neighbour runs on
        var bad = rig.Run(rig.Create("Public Sub Main()\n Do\n Loop\nEnd Sub\n"));
        var good = rig.Run(rig.Create("Event Out(ByVal S As String)\nPublic Sub Main()\n Sleep 5\n RaiseEvent Out(\"ok\")\nEnd Sub\n"));
        rig.Advance(10);
        Assert.Equal(1050, bad.Error!.Number);
        Assert.Equal(ScriptExecutionState.Completed, good.State);
        Assert.Equal(["Out ok @5"], rig.Raised);
    }
}
