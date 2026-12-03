using CharacterRuntime.Script;
using System.Diagnostics;
using CharacterRuntime.Script.Execution;
using Xunit;
using static CharacterRuntime.Script.Tests.Execution.ExecutionTestSupport;

namespace CharacterRuntime.Script.Tests.Execution;

/// <summary>Decision N.1–N.3: statement limits count work units; the per-time limit fails one execution; the advance budget only stops
/// the advance, which the next one continues exactly.</summary>
public sealed class WorkUnitTests
{
    static void Prompt(Stopwatch watch) => Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");

    [Fact]
    public void ReDimInLoop_Fails1050Promptly_Uncatchable()
    {
        var watch = Stopwatch.StartNew();
        var r = EvalMain("""
            On Error Resume Next
            Dim a() As Long, i As Long
            For i = 1 To 50000
                ReDim a(999000)
            Next
            RaiseEvent Out("done")
            """);
        Prompt(watch);
        Assert.Equal("failed", r.Status);
        Assert.Equal(1050, r.Error!.Value.Number);
        Assert.Empty(r.Raised);
    }

    [Fact]
    public void ReDimCount_IsBulkUnits()
    {
        // each ReDim of 999,001 elements scans the old storage (975 units after the first) and allocates the new one (975 units):
        // about 1,953 units per iteration, so 50 iterations fit in 100,000 and 52 do not
        Assert.Equal("completed", EvalMain("Dim a() As Long, i As Long\nFor i = 1 To 50\n    ReDim a(999000)\nNext").Status);
        Assert.Equal(1050, EvalMain("Dim a() As Long, i As Long\nFor i = 1 To 52\n    ReDim a(999000)\nNext").Error!.Value.Number);
    }

    [Fact]
    public void ArrayCopyAndErase_CountUnits()
    {
        var watch = Stopwatch.StartNew();
        var r = EvalMain("""
            Dim a() As Long, b() As Long, i As Long
            ReDim a(499000)
            For i = 1 To 100000
                b = a
                Erase b
            Next
            """);
        Prompt(watch);
        Assert.Equal(1050, r.Error!.Value.Number);
    }

    [Fact]
    public void LongStringOperations_CountUnits()
    {
        var watch = Stopwatch.StartNew();
        var r = EvalMain("""
            Dim s As String, t As String, i As Long, n As Long
            s = String$(60000, "x")
            For i = 1 To 1000000
                t = s & "y"
                n = n + InStr(s, "y")
            Next
            """);
        Prompt(watch);
        Assert.Equal(1050, r.Error!.Value.Number);
        // short strings cost nothing extra: 25,000 iterations of 4 units stay below the limit
        EvalMain("""
            Dim s As String, t As String, i As Long
            s = String$(1000, "x")
            For i = 1 To 24000
                t = s & "y"
                t = Left$(t, 1000)
            Next
            """).Completed();
    }

    /// <summary>§17: a string built-in call is one bulk operation whose size is the result's length plus the lengths of all its string
    /// arguments (scalar values), floored after the sum: two 600-value arguments cost 1 unit, which the third statement pays.</summary>
    [Theory]
    [InlineData(4, true)]
    [InlineData(3, false)]
    public void StringBuiltin_SumsArgumentsBeforeFlooring(int limit, bool completes)
    {
        var r = Eval(OutEvent + "Dim s As String\nDim n As Long\nPublic Sub Main()\n    s = Space$(600)\n    n = InStr(s, s)\n    RaiseEvent Out(CStr(n))\nEnd Sub\n",
            new ScriptLimits { MaxStatementsPerTime = limit });
        if (completes) { r.Completed(); Assert.Equal(["1"], r.Out()); }
        else { Assert.Equal(1050, r.Error!.Value.Number); Assert.Empty(r.Raised); }
    }

    /// <summary>§17: sizes are scalar values (600 astral scalars are 1,200 UTF-16 code units but cost no unit), and each call is
    /// floored on its own (three calls of 1,023 values cost nothing).</summary>
    [Fact]
    public void StringBuiltin_CountsScalarsPerCall()
    {
        var r = Eval(OutEvent + "Dim s As String\nDim n As Long\nPublic Sub Main()\n    s = String$(600, Chr$(&H1F600))\n    n = Len(s) + Len(s)\n" +
            "    s = Space$(1023)\n    n = Len(s) + Len(s) + Len(s)\n    RaiseEvent Out(CStr(n))\nEnd Sub\n", new ScriptLimits { MaxStatementsPerTime = 5 });
        r.Completed();
        Assert.Equal(["3069"], r.Out());
    }

    [Fact]
    public void RecordCopiesAndFrames_CountUnits()
    {
        var watch = Stopwatch.StartNew();
        var r = Eval(OutEvent + """
            Type Big
                A(1 To 200000) As Long
            End Type
            Dim G As Big
            Sub Touch(ByVal x As Long)
                Dim scratch As Big
            End Sub
            Public Sub Main()
                Dim b As Big, i As Long
                For i = 1 To 100000
                    b = G
                    Touch i
                Next
            End Sub
            """);
        Prompt(watch);
        Assert.Equal(1050, r.Error!.Value.Number);
    }

