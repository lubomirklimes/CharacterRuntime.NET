using CharacterRuntime.Core;
using CharacterRuntime.Script.Tests.Execution;
using CharacterRuntime.Script.Values;
using Xunit;

namespace CharacterRuntime.Script.Tests.Hosting;

/// <summary>
/// Disposal of the script host or of an instance while an <c>advance</c> runs (CharacterScript.md §9.6, §9.7, §10.1; RT §2 request
/// cancellation): it takes effect at once at T, the advance stops — the clock and the agent host do not move further, the remaining
/// settle rounds do not run, <c>reachedTarget</c> is false — and nothing of the disposed instances runs, stays subscribed or keeps
/// a runtime request; every later operation is misuse.
/// </summary>
public sealed class ScriptHostDisposalTests
{
    const string Out = "Event Out(ByVal S As String)\n";

    static ScriptBindings Bind(Rig rig, ScriptHostObject? calc = null, CharacterAgent? agent = null, Action? resolving = null)
    {
        var bindings = new ScriptBindings
        {
            Resolver = new ScriptResolver { Characters = _ => { resolving?.Invoke(); return CharacterRuntime.Tests.RuntimeCharacter.Source(); } },
        };
        if (agent is not null) bindings.Characters["a"] = agent;
        if (calc is not null) bindings.HostObjects["calc"] = calc;
        return bindings;
    }

    static ScriptHostObject Calc(Action<ScriptHostCall> add) => new ScriptHostObject(Rig.Interface(Rig.CalcJson)).Method("Add", add)
        .Property("Count", () => ScriptValue.FromLong(0), _ => { });

    static void Stopped(Rig rig, ScriptAdvanceResult result, double t)
    {
        Assert.False(result.ReachedTarget);
        Assert.Equal(t, rig.Host.ProcessedTime);
        Assert.Equal(t, rig.Clock.NowMs);                   // the clock and the agent host did not move on
        Assert.All(rig.Steps, s => Assert.True(s <= t, $"step at {s}"));
        Assert.Empty(rig.Host.Instances);
        Assert.Empty(rig.Host.LiveRequests);
        Assert.False(rig.Host.IsSuspended);
        Assert.Throws<ObjectDisposedException>(() => rig.Host.Advance(t));
        Assert.Throws<ObjectDisposedException>(() => rig.Host.Advance(t + 1000));
    }

    [Fact]
    public void DisposingTheHostFromAnEventListenerStopsTheAdvance()
    {
        using var rig = new Rig();
        var one = rig.Create(Out + "Public Sub Main()\n    Sleep 5\n    RaiseEvent Out(\"x\")\n    RaiseEvent Out(\"never\")\nEnd Sub\n");
        var two = rig.Create(Out + "Public Sub Main()\n    Sleep 7\n    RaiseEvent Out(\"two\")\nEnd Sub\n");
        one.EventRaised += (_, _) => { rig.Host.Dispose(); rig.Host.Dispose(); };     // repeated disposal is harmless
        var a = rig.Run(one); var b = rig.Run(two);
        var result = rig.Host.Advance(100);
        Stopped(rig, result, 5);
        Assert.Equal(["Out x @5"], rig.Raised);              // the running statement finishes; nothing runs after it
        Assert.True(one.IsDisposed && two.IsDisposed);
        Assert.Equal(ScriptExecutionState.Cancelled, a.State);
        Assert.Equal(ScriptExecutionState.Cancelled, b.State);
        Assert.True(a.Completion.IsCompleted && b.Completion.IsCompleted);
        Assert.Throws<ObjectDisposedException>(() => one.Run());
        one.Dispose();
        rig.Host.Dispose();
    }

    [Fact]
    public void DisposingTheHostFromAHostMethodStopsTheAdvance()
    {
        using var rig = new Rig();
        var calc = Calc(call => { rig.Host.Dispose(); call.Complete(ScriptValue.FromLong(5)); });
        var one = rig.Create(Out + "Dim C As Calc\nPublic Sub Main()\n    Set C = HostObject(\"calc\")\n    Sleep 3\n    Dim N As Long\n    N = C.Add(2, 3)\n    RaiseEvent Out(CStr(N))\nEnd Sub\n", Bind(rig, calc));
        var two = rig.Create(Out + "Public Sub Main()\n    Sleep 4\n    RaiseEvent Out(\"two\")\nEnd Sub\n");
        var a = rig.Run(one); var b = rig.Run(two);
        Stopped(rig, rig.Host.Advance(100), 3);
        Assert.Empty(rig.Raised);
        Assert.Equal(ScriptExecutionState.Cancelled, a.State);
        Assert.Equal(ScriptExecutionState.Cancelled, b.State);
        Assert.Equal(0, calc.BindingCount);
        calc.RaiseEvent("Rang", ScriptValue.FromLong(1));   // no instance is subscribed any more
    }

