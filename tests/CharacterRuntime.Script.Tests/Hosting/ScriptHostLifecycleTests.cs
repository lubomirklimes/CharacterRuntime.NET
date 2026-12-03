using System.Runtime.CompilerServices;
using CharacterRuntime.Script.Values;
using Xunit;

namespace CharacterRuntime.Script.Tests.Hosting;

/// <summary>Instance and host lifetime (CharacterScript.md §9.7, §10.1): disposal ends the executions, cancels their requests, unloads
/// script-owned characters and unbinds host objects; nothing of a disposed instance stays reachable from the script host or its host
/// objects (leak checks).</summary>
public sealed class ScriptHostLifecycleTests
{
    const string Busy = """
        Dim A As Character
        Dim G As Character
        Dim WithEvents C As Calc
        Public Sub Main()
            Set C = HostObject("calc")
            Set G = LoadCharacter("guide")
            Set A = HostCharacter("a")
            A.Play "Forever"
        End Sub
        Private Sub C_Rang(ByVal N As Long)
            Sleep 10000
        End Sub
        """;

    static ScriptHostObject Calc() => new ScriptHostObject(Rig.Interface(Rig.CalcJson)).Method("Add", c => c.Complete(ScriptValue.FromLong(0)))
        .Property("Count", () => ScriptValue.FromLong(0), _ => { });

    static ScriptBindings Bindings(Rig rig, ScriptHostObject calc)
    {
        var bindings = new ScriptBindings { Resolver = new ScriptResolver { Characters = _ => CharacterRuntime.Tests.RuntimeCharacter.Source() } };
        bindings.Characters["a"] = rig.Agents.Agents.FirstOrDefault(a => a.Name == "a") ?? rig.Agent();
        bindings.HostObjects["calc"] = calc;
        return bindings;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference StartAndDispose(Rig rig, ScriptHostObject calc)
    {
        var instance = rig.Create(Busy, Bindings(rig, calc));
        var execution = rig.Run(instance);
        rig.Advance(rig.Host.ProcessedTime + 100);
        calc.RaiseEvent("Rang", ScriptValue.FromLong(1));
        rig.Advance(rig.Host.ProcessedTime + 100);
        Assert.Equal(2, rig.Agents.Agents.Count);
        Assert.NotEmpty(rig.Host.LiveRequests);
        instance.Dispose();
        instance.Dispose();       // idempotent
        Assert.Equal(ScriptExecutionState.Cancelled, execution.State);      // §9.7: cancelled as in §9.6
        Assert.True(execution.Completion.IsCompleted);
        Assert.Throws<ObjectDisposedException>(() => instance.Run());
        return new WeakReference(instance);
    }

    /// <summary>Returns the events the disposal produced and forgets them: the script events refer to the instance. A helper of its own,
    /// so that no local of the test method (a Debug build keeps them alive) holds the advance result.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void DrainEvents(Rig rig)
    {
        rig.Advance(rig.Host.ProcessedTime + 10);
        rig.Events.Clear();                             // the test's own record of script events refers to the instance
    }

    [Fact]
    public void ADisposedInstanceLeavesNothingBehind()
    {
        using var rig = new Rig();
        var calc = Calc();
        var weak = StartAndDispose(rig, calc);
        Assert.Empty(rig.Host.Instances);
        Assert.Empty(rig.Host.LiveRequests);
        Assert.Equal(0, calc.BindingCount);
        Assert.Equal(["a"], rig.Agents.Agents.Select(a => a.Name));        // the host-bound character stays, the loaded one is gone
        Assert.Empty(rig.Agents.Agents[0].QueuedRequests);                  // its request was cancelled
        DrainEvents(rig);
        for (int i = 0; i < 3 && weak.IsAlive; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
        Assert.False(weak.IsAlive);
    }

    [Fact]
    public void ManyInstancesDoNotAccumulateState()
    {
        using var rig = new Rig();
        var calc = Calc();
        for (int i = 0; i < 25; i++) StartAndDispose(rig, calc);
        Assert.Empty(rig.Host.Instances);
        Assert.Empty(rig.Host.LiveRequests);
        Assert.Equal(0, calc.BindingCount);
        Assert.Single(rig.Agents.Agents);
    }

    [Fact]
    public void DisposingTheScriptHostEndsEveryInstance()
    {
        var rig = new Rig();
        var calc = Calc();
        var one = rig.Create(Busy, Bindings(rig, calc));
        var two = rig.Create(Busy, Bindings(rig, calc));
        var first = rig.Run(one); var second = rig.Run(two);
        rig.Advance(50);
        rig.Host.Dispose();
        Assert.True(one.IsDisposed && two.IsDisposed);
        Assert.Equal([ScriptExecutionState.Cancelled, ScriptExecutionState.Cancelled], new[] { first.State, second.State });
        Assert.Equal(0, calc.BindingCount);
        Assert.Single(rig.Agents.Agents);                  // the agent host is not owned: only the script-owned characters left
        Assert.Throws<ObjectDisposedException>(() => rig.Host.Advance(100));
        rig.Host.Dispose();
        rig.Agents.Dispose();
    }

    [Fact]
    public void BindingsAreCheckedAtCreation()
    {
        using var rig = new Rig();
        using var other = new Rig();
        var bindings = new ScriptBindings(); bindings.Characters["a"] = other.Agent();
        var tree = CharacterScript.Parse("Version 1.0\nPublic Sub Main()\nEnd Sub\n").Tree!;
        Assert.Throws<ArgumentException>(() => rig.Host.CreateInstance(tree, bindings));
        // A script that names an unbound host character is refused with its diagnostics.
        var refused = rig.Host.CreateInstance(CharacterScript.Parse("Version 1.0\nDim A As Character\nPublic Sub Main()\n    Set A = HostCharacter(\"x\")\nEnd Sub\n").Tree!);
        Assert.False(refused.Succeeded);
        Assert.NotEmpty(refused.Refusals);
        Assert.Throws<ArgumentException>(() => new ScriptHost(rig.Agents, new CharacterRuntime.Core.ManualClock()));
    }

    [Fact]
    public void DescriptionsInTheBindingsResolveNamesAtCreation()
    {
        using var rig = new Rig();
        var tree = CharacterScript.Parse("Version 1.0\nDim G As Character\nPublic Sub Main()\n    Set G = LoadCharacter(\"robot\")\nEnd Sub\n").Tree!;
        // Without descriptions the id is resolved at run time (1031); with them, it refuses the instance (CS §14).
        Assert.True(rig.Host.CreateInstance(tree).Succeeded);
        var described = new ScriptBindings { CharacterDescriptions = [new ScriptCharacterDescription("guide", ["Wave"], [])], ResourceDescriptions = [] };
        var refused = rig.Host.CreateInstance(tree, described);
        Assert.Equal(["character-unresolved"], refused.Refusals);
    }
}
