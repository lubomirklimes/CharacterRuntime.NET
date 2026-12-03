using CharacterRuntime.Script.Binding;
using CharacterRuntime.Script.Execution;
using CharacterRuntime.Script.Tests.Binding;
using CharacterRuntime.Script.Tests.Syntax;
using CharacterRuntime.Script.Values;
using Xunit;

namespace CharacterRuntime.Script.Tests.Execution;

/// <summary>An object handle of the test host.</summary>
internal sealed class TestObject(ObjectKind kind, string name) : ScriptObject
{
    public override ObjectKind Kind => kind;
    public override string SourceName => name;
    public Dictionary<string, ScriptValue> Properties { get; } = new(StringComparer.OrdinalIgnoreCase);
    public override string ToString() => name;
}

/// <summary>A member call the test host received.</summary>
internal sealed record TestCall(TestObject Target, string Member, IReadOnlyList<object?> Arguments, ScriptCallContext Context, ScriptOperation Operation, double Time);

/// <summary>
/// A scriptable host for the interpreter tests: characters by id (one handle per id while loaded), host objects by binding name, member
/// calls recorded with their operation (pending by default for requests and host calls, completed for control methods), and every
/// observation. The clock is set by the tests (or by <see cref="Advance"/>).
/// </summary>
internal sealed class TestHost : IScriptHost
{
    int ids;
    readonly Dictionary<string, TestObject> characters = new(StringComparer.OrdinalIgnoreCase);
    public double Now { get; set; }
    public List<ScriptObservation> Observations { get; } = [];
    public List<TestCall> Calls { get; } = [];
    public List<(string Event, ScriptValue[] Arguments)> Raised { get; } = [];
    public List<ScriptFiber> CancelledBranches { get; } = [];
    public List<ScriptExecution> Finished { get; } = [];
    public Dictionary<string, TestObject> HostObjects { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> ResStrings { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Decides the operation of a call; null: requests and host calls stay pending, everything else completes.</summary>
    public Func<TestCall, ScriptOperation?>? OnInvoke { get; set; }
    public Action<EventSymbol, IReadOnlyList<ScriptValue>>? OnRaise { get; set; }
    public int Ended { get; private set; }

    public int NextExecutionId() => ++ids;
    public void Observe(ScriptObservation observation) => Observations.Add(observation);

    public TestObject Character(string id)
    {
        if (!characters.TryGetValue(id, out var c)) characters[id] = c = new TestObject(ObjectKind.Character, char.ToUpperInvariant(id[0]) + id[1..]);
        return c;
    }

    public ScriptObject LoadCharacter(ScriptCallContext context, string id) =>
        id.StartsWith("missing", StringComparison.Ordinal) ? throw new ScriptErrorException(ScriptErrors.CharacterUnavailable) : Character(id);
    public ScriptObject HostCharacter(ScriptCallContext context, string name) => Character(name);
    public ScriptObject HostObject(ScriptCallContext context, string name, string interfaceName)
    {
        if (!HostObjects.TryGetValue(name, out var o)) HostObjects[name] = o = new TestObject(ObjectKind.Host, name);
        return o;
    }
    public ScriptObject LoadResource(ScriptCallContext context, string id) => new TestObject(ObjectKind.Resource, id);
    public string LoadResString(ScriptCallContext context, string id) =>
        ResStrings.TryGetValue(id, out var s) ? s : throw new ScriptErrorException(ScriptErrors.ResourceNotFound);

    public ScriptValue GetProperty(ScriptCallContext context, ScriptObject target, ObjectMember member)
    {
        var o = (TestObject)target;
        if (o.Properties.TryGetValue(member.Name, out var v)) return v;
        return member.Name == "Name" ? ScriptValue.FromString(o.SourceName) : ScriptValue.Default(((ScalarType)member.ValueType!).Scalar);
    }

    public void SetProperty(ScriptCallContext context, ScriptObject target, ObjectMember member, ScriptValue value)
    {
        if (member.Name == "Scale" && value.NumericValue <= 0) throw new ScriptErrorException(ScriptErrors.InvalidProcedureCall);
        ((TestObject)target).Properties[member.Name] = value;
    }

    public ScriptOperation Invoke(ScriptCallContext context, ScriptObject target, ObjectMember member, IReadOnlyList<object?> arguments)
    {
        var call = new TestCall((TestObject)target, member.Name, arguments, context, null!, Now);
        var operation = OnInvoke?.Invoke(call) ?? (member.IsRequest || member.IsHostCall ? new ScriptOperation() : ScriptOperation.Done());
        Calls.Add(call with { Operation = operation });
        return operation;
    }

    public void Unload(ScriptCallContext context, ScriptObject character)
    {
        var o = (TestObject)character;
        if (o.SourceName == "Guide") throw new ScriptErrorException(ScriptErrors.InvalidProcedureCall);
        characters.Remove(o.SourceName.ToLowerInvariant());
    }

    public void RaiseEvent(ScriptCallContext context, EventSymbol @event, IReadOnlyList<ScriptValue> arguments)
    {
        Raised.Add((@event.Name, [.. arguments]));
        OnRaise?.Invoke(@event, arguments);
    }

    public void ExecutionFinished(ScriptExecution execution) => Finished.Add(execution);
    public void BranchCancelled(ScriptFiber branch) => CancelledBranches.Add(branch);
    public void InstanceEnded(ScriptInstance instance) => Ended++;

    /// <summary>The pending operations, oldest first.</summary>
    public IEnumerable<TestCall> Pending => Calls.Where(c => c.Operation.IsPending);

    /// <summary>The <c>script-error</c> events as (number, statement, handled).</summary>
    public List<(int Number, int Statement, bool Handled)> Errors =>
        [.. Observations.OfType<ScriptErrorRaised>().Select(e => (e.Error.Number, e.Error.Statement, e.Handled))];

    /// <summary>The values of the raised events, formatted as text, one string per event: "Name a, b".</summary>
    public List<string> Out => [.. Raised.Select(r => r.Arguments.Length == 0 ? r.Event : r.Event + " " + string.Join(", ", r.Arguments.Select(Text)))];

    public static string Text(ScriptValue v) => v.Type switch
    {
        ScriptScalarType.String => v.AsString,
        ScriptScalarType.Boolean => v.AsBoolean ? "True" : "False",
        _ => ScriptFormatting.ToText(v),
    };

    /// <summary>A simplified <c>advance(target)</c> of §9.3 without agents: settle, then step to each Sleep deadline up to the target.
    /// When the advance budget runs out it stops where it is (decision N.3) and returns false; calling it again continues.</summary>
    public bool Advance(ScriptInstance instance, double target)
    {
        instance.Budget.Reset();
        if (instance.IsSuspended) return true;
        instance.Settle();
        if (instance.Budget.IsExhausted) return false;
        while (Now < target && !instance.IsSuspended)
        {
            double t = instance.NextSleepDeadline(Now) is { } d && d < target ? d : target;
            Now = t;
            instance.Settle();
            if (instance.Budget.IsExhausted) return false;
        }
        return true;
    }

    /// <summary><see cref="Advance"/> repeated until the target is reached; returns the number of calls.</summary>
    public int AdvanceFully(ScriptInstance instance, double target)
    {
        int calls = 1;
        while (!Advance(instance, target)) calls++;
        return calls;
    }
}

internal static class ExecutionTestSupport
{
    public const string OutEvent = "Event Out(ByVal S As String)\n";

    public static BoundProgram Program(string body, ScriptEnvironment? environment = null)
    {
        var parsed = SyntaxTestSupport.Parse(body);
        Assert.True(parsed.Success, string.Join("\n", parsed.Diagnostics));
        var program = CharacterScript.Bind(parsed.Tree!, environment ?? BindingTestSupport.ExampleEnvironment, out var diagnostics);
        Assert.True(!diagnostics.Any(d => d.IsError), string.Join("\n", diagnostics));
        Assert.True(program.IsExecutable, string.Join("\n", diagnostics));
        return program;
    }

    public static ScriptInstance Instance(string body, TestHost host, ScriptLimits? limits = null, long seed = 0)
    {
        var instance = ScriptInstance.Create(Program(body), host, seed, limits, out var refusals);
        Assert.True(instance is not null, string.Join(", ", refusals));
        return instance!;
    }

    /// <summary>Creates an instance, runs <paramref name="entry"/> and settles at T = 0.</summary>
    public static (ScriptInstance Instance, ScriptExecution Execution) Start(string body, TestHost host, string entry = "Main", ScriptLimits? limits = null, IReadOnlyList<ScriptValue>? arguments = null)
    {
        var instance = Instance(body, host, limits);
        var execution = instance.Run(entry, arguments, null, out var refusals);
        Assert.True(execution is not null, string.Join(", ", refusals));
        host.Advance(instance, host.Now);
        return (instance, execution!);
    }

    /// <summary>The script-eval runner over a script body (the version line is added).</summary>
    public static ScriptEvalResult Eval(string body, ScriptLimits? limits = null, long seed = 0, string entry = "Main", IReadOnlyList<ScriptValue>? arguments = null, IReadOnlyDictionary<string, ScriptValue>? named = null)
    {
        var result = ScriptEvalRunner.Run("Version 1.0\n" + body, entry, arguments, named, seed, limits);
        Assert.True(result.Diagnostics is null || !result.Diagnostics.Any(d => d.IsError), result.Diagnostics is null ? "" : string.Join("\n", result.Diagnostics));
        return result;
    }

    /// <summary>Runs <c>Main</c> with the given statements (and <c>Event Out(ByVal S As String)</c>) and returns the raised texts.</summary>
    public static ScriptEvalResult EvalMain(string statements, string declarations = "", ScriptLimits? limits = null, long seed = 0) =>
        Eval(OutEvent + declarations + "\nPublic Sub Main()\n" + statements + "\nEnd Sub\n", limits, seed);

    public static List<string> Out(this ScriptEvalResult result) =>
        [.. result.Raised.Select(r => r.Arguments.Count == 1 ? TestHost.Text(r.Arguments[0]) : string.Join(", ", r.Arguments.Select(TestHost.Text)))];

    public static void Completed(this ScriptEvalResult result)
    {
        Assert.Null(result.Refused);
        Assert.True(result.Status == "completed", $"status {result.Status}, error {result.Error}, errors {string.Join(";", result.Errors)}");
    }

    /// <summary>The statement id of the first statement whose source starts with <paramref name="text"/> (trimmed).</summary>
    public static int StatementId(BoundProgram program, string text) =>
        program.StatementsById.Where(kv => SourceOf(program, kv.Value).StartsWith(text, StringComparison.Ordinal)).Select(kv => kv.Key).DefaultIfEmpty(-1).Min();

    static string SourceOf(BoundProgram program, BoundStatement s) => program.Tree.Text.Substring(s.Span.Start, Math.Min(s.Span.Length, program.Tree.Text.Length - s.Span.Start)).Trim();
}
