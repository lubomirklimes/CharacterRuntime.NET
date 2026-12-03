using System.Globalization;
using CharacterRuntime.Core;
using CharacterRuntime.Pack;
using CharacterRuntime.Script;
using CharacterRuntime.Script.Syntax;
using CharacterRuntime.ScriptPack;

namespace CharacterPlayer.Blazor.Services;

/// <summary>Where the Script buffer came from.</summary>
public enum ScriptSourceKind { New, Example, File, Package }

/// <summary>What a Bindings row supplies: a <c>LoadCharacter</c> id, a <c>HostCharacter</c> name, a resource id or a <c>HostObject</c>.</summary>
public enum ScriptBindingKind { Character, HostCharacter, Resource, HostObject }

/// <summary>One row of the Bindings list. <see cref="Character"/> is the player character chosen for a selectable row.</summary>
public sealed class ScriptBindingRow(ScriptBindingKind kind, string name, bool selectable, string note)
{
    public ScriptBindingKind Kind { get; } = kind;
    public string Name { get; } = name;
    /// <summary>The user chooses a loaded player character for this row.</summary>
    public bool Selectable { get; } = selectable;
    public string Note { get; internal set; } = note;
    public CharacterItem? Character { get; set; }
    public string KindText => Kind switch
    {
        ScriptBindingKind.Character => "LoadCharacter",
        ScriptBindingKind.HostCharacter => "Host character",
        ScriptBindingKind.Resource => "Resource",
        _ => "Host object",
    };
}

/// <summary>A validation (or refused creation) of one snapshot of the Script text: the tree, the diagnostics and the facts.</summary>
public sealed record ScriptCheck(string Text, ScriptSyntaxTree? Tree, IReadOnlyList<ScriptDiagnostic> Diagnostics, ScriptFacts? Facts)
{
    public bool IsValid => Tree != null && Facts != null && !Diagnostics.Any(d => d.IsError);
}

/// <summary>One row of the script events list (<c>script-statement</c> is not listed: too frequent).</summary>
public sealed record ScriptEventRow(long Sequence, string Type, double TimeMs, int? Line, string Detail);

/// <summary>
/// The Script panel's state over the player's one <see cref="ScriptHost"/>: the text buffer and where it came from, Validate (parse,
/// inspect, validate against the environment a Run would use), the Entry, the Bindings, the running instance and its execution, the
/// status words (derived from SDK state only), the current line and the bounded script events list. Every operation is one SDK call; the
/// instance runs only inside <see cref="PlayerRuntime.Frame"/>'s <c>scriptHost.Advance</c>.
/// </summary>
public sealed class ScriptSession
{
    /// <summary>Rows kept in the script events list.</summary>
    public const int MaxEvents = 500;
    /// <summary>Two clicks on the same character within this time also report a double click (the stage reports pointer presses).</summary>
    public const double DoubleClickMs = 500;

    readonly ScriptHost scripts;
    readonly PlayerSession session;
    readonly PackageSession package;
    readonly List<ScriptBindingRow> rows = [];
    readonly List<ScriptEventRow> events = [];
    readonly Dictionary<string, CharacterAgent> liveHostCharacters = new(StringComparer.Ordinal);
    long sequence;
    string text = "";
    (CharacterPack Pack, string Id, string? Language, PackScriptLoadResult Result)? load;
    CharacterPack? instancePack;
    int? lastStatement;
    (CharacterAgent Agent, double At)? lastClick;

    public ScriptSession(ScriptHost scripts, PlayerSession session, PackageSession package)
    {
        this.scripts = scripts ?? throw new ArgumentNullException(nameof(scripts));
        this.session = session ?? throw new ArgumentNullException(nameof(session));
        this.package = package ?? throw new ArgumentNullException(nameof(package));
        Load(ScriptExamples.Template, ScriptSourceKind.New, "New script");
    }

    // ───────────────────────────── buffer ─────────────────────────────