    [Fact]
    public void ADeferredHostCallIsAbandonedByDisposalAndALaterCompletionIsIgnored()
    {
        using var rig = new Rig();
        ScriptHostCall? pending = null;
        var calc = Calc(call => pending = call);
        var one = rig.Create(Out + "Dim C As Calc\nPublic Sub Main()\n    Set C = HostObject(\"calc\")\n    RaiseEvent Out(CStr(C.Add(2, 3)))\nEnd Sub\n", Bind(rig, calc));
        var two = rig.Create(Out + "Public Sub Main()\n    Sleep 5\n    RaiseEvent Out(\"two\")\nEnd Sub\n");
        two.EventRaised += (_, _) => rig.Host.Dispose();
        var a = rig.Run(one); rig.Run(two);
        Stopped(rig, rig.Host.Advance(100), 5);
        Assert.NotNull(pending);
        Assert.True(pending!.Cancellation.IsCancellationRequested);      // §9.6: host calls receive a cancellation signal
        Assert.Equal(ScriptExecutionState.Cancelled, a.State);
        var thread = new Thread(() => pending.Complete(ScriptValue.FromLong(5)));    // an async completion after disposal
        thread.Start(); thread.Join();
        pending.Complete(ScriptValue.FromLong(5));
        Assert.Equal(["Out two @5"], rig.Raised);
    }

    [Fact]
    public void ADeferredHostCallCompletedAfterTheHostWasDisposedFromItsHandler()
    {
        using var rig = new Rig();
        ScriptHostCall? pending = null;
        var calc = Calc(call => { pending = call; rig.Host.Dispose(); });
        var one = rig.Create(Out + "Dim C As Calc\nPublic Sub Main()\n    Set C = HostObject(\"calc\")\n    RaiseEvent Out(CStr(C.Add(2, 3)))\nEnd Sub\n", Bind(rig, calc));
        var a = rig.Run(one);
        Stopped(rig, rig.Host.Advance(100), 0);
        Assert.True(pending!.Cancellation.IsCancellationRequested);
        pending.Complete(ScriptValue.FromLong(5));
        Assert.Empty(rig.Raised);
        Assert.Equal(ScriptExecutionState.Cancelled, a.State);
    }

    [Fact]
    public void DisposalDuringAnAdvanceCancelsTheScriptsRequestsOnly()
    {
        using var rig = new Rig();
        var agent = rig.Agent();
        var one = rig.Create(Out + """
            Dim A As Character
            Dim G As Character
            Public Sub Main()
                Set A = HostCharacter("a")
                Set G = LoadCharacter("guide")
                Parallel
                Branch
                    A.Play "Forever"
                Branch
                    G.Play "Forever"
                Branch
                    Sleep 5
                    RaiseEvent Out("dispose")
                    RaiseEvent Out("never")
                End Parallel
            End Sub
            """, Bind(rig, agent: agent));
        var unloaded = new List<string>();
        rig.Host.CharacterUnloaded += (_, e) => unloaded.Add(e.Id);
        one.EventRaised += (_, _) => rig.Host.Dispose();
        var execution = rig.Run(one);
        rig.Advance(2);
        var requests = rig.Host.LiveRequests.Select(r => r.Request).ToList();
        Assert.Equal(2, requests.Count);
        var own = agent.Play("Wave");                       // the host's own request, queued behind the script's
        var result = rig.Host.Advance(100);
        Stopped(rig, result, 5);
        Assert.Equal(["Out dispose @5"], rig.Raised);
        Assert.Equal(ScriptExecutionState.Cancelled, execution.State);
        Assert.All(requests, r => Assert.Equal(RequestStatus.Cancelled, r.Status));
        Assert.All(requests, r => Assert.Equal(5, r.EndedAtMs));
        Assert.Equal(["guide"], unloaded);
        Assert.Equal([agent], rig.Agents.Agents);           // the script-owned character is gone, the host-bound one stays
        Assert.False(own.IsTerminal);                       // the host's own request is untouched (§9.6)
        Assert.Equal(2, result.ScriptEvents.Count(e => e.Type == "script-request-ended"));
        rig.Clock.Set(1000); rig.Agents.Advance();          // the application drives its agent host again
        Assert.Equal(RequestStatus.Completed, own.Status);
    }

