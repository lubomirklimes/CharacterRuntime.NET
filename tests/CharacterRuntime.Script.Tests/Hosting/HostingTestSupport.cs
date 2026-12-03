using CharacterRuntime.Core;
using CharacterRuntime.Script.Values;
using CharacterRuntime.Tests;
using Xunit;

namespace CharacterRuntime.Script.Tests.Hosting;

/// <summary>A script host on a manual clock with the runtime-services character (idle off), recording every agent-host step the
/// advance loop makes (CharacterScript.md §9.3), every script event and every <c>RaiseEvent</c> of the script.</summary>
sealed class Rig : IDisposable
{
    public readonly ManualClock Clock = new();
    public readonly AgentHost Agents;
    public readonly ScriptHost Host;
    /// <summary>The clock time of every <c>AgentHost.Advance</c> the loop made.</summary>
    public readonly List<double> Steps = [];
    public readonly List<ScriptEvent> Events = [];
    /// <summary>"name arg1 arg2 @time" for every script <c>RaiseEvent</c>.</summary>
    public readonly List<string> Raised = [];

    public Rig()
    {
        Agents = new AgentHost(Clock);
        Host = new ScriptHost(Agents, Clock) { AfterRuntimeAdvance = _ => Steps.Add(Clock.NowMs) };
    }

    public CharacterAgent Agent(string name = "a", bool hidden = false) => Agents.Create(RuntimeCharacter.Source(), new AgentOptions
    {
        Name = name, InitialVisibility = hidden ? AgentVisibility.Hidden : AgentVisibility.Visible,
        Idle = new AgentOptions().Idle with { Enabled = false },
    });

    public ScriptHostInstance Create(string source, ScriptBindings? bindings = null, ScriptInstanceOptions? options = null)
    {
        var parsed = CharacterScript.Parse("Version 1.0\n" + source);
        Assert.True(parsed.Success, string.Join("; ", parsed.Diagnostics));
        var created = Host.CreateInstance(parsed.Tree!, bindings, options);
        Assert.True(created.Succeeded, string.Join(", ", created.Refusals) + " " + string.Join("; ", created.Diagnostics));
        var instance = created.Instance!;
        instance.EventRaised += (_, e) => Raised.Add(string.Join(" ", [e.Name, .. e.Arguments.Select(Text)]) + " @" + Host.ProcessedTime);
        return instance;
    }

    public ScriptHostExecution Run(ScriptHostInstance instance, string entry = "Main", params ScriptValue[] arguments)
    {
        var started = instance.Run(entry, arguments);
        Assert.True(started.Succeeded, string.Join(", ", started.Refusals));
        return started.Execution!;
    }

    public ScriptAdvanceResult Advance(double target)
    {
        var result = Host.Advance(target);
        Events.AddRange(result.ScriptEvents);
        return result;
    }

    public IEnumerable<ScriptEvent> Of(string type) => Events.Where(e => e.Type == type);

    static string Text(ScriptValue v) => v.Type switch
    {
        ScriptScalarType.String => v.AsString,
        ScriptScalarType.Boolean => v.AsBoolean ? "True" : "False",
        _ when v.IsInteger => v.IntegerValue.ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => v.ToString(),
    };

    public void Dispose() { Host.Dispose(); Agents.Dispose(); }

    /// <summary>A host interface description from its JSON text (CS §10.2).</summary>
    public static ScriptInterfaceDescription Interface(string json)
    {
        var description = ScriptInterfaceDescription.FromJson(json, out var diagnostics);
        Assert.True(description is not null, string.Join("; ", diagnostics));
        return description!;
    }

    public static readonly string CalcJson = """
        {"interface": "Calc", "events": [{"name": "Rang", "parameters": [{"name": "N", "type": "Long"}]}], "members": [
            {"name": "Add", "kind": "function", "returns": "Long", "parameters": [{"name": "A", "type": "Long"}, {"name": "B", "type": "Long"}]},
            {"name": "Hint", "kind": "sub", "optional": true, "parameters": []},
            {"name": "Count", "kind": "property", "type": "Long", "access": "readwrite"}]}
        """;
}
