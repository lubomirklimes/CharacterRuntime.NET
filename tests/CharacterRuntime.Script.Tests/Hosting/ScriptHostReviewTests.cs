using CharacterRuntime.Core;
using CharacterRuntime.Script.Values;
using Xunit;

namespace CharacterRuntime.Script.Tests.Hosting;

/// <summary>Host robustness at the edges of CharacterScript.md §9.3/§9.6/§10: the runtime's bounded event buffer, non-finite property
/// values, failing listeners, overlong host strings, object identity of leases and handles, resource read failures and host misuse.</summary>
public sealed class ScriptHostReviewTests
{
    const string Out = "Event Out(ByVal S As String)\n";

    static (Rig rig, ScriptHostInstance instance, CharacterAgent agent) WithCharacter(string source, ScriptResolver? resolver = null)
    {
        var rig = new Rig();
        var agent = rig.Agent();
        var bindings = new ScriptBindings { Resolver = resolver }; bindings.Characters["a"] = agent;
        return (rig, rig.Create(Out + "Dim A As Character\n" + source, bindings), agent);
    }

    // ─────────────────────────────────────────── runtime event delivery (§9.3) ───────────────────────────────────────────

    [Fact]
    public void ThousandsOfInstantRequestsAtOneTimeDoNotOverflowTheRuntimeEventBuffer()
    {
        var (rig, instance, agent) = WithCharacter("""
            Public Sub Main()
                Set A = HostCharacter("a")
                Dim i As Long
                For i = 1 To 3000
                    A.Wait 0
                Next
                RaiseEvent Out("done")
            End Sub
            """);
        using var _ = rig;
        var execution = rig.Run(instance);
        var result = rig.Advance(0);
        Assert.Equal(ScriptExecutionState.Completed, execution.State);
        Assert.Equal(["Out done @0"], rig.Raised);
        Assert.Equal(3000, result.RuntimeEvents.OfType<RequestCompletedEvent>().Count());
        Assert.Equal(3000, rig.Of("script-request-ended").Count());
        agent.Play("Greet");
        rig.Advance(1000);
        Assert.Null(agent.ActiveRequest);
    }

    [Fact]
    public void TheTraceKeepsExecutionOrderOfRuntimeAndScriptEvents()
    {
        var (rig, instance, _) = WithCharacter("""
            Public Sub Main()
                Set A = HostCharacter("a")
                A.Wait 0
                A.Wait 0
            End Sub
            """);
        using var _ = rig;
        rig.Run(instance);
        var trace = rig.Advance(0).Trace;
        string Item(ScriptTraceItem i) => i.ScriptEvent is { } s ? s.Type : i.RuntimeEvent!.GetType().Name;
        var order = trace.Select(Item).Where(n => n is "script-submitted" or "script-request-ended" or nameof(RequestCompletedEvent)).ToList();
        Assert.Equal(["script-submitted", nameof(RequestCompletedEvent), "script-request-ended",
            "script-submitted", nameof(RequestCompletedEvent), "script-request-ended"], order);
    }

    // ─────────────────────────────────────────── non-finite property values (DECISIONS N.5) ───────────────────────────────────────────

    [Fact]
    public void ANonFiniteCharacterPropertyReadIsAnOverflow()
    {
        var (rig, instance, _) = WithCharacter("""
            Public Sub Main()
                Set A = HostCharacter("a")
                On Error Resume Next
                A.Scale = 1E+307
                RaiseEvent Out("set " & Err.Number)
                Err.Clear
                Dim w As Double
                w = A.Width
                RaiseEvent Out("width " & Err.Number & " " & Err.Source)
                Err.Clear
                w = A.Height
                RaiseEvent Out("height " & Err.Number)
                Err.Clear
                w = A.Scale
                RaiseEvent Out("scale " & Err.Number & " " & (w = 1E+307))
            End Sub
            """);
        using var _ = rig;
        var execution = rig.Run(instance);
        rig.Advance(10);
        Assert.Equal(["Out set 0 @0", "Out width 6 a @0", "Out height 6 @0", "Out scale 0 True @0"], rig.Raised);
        Assert.Equal(ScriptExecutionState.Completed, execution.State);
    }

