using static CharacterRuntime.Conformance.Canonical;
using Input = System.Collections.Generic.IReadOnlyDictionary<string, object?>;

namespace CharacterRuntime.Conformance;

/// <summary>
/// The fixture kind <c>script-run</c> (Conformance.md §13.5, §13.6): a script on the runtime and the script host, driven by the runtime
/// steps of §6.1 and the script steps. The as-written run (<see cref="ScriptRunSession"/>) is the result; a fixture without host input
/// is also run as <c>step10</c>, <c>step70</c> and <c>oracle</c>, and each must give the as-written <c>script</c>, <c>executions</c>,
/// <c>requests</c>, <c>calls</c>, <c>inspections</c>, <c>final</c> and <c>end</c>, and per agent the same <c>events</c> and <c>audio</c>; a difference fails
/// the fixture with <c>"&lt;variant&gt;:&lt;path&gt;"</c> (§12.4) through <see cref="GranularityException"/>.
/// </summary>
static class ScriptRunKind
{
    static readonly string[] HostInput = ["reportClick", "reportDoubleClick", "hostEvent", "hostCallComplete"];
    internal static readonly string[] Variants = ["step10", "step70", "oracle"];

    public static object? Execute(Input input, Func<string, byte[]> named)
    {
        ArgumentNullException.ThrowIfNull(input); ArgumentNullException.ThrowIfNull(named);
        ScriptKinds.Members(input, "script-run", "source", "sourceBase64", "agents", "steps", "bindings", "resources");
        var result = new ScriptRunSession(input, named, "as-written").Run();
        if (!HasHostInput(input))
        {
            var reference = Comparable(result);
            foreach (string variant in Variants)
            {
                var other = Comparable(new ScriptRunSession(input, named, variant).Run());
                if (FirstDifference(reference, other) is { } path) throw new GranularityException(result, variant + ":" + path);
            }
        }
        return result;
    }

    /// <summary>The fixture's steps contain host input (§13.6: such fixtures run as written only).</summary>
    internal static bool HasHostInput(Input input) =>
        In.ListOrEmpty(input, "steps").Any(s => s is Input step && HostInput.Contains(step.GetValueOrDefault("op") as string));

    /// <summary>The members the four variants must share (§13.6), with <c>events</c> and <c>audio</c> split per agent.</summary>
    internal static SortedDictionary<string, object?> Comparable(SortedDictionary<string, object?> result)
    {
        static SortedDictionary<string, object?> PerAgent(object? records)
        {
            var map = new SortedDictionary<string, object?>(StringComparer.Ordinal);
            foreach (var r in (IEnumerable<object?>)records!)
            {
                var record = (SortedDictionary<string, object?>)r!;
                string agent = (string)record["agent"]!;
                if (!map.TryGetValue(agent, out var list)) map[agent] = list = new List<object?>();
                ((List<object?>)list!).Add(record);
            }
            return map;
        }
        var comparable = Obj(("script", result["script"]), ("executions", result["executions"]), ("requests", result["requests"]), ("calls", result["calls"]),
            ("final", result["final"]), ("end", result["end"]), ("events", PerAgent(result["events"])), ("audio", PerAgent(result["audio"])));
        if (result.TryGetValue("inspections", out var inspections)) comparable["inspections"] = inspections;
        return comparable;
    }
}

/// <summary>A <c>script-run</c> fixture failed the four-granularity rule (Conformance.md §13.6): the as-written result and the
/// difference <c>"&lt;variant&gt;:&lt;path&gt;"</c> (§12.4).</summary>
public sealed class GranularityException(object? result, string difference) : Exception("The four-granularity rule failed at " + difference + ".")
{
    public object? Result { get; } = result;
    public string Difference { get; } = difference;
}