    /// <summary>The editor text (applies to the next Validate or Run).</summary>
    public string Text { get => text; set => text = Normalize(value ?? ""); }
    public ScriptSourceKind Kind { get; private set; }
    /// <summary>The buffer's name: "New script", the example or file name, or "package-id: script-id".</summary>
    public string Name { get; private set; } = "";
    /// <summary>The package and script id of a buffer opened from the Package view, with its unmodified text.</summary>
    public CharacterPack? SourcePack { get; private set; }
    public string? PackageScriptId { get; private set; }
    public string? OriginalText { get; private set; }
    /// <summary>The buffer is a script of the currently open package (closing the package makes it a standalone text).</summary>
    public bool IsPackageScript => Kind == ScriptSourceKind.Package && SourcePack != null && ReferenceEquals(SourcePack, package.Pack);
    /// <summary>A package script whose text was changed: it runs as an "edited copy" with the package's resolver.</summary>
    public bool IsEditedCopy => IsPackageScript && Text != OriginalText;
    /// <summary>A suggested file name for Save/Download.</summary>
    public string FileName => Kind switch
    {
        ScriptSourceKind.Package => $"{PackageScriptId}{(IsEditedCopy ? "-edited" : "")}.charscript",
        ScriptSourceKind.New => "script.charscript",
        _ => Name.EndsWith(".charscript", StringComparison.OrdinalIgnoreCase) ? Name : Name + ".charscript",
    };

    static string Normalize(string value) => value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    /// <summary>Replaces the buffer (New, an example or a file). The running instance, if any, keeps running.</summary>
    public void Load(string source, ScriptSourceKind kind, string name)
    {
        Text = source; Kind = kind; Name = name;
        SourcePack = null; PackageScriptId = null; OriginalText = null; load = null;
        Check = null; Diagnostics = []; DiagnosticsText = null; Message = null;
        rows.Clear();
    }

    /// <summary>Opens a script of the current Package into the buffer (<c>pack.ReadScript(id, languages).Text</c>); the package is never
    /// rewritten. False (with the entry's diagnostic in the Package view) when the script cannot be read.</summary>
    public bool OpenFromPackage(string id)
    {
        if (package.Pack is not { } pack || package.ReadScript(id) is not { Error: null, Text: { } source } read) return false;
        Load(source, ScriptSourceKind.Package, $"{pack.Manifest.Id}: {id}{(read.Language is { } l ? $" ({l})" : "")}");
        SourcePack = pack; PackageScriptId = id; OriginalText = Text;
        return true;
    }

    /// <summary>After the Resource language changed: an unmodified package script is read again in the selected variant.</summary>
    public void LanguageChanged()
    {
        load = null;
        if (IsPackageScript && !IsEditedCopy && PackageScriptId is { } id) OpenFromPackage(id);
    }

    // ───────────────────────────── validation ─────────────────────────────

    /// <summary>The latest validation (of <see cref="ScriptCheck.Text"/>, which may differ from the buffer now).</summary>
    public ScriptCheck? Check { get; private set; }
    /// <summary>The diagnostics shown: of the latest validation or of a refused instance creation.</summary>
    public IReadOnlyList<ScriptDiagnostic> Diagnostics { get; private set; } = [];
    /// <summary>The text the shown diagnostics refer to.</summary>
    public string? DiagnosticsText { get; private set; }
    public bool IsValidated => Check is { } c && c.Text == Text;
    public IReadOnlyList<string> Entries => IsValidated ? [.. Check!.Facts?.Entries.Select(e => e.Name) ?? []] : [];
    /// <summary>The Entry Run starts (Main when present).</summary>
    public string? Entry { get; set; }
    public IReadOnlyList<ScriptBindingRow> Rows => rows;
    /// <summary>The latest message of an operation (refusal, why Run is disabled, a stale diagnostic).</summary>
    public string? Message { get; private set; }

