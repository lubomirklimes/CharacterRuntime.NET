using CharacterRuntime.Script.Values;
using Xunit;

namespace CharacterRuntime.Script.Tests.Hosting;

/// <summary>Host objects (CharacterScript.md §10.2): synchronous and deferred completion, failures (20,000–29,999 and 1060), missing
/// optional members (438), cancellation of an abandoned call, properties, events to several instances (§9.5) and unbinding.</summary>
public sealed class ScriptHostObjectTests
{
    const string Script = """
        Event Out(ByVal S As String)
        Dim C As Calc
        Public Sub Main()
            Set C = HostObject("calc")
            Dim N As Long
            On Error Resume Next
            N = C.Add(2, 3)
            RaiseEvent Out(CStr(N) & " " & CStr(Err.Number))
        End Sub
        """;

    static (Rig, ScriptHostObject, ScriptHostInstance) Start(Action<ScriptHostCall> add, string script = Script, int count = 0)
    {
        var rig = new Rig();
        int stored = count;
        var calc = new ScriptHostObject(Rig.Interface(Rig.CalcJson)).Method("Add", add)
            .Property("Count", () => ScriptValue.FromLong(stored), v => stored = v.AsLong);
        var bindings = new ScriptBindings(); bindings.HostObjects["calc"] = calc;
        return (rig, calc, rig.Create(script, bindings));
    }

    static int Sum(ScriptHostCall c) => (int)(c.Arguments[0].IntegerValue + c.Arguments[1].IntegerValue);

    [Fact]
    public void ASynchronousCompletionContinuesTheStatement()
    {
        var calls = new List<ScriptHostCall>();
        var (rig, _, instance) = Start(c => { calls.Add(c); c.Complete(ScriptValue.FromLong(Sum(c))); });
        using var _ = rig;
        rig.Run(instance);
        rig.Advance(0);
        Assert.Equal(["Out 5 0 @0"], rig.Raised);
        var call = Assert.Single(calls);
        Assert.Equal((1, "calc", "Add"), (call.Number, call.Binding, call.Member));
        Assert.True(call.IsCompleted);
        Assert.Single(rig.Of("script-host-call"));
        Assert.Equal(5, Assert.Single(rig.Of("script-host-result")).Result!.Value.IntegerValue);
    }

    [Fact]
    public void ADeferredCompletionResumesAtTheNextSettle()
    {
        ScriptHostCall? pending = null;
        var (rig, _, instance) = Start(c => pending = c);
        using var _ = rig;
        var execution = rig.Run(instance);
        rig.Advance(100);
        Assert.Empty(rig.Raised);
        Assert.Equal(ScriptExecutionState.Running, execution.State);
        Assert.Equal([100], rig.Steps);  // a pending host call is not a request: no runtime step before the target
        pending!.Complete(ScriptValue.FromLong(9));
        pending.Complete(ScriptValue.FromLong(10));     // every completion after the first is ignored
        rig.Advance(250);
        Assert.Equal(["Out 9 0 @100"], rig.Raised);
        Assert.Equal(100, Assert.Single(rig.Of("script-host-result")).TimeMs);
    }

    [Fact]
    public void ACompletionFromAnotherThreadIsTakenAtSettle()
    {
        ScriptHostCall? pending = null;
        var (rig, _, instance) = Start(c => pending = c);
        using var _ = rig;
        rig.Run(instance);
        rig.Advance(0);
        var thread = new Thread(() => pending!.Complete(ScriptValue.FromLong(4)));
        thread.Start(); thread.Join();
        rig.Advance(1);
        Assert.Equal(["Out 4 0 @0"], rig.Raised);     // input is taken by the settle at T, before the clock moves
    }

    [Theory]
    [InlineData(20_000, 20_000)]
    [InlineData(29_999, 29_999)]
    [InlineData(null, 1060)]
    public void FailuresAreHostErrorsOr1060(int? number, int expected)
    {
        var (rig, _, instance) = Start(c => c.Fail(number));
        using var _ = rig;
        rig.Run(instance);
        rig.Advance(0);
        Assert.Equal([$"Out 0 {expected} @0"], rig.Raised);
        Assert.Equal(expected, Assert.Single(rig.Of("script-host-result")).ErrorNumber);
    }

    [Fact]
    public void BrokenHandlersAre1060AndMisuseInsideAHandlerPropagates()
    {
        Exception? misuse = null;
        var (rig, _, instance) = Start(c => { misuse = Record.Exception(() => c.Fail(19_999)); throw new FormatException("host bug"); });
        using (rig)
        {
            rig.Run(instance);
            rig.Advance(0);
            Assert.IsType<ArgumentOutOfRangeException>(misuse);
            Assert.Equal(["Out 0 1060 @0"], rig.Raised);     // the handler threw (its own bug, after a misuse it caught): 1060
        }
        var (rig1, _, instance1) = Start(c => c.Fail(5));
        using (rig1)
        {
            rig1.Run(instance1);
            // a misuse escaping the handler propagates as misuse (decision N.11)
            Assert.Throws<ArgumentOutOfRangeException>(() => rig1.Host.Advance(0));
        }
        var (rig2, _, instance2) = Start(c => c.Complete(ScriptValue.FromString("five")));
        using (rig2)
        {
            rig2.Run(instance2);
            rig2.Advance(0);
            Assert.Equal(["Out 0 1060 @0"], rig2.Raised);    // a function result that does not convert
        }
        var (rig3, _, instance3) = Start(_ => throw new InvalidOperationException("host bug"));
        using (rig3)
        {
            rig3.Run(instance3);
            rig3.Advance(0);
            Assert.Equal(["Out 0 1060 @0"], rig3.Raised);
        }
    }

