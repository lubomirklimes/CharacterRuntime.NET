using System.Text;
using CharacterRuntime.Script;
using static CharacterRuntime.Conformance.Canonical;
using Input = System.Collections.Generic.IReadOnlyDictionary<string, object?>;

namespace CharacterRuntime.Conformance;

/// <summary>
/// The fixture kinds of the CharacterScript suite (Conformance.md §13): <c>script-parse</c> and <c>script-validate</c> through the
/// public CharacterScript operations (CS §10.1), <c>script-eval</c> (<see cref="ScriptEvaluation"/>) and <c>script-run</c>
/// (<see cref="ScriptRunKind"/>). The runner adds no behavior: it decodes the input, calls the implementation and writes down its
/// diagnostics in the canonical form.
/// </summary>
static class ScriptKinds
{
    public static bool Handles(string kind) => kind is "script-parse" or "script-validate" or "script-eval" or "script-run" or "script-semantic";

    public static object? Execute(string kind, Input input, Func<string, byte[]> named) => kind switch
    {
        "script-parse" => Parse(input),
        "script-validate" => Validate(input),
        "script-eval" => ScriptEvaluation.Execute(input),
        "script-run" => ScriptRunKind.Execute(input, named),
        "script-semantic" => ScriptSemanticKind.Execute(input, Environment(In.Map(input, "environment"))),
        _ => throw new ConformanceException("fixture-kind", "Unknown fixture kind: " + kind),
    };

    // ---------------------------------------------------------------- script-parse (CF §13.2)
    static object? Parse(Input input)
    {
        Members(input, "script-parse", "source", "sourceBase64", "limits");
        var parsed = CharacterScript.Parse(Source(input), Limits(input));
        if (parsed.Success) return Obj(("tree", Canonical.Parse(parsed.Tree!.ToCanonicalJson())));
        return Obj(("diagnostics", Diagnostics(parsed.Diagnostics, withSeverity: false)));
    }

    // ---------------------------------------------------------------- script-validate (CF §13.3)
    static object? Validate(Input input)
    {
        Members(input, "script-validate", "source", "sourceBase64", "limits", "environment");
        return Obj(("diagnostics", Diagnostics(Check(input, Environment(In.Map(input, "environment"))), withSeverity: true)));
    }

    /// <summary>Parse and validate (CS §10.1): the parse diagnostics alone when parsing reports an error (validation needs a tree),
    /// otherwise every diagnostic of the categories parse, static and resolve.</summary>
    internal static IReadOnlyList<ScriptDiagnostic> Check(Input input, ScriptEnvironment? environment)
    {
        var parsed = CharacterScript.Parse(Source(input), Limits(input));
        return parsed.Tree is { HasErrors: false } tree ? CharacterScript.Validate(tree, environment) : parsed.Diagnostics;
    }

    /// <summary>The canonical diagnostic list (CF §13.1): <c>{code, severity, line, column}</c> sorted by line, column, code and then
    /// severity (ordinal); <c>script-parse</c> omits the severity.</summary>
    internal static List<object?> Diagnostics(IEnumerable<ScriptDiagnostic> diagnostics, bool withSeverity)
        => [.. diagnostics.Select(d => (Line: (long)d.Span.StartLine, Column: (long)d.Span.StartColumn, d.Code, Severity: d.IsError ? "error" : "warning"))
            .OrderBy(d => d.Line).ThenBy(d => d.Column).ThenBy(d => d.Code, StringComparer.Ordinal).ThenBy(d => d.Severity, StringComparer.Ordinal)
            .Select(d => (object?)(withSeverity ? Obj(("code", d.Code), ("severity", d.Severity), ("line", d.Line), ("column", d.Column))
                : Obj(("code", d.Code), ("line", d.Line), ("column", d.Column))))];

    // ---------------------------------------------------------------- common input members (CF §13.1)
    /// <summary>The script bytes: <c>source</c> encoded as UTF-8 without a byte-order mark, or the exact bytes of <c>sourceBase64</c>.</summary>
    internal static byte[] Source(Input input)
    {
        bool text = input.ContainsKey("source"), bytes = input.ContainsKey("sourceBase64");
        if (text == bytes) throw new ConformanceException("fixture", "A script fixture has exactly one of 'source' and 'sourceBase64'.");
        if (text) return new UTF8Encoding(false, true).GetBytes(In.Text(input, "source"));
        try { return Convert.FromBase64String(In.Text(input, "sourceBase64")); }
        catch (FormatException) { throw new ConformanceException("fixture", "'sourceBase64' is not standard base64."); }
    }

