using CharacterRuntime.Script.Syntax;
using CharacterRuntime.Script.Values;
using static CharacterRuntime.Script.ScriptDiagnosticCodes;

namespace CharacterRuntime.Script.Binding;

/// <summary>The direct effects of a procedure body or of a <c>Branch</c> (§7.4 static analysis, §9.4 write sets).</summary>
internal sealed class Effects
{
    /// <summary>Storage units written directly (assignment, <c>Set</c>, <c>ReDim</c>, <c>Erase</c>, <c>For</c>, <c>Wait For</c> captures).</summary>
    public HashSet<VariableSymbol> Writes { get; } = [];
    /// <summary>Object variables used for ordinary operations (requests, property writes, <c>DismissBalloon</c>, host calls), §9.4.</summary>
    public HashSet<VariableSymbol> Leases { get; } = [];
    public Dictionary<VariableSymbol, ScriptNode> WriteSites { get; } = [];
    public Dictionary<VariableSymbol, ScriptNode> LeaseSites { get; } = [];
    public HashSet<EventKind> Waits { get; } = [];
    public List<CallSite> Calls { get; } = [];
    public List<ScriptNode> DoEvents { get; } = [];
    public List<ScriptNode> Ends { get; } = [];
}

/// <summary>A call of a script procedure: per parameter the argument kind and the variable whose storage the argument designates.</summary>
/// <param name="Arguments">The argument expression written for each parameter (null when omitted).</param>
internal sealed record CallSite(ProcedureSymbol Callee, ArgumentKind[] Kinds, VariableSymbol?[] Roots, ScriptNode Syntax, ScriptNode?[] Arguments);

/// <summary>What a procedure may do, directly or through the procedures it calls (fixed point over the static call graph).</summary>
internal sealed class ProcedureSummary(int parameters)
{
    public bool[] WriteParameter { get; } = new bool[parameters];
    public bool[] LeaseParameter { get; } = new bool[parameters];
    /// <summary>Module variables and <c>Static</c> locals.</summary>
    public HashSet<VariableSymbol> Writes { get; } = [];
    public HashSet<VariableSymbol> Leases { get; } = [];
    public HashSet<EventKind> Waits { get; } = [];
    public bool DoEvents { get; set; }
    public bool End { get; set; }
}

internal sealed partial class Binder
{
    readonly List<(BoundMemberCall Call, ScriptNode? Statement)> requestChecks = [];
    readonly Dictionary<VariableSymbol, List<BoundExpression>> setSources = [];
    readonly HashSet<VariableSymbol> sourceUnknown = [];
    readonly Dictionary<ProcedureSymbol, ProcedureSummary> summaries = [];

    // facts (CharacterPack.md §12.2)
    readonly List<string> loadCharacterIds = [], loadResourceIds = [], loadResStringIds = [], hostCharacterNames = [];
    readonly List<(string Name, string Interface)> hostObjects = [];

    // ───────────────────────────── recording during binding ─────────────────────────────

    /// <summary>The effect sinks of the current position: the procedure and every enclosing <c>Branch</c>.</summary>
    IEnumerable<Effects> Sinks()
    {
        if (proc is null) yield break;
        yield return procEffects;
        foreach (var c in contexts) if (c.Effects is { } e) yield return e;
    }

    void RecordWrite(BoundReference target, ScriptNode at)
    {
        if (target.Root is not { } root) return;
        foreach (var e in Sinks()) { e.Writes.Add(root); e.WriteSites.TryAdd(root, at); }
    }

    void RecordLease(BoundExpression target, ScriptNode at)
    {
        if ((target as BoundReference)?.Root is not { } root) return;
        foreach (var e in Sinks()) { e.Leases.Add(root); e.LeaseSites.TryAdd(root, at); }
    }

    void RecordCall(CallSite site)
    {
        foreach (var e in Sinks()) e.Calls.Add(site);
        foreach (var c in contexts) if (c.Kind == ContextKind.For) c.Calls.Add(site);
    }

    /// <summary>A value assigned with <c>Set</c> to storage of <paramref name="root"/> (for the resolution of animation, state and
    /// resource names, §16.3).</summary>
    void RecordSource(VariableSymbol root, BoundExpression value)
    {
        if (value is BoundNothing) return;
        if (!setSources.TryGetValue(root, out var list)) setSources[root] = list = [];
        list.Add(value);
    }

