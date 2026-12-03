using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using CharacterPlayer.Wpf.Models;
using CharacterPlayer.Wpf.Services;
using CharacterRuntime.Core;
using CharacterRuntime.Pack;
using CharacterRuntime.Script;
using CharacterRuntime.Script.Syntax;
using CharacterRuntime.ScriptPack;

namespace CharacterPlayer.Wpf.ViewModels;

/// <summary>A Script read from the open Package into the editor buffer: the package, the script id and the text as read (the package is
/// never rewritten; a buffer that differs from <see cref="Text"/> runs as an "edited copy").</summary>
public sealed record PackageScriptOrigin(CharacterPack Pack, string Id, string Text, string? Language);

/// <summary>
/// The Script tab: one editor buffer (template, bundled example, .charscript file or package script), Validate, Entry and Bindings, and the
/// execution controls Run, Pause, Resume, Step, Stop and End over one <see cref="ScriptHostInstance"/> of the player's
/// <see cref="ScriptHost"/>. Every status word is derived from SDK state (instance, execution, validation result); script events come
/// from <see cref="ScriptHost.Advance"/> (<see cref="OnAdvanced"/>). Run creates a new instance (the previous one is Ended first).
/// </summary>
public sealed class ScriptViewModel : ObservableObject
{
    /// <summary>Script events kept in the list (the oldest are dropped).</summary>
    public const int KeptEvents = 500;
    readonly MainViewModel main;
    /// <summary>The tree each instance runs, for statement lines of events that arrive after a newer Run.</summary>
    readonly ConditionalWeakTable<ScriptHostInstance, ScriptSyntaxTree> trees = [];
    readonly Dictionary<string, CharacterAgent> hostBound = new(StringComparer.Ordinal);
    string text = "", title = "Untitled", state = "", result = "", line = "", time = "", edited = "", runBlocked = "";
    string? filePath, checkedText, selectedEntry;
    PackageScriptOrigin? origin;
    ScriptSyntaxTree? checkedTree;
    ScriptFacts? facts, runFacts;
    bool valid, pauseRequested;
    ScriptHostInstance? instance;
    ScriptHostExecution? execution;
    ScriptSyntaxTree? runTree;
    string? runText;
    CharacterPack? runPack;
    int? currentStatement;

    public ScriptViewModel(MainViewModel main)
    {
        this.main = main;
        NewCommand = new(p => New(p as ScriptExample ?? ScriptExamples.Template));
        ValidateCommand = new(() => Validate(), () => text.Length > 0);
        RunCommand = new(() => Run(), () => CanRun);
        PauseCommand = new(Pause, () => IsAlive && !instance!.IsSuspended && !pauseRequested && !instance.IsIdle);
        ResumeCommand = new(Resume, () => IsAlive && (instance!.IsSuspended || pauseRequested));
        StepCommand = new(Step, () => IsAlive && instance!.IsSuspended);
        StopCommand = new(Stop, () => IsAlive && instance!.Executions.Count > 0);
        EndCommand = new(End, () => IsAlive);
        main.Characters.CollectionChanged += (_, _) => RefreshChoices();
        Refresh();
    }

    public RelayCommand NewCommand { get; }
    public RelayCommand ValidateCommand { get; }
    public RelayCommand RunCommand { get; }
    public RelayCommand PauseCommand { get; }
    public RelayCommand ResumeCommand { get; }
    public RelayCommand StepCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand EndCommand { get; }

    // ---- buffer ----
    public string Text
    {
        get => text;
        set { if (Set(ref text, value ?? "")) { Raise(nameof(OriginText)); Refresh(); RelayCommand.Refresh(); } }
    }
    /// <summary>The buffer's name: the file name, "package-id/script-id" or the example's title.</summary>
    public string Title { get => title; private set => Set(ref title, value); }
    public string? FilePath => filePath;
    public PackageScriptOrigin? Origin => origin;
    /// <summary>Where the buffer came from: a file, a package script or its edited copy.</summary>
    public string OriginText => origin is { } o ? (text == o.Text ? "package script" + (o.Language != null ? $" ({o.Language})" : "") : "edited copy") : filePath ?? "not saved";
    public IReadOnlyList<ScriptExample> Examples => ScriptExamples.Bundled;
    public ScriptExample Template => ScriptExamples.Template;
    /// <summary>Raised when a script was opened into the buffer (the window shows the Script tab).</summary>
    public event EventHandler? Opened;
    /// <summary>Raised with a span of the current text the editor should select (a diagnostic, the statement a pause stopped before).</summary>
    public event EventHandler<SourceSpan>? RevealRequested;