    /// <summary>Parses the buffer, inspects it (Entries, Bindings), and validates it against the environment a Run would use.</summary>
    public ScriptCheck Validate()
    {
        string snapshot = Text;
        var parsed = CharacterScript.Parse(snapshot);
        Message = null;
        if (parsed.Tree is not { } tree || tree.HasErrors)
            return Checked(new ScriptCheck(snapshot, parsed.Tree, parsed.Diagnostics, null));
        var facts = CharacterScript.Inspect(tree);
        UpdateRows(facts);
        var check = new ScriptCheck(snapshot, tree, CharacterScript.Validate(tree, Environment()), facts);
        var names = facts.Entries.Select(e => e.Name).ToList();
        if (Entry == null || !names.Contains(Entry, StringComparer.Ordinal))
            Entry = names.FirstOrDefault(n => string.Equals(n, "Main", StringComparison.OrdinalIgnoreCase)) ?? names.FirstOrDefault();
        return Checked(check);
    }

    ScriptCheck Checked(ScriptCheck check)
    {
        Check = check; Diagnostics = check.Diagnostics; DiagnosticsText = check.Text;
        return check;
    }

    /// <summary>A binding changed: an existing validation of the current text is repeated (the environment changed).</summary>
    public void BindingChanged() { if (IsValidated) Validate(); }

    /// <summary>The package load of the buffer's script (cached per package, id and Resource language).</summary>
    PackScriptLoadResult? PackageLoad()
    {
        if (!IsPackageScript || PackageScriptId is not { } id) return null;
        var pack = SourcePack!;
        if (load is { } l && ReferenceEquals(l.Pack, pack) && l.Id == id && l.Language == package.Language) return l.Result;
        var result = PackScripts.LoadScript(pack, id, package.Languages);
        load = (pack, id, package.Language, result);
        return result;
    }

