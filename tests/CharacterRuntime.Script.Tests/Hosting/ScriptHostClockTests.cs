using CharacterRuntime.Script.Values;
using Xunit;

namespace CharacterRuntime.Script.Tests.Hosting;

/// <summary>The advance loop of CharacterScript.md §9.3: T moves only through <c>advance</c>, to Sleep deadlines and — while a request is
/// awaited — to the agent host's next due time (R2), never by fixed polling; the debugger freezes T; misuse throws.</summary>
public sealed class ScriptHostClockTests
{
    const string Out = "Event Out(ByVal S As String)\n";

    [Fact]
    public void SleepDeadlinesAreTheOnlyStepsWithoutRequests()
    {
        using var rig = new Rig();
        var instance = rig.Create(Out + """
            Public Sub Main()
                Sleep 1000
                RaiseEvent Out("a")
                Sleep 500
                RaiseEvent Out("b")
            End Sub
            """);
        var execution = rig.Run(instance);
        rig.Advance(10_000);
        Assert.Equal([1000, 1500, 10_000], rig.Steps);
        Assert.Equal(["Out a @1000", "Out b @1500"], rig.Raised);
        Assert.Equal(ScriptExecutionState.Completed, execution.State);
        Assert.Equal(10_000, rig.Host.ProcessedTime);
        Assert.Equal(10_000, rig.Clock.NowMs);
    }

    [Fact]
    public void AnAwaitedRequestStepsToTheAgentHostsDueTimesOnly()
    {
        using var rig = new Rig();
        var agent = rig.Agent();
        var bindings = new ScriptBindings(); bindings.Characters["a"] = agent;
        var instance = rig.Create(Out + """
            Dim A As Character
            Public Sub Main()
                Set A = HostCharacter("a")
                A.Play "Greet"
                RaiseEvent Out("done")
            End Sub
            """, bindings);
        rig.Run(instance);
        rig.Advance(5000);
        // Greet has three 100 ms frames: the loop visits the frame boundaries (R2), then jumps to the target.
        var ended = Assert.Single(rig.Of("script-request-ended"));
        Assert.Equal(300, ended.TimeMs);
        Assert.Equal("completed", ended.Status);
        Assert.Equal(["Out done @300"], rig.Raised);
        Assert.Equal(rig.Steps.Order(), rig.Steps);
        Assert.Equal(rig.Steps.Distinct(), rig.Steps);
        Assert.All(rig.Steps, t => Assert.True(t % 100 == 0, t.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Assert.True(rig.Steps.Count <= 6, string.Join(", ", rig.Steps));
        Assert.Equal(5000, rig.Steps[^1]);
    }

    [Fact]
    public async Task AdvanceToTheProcessedTimeSettlesWithoutMovingTheClock()
    {
        using var rig = new Rig();
        var instance = rig.Create(Out + "Public Sub Main()\n    RaiseEvent Out(\"x\")\nEnd Sub\n");
        var execution = rig.Run(instance);
        rig.Advance(0);
        Assert.Empty(rig.Steps);
        Assert.Equal(["Out x @0"], rig.Raised);
        Assert.Equal(ScriptExecutionState.Completed, execution.State);
        Assert.True(execution.Completion.IsCompletedSuccessfully);
        Assert.Equal(ScriptExecutionState.Completed, (await execution.Completion).State);
    }

    [Fact]
    public void MisuseOfAdvanceThrows()
    {
        using var rig = new Rig();
        rig.Advance(100);
        Assert.Throws<ArgumentOutOfRangeException>(() => rig.Host.Advance(99));
        Assert.Throws<ArgumentOutOfRangeException>(() => rig.Host.Advance(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => rig.Host.Advance(double.PositiveInfinity));
        rig.Clock.Advance(5);
        Assert.Throws<InvalidOperationException>(() => rig.Host.Advance(200));
    }

    [Fact]
    public void AdvanceIsNotReentrant()
    {
        using var rig = new Rig();
        var instance = rig.Create(Out + "Public Sub Main()\n    RaiseEvent Out(\"x\")\nEnd Sub\n");
        Exception? inner = null;
        instance.EventRaised += (_, _) => inner = Record.Exception(() => rig.Host.Advance(50));
        rig.Run(instance);
        rig.Advance(10);
        Assert.IsType<InvalidOperationException>(inner);
    }

    [Fact]
    public void TheDebuggerFreezesTheProcessedTime()
    {
        using var rig = new Rig();
        var instance = rig.Create(Out + """
            Public Sub Main()
                Sleep 100
                RaiseEvent Out("a")
            End Sub
            """);
        instance.Suspend();
        var execution = rig.Run(instance);
        rig.Advance(1000);
        Assert.True(instance.IsSuspended);
        Assert.True(rig.Host.IsSuspended);
        Assert.Equal(0, rig.Host.ProcessedTime);
        Assert.Equal(0, rig.Clock.NowMs);
        Assert.NotNull(instance.SuspendedStatement);
        Assert.NotEmpty(instance.Frames(execution));
        Assert.Equal(ScriptExecutionState.Running, execution.State);

        // Resumed, the Sleep counts from the frozen T, not from the target of the suspended call.
        instance.Resume();
        rig.Advance(1000);
        Assert.Equal(["Out a @100"], rig.Raised);
        Assert.Equal(ScriptExecutionState.Completed, execution.State);
    }

    [Fact]
    public void ExecutionsAreNumberedPerScriptHostAcrossInstances()
    {
        using var rig = new Rig();
        var one = rig.Create(Out + "Public Sub Main()\n    RaiseEvent Out(\"1\")\nEnd Sub\n");
        var two = rig.Create(Out + "Public Sub Main()\n    RaiseEvent Out(\"2\")\nEnd Sub\n");
        var a = rig.Run(one); var b = rig.Run(two);
        Assert.Equal([1, 2], new[] { a.Id, b.Id });
        Assert.Equal(["instance-busy"], one.Run().Refusals);
        rig.Advance(0);
        Assert.Equal(3, rig.Run(one).Id);
        rig.Advance(0);
        // Instances settle in creation order.
        Assert.Equal(["Out 1 @0", "Out 2 @0", "Out 1 @0"], rig.Raised);
    }

    [Fact]
    public void RunRefusalsAreReportedNotThrown()
    {
        using var rig = new Rig();
        var instance = rig.Create("Public Sub Main(ByVal N As Long)\nEnd Sub\n");
        Assert.Equal(["unknown-entry"], instance.Run("Other").Refusals);
        Assert.Equal(["argument-missing"], instance.Run("Main").Refusals);
        Assert.True(instance.Run("Main", [ScriptValue.FromLong(1)]).Succeeded);
    }
}