    // ─────────────────────────────────────────── failing listeners (DECISIONS N.6) ───────────────────────────────────────────

    [Fact]
    public void AFailingRequestEndedListenerNeitherHangsTheExecutionNorLeaksTheRequest()
    {
        var (rig, instance, _) = WithCharacter("""
            Public Sub Main()
                Set A = HostCharacter("a")
                A.Play "Greet"
                RaiseEvent Out("after")
            End Sub
            """);
        using var _ = rig;
        bool armed = true;
        instance.ScriptEventRaised += (_, e) =>
        {
            if (armed && e.Type == "script-request-ended") { armed = false; throw new InvalidOperationException("listener bug"); }
        };
        var execution = rig.Run(instance);
        var thrown = Assert.Throws<InvalidOperationException>(() => rig.Host.Advance(1000));
        Assert.Equal("listener bug", thrown.Message);
        Assert.Equal(1000, rig.Host.ProcessedTime);
        Assert.Equal(ScriptExecutionState.Completed, execution.State);
        Assert.Equal(["Out after @300"], rig.Raised);
        Assert.Empty(rig.Host.LiveRequests);
        // The events of the interrupted advance are returned by the next one.
        Assert.Contains(rig.Advance(2000).ScriptEvents, e => e.Type == "script-ended");
        Assert.True(instance.IsIdle);
    }

    [Fact]
    public void AFailingScriptEndedListenerSeesTheCompletionAndTheRequestsAlreadyCancelled()
    {
        var (rig, instance, agent) = WithCharacter("""
            Public Sub Main()
                Set A = HostCharacter("a")
                A.PlayState "SPEAKING"
                Sleep 100
                Err.Raise 5
            End Sub
            """);
        using var _ = rig;
        ScriptHostExecution? execution = null;
        bool completedFirst = false;
        instance.ScriptEventRaised += (_, e) =>
        {
            if (e.Type != "script-ended") return;
            completedFirst = execution!.Completion.IsCompleted;
            throw new InvalidOperationException("listener");
        };
        execution = rig.Run(instance);
        Assert.Throws<InvalidOperationException>(() => rig.Host.Advance(1000));
        Assert.True(completedFirst);
        Assert.True(execution.Completion.IsCompletedSuccessfully);
        Assert.Equal(ScriptExecutionState.Failed, execution.State);
        Assert.Equal(5, execution.Error!.Number);
        Assert.True(instance.IsIdle);
        Assert.Empty(rig.Host.LiveRequests);
        rig.Advance(5000);
        Assert.Null(agent.ActiveRequest);
    }

    [Fact]
    public void AFailingRaiseEventListenerDoesNotInterruptTheStatement()
    {
        using var rig = new Rig();
        var instance = rig.Create(Out + """
            Public Sub Main()
                Parallel
                Branch
                    RaiseEvent Out("a")
                Branch
                    Sleep 5
                End Parallel
                RaiseEvent Out("z")
            End Sub
            """);
        instance.EventRaised += (_, e) => { if (e.Arguments[0].AsString == "a") throw new InvalidOperationException("listener"); };
        var execution = rig.Run(instance);
        Assert.Throws<InvalidOperationException>(() => rig.Host.Advance(10));
        Assert.Equal(["Out a @0", "Out z @5"], rig.Raised);
        Assert.Equal(ScriptExecutionState.Completed, execution.State);
        rig.Advance(20);
    }

    [Fact]
    public void AFailingListenerDuringDisposeIsRethrownAfterTheDisposal()
    {
        var (rig, instance, _) = WithCharacter("""
            Public Sub Main()
                Set A = HostCharacter("a")
                A.Play "Greet"
            End Sub
            """);
        using var _ = rig;
        instance.ScriptEventRaised += (_, e) => { if (e.Type == "script-ended") throw new InvalidOperationException("listener"); };
        var execution = rig.Run(instance);
        rig.Advance(0);
        Assert.Throws<InvalidOperationException>(instance.Dispose);
        Assert.True(instance.IsDisposed);
        Assert.True(execution.Completion.IsCompletedSuccessfully);
        Assert.Equal(ScriptExecutionState.Cancelled, execution.State);
        Assert.Empty(rig.Host.LiveRequests);
        Assert.Empty(rig.Host.Instances);
    }

