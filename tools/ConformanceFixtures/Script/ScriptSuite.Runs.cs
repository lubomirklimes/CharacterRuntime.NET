namespace CharacterRuntime.Conformance.Fixtures.Script;

/// <summary>
/// The <c>script-run</c> groups S10–S13 and S16 (Conformance.md §13.5, §15). A run result has too many members to write by hand, so the
/// expectation of each scenario of <see cref="ScriptScenarios"/> is the C# runner's result, accepted only when it satisfies every key
/// assertion the scenario derives by hand from CharacterScript.md, passes the four-granularity rule (§13.6, enforced by the runner) and
/// produces no sound cue outside a request the script awaits (§13.6, checked here). A failed key assertion stops the generation: it is
/// triaged against the specification, never edited to match.
/// </summary>
public static partial class ScriptSuite
{
    /// <summary>The named inputs of the script suite: the runtime-services character of the run fixtures and the behaviour character
    /// (named returns, CS §9.1 case 4).</summary>
    public static IReadOnlyDictionary<string, byte[]> Inputs { get; } = new Dictionary<string, byte[]>(StringComparer.Ordinal)
    {
        ["behavior"] = FixtureCharacters.All()["behavior"], ["runtime"] = FixtureCharacters.All()["runtime"],
    };

    static void Runs()
    {
        var failures = new List<string>();
        foreach (var s in ScriptScenarios.All())
        {
            object? result;
            try { result = ConformanceRunner.ExecuteGuarded("script-run", s.Input, name => Inputs[name]); }
            catch (GranularityException ex) { failures.Add($"{s.Id}: the four-granularity rule fails at {ex.Difference}"); continue; }
            var map = (IReadOnlyDictionary<string, object?>)result!;
            if (map.ContainsKey("runnerError")) { failures.Add($"{s.Id}: runner error {Canonical.Serialize(result)}"); continue; }
            failures.AddRange(ScriptScenarios.Check(s, map).Select(f => s.Id + ": " + f));
            if (!ScriptRunKindFacts.HasHostInput(s.Input)) failures.AddRange(UnawaitedSoundCues(map).Select(f => s.Id + ": " + f));
            list.Add(new Definition(s.Id, s.Group, "script-run", s.Title, s.Rules, s.Input, result));
        }
        foreach (var s in ScriptScenarios.Semantics())
        {
            object? result;
            try { result = ConformanceRunner.ExecuteGuarded("script-semantic", s.Input, name => Inputs[name]); }
            catch (Exception ex) { failures.Add($"{s.Id}: {ex.GetType().Name} {ex.Message}"); continue; }
            var map = (IReadOnlyDictionary<string, object?>)result!;
            if (map.ContainsKey("runnerError")) { failures.Add($"{s.Id}: runner error {Canonical.Serialize(result)}"); continue; }
            failures.AddRange(ScriptScenarios.Check(s, map).Select(f => s.Id + ": " + f));
            list.Add(new Definition(s.Id, s.Group, "script-semantic", s.Title, s.Rules, s.Input, result));
        }
        var results = list.Where(d => d.Kind == "script-run").ToDictionary(d => d.Id, d => (IReadOnlyDictionary<string, object?>)d.Expected!, StringComparer.Ordinal);
        foreach (var (queued, scripted) in ScriptScenarios.Twins)
            if (results.TryGetValue(queued, out var q) && results.TryGetValue(scripted, out var r) && TwinDifference(q, r) is { } difference)
                failures.Add($"V-1 twins {queued} / {scripted}: {difference}");
        if (results.TryGetValue("S10-playstate-preempted", out var state)) failures.AddRange(V10(state).Select(f => "S10-playstate-preempted: " + f));
        if (failures.Count > 0) throw new InvalidOperationException(failures.Count + " script-run key assertions fail:\n" + string.Join("\n", failures));
    }