    void UpdateRows(ScriptFacts facts)
    {
        var previous = rows.Where(r => r.Character != null && session.Characters.Contains(r.Character)).ToDictionary(r => (r.Kind, r.Name), r => r.Character);
        rows.Clear();
        bool fromPackage = IsPackageScript;
        var entry = fromPackage ? package.Pack!.SelectScript(PackageScriptId!, package.Languages) : null;
        foreach (string id in facts.CharacterIds)
            rows.Add(new(ScriptBindingKind.Character, id, !fromPackage, fromPackage ? "from the package" : "a loaded character (the script loads its own copy)"));
        foreach (string name in facts.HostCharacters.Concat(entry?.HostCharacters ?? []).Distinct(StringComparer.Ordinal))
            rows.Add(new(ScriptBindingKind.HostCharacter, name, true, "a loaded character (never unloaded by the script)"));
        foreach (string id in facts.ResourceIds.Concat(facts.ResStringIds).Distinct(StringComparer.Ordinal))
            rows.Add(new(ScriptBindingKind.Resource, id, false, fromPackage ? $"from the package ({package.Language ?? "package default"})" : "not available outside a package"));
        foreach (string name in facts.HostObjects.Select(h => $"{h.Name} ({h.Interface})").Concat(entry?.HostObjects.Select(h => $"{h.Name} ({h.Interface})") ?? []).Distinct(StringComparer.Ordinal))
            rows.Add(new(ScriptBindingKind.HostObject, name, false, "not supported by this player"));
        foreach (var row in rows.Where(r => r.Selectable))
        {
            if (previous.TryGetValue((row.Kind, row.Name), out var kept)) { row.Character = kept; continue; }
            var match = Choices.Where(c => string.Equals(c.Agent.Name, row.Name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (match.Count == 1) row.Character = match[0];
        }
    }

    /// <summary>The player characters a row can be bound to (script characters are owned by their instance and are not offered).</summary>
    public IEnumerable<CharacterItem> Choices => session.Characters.Where(c => c.Origin != CharacterOrigin.Script);

    IEnumerable<(string Name, CharacterAgent Agent)> Bound(ScriptBindingKind kind) => rows
        .Where(r => r.Kind == kind && r.Character is { } c && session.Characters.Contains(c))
        .Select(r => (r.Name, r.Character!.Agent));

    /// <summary>The validation environment of the next Run: the package's descriptions for a package script, the bound loaded characters
    /// for a standalone one (resources are not checked there: <c>LoadResource</c> is error 1040 at run time).</summary>
    ScriptEnvironment Environment()
    {
        var hostNames = Bound(ScriptBindingKind.HostCharacter).Select(b => b.Name).ToList();
        if (PackageLoad() is { } loaded)
            return new ScriptEnvironment { Characters = loaded.CharacterDescriptions, Resources = loaded.ResourceDescriptions, HostCharacters = hostNames };
        return new ScriptEnvironment { Characters = Describe(), HostCharacters = hostNames };
    }

    List<ScriptCharacterDescription> Describe() => [.. Bound(ScriptBindingKind.Character).Select(b => new ScriptCharacterDescription(b.Name,
        [.. b.Agent.Character.Animations.Select(a => a.Name)], [.. b.Agent.Character.States.Keys])
        { UnavailableAnimations = [.. b.Agent.Diagnostics.UnavailableAnimations.Keys] })];

    /// <summary>Why Run is disabled for the validated text, or null: host objects (the player binds none), unsatisfied manifest host
    /// requirements, or a package script the package cannot load.</summary>
    public string? BlockReason
    {
        get
        {
            var hostObjects = rows.Where(r => r.Kind == ScriptBindingKind.HostObject).Select(r => r.Name).ToList();
            if (hostObjects.Count > 0) return $"Host objects are not supported by this player: {string.Join(", ", hostObjects)}";
            if (!IsPackageScript) return null;
            if (PackageLoad() is { Error: { } error }) return $"Package: {error.Code} — {error.Message}";
            return !IsEditedCopy && Requirements() is { Length: > 0 } missing ? $"Unsatisfied host requirements: {missing}" : null;
        }
    }

    /// <summary>The manifest's host requirements of the package script (CP §5.4) that the Bindings do not satisfy.</summary>
    string Requirements()
    {
        if (!IsPackageScript || package.Pack!.SelectScript(PackageScriptId!, package.Languages) is not { } entry) return "";
        var bound = Bound(ScriptBindingKind.HostCharacter).Select(b => b.Name).ToHashSet(StringComparer.Ordinal);
        return string.Join(", ", entry.HostCharacters.Where(n => !bound.Contains(n)).Select(n => $"host character \"{n}\"")
            .Concat(entry.HostObjects.Select(h => $"host object \"{h.Name}\" ({h.Interface})")));
    }

    /// <summary>Run is enabled only after a successful Validate of the current text, with an Entry and nothing blocking.</summary>
    public bool CanRun => IsValidated && Check!.IsValid && Entry != null && BlockReason == null;

    // ───────────────────────────── execution ─────────────────────────────

    /// <summary>The live instance (null after End or before the first Run).</summary>
    public ScriptHostInstance? Instance { get; private set; }
    /// <summary>The instance whose events are listed (stays after End until the next Run; events of any other instance are stale).</summary>
    public ScriptHostInstance? ShownInstance { get; private set; }
    /// <summary>The execution of the Entry the latest Run started.</summary>
    public ScriptHostExecution? Execution { get; private set; }
    /// <summary>The validation the running instance was created from (lines of statement ids refer to its text).</summary>
    public ScriptCheck? RunCheck { get; private set; }
    public string? RunEntry { get; private set; }
    /// <summary>The instance was created from the package script's own text (<see cref="PackScripts.LoadScript"/>) or as an edited copy.</summary>
    public string? RunLabel { get; private set; }
    public IReadOnlyList<ScriptEventRow> Events => events;
    public bool IsAlive => Instance is { IsDisposed: false };
    /// <summary>The buffer differs from the text of the running instance: edits apply to the next Run.</summary>
    public bool EditedSinceRun => IsAlive && RunCheck != null && RunCheck.Text != Text;

    /// <summary>Validates, ends the previous instance, creates a new one with the Bindings and starts the selected Entry.</summary>
    public bool Run()
    {
        var check = Validate();
        if (!check.IsValid) { Message = "Invalid — see the diagnostics."; return false; }
        if (BlockReason is { } reason) { Message = reason; return false; }
        if (Entry is not { } entry) { Message = "The script has no Entry (a Public Sub)."; return false; }
        End("a new Run");
        var hostCharacters = Bound(ScriptBindingKind.HostCharacter).ToList();
        var options = new ScriptInstanceOptions(Seed: session.Seed());
        ScriptCreateResult created;
        CharacterPack? from = null;
        string label;
        if (PackageLoad() is { } loaded)
        {
            from = SourcePack;
            if (!IsEditedCopy)
            {
                var bindings = new ScriptBindings();
                foreach (var (name, agent) in hostCharacters) bindings.Characters[name] = agent;
                created = loaded.CreateInstance(scripts, bindings, options);
                label = "package script";
            }
            else
            {
                var bindings = new ScriptBindings
                {
                    Resolver = loaded.Resolver, CharacterDescriptions = loaded.CharacterDescriptions, ResourceDescriptions = loaded.ResourceDescriptions,
                };
                foreach (var (name, agent) in hostCharacters) bindings.Characters[name] = agent;
                created = scripts.CreateInstance(check.Tree!, bindings, options);
                label = "edited copy";
            }
        }
        else
        {
            var sources = Bound(ScriptBindingKind.Character).ToDictionary(b => b.Name, b => b.Agent, StringComparer.Ordinal);
            var bindings = new ScriptBindings
            {
                // LoadCharacter(id) gets the bound player character's source: the script creates its own agent from it (a script character).
                Resolver = new ScriptResolver { Characters = id => sources.TryGetValue(id, out var agent) ? agent.Source : null },
                CharacterDescriptions = Describe(),
            };
            foreach (var (name, agent) in hostCharacters) bindings.Characters[name] = agent;
            created = scripts.CreateInstance(check.Tree!, bindings, options);
            label = "standalone";
        }
        events.Clear(); lastStatement = null;
        RunCheck = check; RunEntry = entry; RunLabel = label; Execution = null;
        if (created.Instance is not { } instance)
        {
            Diagnostics = created.Diagnostics; DiagnosticsText = check.Text;
            Message = created.Refusals.Contains(PackCodes.ScriptRequirements)
                ? $"Unsatisfied host requirements: {Requirements()}"
                : $"Refused: {string.Join(", ", created.Refusals)}";
            return false;
        }
        instance.Tracing = true;
        var started = instance.Run(entry);
        if (started.Execution is not { } execution)
        {
            instance.Dispose();
            Message = $"Run refused: {string.Join(", ", started.Refusals)}";
            return false;
        }
        Instance = ShownInstance = instance; Execution = execution; instancePack = from;
        liveHostCharacters.Clear();
        foreach (var (name, agent) in hostCharacters) liveHostCharacters[name] = agent;
        session.Note("Script", $"Run {entry} ({label}).");
        return true;
    }

    /// <summary>Pause: <c>instance.Suspend()</c> (before the next statement any execution runs).</summary>
    public void Pause() { if (IsAlive && !Instance!.IsSuspended) Instance.Suspend(); }
    /// <summary>Resume: <c>instance.Resume()</c>, or <c>CancelSuspend()</c> while a pause is still pending.</summary>
    public void Resume() { if (IsAlive) { if (Instance!.IsSuspended) Instance.Resume(); else Instance.CancelSuspend(); } }
    /// <summary>Step: <c>instance.StepInto()</c> while suspended (one statement, into procedures).</summary>
    public void Step() { if (IsAlive && Instance!.IsSuspended) Instance.StepInto(); }
    /// <summary>Stop: cancels every running execution; the instance (and its script characters) stays.</summary>
    public void Stop()
    {
        if (!IsAlive) return;
        foreach (var execution in Instance!.Executions) execution.Cancel();
        Instance.CancelSuspend();   // a pause requested before Stop must not stop the next run
    }
    /// <summary>End: <c>instance.Dispose()</c> — cancels everything, unloads its script characters, removes its handlers.</summary>
    public void End(string? reason = null)
    {
        if (Instance is not { } instance) return;
        Instance = null; instancePack = null;
        liveHostCharacters.Clear();
        if (!instance.IsDisposed) instance.Dispose();
        session.Note("Script", reason == null ? "Ended the script instance." : $"Ended the script instance ({reason}).");
    }

    /// <summary>Ends the instance when it was created from <paramref name="pack"/> (before the package is closed or replaced).</summary>
    public void EndIfFrom(CharacterPack pack, string reason)
    {
        if (Instance != null && ReferenceEquals(instancePack, pack)) End($"package {reason}");
        if (load is { } l && ReferenceEquals(l.Pack, pack)) load = null;
    }

    /// <summary>A click on a character of the stage: <c>ReportClick</c> (and <c>ReportDoubleClick</c> for a second click within
    /// <see cref="DoubleClickMs"/>) while an instance is alive.</summary>
    public void ReportClick(CharacterAgent agent, double nowMs)
    {
        if (!IsAlive) { lastClick = null; return; }
        Instance!.ReportClick(agent);
        if (lastClick is { } last && ReferenceEquals(last.Agent, agent) && nowMs - last.At <= DoubleClickMs)
        {
            Instance.ReportDoubleClick(agent);
            lastClick = null;
        }
        else lastClick = (agent, nowMs);
    }

    /// <summary>The host character name <paramref name="agent"/> is bound as in the live instance, or null.</summary>
    public string? HostBindingOf(CharacterAgent agent) => IsAlive ? liveHostCharacters.FirstOrDefault(p => ReferenceEquals(p.Value, agent)).Key : null;

    /// <summary>Takes the script events one advance returned (events of an instance that is no longer shown are stale and dropped).</summary>
    public void Take(ScriptAdvanceResult result)
    {
        foreach (var e in result.ScriptEvents)
        {
            if (!ReferenceEquals(e.Instance, ShownInstance)) continue;
            if (e.Type == "script-statement") { lastStatement = e.Statement; continue; }
            if (e.Type == "script-paused") lastStatement = e.Statement;
            if (e.Type == "script-submitted" && e.Request is { } request) session.Track(request);
            events.Add(new(++sequence, e.Type, e.TimeMs, Line(e.Statement), Describe(e)));
        }
        if (events.Count > MaxEvents) events.RemoveRange(0, events.Count - MaxEvents);
    }

    int? Line(int? statement) => statement is int id && RunCheck?.Tree is { } tree && id >= 0 && id < tree.Statements.Count ? tree.Statements[id].Span.StartLine : null;

    static string Describe(ScriptEvent e)
    {
        string Args() => e.Arguments is { Count: > 0 } a ? "(" + string.Join(", ", a.Select(Value)) + ")" : "";
        string Error(ScriptExecutionError? x) => x == null ? "" : $" error {x.Number}: {x.Description}";
        return e.Type switch
        {
            "script-started" => $"#{e.Execution?.Id} {e.Entry}{Args()}",
            "script-submitted" => $"#{e.Execution?.Id} {e.Agent?.Name}: {e.Request}",
            "script-request-ended" => $"#{e.Execution?.Id} {e.Agent?.Name}: {e.Request} {e.Status}{(e.Code is { } c ? $" ({c})" : "")}",
            "script-raised" => $"#{e.Execution?.Id} {e.Event}{Args()}",
            "script-error" => $"#{e.Execution?.Id}{Error(e.Error)}{(e.Handled == true ? " (handled)" : "")}",
            "script-paused" => $"#{e.Execution?.Id} {e.Reason}",
            "script-ended" => $"#{e.Execution?.Id} {e.Status}{Error(e.Error)}",
            "script-host-call" => $"#{e.Execution?.Id} {e.Object}.{e.Member}{Args()}",
            _ => $"{e.Event}{Args()}{(e.Source?.Agent is { } a ? $" from {a.Name}" : e.Source?.Binding is { } b ? $" from {b}" : "")}{(e.By is { } by ? $" by {by}" : "")}",
        };
    }

    static string Value(ScriptValue v) => v.Type switch
    {
        ScriptScalarType.String => "\"" + v.AsString + "\"",
        ScriptScalarType.Boolean => v.AsBoolean ? "True" : "False",
        _ when v.IsInteger => v.IntegerValue.ToString(CultureInfo.InvariantCulture),
        _ => v.ToString(),
    };

    // ───────────────────────────── status ─────────────────────────────

    /// <summary>The status word, derived only from SDK state: Not validated, Valid, Invalid, Running, Pausing…, Paused at line N,
    /// Completed, Failed, Cancelled, Ended, Idle (handlers active).</summary>
    public string Status
    {
        get
        {
            if (Instance is not { } instance)
            {
                if (ShownInstance is { IsDisposed: true } && RunCheck is { } run && run.Text == Text && Check == run) return "Ended";
                return !IsValidated ? "Not validated" : Check!.IsValid ? "Valid" : "Invalid";
            }
            if (instance.IsDisposed) return "Ended";
            if (instance.IsSuspended) return $"Paused at line {CurrentLine?.ToString(CultureInfo.InvariantCulture) ?? "?"}";
            if (!instance.IsIdle) return instance.IsSuspendPending ? "Pausing…" : "Running";
            return Execution?.State switch
            {
                ScriptExecutionState.Failed => "Failed",
                ScriptExecutionState.Cancelled => "Cancelled",
                ScriptExecutionState.Ended => "Ended",
                _ when RunCheck?.Facts?.ObservedEvents.Any(o => o.HasHandler) == true => "Idle (handlers active)",
                _ => "Completed",
            };
        }
    }

    /// <summary>The line of the running statement (the suspended one when paused), in the text of the run.</summary>
    public int? CurrentLine => Line(Instance is { IsDisposed: false, SuspendedStatement: int s } ? s : lastStatement);

    /// <summary>The completion of the Entry's execution: state and error number, description and line.</summary>
    public string? Completion => Execution is { State: not ScriptExecutionState.Running } x
        ? $"{x.Entry}: {x.State}{(x.Error is { } e ? $" — error {e.Number}: {e.Description}{(Line(e.Statement) is int l ? $" (line {l})" : "")}" : "")}"
        : null;

    /// <summary>The span of a diagnostic in the buffer, or null with <see cref="Message"/> saying why (the text changed since).</summary>
    public (int Start, int End)? SpanOf(ScriptDiagnostic diagnostic)
    {
        ArgumentNullException.ThrowIfNull(diagnostic);
        if (DiagnosticsText != Text) { Message = "The text changed since these diagnostics — Validate again."; return null; }
        var span = diagnostic.Span;
        int start = Math.Clamp(span.Start, 0, Text.Length);
        return (start, Math.Clamp(Math.Max(span.End, start), 0, Text.Length));
    }

    /// <summary>Line and column (1-based) of a text offset of the buffer.</summary>
    public (int Line, int Column) Position(int offset)
    {
        offset = Math.Clamp(offset, 0, Text.Length);
        int line = 1, start = 0;
        for (int i = 0; i < offset; i++) if (Text[i] == '\n') { line++; start = i + 1; }
        return (line, offset - start + 1);
    }
}