    // ─────────────────────────────────────────── host strings and the string limit (DECISIONS N.7, N.8) ───────────────────────────────────────────

    const string EdJson = """
        {"interface": "Ed", "events": [{"name": "A", "parameters": [{"name": "S", "type": "String"}]}], "members": [
            {"name": "Get", "kind": "function", "returns": "String", "parameters": []},
            {"name": "Go", "kind": "sub", "parameters": []},
            {"name": "Text", "kind": "property", "type": "String", "access": "read"}]}
        """;

    static ScriptHostObject Ed(Func<string> text, Action<ScriptHostCall>? go = null) => new ScriptHostObject(Rig.Interface(EdJson))
        .Method("Get", c => c.Complete(ScriptValue.FromString(text())))
        .Method("Go", go ?? (c => c.Complete()))
        .Property("Text", () => ScriptValue.FromString(text()));

    const string Reads = Out + """
        Dim E As Ed
        Public Sub Main()
            Set E = HostObject("ed")
            Dim s As String
            On Error Resume Next
            s = E.Get()
            RaiseEvent Out("fn " & Len(s) & " " & Err.Number)
            Err.Clear
            s = E.Text
            RaiseEvent Out("prop " & Len(s) & " " & Err.Number)
        End Sub
        """;

    static List<string> ReadHostStrings(int length, ScriptLimits? limits = null)
    {
        using var rig = new Rig();
        var bindings = new ScriptBindings(); bindings.HostObjects["ed"] = Ed(() => new string('x', length));
        var execution = rig.Run(rig.Create(Reads, bindings, new ScriptInstanceOptions(0, limits)));
        rig.Advance(0);
        return [.. rig.Raised, execution.State + " " + execution.Error?.Number];
    }

    [Fact]
    public void HostStringsLongerThanTheInstanceLimitAre1060()
    {
        Assert.Equal(["Out fn 65536 0 @0", "Out prop 65536 0 @0", "Completed "], ReadHostStrings(65_536));
        Assert.Equal(["Out fn 0 1060 @0", "Out prop 0 1060 @0", "Completed "], ReadHostStrings(200_000));
        // a lowered limit (the script's own texts below stay within 12 scalar values)
        var lowered = new ScriptLimits { MaxStringLength = 12 };
        Assert.Equal(["Out fn 12 0 @0", "Out prop 12 0 @0", "Completed "], ReadHostStrings(12, lowered));
        Assert.Equal(["Out fn 0 1060 @0", "Out prop 0 1060 @0", "Completed "], ReadHostStrings(13, lowered));
    }

    [Fact]
    public void OverlongEntryArgumentsAreRefused()
    {
        using var rig = new Rig();
        const string Entry = Out + "Public Sub Main(ByVal S As String)\n RaiseEvent Out(CStr(Len(S)))\nEnd Sub\n";
        var instance = rig.Create(Entry);
        Assert.Equal(["argument-type"], instance.Run("Main", [ScriptValue.FromString(new string('x', 65_537))]).Refusals);
        Assert.Equal(["argument-type"], instance.Run("Main", namedArguments: new Dictionary<string, ScriptValue> { ["S"] = ScriptValue.FromString(new string('x', 70_000)) }).Refusals);
        var lowered = rig.Create(Entry, options: new ScriptInstanceOptions(0, new ScriptLimits { MaxStringLength = 4 }));
        Assert.Equal(["argument-type"], lowered.Run("Main", [ScriptValue.FromString("12345")]).Refusals);
        Assert.True(lowered.Run("Main", [ScriptValue.FromString("1234")]).Succeeded);
        rig.Advance(0);
        Assert.Equal(["Out 4 @0"], rig.Raised);
    }