    /// <summary>V-1 (CS §9.1, CF §15): the per-agent runtime events of the two twins are identical except the <c>request-queued</c> records,
    /// which must be the same records apart from their time (and therefore their position).</summary>
    static string? TwinDifference(IReadOnlyDictionary<string, object?> queued, IReadOnlyDictionary<string, object?> scripted)
    {
        static (SortedDictionary<string, object?> Events, SortedDictionary<string, object?> Queued) Split(IReadOnlyDictionary<string, object?> result)
        {
            var events = new SortedDictionary<string, object?>(StringComparer.Ordinal); var queuedRecords = new SortedDictionary<string, object?>(StringComparer.Ordinal);
            foreach (var e in ((IEnumerable<object?>)result["events"]!).Cast<IReadOnlyDictionary<string, object?>>())
            {
                string agent = (string)e["agent"]!;
                if ((string)e["type"]! == "request-queued")
                {
                    var copy = new SortedDictionary<string, object?>(e.ToDictionary(p => p.Key, p => p.Value), StringComparer.Ordinal);
                    copy.Remove("t");
                    if (!queuedRecords.TryGetValue(agent, out var l)) queuedRecords[agent] = l = new List<object?>();
                    ((List<object?>)l!).Add(copy);
                }
                else
                {
                    if (!events.TryGetValue(agent, out var l)) events[agent] = l = new List<object?>();
                    ((List<object?>)l!).Add(e);
                }
            }
            return (events, queuedRecords);
        }
        var (qe, qq) = Split(queued); var (se, sq) = Split(scripted);
        return Canonical.FirstDifference(qe, se, "$.events") ?? Canonical.FirstDifference(qq, sq, "$.queued");
    }

    /// <summary>V-10 (CS §9.1 case 6, D-17), derived by hand: the state request (#1) starts at 0 with an animation of GREETINGS, and the
    /// Play submitted at 0 preempts it at 0 (cancelled, reason interrupted); the Play starts at 0.</summary>
    static IEnumerable<string> V10(IReadOnlyDictionary<string, object?> result)
    {
        var events = ((IEnumerable<object?>)result["events"]!).Cast<IReadOnlyDictionary<string, object?>>().ToList();
        bool Has(string type, long request, Func<IReadOnlyDictionary<string, object?>, bool>? more = null) =>
            events.Any(e => (string)e["type"]! == type && e.GetValueOrDefault("request") is long r && r == request && (long)e["t"]! == 0 && (more?.Invoke(e) ?? true));
        if (!Has("request-started", 1, e => (string)e["kind"]! == "state")) yield return "the state request does not start at 0";
        if (!Has("request-cancelled", 1, e => (string)e["reason"]! == "interrupted")) yield return "the state request is not preempted (interrupted) at 0";
        if (!Has("request-started", 2)) yield return "the next request does not start at 0";
    }

    /// <summary>Sound cues of a run without host input must belong to a request the script submitted, between its submission and its end
    /// (§13.6: cues are selected per advance and would otherwise depend on the stepping).</summary>
    static IEnumerable<string> UnawaitedSoundCues(IReadOnlyDictionary<string, object?> result)
    {
        var windows = new Dictionary<(string, long), (long From, long To)>();
        var script = ((IEnumerable<object?>)result["script"]!).Cast<IReadOnlyDictionary<string, object?>>().ToList();
        foreach (var e in script.Where(e => (string)e["type"]! == "script-submitted"))
            windows[((string)e["agent"]!, (long)e["request"]!)] = ((long)e["t"]!, long.MaxValue);
        foreach (var e in script.Where(e => (string)e["type"]! == "script-request-ended"))
        {
            var key = ((string)e["agent"]!, (long)e["request"]!);
            if (windows.TryGetValue(key, out var w)) windows[key] = (w.From, (long)e["t"]!);
        }
        foreach (var e in ((IEnumerable<object?>)result["events"]!).Cast<IReadOnlyDictionary<string, object?>>())
        {
            if ((string)e["type"]! != "sound-cue") continue;
            long t = (long)e["t"]!;
            if (!windows.TryGetValue(((string)e["agent"]!, (long)e["request"]!), out var w) || t < w.From || t > w.To)
                yield return $"a sound cue at {t} µs of request {e["request"]} of {e["agent"]} is outside the requests the script awaits";
        }
    }
}

/// <summary>Facts about a <c>script-run</c> input the generator shares with the runner (CF §13.6).</summary>
static class ScriptRunKindFacts
{
    static readonly string[] HostInput = ["reportClick", "reportDoubleClick", "hostEvent", "hostCallComplete"];

    public static bool HasHostInput(IReadOnlyDictionary<string, object?> input) =>
        input.GetValueOrDefault("steps") is IEnumerable<object?> steps
        && steps.Any(s => s is IReadOnlyDictionary<string, object?> step && HostInput.Contains(step.GetValueOrDefault("op") as string));
}