    [Fact]
    public void DisposingTheHostWhileAnotherInstanceIsSuspended()
    {
        using var rig = new Rig();
        var one = rig.Create(Out + "Public Sub Main()\n    RaiseEvent Out(\"one\")\nEnd Sub\n");
        var two = rig.Create(Out + "Public Sub Main()\n    RaiseEvent Out(\"two\")\nEnd Sub\n");
        one.Suspend();
        two.EventRaised += (_, _) => rig.Host.Dispose();
        var a = rig.Run(one); rig.Run(two);
        Stopped(rig, rig.Host.Advance(100), 0);
        Assert.False(one.IsSuspended);
        Assert.Equal(ScriptExecutionState.Cancelled, a.State);
        Assert.Equal(["Out two @0"], rig.Raised);
        Assert.Throws<ObjectDisposedException>(() => one.Resume());

        // between two advances, while suspended
        using var other = new Rig();
        var three = other.Create(Out + "Public Sub Main()\n    RaiseEvent Out(\"three\")\nEnd Sub\n");
        three.Suspend();
        var c = other.Run(three);
        Assert.False(other.Advance(10).ReachedTarget);
        other.Host.Dispose();
        Assert.False(three.IsSuspended || other.Host.IsSuspended);
        Assert.Equal(ScriptExecutionState.Cancelled, c.State);
    }

    [Fact]
    public void DisposingTheHostFromScriptHostListeners()
    {
        // from a script event listener while requests are observed (script-request-ended), from CharacterLoaded inside a statement and
        // from CharacterUnloaded inside the disposal itself: no listener sees a half-disposed host, nothing is modified while enumerated
        foreach (var trigger in new[] { "script-request-ended", "loaded", "unloaded" })
        {
            using var rig = new Rig();
            var agent = rig.Agent();
            var one = rig.Create(Out + """
                Dim A As Character
                Dim G As Character
                Public Sub Main()
                    Set A = HostCharacter("a")
                    A.Play "Wave"
                    Set G = LoadCharacter("guide")
                    G.Play "Forever"
                End Sub
                """, Bind(rig, agent: agent));
            var two = rig.Create(Out + "Dim G As Character\nPublic Sub Main()\n    Set G = LoadCharacter(\"guide\")\n    Sleep 1000\nEnd Sub\n", Bind(rig));
            int listened = 0;
            if (trigger == "script-request-ended") one.ScriptEventRaised += (_, e) => { if (e.Type == trigger) { listened++; rig.Host.Dispose(); } };
            if (trigger == "loaded") rig.Host.CharacterLoaded += (_, _) => { listened++; rig.Host.Dispose(); };
            if (trigger == "unloaded")
            {
                rig.Host.CharacterUnloaded += (_, _) => { listened++; rig.Host.Dispose(); };
                // the disposal itself unloads the script-owned characters: the listener disposes again, reentrantly
                one.ScriptEventRaised += (_, e) => { if (e.Type == "script-request-ended") rig.Host.Dispose(); };
            }
            var a = rig.Run(one); var b = rig.Run(two);
            var result = rig.Host.Advance(10_000);
            Assert.True(listened > 0, trigger);
            Assert.False(result.ReachedTarget);
            Assert.Empty(rig.Host.Instances);
            Assert.Empty(rig.Host.LiveRequests);
            Assert.Equal([agent], rig.Agents.Agents);
            Assert.True(a.State != ScriptExecutionState.Running && b.State == ScriptExecutionState.Cancelled, trigger);
            Assert.Throws<ObjectDisposedException>(() => rig.Host.Advance(rig.Host.ProcessedTime));
        }
    }

    [Fact]
    public void DisposingAnInstanceFromItsOwnCallbacksDuringAnAdvance()
    {
        // instance disposal (not the host's): the advance continues for the other instances; the disposed one runs nothing more
        foreach (var from in new[] { "listener", "method" })
        {
            using var rig = new Rig();
            ScriptHostInstance? one = null;
            var calc = Calc(call => { one!.Dispose(); call.Complete(ScriptValue.FromLong(1)); });
            one = rig.Create(Out + """
                Dim C As Calc
                Public Sub Main()
                    Set C = HostObject("calc")
                    Parallel
                    Branch
                        Sleep 5
                        RaiseEvent Out("x")
                        Dim N As Long
                        N = C.Add(1, 2)
                        RaiseEvent Out("never")
                    Branch
                        Sleep 50
                        RaiseEvent Out("never")
                    End Parallel
                End Sub
                """, Bind(rig, calc));
            var two = rig.Create(Out + "Public Sub Main()\n    Sleep 7\n    RaiseEvent Out(\"two\")\nEnd Sub\n");
            if (from == "listener") one.EventRaised += (_, _) => one.Dispose();
            var a = rig.Run(one); var b = rig.Run(two);
            Assert.True(rig.Advance(100).ReachedTarget);
            Assert.Equal(["Out x @5", "Out two @7"], rig.Raised);
            Assert.True(one.IsDisposed);
            Assert.Equal(ScriptExecutionState.Cancelled, a.State);
            Assert.Equal(ScriptExecutionState.Completed, b.State);
            Assert.Equal([two], rig.Host.Instances);
            Assert.Equal(0, calc.BindingCount);
        }
    }