    /// <summary>The host limits of CF §13.1 (each member an integer from 1 to twice the CS §17 default); null for the defaults.</summary>
    internal static ScriptLimits? Limits(Input input)
    {
        if (input.GetValueOrDefault("limits") is null) return null;
        var members = In.Map(input, "limits") ?? throw new ConformanceException("fixture", "'limits' is an object.");
        var limits = new ScriptLimits();
        foreach (var (name, value) in members)
        {
            if (value is not long n || n < 1 || n > int.MaxValue) throw new ConformanceException("fixture", $"Limit '{name}' is not a positive integer.");
            int v = (int)n;
            limits = name switch
            {
                "scriptSize" => limits with { MaxScriptBytes = v },
                "blockNesting" => limits with { MaxBlockNesting = v },
                "parallelNesting" => limits with { MaxParallelNesting = v },
                "expressionDepth" => limits with { MaxExpressionDepth = v },
                "expressionNodes" => limits with { MaxExpressionNodes = v },
                "statements" => limits with { MaxStatements = v },
                "procedures" => limits with { MaxProcedures = v },
                "moduleVariables" => limits with { MaxModuleVariables = v },
                "recordTypes" => limits with { MaxRecordTypes = v },
                "recordFields" => limits with { MaxRecordFields = v },
                "parameters" => limits with { MaxParameters = v },
                "arrayElements" => limits with { MaxArrayElements = v },
                "storageCells" => limits with { MaxStorageCells = v },
                "stringData" => limits with { MaxStringData = v },
                "callDepth" => limits with { MaxCallDepth = v },
                "statementsPerTime" => limits with { MaxStatementsPerTime = v },
                "statementsPerAdvance" => v <= 2 * ScriptHost.DefaultAdvanceBudget ? limits
                    : throw new ConformanceException("fixture", "A limit is outside 1 … twice its default: statementsPerAdvance"),
                "requestsPerExecution" => limits with { MaxRequestsPerExecution = v },
                "characters" => limits with { MaxCharactersPerInstance = v },
                "queuedEvents" => limits with { MaxQueuedEvents = v },
                _ => throw new ConformanceException("fixture", $"Unknown limit '{name}' (CF §13.1)."),
            };
        }
        try { limits.Validate(); }
        catch (ArgumentOutOfRangeException ex) { throw new ConformanceException("fixture", "A limit is outside 1 … twice its default: " + ex.ParamName); }
        return limits;
    }

    /// <summary>The script host's per-advance budget of CF §13.1 <c>statementsPerAdvance</c> (CS §9.3 <i>Partial advance</i>; not an
    /// instance limit), or the default.</summary>
    internal static int AdvanceBudget(Input input) =>
        input.GetValueOrDefault("limits") is Input members && members.GetValueOrDefault("statementsPerAdvance") is long n ? (int)n : ScriptHost.DefaultAdvanceBudget;

    /// <summary>The validation environment of CF §13.3; an absent member is not checked.</summary>
    static ScriptEnvironment? Environment(Input? environment)
    {
        if (environment == null) return null;
        foreach (string key in environment.Keys)
            if (key is not ("characters" or "resources" or "interfaces" or "hostCharacters" or "hostObjects"))
                throw new ConformanceException("fixture", $"Unknown environment member '{key}' (CF §13.3).");
        static IReadOnlyList<T>? Items<T>(Input e, string key, Func<Input, T> item)
            => e.ContainsKey(key) ? [.. In.List(e, key).Select(x => item(x as Input ?? throw new ConformanceException("fixture", $"An item of '{key}' is not an object.")))] : null;
        static string[] Names(Input o, string key) => [.. In.List(o, key).Select(n => n as string ?? throw new ConformanceException("fixture", $"'{key}' lists names."))];
        return new ScriptEnvironment
        {
            Characters = Items(environment, "characters", c => new ScriptCharacterDescription(In.Text(c, "id"), Names(c, "animations"), Names(c, "states"))),
            Resources = Items(environment, "resources", r => new ScriptResourceDescription(In.Text(r, "id"), In.Text(r, "type"), In.TextOrNull(r, "language"),
                r.GetValueOrDefault("durationMs") switch
                {
                    null => null,
                    long ms and >= int.MinValue and <= int.MaxValue => (int)ms,
                    _ => throw new ConformanceException("fixture", "'durationMs' is an integer."),
                })),
            Interfaces = Items(environment, "interfaces", i => ScriptInterfaceDescription.FromJson(Serialize(i), out var problems)
                ?? throw new ConformanceException("fixture", "Invalid interface description: " + string.Join("; ", problems.Select(p => p.Message)))),
            HostCharacters = environment.ContainsKey("hostCharacters") ? Names(environment, "hostCharacters") : null,
            HostObjects = Items(environment, "hostObjects", h => new ScriptHostObjectDescription(In.Text(h, "name"), In.Text(h, "interface"))),
        };
    }

    /// <summary>Refuses input members the kind does not define (a fixture error, CF §12.2).</summary>
    internal static void Members(Input input, string kind, params string[] allowed)
    {
        foreach (string key in input.Keys)
            if (!allowed.Contains(key)) throw new ConformanceException("fixture", $"'{key}' is not an input member of {kind}.");
    }
}