    public void New(ScriptExample example) => Load(example.Text, example.Title, null, null);
    /// <summary>Opens a standalone .charscript file (UTF-8; the file is only read).</summary>
    public bool OpenFile(string path)
    {
        try { Load(File.ReadAllText(path), Path.GetFileName(path), Path.GetFullPath(path), null); main.Remember(Path.GetFullPath(path)); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { main.Status = $"Cannot open {Path.GetFileName(path)}: {ex.Message}"; return false; }
    }
    /// <summary>Reads a package script (<c>ReadScript</c> with the Resource language) into the buffer.</summary>
    public bool OpenFromPackage(CharacterPack pack, string id)
    {
        var read = pack.ReadScript(id, main.Package.Languages);
        if (read.Error is { } error || read.Text is not { } script) { if (read.Error is { } e) main.Package.ReportEntry(e); return false; }
        Load(script, $"{pack.Manifest.Id}/{id}", null, new(pack, id, script, read.Language));
        return true;
    }
    /// <summary>Writes the buffer to a separate file (a package script is never rewritten in its package).</summary>
    public bool Save(string path)
    {
        try
        {
            File.WriteAllText(path, text, new UTF8Encoding(false));
            filePath = Path.GetFullPath(path);
            if (origin == null) Title = Path.GetFileName(path);
            Raise(nameof(FilePath)); Raise(nameof(OriginText));
            main.Status = $"Saved {path}.";
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { main.Status = $"Cannot save {Path.GetFileName(path)}: {ex.Message}"; return false; }
    }
    void Load(string source, string name, string? path, PackageScriptOrigin? from)
    {
        origin = from; filePath = path; Title = name;
        text = source; Raise(nameof(Text)); Raise(nameof(FilePath)); Raise(nameof(Origin)); Raise(nameof(OriginText));
        Validate();
        Opened?.Invoke(this, EventArgs.Empty);
    }

    // ---- validation, entries, bindings ----
    public ObservableCollection<ScriptDiagnosticRow> Diagnostics { get; } = [];
    public ObservableCollection<string> Entries { get; } = [];
    public string? SelectedEntry { get => selectedEntry; set { if (Set(ref selectedEntry, value)) RelayCommand.Refresh(); } }
    public ObservableCollection<BindingRow> Bindings { get; } = [];
    /// <summary>Why Run is not possible now (shown as the Run button's tooltip), or empty.</summary>
    public string RunBlocked { get => runBlocked; private set { if (Set(ref runBlocked, value)) Raise(nameof(RunToolTip)); } }
    public string RunToolTip => runBlocked.Length > 0 ? runBlocked : "Run the selected Entry in a new instance (the previous one is Ended)";
    public bool CanRun => valid && checkedText == text && SelectedEntry != null && RunBlocked.Length == 0;

    /// <summary>Validate: <c>CharacterScript.Parse</c> of the current text, then <c>CharacterScript.Validate</c> against the environment Run
    /// would use (package script: the package's characters and resources; standalone: the bound loaded characters), with the Host characters
    /// bound. The Entries and Bindings come from <c>CharacterScript.Inspect</c>. Returns whether the script is valid.</summary>
    public bool Validate()
    {
        if (instance is { IsDisposed: true }) { instance = null; execution = null; }
        string snapshot = text;
        var parsed = CharacterScript.Parse(snapshot);
        checkedText = snapshot; checkedTree = parsed.Tree;
        Diagnostics.Clear();
        if (!parsed.Success || parsed.Tree is not { } tree)
        {
            facts = null; valid = false;
            foreach (var d in parsed.Diagnostics) Diagnostics.Add(ScriptDiagnosticRow.From(d, snapshot));
            Entries.Clear(); SelectedEntry = null;
            Done();
            return false;
        }
        facts = CharacterScript.Inspect(tree);
        string? keep = SelectedEntry;
        Entries.Clear();
        foreach (var e in facts.Entries) Entries.Add(e.Name);
        SelectedEntry = Entries.FirstOrDefault(e => e == keep) ?? Entries.FirstOrDefault(e => e.Equals("Main", StringComparison.OrdinalIgnoreCase)) ?? Entries.FirstOrDefault();
        RebuildBindings();
        var environment = Environment(out var packError);
        var diagnostics = packError == null ? CharacterScript.Validate(tree, environment) : parsed.Diagnostics;
        foreach (var d in diagnostics) Diagnostics.Add(ScriptDiagnosticRow.From(d, snapshot));
        if (packError != null) Diagnostics.Add(ScriptDiagnosticRow.Refusal(packError.Code, packError.Message, snapshot));
        valid = packError == null && !diagnostics.Any(d => d.IsError);
        Done();
        return valid;

        void Done()
        {
            RunBlocked = Blocked();
            Refresh(); RelayCommand.Refresh();
        }
    }

    /// <summary>The validation environment Run uses (see <see cref="Validate"/>).</summary>
    ScriptEnvironment Environment(out PackDiagnostic? packError)
    {
        packError = null;
        IReadOnlyList<string> host = [.. HostBindings().Keys];
        if (origin is { } o)
        {
            var loaded = PackScripts.LoadScript(o.Pack, o.Id, main.Package.Languages);
            packError = loaded.Error;
            return new() { Characters = loaded.CharacterDescriptions, Resources = loaded.ResourceDescriptions, HostCharacters = host };
        }
        return new() { Characters = [.. CharacterSources().Select(p => Describe(p.Key, p.Value))], HostCharacters = host };
    }
    static ScriptCharacterDescription Describe(string id, CharacterAgent agent)
        => new(id, [.. agent.Character.Animations.Select(a => a.Name)], [.. agent.Character.States.Keys]);

    Dictionary<string, CharacterAgent> HostBindings()
        => Bindings.Where(b => b.Kind == "Host character" && b.Selected != null).ToDictionary(b => b.Name, b => b.Selected!.Agent, StringComparer.Ordinal);
    Dictionary<string, CharacterAgent> CharacterSources()
        => Bindings.Where(b => b.Kind == "Character" && b.IsBindable && b.Selected != null).ToDictionary(b => b.Name, b => b.Selected!.Agent, StringComparer.Ordinal);

    void RebuildBindings()
    {
        var previous = Bindings.ToDictionary(b => (b.Kind, b.Name), b => b.Selected);
        Bindings.Clear();
        if (facts == null) return;
        bool package = origin != null;
        foreach (string id in facts.CharacterIds) Add("Character", id, package ? "from the package" : "", !package);
        foreach (string name in facts.HostCharacters) Add("Host character", name, "", true);
        foreach (string id in facts.ResourceIds.Concat(facts.ResStringIds).Distinct(StringComparer.Ordinal))
            Add("Resource", id, package ? "from the package" : "not available outside a package", false);
        foreach (var o in facts.HostObjects) Add("Host object", o.Name, $"{o.Interface}: not provided by this player", false);

        void Add(string kind, string name, string note, bool bindable)
        {
            var row = new BindingRow(kind, name, note, bindable, BindingChanged);
            if (bindable)
            {
                foreach (var c in Choices()) row.Choices.Add(c);
                // Keep the previous choice; otherwise pre-select a character whose name matches (ignoring case) when exactly one does.
                var matches = row.Choices.Where(c => c.Agent.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || c.DisplayName.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
                row.Preset(previous.GetValueOrDefault((kind, name)) is { } kept && row.Choices.Contains(kept) ? kept : matches.Length == 1 ? matches[0] : null);
            }
            Bindings.Add(row);
        }
    }
    /// <summary>The loaded characters a binding may name (Script characters belong to their instance and are not offered).</summary>
    IEnumerable<CharacterViewModel> Choices() => main.Characters.Where(c => c.Origin != CharacterOrigin.Script);
    void RefreshChoices()
    {
        bool lost = false;
        foreach (var row in Bindings.Where(b => b.IsBindable))
        {
            var choices = Choices().ToArray();
            if (row.Choices.SequenceEqual(choices)) continue;
            var keep = row.Selected;
            row.Choices.Clear(); foreach (var c in choices) row.Choices.Add(c);
            row.Preset(keep != null && choices.Contains(keep) ? keep : null);
            lost |= keep != null && row.Selected == null;
        }
        if (lost) BindingChanged();
    }
    /// <summary>A binding changed: the validation of the current text is repeated (the environment changed).</summary>
    void BindingChanged() { if (checkedText == text && facts != null) Validate(); }

    /// <summary>Why the script cannot run in this player regardless of its text: host objects (none are bound) and unsatisfied package host
    /// requirements.</summary>
    string Blocked()
    {
        var reasons = new List<string>();
        var objects = facts?.HostObjects.Select(o => $"{o.Name} ({o.Interface})").ToList() ?? [];
        if (origin is { } o && o.Pack.SelectScript(o.Id, main.Package.Languages) is { } entry)
        {
            objects.AddRange(entry.HostObjects.Select(h => $"{h.Name} ({h.Interface})"));
            var bound = HostBindings();
            var missing = entry.HostCharacters.Where(n => !bound.ContainsKey(n)).ToArray();
            if (missing.Length > 0) reasons.Add("Unsatisfied host requirements: " + string.Join(", ", missing.Select(n => $"host character \"{n}\"")));
        }
        if (objects.Count > 0) reasons.Add("Unsupported: host objects are not provided by this player — " + string.Join(", ", objects.Distinct()));
        return string.Join(" · ", reasons);
    }

    /// <summary>The selected diagnostic's span when the editor still holds the text that produced it; otherwise a status message.</summary>
    public void Reveal(ScriptDiagnosticRow? row)
    {
        if (row == null || row.Line == 0) return;
        if (row.Text != text) { main.Status = "The text changed since this diagnostic was produced — Validate again."; return; }
        RevealRequested?.Invoke(this, row.Span);
    }

    // ---- execution ----
    public ScriptHostInstance? Instance => instance;
    public ScriptHostExecution? Execution => execution;
    /// <summary>The instance exists and was not Ended.</summary>
    public bool IsAlive => instance is { IsDisposed: false };
    /// <summary>The Package whose resolver the instance uses (closing it Ends the instance first), or null.</summary>
    public CharacterPack? InstancePackage => IsAlive ? runPack : null;

    /// <summary>Run: validates the current text (refusing an invalid one with its diagnostics), Ends the previous instance, creates a new
    /// instance and starts the selected Entry. A package script runs through <c>PackScripts.LoadScript(…).CreateInstance</c> (the SDK checks
    /// the manifest's host requirements); an edited copy and a standalone script through <c>ScriptHost.CreateInstance</c>.</summary>
    public bool Run()
    {
        if (!Validate()) { Result = "Not run: the script has errors (see the diagnostics)."; return false; }
        if (RunBlocked.Length > 0) { Result = "Not run: " + RunBlocked; return false; }
        if (SelectedEntry is not { } entry) { Result = "Not run: the script has no Public Sub entry."; return false; }
        End();
        var tree = checkedTree!; string snapshot = checkedText!;
        var host = HostBindings();
        var options = new ScriptInstanceOptions(Seed: main.NextSeed());
        ScriptCreateResult created;
        CharacterPack? from = null;
        if (origin is { } o)
        {
            var loaded = PackScripts.LoadScript(o.Pack, o.Id, main.Package.Languages);
            if (loaded.Error is { } error) { Result = $"Not run: {error.Code} — {error.Message}"; return false; }
            from = o.Pack;
            if (snapshot == o.Text)
            {
                tree = loaded.Tree!;
                var bindings = new ScriptBindings();
                foreach (var (name, agent) in host) bindings.Characters[name] = agent;
                created = loaded.CreateInstance(main.ScriptHost, bindings, options);
            }
            else
            {
                var bindings = new ScriptBindings { Resolver = loaded.Resolver, CharacterDescriptions = loaded.CharacterDescriptions, ResourceDescriptions = loaded.ResourceDescriptions };
                foreach (var (name, agent) in host) bindings.Characters[name] = agent;
                created = main.ScriptHost.CreateInstance(tree, bindings, options);
            }
        }
        else
        {
            // The script loads its OWN agent (a Script character) from the source of the character chosen for each LoadCharacter id.
            var sources = CharacterSources().ToDictionary(p => p.Key, p => p.Value.Source, StringComparer.Ordinal);
            var bindings = new ScriptBindings
            {
                Resolver = new ScriptResolver { Characters = id => sources.GetValueOrDefault(id) },
                CharacterDescriptions = [.. CharacterSources().Select(p => Describe(p.Key, p.Value))],
            };
            foreach (var (name, agent) in host) bindings.Characters[name] = agent;
            created = main.ScriptHost.CreateInstance(tree, bindings, options);
        }
        if (created.Instance is not { } created1)
        {
            Diagnostics.Clear();
            foreach (var d in created.Diagnostics) Diagnostics.Add(ScriptDiagnosticRow.From(d, snapshot));
            Result = created.Refusals.Contains(PackCodes.ScriptRequirements)
                ? "Not run: unsatisfied host requirements: " + string.Join(", ", Missing())
                : "Not run: " + string.Join(", ", created.Refusals);
            Refresh(); RelayCommand.Refresh();
            return false;
        }
        instance = created1; trees.AddOrUpdate(created1, tree);
        created1.Tracing = true;                       // script-statement events: the current line
        runPack = from; runText = snapshot; runTree = tree; runFacts = facts; currentStatement = null; pauseRequested = false;
        hostBound.Clear(); foreach (var p in host) hostBound[p.Key] = p.Value;
        var started = created1.Run(entry);
        if (started.Execution is not { } x)
        {
            Result = "Not run: " + string.Join(", ", started.Refusals);
            End();
            return false;
        }
        execution = x; Result = "";
        main.Note(null, $"Script: Run {entry} of {Title}{(from != null && snapshot != origin!.Text ? " (edited copy)" : "")}.");
        Refresh(); RelayCommand.Refresh(); main.ScriptChanged();
        return true;

        IEnumerable<string> Missing() => origin is { } p && p.Pack.SelectScript(p.Id, main.Package.Languages) is { } e
            ? e.HostCharacters.Where(n => !host.ContainsKey(n)).Select(n => $"host character \"{n}\"").Concat(e.HostObjects.Select(h => $"host object {h.Name}"))
            : [];
    }

    /// <summary>Pause: <c>Suspend</c> — the instance stops before its next statement; logical time is then frozen for every character.</summary>
    public void Pause() { if (IsAlive) { instance!.Suspend(); pauseRequested = true; Refresh(); RelayCommand.Refresh(); } }
    /// <summary>Resume: continues a suspended script, or withdraws a pause that has not taken effect yet (<c>CancelSuspend</c>).</summary>
    public void Resume() { if (IsAlive) { if (instance!.IsSuspended) instance.Resume(); else instance.CancelSuspend(); pauseRequested = false; Refresh(); RelayCommand.Refresh(); } }
    /// <summary>Step: <c>StepInto</c> — one statement (into procedures), then suspended again.</summary>
    public void Step() { if (IsAlive && instance!.IsSuspended) { instance.StepInto(); Refresh(); RelayCommand.Refresh(); } }
    /// <summary>Stop: cancels every running execution; the instance stays (its Script characters and handlers remain).</summary>
    public void Stop()
    {
        if (!IsAlive) return;
        pauseRequested = false;
        foreach (var x in instance!.Executions) x.Cancel();
        instance.CancelSuspend();   // a pause requested before Stop must not stop the next run
        main.Note(null, "Script: Stop — executions cancelled.");
        Refresh(); RelayCommand.Refresh();
    }
    /// <summary>End: disposes the instance (cancels everything, unloads its Script characters, releases its Host characters).</summary>
    public void End()
    {
        if (!IsAlive) return;
        var ending = instance!;
        pauseRequested = false; hostBound.Clear(); runPack = null;
        ending.Dispose();
        main.Note(null, "Script: End — instance disposed.");
        Refresh(); RelayCommand.Refresh(); main.ScriptChanged();
    }

    /// <summary>The package is closing or being replaced: an instance using its resolver is Ended first; a buffer read from it stays as a
    /// standalone text.</summary>
    public void ReleasePackage(CharacterPack pack)
    {
        if (IsAlive && ReferenceEquals(runPack, pack))
        {
            End();
            main.Note(null, $"Script: the instance from package {pack.Manifest.Id} was Ended before the package closed.");
        }
        if (ReferenceEquals(origin?.Pack, pack))
        {
            origin = null; Title += " (package closed)"; checkedText = null;
            Raise(nameof(Origin)); Raise(nameof(OriginText)); RebuildBindings(); Refresh(); RelayCommand.Refresh();
        }
    }
    /// <summary>The Resource language changed: an unmodified package script is read again (the variant may differ); otherwise the
    /// validation is repeated with the new environment.</summary>
    public void OnResourceLanguageChanged()
    {
        if (origin is { } o && text == o.Text) OpenFromPackage(o.Pack, o.Id);
        else if (checkedText == text && facts != null) Validate();
    }

    /// <summary>Host input: a click on a character on the stage or the desktop (example 10's event handlers).</summary>
    public void ReportClick(CharacterAgent agent, int clicks)
    {
        if (!IsAlive) return;
        if (clicks >= 2) instance!.ReportDoubleClick(agent); else instance!.ReportClick(agent);
    }
    /// <summary>The Host character name <paramref name="agent"/> is bound as while the instance is alive, or null.</summary>
    public string? HostBindingOf(CharacterAgent agent) => IsAlive ? hostBound.FirstOrDefault(p => ReferenceEquals(p.Value, agent)).Key : null;

    // ---- events and status ----
    public ObservableCollection<ScriptEventRow> Events { get; } = [];
    /// <summary>The status word (Not validated, Valid, Invalid, Running, Pausing…, Paused at line N, Completed, Failed, Cancelled, Ended,
    /// Idle (handlers active)).</summary>
    public string State { get => state; private set => Set(ref state, value); }
    /// <summary>The run's completion result or refusal.</summary>
    public string Result { get => result; private set => Set(ref result, value); }
    /// <summary>The current line of the run ("line 7"), qualified when the buffer changed since the run started.</summary>
    public string Line { get => line; private set => Set(ref line, value); }
    /// <summary>The logical time T of the script host.</summary>
    public string Time { get => time; private set => Set(ref time, value); }
    /// <summary>"changed — applies to next Run" while an instance runs a different text.</summary>
    public string Edited { get => edited; private set => Set(ref edited, value); }

    /// <summary>The script events of one <see cref="ScriptHost.Advance"/> (every instance's; <c>script-statement</c> only moves the current line).</summary>
    public void OnAdvanced(ScriptAdvanceResult advanced)
    {
        bool paused = false, changed = false;
        foreach (var e in advanced.ScriptEvents)
        {
            bool current = ReferenceEquals(e.Instance, instance);
            if (e.Type == "script-statement") { if (current) currentStatement = e.Statement; continue; }
            if (e.Type == "script-paused" && current) { currentStatement = e.Statement; paused = true; }
            trees.TryGetValue(e.Instance, out var tree);
            Events.Add(ScriptEventRow.From(e, id => LineOf(tree, id)));
            changed |= current && e.Type is "script-started" or "script-ended";      // Pause and Stop depend on running executions
        }
        while (Events.Count > KeptEvents) Events.RemoveAt(0);
        bool wasPausing = pauseRequested;
        Refresh();
        if (paused || changed || wasPausing != pauseRequested) RelayCommand.Refresh();
        if (paused && text == runText && instance?.SuspendedStatement is int s && runTree != null) RevealRequested?.Invoke(this, runTree.Statements[s].Span);
    }

    static int? LineOf(ScriptSyntaxTree? tree, int? statement)
        => tree != null && statement is int id && id >= 0 && id < tree.Statements.Count ? tree.Statements[id].Span.StartLine : null;

    /// <summary>Recomputes the status texts from SDK state.</summary>
    public void Refresh()
    {
        if (instance is { } i)
        {
            pauseRequested = !i.IsDisposed && i.IsSuspendPending;   // the SDK's pending pause (it can outlive the execution)
            if (i.IsDisposed) State = "Ended";
            else if (i.IsSuspended) State = $"Paused at line {LineOf(runTree, i.SuspendedStatement)}";
            else if (pauseRequested) State = "Pausing…";
            else if (!i.IsIdle) State = "Running";
            else
            {
                bool handlers = runFacts?.ObservedEvents.Any(o => o.HasHandler) == true;
                string ended = execution?.State is { } st and not ScriptExecutionState.Running ? st.ToString() : "";
                State = handlers ? (ended.Length > 0 ? ended + " · " : "") + "Idle (handlers active)" : ended.Length > 0 ? ended : "Idle (handlers active)";
            }
            if (execution is { State: not ScriptExecutionState.Running, Error: { } x })
                Result = $"error {x.Number}: {x.Description}" + (LineOf(runTree, x.Statement) is int l ? $" (line {l})" : "");
            // The running line only while statements run (a pause names its line in the state; a finished run has none).
            bool active = !i.IsDisposed && !i.IsIdle && !i.IsSuspended;
            Line = active && currentStatement is int c && LineOf(runTree, c) is int n ? $"line {n}" + (text != runText ? " of the run's text" : "") : "";
            Edited = !i.IsDisposed && text != runText ? "changed — applies to next Run" : "";
        }
        else
        {
            State = checkedText != text ? "Not validated" : valid ? "Valid" : "Invalid";
            Line = ""; Edited = "";
        }
        Time = $"T = {main.ScriptHost.ProcessedTime:0} ms";
    }
}