    [Fact]
    public void NothingOfTheStatementThatDisposedReachesTheRuntime()
    {
        // the host method disposes while the statement evaluates its arguments: the request the statement then makes, or the character
        // it loads, must not outlive the instance (no orphaned request, no orphaned script-owned agent)
        foreach (var statement in new[] { "A.MoveTo C.Add(100, 0), 0", "A.Play \"Forever\" & Left$(\"x\", C.Add(0, 0))",
                     "Set G = LoadCharacter(\"guide\")", "A.Left = C.Add(1, 0)" })
        {
            using var rig = new Rig();
            var agent = rig.Agent();
            var calc = Calc(call => { rig.Host.Dispose(); call.Complete(ScriptValue.FromLong(call.Arguments[0].AsLong)); });
            // LoadCharacter: the host's character resolver is the callback that disposes
            var bindings = Bind(rig, calc, agent, resolving: () => rig.Host.Dispose());
            var one = rig.Create(Out + $"Dim C As Calc\nDim A As Character\nDim G As Character\nPublic Sub Main()\n    Set C = HostObject(\"calc\")\n    Set A = HostCharacter(\"a\")\n    Sleep 3\n    {statement}\n    RaiseEvent Out(\"never\")\nEnd Sub\n", bindings);
            var a = rig.Run(one);
            var result = rig.Host.Advance(100);
            Assert.False(result.ReachedTarget);
            Assert.Equal(3, rig.Host.ProcessedTime);
            Assert.Empty(rig.Raised);
            Assert.Equal(ScriptExecutionState.Cancelled, a.State);
            Assert.Empty(rig.Host.LiveRequests);
            Assert.Equal([agent], rig.Agents.Agents);
            Assert.All(agent.QueuedRequests, r => Assert.True(r.IsTerminal, statement));
            Assert.Empty(agent.QueuedRequests);
        }
    }

    [Fact]
    public void DisposingFromTheCharacterOptionsCallbackLoadsNoCharacter()
    {
        // the options callback runs after the resolver; disposing there must not leave a script-owned agent behind either
        using var rig = new Rig();
        var agent = rig.Agent();
        var calc = Calc(call => call.Complete(ScriptValue.FromLong(0)));
        rig.Host.CharacterOptions = _ => { rig.Host.Dispose(); return new AgentOptions(); };
        var one = rig.Create(Out + "Dim G As Character\nPublic Sub Main()\n    Sleep 3\n    Set G = LoadCharacter(\"guide\")\n    RaiseEvent Out(\"never\")\nEnd Sub\n", Bind(rig, calc, agent));
        var a = rig.Run(one);
        Assert.False(rig.Host.Advance(100).ReachedTarget);
        Assert.Empty(rig.Raised);
        Assert.Equal(ScriptExecutionState.Cancelled, a.State);
        Assert.Equal([agent], rig.Agents.Agents);
    }

    [Fact]
    public void InputForADisposedHostIsIgnored()
    {
        using var rig = new Rig();
        var agent = rig.Agent();
        var calc = Calc(call => call.Complete(ScriptValue.FromLong(0)));
        var one = rig.Create(Out + "Dim WithEvents C As Calc\nDim WithEvents A As Character\nPublic Sub Main()\n    Set C = HostObject(\"calc\")\n    Set A = HostCharacter(\"a\")\n    Sleep 100\nEnd Sub\nSub C_Rang(ByVal N As Long)\nEnd Sub\nSub A_Click()\nEnd Sub\n", Bind(rig, calc, agent));
        rig.Run(one);
        rig.Advance(10);
        calc.RaiseEvent("Rang", ScriptValue.FromLong(1));   // pending input dropped by the disposal
        one.ReportClick(agent);
        rig.Host.Dispose();
        Assert.Equal(0, calc.BindingCount);
        calc.RaiseEvent("Rang", ScriptValue.FromLong(2));
        Assert.Throws<ObjectDisposedException>(() => one.ReportClick(agent));
        Assert.False(rig.Host.HasInput);
    }
}