    [Fact]
    public void PerTimeLimit_FailsOnlyThatExecution()
    {
        var host = new TestHost();
        var instance = Instance(OutEvent + """
            Public Sub Spin()
                Do
                Loop
            End Sub
            Public Sub Tick()
                Dim i As Long
                For i = 1 To 3
                    Sleep 1
                    RaiseEvent Out("tick " & CStr(i))
                Next
            End Sub
            """, host);
        var tick = instance.Run("Tick", null, null, out _)!;
        host.Advance(instance, 0);
        var spin = instance.Run("Spin", null, null, out _);
        Assert.Null(spin);   // one active execution per instance (§3.3): run Spin in a second instance instead
        var other = Instance(OutEvent + "Public Sub Spin()\n    Do\n    Loop\nEnd Sub\n", host);
        var spinning = other.Run("Spin", null, null, out _)!;
        other.Budget = instance.Budget;   // shared, as the script host shares it
        host.AdvanceFully(other, 0);
        Assert.Equal(1050, spinning.Error!.Number);
        host.AdvanceFully(instance, 10);
        Assert.Equal(ScriptExecutionStatus.Completed, tick.Status);
        Assert.Equal(["Out tick 1", "Out tick 2", "Out tick 3"], host.Out);
    }

    const string SleepLoop = OutEvent + """
        Public Sub Main()
            Dim i As Long, k As Long
            For i = 1 To 600000
                Sleep 1
                k = k + 1
                If i Mod 100000 = 0 Then RaiseEvent Out(CStr(i) & " " & CStr(k))
            Next
        End Sub
        """;

    static (List<string> Out, ScriptExecutionStatus Status, int Calls) RunSleepLoop(double step)
    {
        var host = new TestHost();
        var times = new List<string>();
        host.OnRaise = (e, args) => times.Add(host.Now + ": " + TestHost.Text(args[0]));
        var instance = Instance(SleepLoop, host);
        var e = instance.Run("Main", null, null, out _)!;
        int calls = 0;
        for (double t = step; ; t = Math.Min(t + step, 600000))
        {
            calls += host.AdvanceFully(instance, t);
            if (t >= 600000) break;
        }
        return (times, e.Status, calls);
    }

    [Fact]
    public void SleepLoopOver600000ms_OneAdvanceOrSplit_SameOutcome()
    {
        var big = RunSleepLoop(600000);
        Assert.Equal(ScriptExecutionStatus.Completed, big.Status);
        // about 4 units per iteration: 2.4 million units need three advances of 1,000,000
        Assert.Equal(3, big.Calls);
        Assert.Equal(6, big.Out.Count);
        Assert.Equal("600000: 600000 600000", big.Out[^1]);
        var split = RunSleepLoop(997);
        Assert.Equal(ScriptExecutionStatus.Completed, split.Status);
        Assert.Equal(big.Out, split.Out);
    }

    /// <summary>Two executions, nested Parallel branches and a handler interleave at every logical time; the trace is the same with any
    /// advance budget, however small.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(7)]
    [InlineData(13)]
    public void TinyAdvanceBudget_SameTrace(int budget)
    {
        static List<string> Trace(int? budget)
        {
            const string source = OutEvent + """
                Sub Work(ByVal tag As String, ByVal count As Long)
                    Dim i As Long
                    For i = 1 To count
                        RaiseEvent Out(tag & CStr(i))
                        If i Mod 3 = 0 Then Sleep 1
                    Next
                End Sub
                Public Sub Main()
                    Parallel
                    Branch
                        Work "a", 7
                        Parallel
                        Branch
                            Work "c", 5
                        Branch
                            Work "d", 4
                        End Parallel
                    Branch
                        Work "b", 9
                    End Parallel
                    RaiseEvent Out("main")
                End Sub
                Public Sub Second()
                    Work "s", 8
                End Sub
                """;
            var host = new TestHost();
            var trace = new List<string>();
            host.OnRaise = (e, args) => trace.Add(host.Now + " " + TestHost.Text(args[0]));
            var first = Instance(source, host);
            var second = Instance(source, host);
            if (budget is { } b) second.Budget = first.Budget = new ScriptStatementBudget(b);
            else second.Budget = first.Budget;
            first.Run("Main", null, null, out _);
            second.Run("Second", null, null, out _);
            // a minimal two-instance host: settle passes over the instances until nothing progresses; when the budget stops an
            // instance, the advance returns and the next one continues the same pass at that instance (N.3)
            var order = new[] { first, second };
            int next = 0;
            bool passProgressed = false;
            for (int guard = 0; guard < 1_000_000; guard++)
            {
                first.Budget.Reset();
                bool stopped = false;
                while (!stopped)
                {
                    for (; next < order.Length; next++)
                    {
                        if (order[next].Settle()) passProgressed = true;
                        if (order[next].IsStoppedByBudget) { stopped = true; break; }
                    }
                    if (stopped) break;
                    next = 0;
                    if (!passProgressed) break;
                    passProgressed = false;
                }
                if (stopped) continue;
                double? due = new[] { first.NextSleepDeadline(host.Now), second.NextSleepDeadline(host.Now) }.Where(d => d is not null).Min();
                if (due is null) break;
                host.Now = due.Value;
            }
            return trace;
        }

        var reference = Trace(null);
        Assert.Contains(reference, l => l.EndsWith(" main", StringComparison.Ordinal));
        Assert.Equal(reference, Trace(budget));
    }
}
