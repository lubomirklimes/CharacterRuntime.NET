using CharacterRuntime.Core;
using Xunit;

namespace CharacterRuntime.Script.Tests.Hosting;

/// <summary>Character requests of scripts (CharacterScript.md §8.3, §9.1, §9.6): cancellation of the requests an execution owns only,
/// Stop by the host (1020), PlayState preemption (D-17, V-10), script-owned characters (§8.1, §8.2).</summary>
public sealed class ScriptHostRequestTests
{
    const string Out = "Event Out(ByVal S As String)\n";

    static (Rig Rig, CharacterAgent Agent, ScriptHostInstance Instance) Start(string body)
    {
        var rig = new Rig();
        var agent = rig.Agent();
        var bindings = new ScriptBindings(); bindings.Characters["a"] = agent;
        var instance = rig.Create(Out + "Dim A As Character\n" + body, bindings);
        return (rig, agent, instance);
    }

    [Fact]
    public async Task CancellingAnExecutionCancelsOnlyTheRequestsItOwns()
    {
        var (rig, agent, instance) = Start("""
            Public Sub Main()
                Set A = HostCharacter("a")
                A.Play "Forever"
            End Sub
            """);
        using var _ = rig;
        var execution = rig.Run(instance);
        rig.Advance(250);
        var hostRequest = agent.Play("Wave");        // the host's own request, queued behind the script's
        Assert.True(execution.Cancel());
        Assert.False(execution.Cancel());
        rig.Advance(1000);
        Assert.Equal(ScriptExecutionState.Cancelled, execution.State);
        Assert.Equal(ScriptExecutionState.Cancelled, (await execution.Completion).State);
        var ended = Assert.Single(rig.Of("script-request-ended"));
        Assert.Equal("cancelled", ended.Status);
        Assert.Equal(250, ended.TimeMs);
        Assert.Equal(RequestStatus.Completed, hostRequest.Status);
        Assert.Empty(rig.Host.LiveRequests);
    }

    [Fact]
    public void AStopByTheHostIsError1020InTheScript()
    {
        var (rig, agent, instance) = Start("""
            Public Sub Main()
                Set A = HostCharacter("a")
                On Error Resume Next
                A.Play "Forever"
                RaiseEvent Out(CStr(Err.Number) & " " & Err.Source)
            End Sub
            """);
        using var _ = rig;
        var execution = rig.Run(instance);
        rig.Advance(100);
        agent.StopAll();
        rig.Advance(200);
        Assert.Equal(["Out 1020 a @100"], rig.Raised);
        Assert.Equal(ScriptExecutionState.Completed, execution.State);
    }

    [Fact]
    public void PlayStateIsPreemptedByTheNextRequest()
    {
        // D-17 / V-10: PlayState completes when its request starts; the next request of the same character preempts it.
        var (rig, agent, instance) = Start("""
            Public Sub Main()
                Set A = HostCharacter("a")
                A.PlayState "GREETINGS"
                RaiseEvent Out("state")
                A.Play "Wave"
                RaiseEvent Out("wave")
            End Sub
            """);
        using var _ = rig;
        var runtime = new List<AgentEvent>();
        rig.Run(instance);
        runtime.AddRange(rig.Advance(1000).RuntimeEvents);
        Assert.Equal(["Out state @0", "Out wave @200"], rig.Raised);
        var first = runtime.OfType<RequestCancelledEvent>().Single();
        Assert.Equal(0, first.TimeMs);
        Assert.Equal(RequestEndReason.Interrupted, first.Reason);
        Assert.Equal(2, rig.Of("script-request-ended").Count());
        // The state request's operation completed when it started; the request itself ends preempted.
        Assert.Equal([("cancelled", 0.0), ("completed", 200.0)], rig.Of("script-request-ended").Select(e => (e.Status!, e.TimeMs)));
    }

    [Fact]
    public void ScriptOwnedCharactersAreLoadedHiddenAndUnloaded()
    {
        using var rig = new Rig();
        var loaded = new List<string>(); var unloaded = new List<string>();
        rig.Host.CharacterLoaded += (_, e) => loaded.Add(e.Id);
        rig.Host.CharacterUnloaded += (_, e) => unloaded.Add(e.Id);
        var bindings = new ScriptBindings { Resolver = new ScriptResolver { Characters = id => id == "guide" ? CharacterRuntime.Tests.RuntimeCharacter.Source() : null } };
        var instance = rig.Create(Out + """
            Dim G As Character
            Dim H As Character
            Public Sub Main()
                Set G = LoadCharacter("guide")
                Set H = LoadCharacter("guide")
                RaiseEvent Out(CStr(G Is H) & " " & CStr(G.Visible) & " " & G.Name)
                G.Show
                Unload G
                On Error Resume Next
                G.Play "Wave"
                RaiseEvent Out(CStr(Err.Number))
                Err.Clear
                Set G = LoadCharacter("robot")
                RaiseEvent Out(CStr(Err.Number))
                Set G = LoadCharacter("guide")
            End Sub
            """, bindings);
        var execution = rig.Run(instance);
        rig.Advance(2000);
        Assert.Equal(ScriptExecutionState.Completed, execution.State);
        // §8.2: Unload sets the variables that refer to the character to Nothing (91); an unknown id is 1031.
        Assert.Equal(["Out True False guide", "Out 91", "Out 1031"], rig.Raised.Select(r => r[..r.IndexOf(" @", StringComparison.Ordinal)]));
        Assert.Equal(["guide", "guide"], loaded);
        Assert.Equal(["guide"], unloaded);
        Assert.Single(rig.Agents.Agents);
        instance.Dispose();
        Assert.Equal(["guide", "guide"], unloaded);
        Assert.Empty(rig.Agents.Agents);
    }

    [Fact]
    public void HostBoundCharactersCannotBeUnloadedAndStayAfterDisposal()
    {
        var (rig, agent, instance) = Start("""
            Public Sub Main()
                Set A = HostCharacter("a")
                Unload A
            End Sub
            """);
        using var _ = rig;
        var execution = rig.Run(instance);
        rig.Advance(0);
        Assert.Equal(5, execution.Error!.Number);
        instance.Dispose();
        Assert.Equal([agent], rig.Agents.Agents);
    }
}