    /// <summary>Facts and environment resolution of <c>LoadCharacter</c>, <c>HostCharacter</c>, <c>LoadResource</c>, <c>LoadResString</c>.</summary>
    void ResolveObjectName(Intrinsic intrinsic, string name, ScriptNode at)
    {
        static void Add(List<string> list, string value) { if (!list.Contains(value)) list.Add(value); }
        switch (intrinsic)
        {
            case Intrinsic.LoadCharacter:
                Add(loadCharacterIds, name);
                if (env?.Characters is { } characters)
                {
                    var c = characters.FirstOrDefault(x => x.Id == name);
                    if (c is null) Report(CharacterUnresolved, at, $"There is no character \"{name}\" (CharacterScript.md §8.1).");
                    else if (c.IsInvalid) Report(CharacterInvalid, at, $"The character \"{name}\" cannot be read (CharacterScript.md §8.1, CharacterPack.md §7).");
                }
                break;
            case Intrinsic.HostCharacter:
                Add(hostCharacterNames, name);
                if (env?.HostCharacters is { } bound && !bound.Contains(name))
                    Report(HostObjectMissing, at, $"The host binds no character named \"{name}\" (CharacterScript.md §8.1, §10.1).");
                break;
            case Intrinsic.LoadResource:
                Add(loadResourceIds, name);
                if (env?.Resources is { } resources && !resources.Any(r => r.Id == name))
                    Report(ResourceUnresolved, at, $"There is no resource \"{name}\" (CharacterScript.md §10.3).");
                break;
            case Intrinsic.LoadResString:
                Add(loadResStringIds, name);
                if (env?.Resources is { } all)
                {
                    var variants = all.Where(r => r.Id == name).ToList();
                    if (variants.Count == 0) Report(ResourceUnresolved, at, $"There is no resource \"{name}\" (CharacterScript.md §10.3).");
                    else if (variants.FirstOrDefault(r => !IsText(r.Type)) is { } wrong)
                        Report(ResourceType, at, $"LoadResString reads text/plain or text/markdown resources; \"{name}\" is {wrong.Type} (CharacterScript.md §10.3).");
                }
                break;
        }
    }

    static bool IsText(string type) => type.Equals("text/plain", StringComparison.OrdinalIgnoreCase) || type.Equals("text/markdown", StringComparison.OrdinalIgnoreCase);
    static bool IsAudio(string type) => type.Equals("audio/wav", StringComparison.OrdinalIgnoreCase) || type.Equals("audio/mpeg", StringComparison.OrdinalIgnoreCase);

    // ───────────────────────────── analyses ─────────────────────────────

    void Analyze()
    {
        Summarize();
        foreach (var p in procedures)
        {
            var s = summaries[p];
            p.MayWriteParameter = s.WriteParameter;
            foreach (var v in s.Writes) p.MayWriteGlobals.Add(v);
        }
        CheckLoopVariables();
        CheckParallels();
        CheckHandlers();
        CheckObservedTwice();
        CheckRequests();
        CheckUnused();
        CheckStatePreempted();
        currentStatement = null;
    }