    [Fact]
    public void RaisingAnOverlongStringEventIsMisuse()
    {
        using var rig = new Rig();
        var ed = Ed(() => "");
        var bindings = new ScriptBindings(); bindings.HostObjects["ed"] = ed;
        rig.Create(Out + "Dim WithEvents E As Ed\nPublic Sub Main()\n Set E = HostObject(\"ed\")\nEnd Sub\nPrivate Sub E_A(ByVal S As String)\n RaiseEvent Out(CStr(Len(S)))\nEnd Sub\n",
            bindings, new ScriptInstanceOptions(0, new ScriptLimits { MaxStringLength = 100 }));
        rig.Run(rig.Host.Instances[0]);
        rig.Advance(0);
        Assert.Throws<ArgumentException>(() => ed.RaiseEvent("A", ScriptValue.FromString(new string('x', 101))));
        ed.RaiseEvent("A", ScriptValue.FromString(new string('x', 100)));
        rig.Advance(1);
        Assert.Equal(["Out 100 @0"], rig.Raised);
        Assert.Throws<ArgumentException>(() => new ScriptHostObject(Rig.Interface(EdJson)).RaiseEvent("A", ScriptValue.FromString(new string('x', 65_537))));
    }

    [Fact]
    public void TheStringLengthLimitCanOnlyBeLowered()
    {
        new ScriptLimits { MaxStringLength = 65_536 }.Validate();
        new ScriptLimits { MaxStringLength = 1 }.Validate();
        Assert.Throws<ArgumentOutOfRangeException>(() => new ScriptLimits { MaxStringLength = 65_537 }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new ScriptLimits { MaxStringLength = 131_072 }.Validate());
    }

    // ─────────────────────────────────────────── object identity (DECISIONS N.9) ───────────────────────────────────────────

    [Fact]
    public void OneHostObjectUnderTwoNamesIsOneObjectWithOneLease()
    {
        using var rig = new Rig();
        int inFlight = 0, most = 0;
        var pending = new List<ScriptHostCall>();
        var ed = Ed(() => "", c => { inFlight++; most = Math.Max(most, inFlight); pending.Add(c); });
        var bindings = new ScriptBindings(); bindings.HostObjects["e1"] = ed; bindings.HostObjects["e2"] = ed;
        var instance = rig.Create(Out + """
            Dim X As Ed, Y As Ed
            Public Sub Main()
                Set X = HostObject("e1")
                Set Y = HostObject("e2")
                RaiseEvent Out("same " & (X Is Y))
                Parallel
                Branch
                    X.Go
                Branch
                    On Error Resume Next
                    Y.Go
                    RaiseEvent Out("y " & Err.Number & " " & Err.Source)
                End Parallel
            End Sub
            """, bindings);
        rig.Run(instance);
        rig.Advance(0);
        Assert.Equal(1, most);
        Assert.Equal(1, ed.BindingCount);
        Assert.Equal(["Out same True @0", "Out y 1030 e1 @0"], rig.Raised);
        pending[0].Complete();
        rig.Advance(1);
        Assert.True(instance.IsIdle);
        instance.Dispose();
        Assert.Equal(0, ed.BindingCount);
    }

    [Fact]
    public void OneAgentUnderTwoCharacterNamesIsOneCharacter()
    {
        using var rig = new Rig();
        var agent = rig.Agent();
        var bindings = new ScriptBindings(); bindings.Characters["a"] = agent; bindings.Characters["b"] = agent;
        var instance = rig.Create(Out + """
            Dim C As Character, D As Character
            Public Sub Main()
                Set C = HostCharacter("a")
                Set D = HostCharacter("b")
                RaiseEvent Out("same " & (C Is D) & " " & D.Name)
                Parallel
                Branch
                    C.Left = 5
                    Sleep 10
                Branch
                    On Error Resume Next
                    D.Top = 5
                    RaiseEvent Out("d " & Err.Number)
                End Parallel
            End Sub
            """, bindings);
        rig.Run(instance);
        rig.Advance(100);
        Assert.Equal(["Out same True a @0", "Out d 1030 @0"], rig.Raised);
    }

    // ─────────────────────────────────────────── resource reads (DECISIONS N.10) ───────────────────────────────────────────