    [Fact]
    public void AnOptionalMemberTheHostDoesNotImplementIs438()
    {
        var (rig, _, instance) = Start(c => c.Complete(ScriptValue.FromLong(0)), """
            Event Out(ByVal S As String)
            Dim C As Calc
            Public Sub Main()
                Set C = HostObject("calc")
                On Error Resume Next
                C.Hint
                RaiseEvent Out(CStr(Err.Number))
            End Sub
            """);
        using var _ = rig;
        rig.Run(instance);
        rig.Advance(0);
        Assert.Equal(["Out 438 @0"], rig.Raised);
    }

    [Fact]
    public void ARequiredMemberTheHostDoesNotImplementIsMisuse()
    {
        using var rig = new Rig();
        var calc = new ScriptHostObject(Rig.Interface(Rig.CalcJson)).Method("Add", c => c.Complete());
        var bindings = new ScriptBindings(); bindings.HostObjects["calc"] = calc;
        var tree = CharacterScript.Parse("Version 1.0\n" + Script).Tree!;
        Assert.Throws<ArgumentException>(() => rig.Host.CreateInstance(tree, bindings));
        Assert.Empty(rig.Host.Instances);
    }

    [Fact]
    public void AnAbandonedCallIsCancelledAndItsLateCompletionIgnored()
    {
        ScriptHostCall? pending = null;
        var (rig, _, instance) = Start(c => pending = c);
        using var _ = rig;
        var execution = rig.Run(instance);
        rig.Advance(10);
        Assert.False(pending!.Cancellation.IsCancellationRequested);
        execution.Cancel();
        Assert.True(pending.Cancellation.IsCancellationRequested);
        pending.Complete(ScriptValue.FromLong(1));
        rig.Advance(20);
        Assert.Empty(rig.Raised);
        Assert.Equal(ScriptExecutionState.Cancelled, execution.State);
        Assert.Empty(rig.Of("script-host-result"));
    }

    [Fact]
    public void PropertiesAreSynchronous()
    {
        var (rig, _, instance) = Start(c => c.Complete(ScriptValue.FromLong(0)), """
            Event Out(ByVal S As String)
            Dim C As Calc
            Public Sub Main()
                Set C = HostObject("calc")
                C.Count = C.Count + 40
                RaiseEvent Out(CStr(C.Count))
            End Sub
            """, count: 2);
        using var _ = rig;
        rig.Run(instance);
        rig.Advance(0);
        Assert.Equal(["Out 42 @0"], rig.Raised);
    }

    [Fact]
    public void EventsReachEveryBoundInstanceAndStopAfterDisposal()
    {
        const string listener = """
            Event Out(ByVal S As String)
            Dim WithEvents C As Calc
            Public Sub Main()
                Set C = HostObject("calc")
            End Sub
            Private Sub C_Rang(ByVal N As Long)
                RaiseEvent Out(CStr(N))
            End Sub
            """;
        using var rig = new Rig();
        var calc = new ScriptHostObject(Rig.Interface(Rig.CalcJson)).Method("Add", c => c.Complete(ScriptValue.FromLong(0)))
            .Property("Count", () => ScriptValue.FromLong(0), _ => { });
        var bindings = new ScriptBindings(); bindings.HostObjects["calc"] = calc;
        var one = rig.Create(listener, bindings);
        var two = rig.Create(listener, bindings);
        Assert.Equal(2, calc.BindingCount);
        rig.Run(one); rig.Run(two);
        rig.Advance(0);
        calc.RaiseEvent("Rang", ScriptValue.FromInteger(7));      // converted to the parameter type (Long)
        rig.Advance(10);
        Assert.Equal(["Out 7 @0", "Out 7 @0"], rig.Raised);     // queued at the settle at T (0), before the clock moves
        Assert.Throws<ArgumentException>(() => calc.RaiseEvent("Rang"));
        Assert.Throws<ArgumentException>(() => calc.RaiseEvent("Missing"));

        one.Dispose();
        Assert.Equal(1, calc.BindingCount);
        calc.RaiseEvent("Rang", ScriptValue.FromLong(8));
        rig.Advance(20);
        Assert.Equal(["Out 7 @0", "Out 7 @0", "Out 8 @10"], rig.Raised);
        two.Dispose();
        Assert.Equal(0, calc.BindingCount);
        Assert.Empty(rig.Host.Instances);
    }
}