    /// <summary>The may-write / may-lease / waits / DoEvents / End fixed point over the call graph (§7.4, §9.4, §9.5).</summary>
    void Summarize()
    {
        foreach (var p in procedures)
        {
            var s = new ProcedureSummary(p.Parameters.Count);
            summaries[p] = s;
            if (!procedureEffects.TryGetValue(p, out var e)) continue;
            foreach (var v in e.Writes) AddUnit(p, s, v, write: true);
            foreach (var v in e.Leases) AddUnit(p, s, v, write: false);
            s.Waits.UnionWith(e.Waits);
            s.DoEvents = e.DoEvents.Count > 0;
            s.End = e.Ends.Count > 0;
        }
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var p in procedures)
            {
                if (!procedureEffects.TryGetValue(p, out var e)) continue;
                var s = summaries[p];
                foreach (var site in e.Calls)
                {
                    var c = summaries[site.Callee];
                    changed |= Merge(s.Writes, c.Writes) | Merge(s.Leases, c.Leases) | Merge(s.Waits, c.Waits);
                    if (c.DoEvents && !s.DoEvents) { s.DoEvents = true; changed = true; }
                    if (c.End && !s.End) { s.End = true; changed = true; }
                    for (int i = 0; i < site.Roots.Length; i++)
                    {
                        if (site.Roots[i] is not { } root) continue;
                        if (c.WriteParameter[i] && site.Kinds[i] is ArgumentKind.Reference or ArgumentKind.Array) changed |= AddUnit(p, s, root, write: true);
                        if (c.LeaseParameter[i]) changed |= AddUnit(p, s, root, write: false);
                    }
                }
            }
        }
    }

    static bool Merge<T>(HashSet<T> into, HashSet<T> from)
    {
        int before = into.Count;
        into.UnionWith(from);
        return into.Count != before;
    }

    static bool AddUnit(ProcedureSymbol p, ProcedureSummary s, VariableSymbol v, bool write)
    {
        if (v.Kind == VariableKind.Parameter && ReferenceEquals(v.Procedure, p))
        {
            var flags = write ? s.WriteParameter : s.LeaseParameter;
            if (flags[v.ParameterIndex]) return false;
            flags[v.ParameterIndex] = true;
            return true;
        }
        if (v.Kind is VariableKind.Module or VariableKind.Static) return (write ? s.Writes : s.Leases).Add(v);
        return false;
    }

    /// <summary>The storage units, object units and event kinds of a sink including those reached through its calls.</summary>
    (HashSet<VariableSymbol> Writes, HashSet<VariableSymbol> Leases, HashSet<EventKind> Waits) Expand(Effects e)
    {
        var writes = new HashSet<VariableSymbol>(e.Writes);
        var leases = new HashSet<VariableSymbol>(e.Leases);
        var waits = new HashSet<EventKind>(e.Waits);
        foreach (var site in e.Calls)
        {
            var c = summaries[site.Callee];
            writes.UnionWith(c.Writes); leases.UnionWith(c.Leases); waits.UnionWith(c.Waits);
            for (int i = 0; i < site.Roots.Length; i++)
            {
                if (site.Roots[i] is not { } root) continue;
                if (c.WriteParameter[i] && site.Kinds[i] is ArgumentKind.Reference or ArgumentKind.Array) writes.Add(root);
                if (c.LeaseParameter[i]) leases.Add(root);
            }
        }
        return (writes, leases, waits);
    }

    /// <summary><c>loop-variable-assigned</c> through a <c>ByRef</c> argument whose parameter the callee may write (§7.2, §7.4).</summary>
    void CheckLoopVariables()
    {
        foreach (var (variable, calls) in forChecks)
        {
            foreach (var site in calls)
            {
                for (int i = 0; i < site.Roots.Length; i++)
                {
                    if (site.Kinds[i] != ArgumentKind.Reference || !ReferenceEquals(site.Roots[i], variable) || !summaries[site.Callee].WriteParameter[i]) continue;
                    currentStatement = site.Syntax;
                    Report(LoopVariableAssigned, site.Arguments[i] ?? site.Syntax, $"'{site.Callee.Name}' may write its ByRef parameter '{site.Callee.Parameters[i].Name}', which receives the loop variable '{variable.Name}'; pass ({variable.Name}) or declare the parameter ByVal (CharacterScript.md §7.2, §7.4).");
                }
            }
        }
    }

    /// <summary>The static rules of <c>Parallel</c> (§9.4): <c>branch-assignment</c>, <c>character-conflict</c>,
    /// <c>event-observed-twice</c>, <c>invalid-in-branch</c>; and the write sets for the run-time alias check.</summary>
    void CheckParallels()
    {
        foreach (var (block, branchEffects) in parallels)
        {
            var expanded = branchEffects.Select(Expand).ToList();
            for (int i = 0; i < expanded.Count; i++)
                block.Branches[i].WriteSet.AddRange(expanded[i].Writes.OrderBy(v => v.Span.Start));
            currentStatement = block.Syntax;
            var header = block.Syntax.FirstToken!;
            for (int i = 0; i < expanded.Count; i++)
            {
                for (int j = i + 1; j < expanded.Count; j++)
                {
                    var shared = expanded[i].Writes.Intersect(expanded[j].Writes).OrderBy(v => v.Span.Start).ToList();
                    if (shared.Count > 0)
                        Report(BranchAssignment, header, $"Branches {i + 1} and {j + 1} both write {string.Join(", ", shared.Select(v => $"'{v.Name}'"))}; a storage unit may be written by one branch only (CharacterScript.md §9.4).",
                            Sites(branchEffects[i].WriteSites, branchEffects[j].WriteSites, shared, block.Branches[i], block.Branches[j]));
                    var leased = expanded[i].Leases.Intersect(expanded[j].Leases).OrderBy(v => v.Span.Start).ToList();
                    if (leased.Count > 0)
                        Report(CharacterConflict, header, $"Branches {i + 1} and {j + 1} both use {string.Join(", ", leased.Select(v => $"'{v.Name}'"))} for requests, property writes or host calls; one object belongs to one branch (CharacterScript.md §9.4).",
                            Sites(branchEffects[i].LeaseSites, branchEffects[j].LeaseSites, leased, block.Branches[i], block.Branches[j]));
                    var events = expanded[i].Waits.Intersect(expanded[j].Waits).ToList();
                    if (events.Count > 0)
                        Report(EventObservedTwice, header, $"Branches {i + 1} and {j + 1} both wait for {string.Join(", ", events)} (CharacterScript.md §9.4, §9.5).",
                            [block.Branches[i].Span, block.Branches[j].Span]);
                }
            }
            for (int i = 0; i < branchEffects.Count; i++)
            {
                foreach (var node in branchEffects[i].DoEvents.Concat(branchEffects[i].Ends))
                {
                    currentStatement = node;
                    Report(InvalidInBranch, node, $"{(node is DoEventsStatement ? "DoEvents" : "End")} is not allowed in a Parallel branch (CharacterScript.md §9.4).");
                }
                foreach (var site in branchEffects[i].Calls)
                {
                    var s = summaries[site.Callee];
                    if (!s.DoEvents && !s.End) continue;
                    currentStatement = site.Syntax;
                    Report(InvalidInBranch, site.Syntax, $"'{site.Callee.Name}' reaches {(s.DoEvents ? "DoEvents" : "End")}, which is not allowed in a Parallel branch or in a procedure called from one (CharacterScript.md §9.4).");
                }
            }
        }
    }

    static IReadOnlyList<SourceSpan> Sites(Dictionary<VariableSymbol, ScriptNode> a, Dictionary<VariableSymbol, ScriptNode> b, List<VariableSymbol> units, BoundBranch first, BoundBranch second)
    {
        var v = units[0];
        return [a.TryGetValue(v, out var x) ? x.Span : first.Span, b.TryGetValue(v, out var y) ? y.Span : second.Span];
    }

    /// <summary><c>invalid-doevents</c>: <c>DoEvents</c> in a handler or in a procedure a handler calls (§9.5).</summary>
    void CheckHandlers()
    {
        foreach (var p in procedures)
        {
            if (p.HandledEvent is null || !procedureEffects.TryGetValue(p, out var e)) continue;
            foreach (var node in e.DoEvents)
            {
                currentStatement = node;
                Report(InvalidDoEvents, node, "DoEvents is not allowed in an event handler: handlers never run inside another handler (CharacterScript.md §9.5).");
            }
            foreach (var site in e.Calls)
            {
                if (!summaries[site.Callee].DoEvents) continue;
                currentStatement = site.Syntax;
                Report(InvalidDoEvents, site.Syntax, $"'{site.Callee.Name}' reaches DoEvents, which is not allowed in an event handler or in a procedure called from one (CharacterScript.md §9.5).");
            }
        }
    }

    /// <summary><c>event-observed-twice</c>: an event kind with a handler and a <c>Wait For</c> (§9.5).</summary>
    void CheckObservedTwice()
    {
        foreach (var (kind, at) in waits)
        {
            if (!handlers.TryGetValue(kind, out var handler)) continue;
            currentStatement = at;
            Report(EventObservedTwice, at, $"The event {kind} has a handler ({handler.Name}); it cannot also be taken by Wait For (CharacterScript.md §9.5).", [handler.Span]);
        }
    }

    // ───────────────────────────── resolution of names (§16.3) ─────────────────────────────

    /// <summary>The ids of the characters an expression may refer to; null when unknown (parameters, host characters, computed objects).</summary>
    HashSet<string>? Sources(BoundExpression e, Intrinsic loader, HashSet<VariableSymbol> visiting)
    {
        switch (e)
        {
            case BoundIntrinsicCall call when call.Intrinsic == loader: return [call.Name!];
            case BoundWithReference w: return Sources(w.With.Target, loader, visiting);
            case BoundReference r when r.Root is { } root:
                if (root.Kind == VariableKind.Parameter || sourceUnknown.Contains(root)) return null;
                if (!visiting.Add(root)) return [];
                var result = new HashSet<string>(StringComparer.Ordinal);
                foreach (var value in setSources.GetValueOrDefault(root) ?? [])
                {
                    var inner = Sources(value, loader, visiting);
                    if (inner is null) return null;
                    result.UnionWith(inner);
                }
                return result;
            default: return null;
        }
    }

    /// <summary>Literal animation and state names against the characters, <c>Speak Audio:=</c> resources against their types (§16.3).</summary>
    void CheckRequests()
    {
        foreach (var (call, statement) in requestChecks)
        {
            currentStatement = statement;
            var member = call.Member.Character!.Value;
            if (member == CharacterMember.Speak)
            {
                if (env?.Resources is not { } resources || call.Arguments[1] is not { } audio) continue;
                var ids = Sources(audio, Intrinsic.LoadResource, []);
                if (ids is null) continue;
                foreach (var id in ids)
                {
                    if (resources.FirstOrDefault(r => r.Id == id && !IsAudio(r.Type)) is { } wrong)
                        Report(ResourceType, audio.Syntax, $"Speak plays audio/wav or audio/mpeg resources; \"{id}\" is {wrong.Type} (CharacterScript.md §10.3).");
                }
                continue;
            }
            if (env?.Characters is not { } characters) continue;
            var argument = call.Arguments[0]!;
            if (argument.Constant is not { } constant)
            {
                Warn(UncheckedName, argument.Syntax, $"The {(member == CharacterMember.Play ? "animation" : "state")} name is computed and cannot be checked (CharacterScript.md §16.3).");
                continue;
            }
            var candidates = Sources(call.Target, Intrinsic.LoadCharacter, []);
            if (candidates is null || candidates.Count == 0) continue;
            var described = candidates.Select(id => characters.FirstOrDefault(c => c.Id == id)).Where(c => c is not null).Select(c => c!).ToList();
            if (described.Count == 0) continue;
            string name = constant.AsString;
            bool isPlay = member == CharacterMember.Play;
            static bool Has(IReadOnlyList<string> names, string n) => names.Any(x => x.Equals(n, StringComparison.OrdinalIgnoreCase));
            if (described.All(c => !Has(isPlay ? c.Animations : c.States, name)))
                Report(isPlay ? UnknownAnimation : UnknownState, argument.Syntax, $"{string.Join(", ", described.Select(c => $"\"{c.Id}\""))} has no {(isPlay ? "animation" : "state")} \"{name}\" (CharacterScript.md §8.3).");
            else if (described.All(c => Has(isPlay ? c.UnavailableAnimations : c.UnusableStates, name)))
                Report(isPlay ? UnavailableAnimation : StateUnusable, argument.Syntax, $"The {(isPlay ? "animation" : "state")} \"{name}\" cannot be played by {string.Join(", ", described.Select(c => $"\"{c.Id}\""))} (CharacterScript.md §8.3).");
        }
    }

    // ───────────────────────────── warnings ─────────────────────────────

    /// <summary><c>unused-variable</c>: a declared variable that is never referenced.</summary>
    void CheckUnused()
    {
        foreach (var v in moduleVariables.Concat(locals))
        {
            // a declaration with missing-type gives no unused-variable follow-on (§16.3)
            if (v.Referenced || v.Declaration is VariableDeclarator { TypeName: null }) continue;
            currentStatement = v.Declaration.Parent;
            diagnostics.Add(new(UnusedVariable, ScriptDiagnosticSeverity.Warning, v.Span, $"The variable '{v.Name}' is never used.", StatementIdOf(currentStatement)));
        }
    }

    /// <summary><c>state-preempted</c> (§9.1 case 6, decision D-17): a <c>PlayState</c> followed in the same block by a request on the same
    /// character with no other blocking statement in between.</summary>
    void CheckStatePreempted()
    {
        foreach (var p in procedures)
        {
            if (p.Body is null) continue;
            foreach (var block in Blocks(p.Body))
            {
                for (int i = 0; i < block.Statements.Count; i++)
                {
                    if (block.Statements[i] is not BoundCallStatement { Call: BoundMemberCall { Member.Character: CharacterMember.PlayState } state }) continue;
                    string key = TargetKey(state.Target);
                    for (int j = i + 1; j < block.Statements.Count; j++)
                    {
                        var next = block.Statements[j];
                        if (next is BoundCallStatement { Call: BoundMemberCall call })
                        {
                            if (call.Member.IsRequest)
                            {
                                if (TargetKey(call.Target) == key && !ContainsCall(call.Target) && call.Arguments.All(a => a is null || !ContainsCall(a)))
                                {
                                    currentStatement = block.Statements[i].Syntax;
                                    Warn(StatePreempted, block.Statements[i].Syntax, "The state starts and is preempted at once by the next request of the same character (CharacterScript.md §9.1 case 6).");
                                }
                                break;
                            }
                            if (call.Member.Character == CharacterMember.DismissBalloon && !ContainsCall(call.Target)) continue;
                            break;
                        }
                        if (next is BoundAssignment or BoundSet or BoundPropertyAssignment or BoundRaiseEvent && !Expressions(next).Any(ContainsCall)) continue;
                        break;
                    }
                }
            }
        }
    }

    static string TargetKey(BoundExpression e) =>
        e is BoundWithReference w ? "with#" + w.Slot : string.Join(" ", e.Syntax.Tokens().Select(t => t.CanonicalText.ToUpperInvariant()));

    /// <summary>A block and every block nested in its statements.</summary>
    internal static IEnumerable<BoundBlock> Blocks(BoundBlock block)
    {
        yield return block;
        foreach (var s in block.Statements)
        {
            IEnumerable<BoundBlock> inner = s switch
            {
                BoundIf i => i.Clauses.Select(c => c.Body).Concat(i.Else is null ? [] : [i.Else]),
                BoundSelect sel => sel.Cases.Select(c => c.Body).Concat(sel.Else is null ? [] : [sel.Else.Body]),
                BoundFor f => [f.Body],
                BoundDo d => [d.Body],
                BoundWith w => [w.Body],
                BoundParallel par => par.Branches.Select(b => b.Body),
                _ => [],
            };
            foreach (var b in inner) foreach (var nested in Blocks(b)) yield return nested;
        }
    }

    static IEnumerable<BoundExpression> Expressions(BoundStatement s) => s switch
    {
        BoundAssignment a => [a.Target, a.Value],
        BoundSet set => [set.Target, set.Value],
        BoundPropertyAssignment p => [p.Target, p.Value],
        BoundRaiseEvent r => r.Arguments,
        _ => [],
    };

    /// <summary>True when evaluating the expression may block or run script code (a procedure or host call).</summary>
    static bool ContainsCall(BoundExpression e) => e switch
    {
        BoundProcedureCall or BoundMemberCall or BoundUnchecked => true,
        BoundConversion c => ContainsCall(c.Operand),
        BoundUnary u => ContainsCall(u.Operand),
        BoundBinary b => ContainsCall(b.Left) || ContainsCall(b.Right),
        BoundIs i => ContainsCall(i.Left) || ContainsCall(i.Right),
        BoundBuiltinCall b => b.Arguments.Any(ContainsCall),
        BoundIntrinsicCall c => c.Arguments.Any(a => a is not null && ContainsCall(a)),
        BoundPropertyRead p => ContainsCall(p.Target),
        BoundElementReference r => ContainsCall(r.Array) || r.Indexes.Any(ContainsCall),
        BoundFieldReference f => ContainsCall(f.Record),
        _ => false,
    };
}