    [Theory]
    [InlineData("text/plain")]
    [InlineData("audio/wav")]
    [InlineData("audio/mpeg")]
    public void AnyExceptionOfAResourceReadIs1042(string mediaType)
    {
        int reads = 0;
        var resource = new ScriptResource("r", mediaType, () => { reads++; throw new IOException("disk"); },
            durationMs: mediaType == "audio/mpeg" ? 500 : null);
        var (rig, instance, _) = WithCharacter("""
            Public Sub Main()
                Set A = HostCharacter("a")
                On Error Resume Next
                Dim s As String
            """ + (mediaType == "text/plain" ? "\n    s = LoadResString(\"r\")\n" : "\n    A.Speak \"hi\", LoadResource(\"r\")\n") + """
                RaiseEvent Out(Err.Number & " " & Err.Source)
                Err.Clear
            """ + (mediaType == "text/plain" ? "\n    s = LoadResString(\"r\")\n" : "\n    A.Speak \"hi\", LoadResource(\"r\")\n") + """
                RaiseEvent Out(CStr(Err.Number))
            End Sub
            """, new ScriptResolver { Resources = id => id == "r" ? resource : null });
        using var _ = rig;
        rig.Run(instance);
        rig.Advance(0);
        Assert.Equal(["Out 1042 r @0", "Out 1042 @0"], rig.Raised);
        Assert.Equal(1, reads);
    }

    // ─────────────────────────────────────────── host misuse in callbacks (DECISIONS N.11) ───────────────────────────────────────────

    [Fact]
    public void AReentrantAdvanceInsideAHostCallPropagatesAsMisuse()
    {
        using var rig = new Rig();
        var ed = Ed(() => "", c => { rig.Host.Advance(5); c.Complete(); });
        var bindings = new ScriptBindings(); bindings.HostObjects["ed"] = ed;
        rig.Run(rig.Create(Out + "Dim E As Ed\nPublic Sub Main()\n Set E = HostObject(\"ed\")\n On Error Resume Next\n E.Go\n RaiseEvent Out(CStr(Err.Number))\nEnd Sub\n", bindings));
        var thrown = Assert.Throws<InvalidOperationException>(() => rig.Host.Advance(10));
        Assert.Contains("not reentrant", thrown.Message, StringComparison.Ordinal);
        Assert.Empty(rig.Raised);
    }

    [Fact]
    public void MisuseInsideAPropertyAccessorPropagates()
    {
        using var rig = new Rig();
        var ed = new ScriptHostObject(Rig.Interface(EdJson)).Method("Get", c => c.Complete(ScriptValue.FromString(""))).Method("Go", c => c.Complete())
            .Property("Text", () => { rig.Host.Advance(1); return ScriptValue.FromString(""); });
        var bindings = new ScriptBindings(); bindings.HostObjects["ed"] = ed;
        rig.Run(rig.Create(Out + "Dim E As Ed\nPublic Sub Main()\n Set E = HostObject(\"ed\")\n On Error Resume Next\n Dim s As String\n s = E.Text\n RaiseEvent Out(CStr(Err.Number))\nEnd Sub\n", bindings));
        Assert.Throws<InvalidOperationException>(() => rig.Host.Advance(10));
    }

    // ─────────────────────────────────────────── requests cancelled before they start (DECISIONS N.12) ───────────────────────────────────────────

    [Fact]
    public void APlayStateTheHostCancelsBeforeItStartsIs1020()
    {
        var (rig, instance, agent) = WithCharacter("""
            Public Sub Main()
                Set A = HostCharacter("a")
                On Error Resume Next
                A.PlayState "SPEAKING"
                RaiseEvent Out("after " & Err.Number)
            End Sub
            """);
        using var _ = rig;
        agent.Play("Greet");
        rig.Run(instance);
        rig.Advance(10);
        Assert.Empty(rig.Raised);
        var queued = Assert.Single(agent.QueuedRequests);
        queued.Cancel();
        rig.Advance(20);
        Assert.Equal(["Out after 1020 @10"], rig.Raised);   // host input between advances is observed at T
    }
}
