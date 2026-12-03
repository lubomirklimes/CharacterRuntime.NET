using CharacterRuntime.Script;
using CharacterRuntime.Script.Execution;
using static CharacterRuntime.Conformance.Canonical;
using Input = System.Collections.Generic.IReadOnlyDictionary<string, object?>;

namespace CharacterRuntime.Conformance;

/// <summary>
/// The fixture kind <c>script-eval</c> (Conformance.md §13.4): the input is decoded and the script is parsed and validated here; the
/// execution itself needs the headless engine of the CharacterScript interpreter (<c>Execution/</c>), which this build does not
/// contain yet.
/// <para><b>Extension point.</b> When the interpreter exists, implement <see cref="Run"/>: create one instance with no characters, host
/// objects or resources (seed and limits from <see cref="EvalInput"/>), run the entry with the arguments, advance the script host to
/// each <c>Sleep</c> deadline while the execution sleeps, stop at a wait that can never continue, and return
/// <see cref="Result"/>. Everything else of the kind (input checks, typed values, the diagnostics result) is already here.</para>
/// </summary>
static class ScriptEvaluation
{
    /// <summary>The decoded <c>script-eval</c> input.</summary>
    /// <param name="Arguments">Positional arguments, or null when <see cref="NamedArguments"/> is given (or neither).</param>
    internal sealed record EvalInput(byte[] Source, string Entry, IReadOnlyList<ScriptValue>? Arguments,
        IReadOnlyList<KeyValuePair<string, ScriptValue>>? NamedArguments, long Seed, ScriptLimits? Limits, int AdvanceBudget);

    public static object? Execute(Input input)
    {
        ScriptKinds.Members(input, "script-eval", "source", "sourceBase64", "entry", "arguments", "seed", "limits");
        // Validation first: a script with an error is {"diagnostics": …} as in §13.3. The instance has no characters, resources or
        // host objects, so nothing is resolved against an environment.
        var diagnostics = ScriptKinds.Check(input, environment: null);
        if (diagnostics.Any(d => d.IsError)) return Obj(("diagnostics", ScriptKinds.Diagnostics(diagnostics, withSeverity: true)));
        return Run(Decode(input));
    }

    static EvalInput Decode(Input input)
    {
        IReadOnlyList<ScriptValue>? positional = null; IReadOnlyList<KeyValuePair<string, ScriptValue>>? named = null;
        switch (input.GetValueOrDefault("arguments"))
        {
            case null: break;
            case IReadOnlyDictionary<string, object?> map: named = [.. map.Select(p => KeyValuePair.Create(p.Key, TypedValues.FromTyped(p.Value)))]; break;
            case IEnumerable<object?> list: positional = [.. list.Select(TypedValues.FromTyped)]; break;
            default: throw new ConformanceException("fixture", "'arguments' is a list of typed values or an object of named typed values.");
        }
        string entry = input.ContainsKey("entry") ? In.Text(input, "entry") : "Main";
        return new EvalInput(ScriptKinds.Source(input), entry, positional, named, In.Int(input, "seed", 0), ScriptKinds.Limits(input), ScriptKinds.AdvanceBudget(input));
    }

    /// <summary>Runs the decoded input on the headless engine (see the class remarks).</summary>
    static object? Run(EvalInput input)
    {
        var named = input.NamedArguments?.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        var result = ScriptEvalRunner.Run(input.Source, input.Entry, input.Arguments, named, input.Seed, input.Limits, input.AdvanceBudget);
        if (result.Diagnostics is { } diagnostics) return Obj(("diagnostics", ScriptKinds.Diagnostics(diagnostics, withSeverity: true)));
        if (result.Refused is { } refused) return Refused(refused);
        return Result(result.Status!, result.Raised.Select(r => (r.Event, r.Arguments)),
            result.Errors.Select(e => ((long)e.Number, (long)e.Statement, e.Handled)),
            result.Error is { } f ? ((long)f.Number, (long)f.Statement) : null);
    }

    /// <summary>The canonical <c>script-eval</c> result (CF §13.4): <paramref name="status"/> ∈ completed, failed, ended, running;
    /// <paramref name="raised"/> every <c>RaiseEvent</c> as (declared event name, arguments); <paramref name="errors"/> every
    /// <c>script-error</c> event as (number, statement, handled); <paramref name="error"/> the execution's final error.</summary>
    internal static SortedDictionary<string, object?> Result(string status, IEnumerable<(string Event, IReadOnlyList<ScriptValue> Arguments)> raised,
        IEnumerable<(long Number, long Statement, bool Handled)> errors, (long Number, long Statement)? error)
        => Obj(("status", status),
            ("raised", raised.Select(r => (object?)List(r.Event, ListOf(r.Arguments.Select(TypedValues.ToTyped)))).ToList()),
            ("errors", errors.Select(e => (object?)Obj(("number", e.Number), ("statement", e.Statement), ("handled", e.Handled))).ToList()),
            ("error", error is { } f ? Obj(("number", f.Number), ("statement", f.Statement)) : null));

    /// <summary>The result when <c>createInstance</c> or <c>run</c> refuses (CF §13.4): the sorted refusal codes.</summary>
    internal static SortedDictionary<string, object?> Refused(IEnumerable<string> codes) => Obj(("refused", ListOf(codes.Order(StringComparer.Ordinal))));
}
