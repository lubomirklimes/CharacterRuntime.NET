using System.Collections.ObjectModel;
using System.IO;
using CharacterPlayer.Wpf.Models;
using CharacterPlayer.Wpf.Services;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterRuntime.Script;
using CharacterRuntime.Wpf;

namespace CharacterPlayer.Wpf.ViewModels;

/// <summary>Host options of the player (not character settings; nothing here is written into a character file).</summary>
public sealed record PlayerOptions
{
    /// <summary>Random seed of each opened character (null = a new seed per character, shown in its information).</summary>
    public long? Seed { get; init; }
    /// <summary>Effect and speech audio outputs (null = Windows audio through <see cref="WpfAgentHost"/>).</summary>
    public Func<IAudioSink>? Audio { get; init; }
    public int KeptEvents { get; init; } = 20_000;
    public int DisplayedEvents { get; init; } = 2_000;
    public int KeptRequests { get; init; } = 300;
}

/// <summary>
/// The player shell: the loaded characters (any number, the same file more than once), the selected character, open/add/remove and recent
/// files, embedded/desktop presentation, the open Package and the Script workspace, and the routing of each frame to the event log, the
/// request list and the characters' live state. Runtime actions are in <see cref="ActionsViewModel"/>; nothing here implements runtime
/// behavior.
/// <para>Time: the host runs on a <see cref="ManualClock"/> owned by one <see cref="CharacterRuntime.Script.ScriptHost"/> (created here,
/// disposed before the host). Only <see cref="Frame"/> moves logical time, through <c>ScriptHost.Advance</c>, with or without a script.</para>
/// </summary>
public sealed class MainViewModel : ObservableObject, IDisposable
{
    readonly PlayerOptions options;
    readonly PlayerSettingsStore? store;
    PlayerSettings settings;
    CharacterViewModel? selected;
    string status = "Ready.";
    bool loading, disposed, lastBalloons, framed;
    long seedCounter, scriptSeed;
    double target;

    /// <summary>The work units one frame's <c>ScriptHost.Advance</c> may run (CharacterScript.md §9.3 partial advance): a script that loops
    /// at one logical time cannot hold the UI thread for more than a few milliseconds per frame; the next frame continues where it stopped
    /// (outcomes do not depend on the split). Measured about 0.6 µs per work unit for a tight loop (Release, x64): 100,000 units took
    /// ~60 ms, a frame's budget of 10,000 units ~6 ms. Scripts that wait for requests use far fewer units per frame.</summary>
    public const int AdvanceBudget = 10_000;

    public MainViewModel(WpfAgentHost wpf, PlayerOptions? options = null, PlayerSettingsStore? store = null, PlayerSettings? settings = null)
    {
        Wpf = wpf ?? throw new ArgumentNullException(nameof(wpf));
        var clock = wpf.Host.Clock as ManualClock ?? throw new ArgumentException("The player's host must run on a ManualClock: its script host owns the clock.", nameof(wpf));
        this.options = options ?? new(); this.store = store;
        this.settings = settings ?? store?.Load() ?? new();
        Events = new(this.options.KeptEvents, this.options.DisplayedEvents, this.settings.ShowFrames, this.settings.ShowSounds, this.settings.ShowSpeechDetail);
        Requests = new(this.options.KeptRequests);
        Actions = new(this);
        Code = new();
        Scenarios = new(this);
        ScriptHost = new ScriptHost(wpf.Host, clock)
        {
            AdvanceBudget = AdvanceBudget,
            // Script characters get the player's normal options (audio, speech, idle, seed); the script host makes them start hidden.
            CharacterOptions = _ => AgentOptionsFor(scriptSeed = NextSeed()),
        };
        target = ScriptHost.ProcessedTime;
        ScriptHost.CharacterLoaded += OnScriptCharacterLoaded;
        ScriptHost.CharacterUnloaded += OnScriptCharacterUnloaded;
        Package = new(this);
        Script = new(this);
        foreach (string f in this.settings.RecentFiles) RecentFiles.Add(f);
        wpf.Ticked += OnTicked;
        wpf.Desktop.AgentPressed += (_, e) =>
        {
            Selected = Characters.FirstOrDefault(c => ReferenceEquals(c.Agent, e.Agent)) ?? Selected;
            if (e.Button == System.Windows.Input.MouseButton.Left) Script.ReportClick(e.Agent, e.ClickCount);
        };

        OpenCommand = new(p => _ = OpenAsync(p as string ?? "", replace: true), p => !loading && p is string { Length: > 0 });
        AddCommand = new(p => _ = OpenAsync(p as string ?? "", replace: false), p => !loading && p is string { Length: > 0 });
        RemoveCommand = new(() => Remove(Selected), () => Selected != null && !loading && RemoveBlockReason(Selected) == null);
        CloseAllCommand = new(CloseAll, () => Characters.Any(c => RemoveBlockReason(c) == null));
        ToggleDesktopCommand = new(() => { if (Selected != null) SetPresentation(Selected, Selected.IsOnDesktop ? AgentPresentation.Embedded : AgentPresentation.Desktop); }, () => Selected != null);
        ClearRecentCommand = new(() => { RecentFiles.Clear(); Save(this.settings with { RecentFiles = [] }); }, () => RecentFiles.Count > 0);
    }

    public WpfAgentHost Wpf { get; }
    public ObservableCollection<CharacterViewModel> Characters { get; } = [];
    public CharacterViewModel? Selected
    {
        get => selected;
        set { if (Set(ref selected, value)) { Requests.SetCharacter(value?.Agent); Actions.OnSelectionChanged(); Raise(nameof(HasSelection)); Raise(nameof(Title)); Raise(nameof(SelectedOnDesktop)); Raise(nameof(RemoveToolTip)); RelayCommand.Refresh(); } }
    }
    public bool HasSelection => selected != null;
    /// <summary>The selected character is on the desktop (setting it moves the character).</summary>
    public bool SelectedOnDesktop
    {
        get => selected?.IsOnDesktop ?? false;
        set { if (selected != null) SetPresentation(selected, value ? AgentPresentation.Desktop : AgentPresentation.Embedded); }
    }
    public EventLogViewModel Events { get; }
    public RequestsViewModel Requests { get; }
    public ActionsViewModel Actions { get; }
    public CodeViewModel Code { get; }
    public ScenariosViewModel Scenarios { get; }
    /// <summary>The session's script host: it owns the host's clock (only <see cref="Frame"/> advances it).</summary>
    public ScriptHost ScriptHost { get; }
    public PackageViewModel Package { get; }
    public ScriptViewModel Script { get; }
    public ObservableCollection<string> RecentFiles { get; } = [];
    public PlayerSettings Settings => settings;
    public string Status { get => status; set => Set(ref status, value); }
    public bool IsLoading { get => loading; private set { if (Set(ref loading, value)) RelayCommand.Refresh(); } }
    public string Title => selected == null ? "CharacterPlayer" : $"{selected.DisplayName} — CharacterPlayer";
    /// <summary>Where new characters are presented (remembered in the settings).</summary>
    public bool OpenOnDesktop
    {
        get => settings.Presentation == AgentPresentation.Desktop;
        set { Save(settings with { Presentation = value ? AgentPresentation.Desktop : AgentPresentation.Embedded }); Raise(); }
    }
    public bool ShowOnOpen { get => settings.ShowOnOpen; set { Save(settings with { ShowOnOpen = value }); Raise(); } }
    public bool IdleOnOpen { get => settings.IdleOnOpen; set { Save(settings with { IdleOnOpen = value }); Raise(); } }
    /// <summary>The size of the embedded stage (logical units), used to place new characters.</summary>
    public (double Width, double Height) StageSize { get; set; } = (640, 480);

    // ---- characters ----
    /// <summary>Opens a character file: <paramref name="replace"/> unloads the loaded characters first (Open), otherwise it is added (Add).
    /// A .charpack file opens as the Package (replacing the open one) and a .charscript file into the Script workspace; both return null.
    /// Load problems are reported in <see cref="Status"/> and the log; the file is never modified.</summary>
    public async Task<CharacterViewModel?> OpenAsync(string file, bool replace = false, AgentPresentation? presentation = null)
    {
        if (disposed || loading || string.IsNullOrWhiteSpace(file)) return null;
        if (Path.GetExtension(file).Equals(".charpack", StringComparison.OrdinalIgnoreCase))
        {
            if (Package.Open(file)) Remember(Path.GetFullPath(file)); else if (!File.Exists(file)) Forget(file);
            return null;
        }
        if (Path.GetExtension(file).Equals(".charscript", StringComparison.OrdinalIgnoreCase))
        {
            if (!Script.OpenFile(file) && !File.Exists(file)) Forget(file);
            return null;
        }
        IsLoading = true; Status = $"Opening {Path.GetFileName(file)}…";
        var where = presentation ?? settings.Presentation;
        try
        {
            long seed = NextSeed();
            var started = System.Diagnostics.Stopwatch.StartNew();
            var agent = await Agent.LoadAsync(file, AgentOptionsFor(seed));
            double loadMs = started.Elapsed.TotalMilliseconds;
            if (disposed) { agent.Dispose(); return null; }
            if (replace) CloseAll();
            var vm = Present(agent, Path.GetFullPath(file), agent.Name, seed, where, CharacterOrigin.File);
            Note(vm, $"Opened {vm.FilePath} ({agent.Diagnostics.Format} {agent.Diagnostics.Version}, seed {seed}, {where}) in {loadMs:0} ms.");
            if (agent.Diagnostics.UnavailableAnimations.Count > 0) Note(vm, $"{agent.Diagnostics.UnavailableAnimations.Count} animation(s) unavailable: {string.Join(", ", agent.Diagnostics.UnavailableAnimations.Keys)}.", EventCategory.Error);
            Status = $"{vm.DisplayName}: {vm.Animations.Count} animations, {vm.States.Count} states, loaded in {loadMs:0} ms.";
            Remember(vm.FilePath);
            Code.Show(CodeExamples.Snippet("Open", Code.Variable(vm), Path.GetFileName(file), flag: where == AgentPresentation.Desktop));
            if (settings.ShowOnOpen) Actions.Submit(vm, a => a.Show());
            RelayCommand.Refresh();
            return vm;
        }
        catch (Exception ex) when (ex is AcsFormatException or NotSupportedException or IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            Status = $"Cannot open {Path.GetFileName(file)}: {ex.Message}";
            Events.Add(new(Wpf.Host.Clock.NowMs, "player", EventCategory.Error, Status, null, 0));
            if (!File.Exists(file)) Forget(file);
            return null;
        }
        finally { IsLoading = false; }
    }

    /// <summary>The seed of the next character or script instance (<see cref="PlayerOptions.Seed"/> + a counter, or random).</summary>
    public long NextSeed() => options.Seed is { } s ? s + seedCounter++ : Random.Shared.NextInt64(1, int.MaxValue);

    /// <summary>Places and presents a loaded agent and lists it (selected).</summary>
    CharacterViewModel Present(CharacterAgent agent, string path, string name, long seed, AgentPresentation where, CharacterOrigin origin)
    {
        Place(agent, where);
        Wpf.Add(agent, where);
        var vm = new CharacterViewModel(Wpf, agent, path, Unique(name), seed) { Origin = origin };
        Characters.Add(vm); Events.AddCharacter(vm.DisplayName);
        Selected = vm;
        return vm;
    }
    /// <summary>A display name not used by a loaded character ("Genie", "Genie (2)", …).</summary>
    string Unique(string name)
    {
        if (Characters.All(c => c.DisplayName != name)) return name;
        for (int i = 2; ; i++) if (Characters.All(c => c.DisplayName != $"{name} ({i})")) return $"{name} ({i})";
    }

    /// <summary>Loads a character of the open Package (<c>CharacterPack.OpenCharacter</c>) with the player's normal options and presents it
    /// like an opened file. An entry that cannot be opened is reported as that entry's diagnostic; nothing is loaded then. The character owns
    /// its bytes: it stays loaded when the package is closed.</summary>
    public CharacterViewModel? LoadPackageCharacter(string id)
    {
        if (disposed || Package.Pack is not { } pack) return null;
        var opened = pack.OpenCharacter(id);
        if (opened.Source is not { } source) { if (opened.Error is { } error) Package.ReportEntry(error); return null; }
        long seed = NextSeed();
        var agent = Agent.Create(source, AgentOptionsFor(seed));
        var vm = Present(agent, $"{Package.FilePath} › {id}", $"{agent.Name} ({pack.Manifest.Id}/{id})", seed, settings.Presentation, CharacterOrigin.Package);
        Note(vm, $"Loaded {id} from package {pack.Manifest.Id} ({opened.Format}, seed {seed}).");
        Status = $"{vm.DisplayName}: {vm.Animations.Count} animations, {vm.States.Count} states.";
        if (settings.ShowOnOpen) Actions.Submit(vm, a => a.Show());
        RelayCommand.Refresh();
        return vm;
    }

    /// <summary>The options of every character the player loads (Open, Add, Recent files, command line, demonstrations): the host's Windows
    /// audio for effects and speech, SAPI 5, and the session speech setting. One place, so every loading path speaks the same way.</summary>
    public AgentOptions AgentOptionsFor(long seed, AgentOptions? overrides = null) => Wpf.Options((overrides ?? new AgentOptions()) with
    {
        Seed = seed, Audio = options.Audio, SpeechAudio = options.Audio, Idle = overrides?.Idle ?? new(Enabled: settings.IdleOnOpen),
        SpeechOptions = new(Enabled: settings.SpeechAudioOnOpen ? true : null),
    });
    public bool SpeechAudioOnOpen { get => settings.SpeechAudioOnOpen; set { Save(settings with { SpeechAudioOnOpen = value }); Raise(); } }

    /// <summary>Initial position: centred on the stage (embedded) or the primary work area (desktop), staggered for each further character,
    /// at the largest quarter-step scale that fits an embedded stage.</summary>
    void Place(CharacterAgent agent, AgentPresentation where)
    {
        double w = agent.Info.Width, h = agent.Info.Height;
        if (where == AgentPresentation.Desktop)
        {
            var work = Wpf.Desktop.Layout.Primary.WorkArea;
            agent.SetPosition(Math.Round(work.Right - w - 80 - Characters.Count * 60), Math.Round(work.Bottom - h - 40));
            return;
        }
        var (sw, sh) = StageSize;
        double fit = Math.Min(sw / w, sh / h);
        if (fit < 1) agent.Scale = Math.Max(0.25, Math.Floor(fit * 4) / 4);
        // The first character is centred; further ones stand to the right of the rightmost one (wrapping to the left edge).
        double s = agent.Scale, y = Math.Round(Math.Max(0, (sh - h * s) / 2));
        var others = Characters.Where(c => !c.IsOnDesktop).Select(c => c.Agent).ToArray();
        double x = others.Length == 0 ? (sw - w * s) / 2 : others.Max(o => o.Position.X + o.Info.Width * o.Scale) + 16;
        if (x + w * s > sw) x = 16 * (others.Length % 4);
        agent.SetPosition(Math.Round(Math.Max(0, x)), y);
    }

    /// <summary>Unloads one character (its requests end with reason Disposed; speech and sounds stop). A Script character, or a character
    /// bound as Host character while its instance is alive, is not removed (<see cref="RemoveBlockReason"/>).</summary>
    public void Remove(CharacterViewModel? vm)
    {
        if (vm == null || !Characters.Contains(vm)) return;
        if (RemoveBlockReason(vm) is { } reason) { Status = $"{vm.DisplayName}: {reason}."; return; }
        Wpf.Unload(vm.Agent);
        Detach(vm, $"Unloaded {vm.DisplayName}.");
        Code.Show(CodeExamples.Snippet("Unload", Code.Variable(vm)));
    }
    /// <summary>Removes every character that may be removed (Script characters and bound Host characters stay with their instance).</summary>
    public void CloseAll() { foreach (var vm in Characters.ToArray()) if (RemoveBlockReason(vm) == null) Remove(vm); }
    void Detach(CharacterViewModel vm, string note)
    {
        int index = Characters.IndexOf(vm);
        Characters.Remove(vm); Requests.RemoveCharacter(vm.Agent); Events.RemoveCharacter(vm.DisplayName);
        Note(null, note);
        if (ReferenceEquals(selected, vm) || selected == null) Selected = Characters.Count == 0 ? null : Characters[Math.Min(index, Characters.Count - 1)];
        Status = Characters.Count == 0 ? "No character loaded." : $"{Characters.Count} character(s) loaded.";
        RelayCommand.Refresh();
    }
    /// <summary>Why a character cannot be removed now (the SDK's ownership rules: a Script character belongs to its instance; a bound Host
    /// character must outlive the instance), or null.</summary>
    public string? RemoveBlockReason(CharacterViewModel vm)
        => vm.Origin == CharacterOrigin.Script ? "Owned by the running script — use End"
         : Script.HostBindingOf(vm.Agent) is { } name ? $"Bound to the script as host character \"{name}\" — End the script first" : null;
    public string RemoveToolTip => selected != null && RemoveBlockReason(selected) is { } reason ? reason : "Remove (unload) the selected character";
    /// <summary>An instance started or ended (ownership of characters changed).</summary>
    internal void ScriptChanged() { Raise(nameof(RemoveToolTip)); RelayCommand.Refresh(); }

    // ---- script characters ----
    void OnScriptCharacterLoaded(object? sender, ScriptCharacterLoadedEventArgs e)
    {
        if (disposed) return;
        Wpf.Add(e.Agent, AgentPresentation.Embedded);
        var vm = new CharacterViewModel(Wpf, e.Agent, $"LoadCharacter(\"{e.Id}\") of the script", Unique($"{e.Id} (script)"), scriptSeed) { Origin = CharacterOrigin.Script };
        Characters.Add(vm); Events.AddCharacter(vm.DisplayName);
        Note(vm, $"Script character {e.Id} loaded (seed {scriptSeed}).");
        RelayCommand.Refresh();
    }
    /// <summary>The script host already removed the agent from the host: only its view and list entry go.</summary>
    void OnScriptCharacterUnloaded(object? sender, ScriptCharacterLoadedEventArgs e)
    {
        Wpf.Stage.Remove(e.Agent, unload: false); Wpf.Desktop.Remove(e.Agent, unload: false);
        if (Characters.FirstOrDefault(c => ReferenceEquals(c.Agent, e.Agent)) is { } vm) Detach(vm, $"Script character {vm.DisplayName} unloaded.");
    }

    /// <summary>Moves a character between the embedded stage and the desktop (the same agent; requests, speech and resources are kept).</summary>
    public void SetPresentation(CharacterViewModel vm, AgentPresentation presentation)
    {
        if (vm.Presentation == presentation) return;
        Wpf.Present(vm.Agent, presentation);
        vm.Presentation = presentation; vm.Update(force: true); Raise(nameof(SelectedOnDesktop));
        Note(vm, presentation == AgentPresentation.Desktop ? $"{vm.DisplayName} moved to the desktop at {vm.Agent.Position}." : $"{vm.DisplayName} moved back into the window at {vm.Agent.Position}.");
        Code.Show(CodeExamples.Snippet("Desktop", Code.Variable(vm), flag: presentation == AgentPresentation.Desktop));
    }

    // ---- recent files and settings ----
    internal void Remember(string path)
    {
        Save(settings.WithRecent(path));
        RecentFiles.Clear(); foreach (string f in settings.RecentFiles) RecentFiles.Add(f);
    }
    void Forget(string path)
    {
        Save(settings with { RecentFiles = settings.RecentFiles.Where(f => !f.Equals(path, StringComparison.OrdinalIgnoreCase)).ToList() });
        RecentFiles.Remove(path);
    }
    public void Save(PlayerSettings next)
    {
        settings = next;
        if (store?.Save(settings) is { } problem) Status = "Settings not saved: " + problem;
    }
    /// <summary>Stores the log filters and window placement (called when the window closes).</summary>
    public void SaveSession(WindowPlacement? window)
        => Save(settings with
        {
            Window = window ?? settings.Window, ShowFrames = Events.IsShown(EventCategory.Frame), ShowSounds = Events.IsShown(EventCategory.Sound),
            ShowSpeechDetail = Events.IsShown(EventCategory.SpeechDetail),
        });

    // ---- log ----
    public void Note(CharacterViewModel? vm, string text, EventCategory category = EventCategory.Player)
        => Events.Add(new(vm?.Agent.Clock.NowMs ?? Wpf.Host.Clock.NowMs, vm?.DisplayName ?? "player", category, text, null, vm?.Agent.Id ?? 0));

    // ---- frames ----
    /// <summary>One display frame: the real time elapsed since the previous frame extends the target (not while a script is suspended:
    /// logical time is then frozen for every character), and <c>ScriptHost.Advance(target)</c> moves the clock and the host there within
    /// <see cref="AdvanceBudget"/> (when the budget runs out the target is kept and the next frame continues). Its runtime events go to
    /// <see cref="OnTick"/>, its script events to the Script workspace. WpfAgentHost's own tick then presents at the unchanged time.</summary>
    public void Frame(double elapsedMs)
    {
        if (disposed) return;
        if (!ScriptHost.IsSuspended && double.IsFinite(elapsedMs) && elapsedMs > 0) target += elapsedMs;
        var advanced = ScriptHost.Advance(Math.Max(target, ScriptHost.ProcessedTime));
        ReachedTarget = advanced.ReachedTarget;
        framed = true;
        OnTick(advanced.RuntimeEvents);
        Script.OnAdvanced(advanced);
    }
    /// <summary>Whether the last <see cref="Frame"/> reached its target (false: the budget ran out or a script is suspended).</summary>
    public bool ReachedTarget { get; private set; } = true;
    /// <summary>WpfAgentHost's tick (after <see cref="Frame"/> in the same render frame): its events are normally empty, as the frame already
    /// advanced the host to the current time; the live state was refreshed by the frame.</summary>
    void OnTicked(object? sender, IReadOnlyList<AgentEvent> batch)
    {
        if (batch.Count > 0 || !framed) OnTick(batch);
        framed = false;
    }
    /// <summary>Routes one host tick: events to the log and the request list, then the characters' live state (UI thread).</summary>
    public void OnTick(IReadOnlyList<AgentEvent> batch)
    {
        if (disposed) return;
        bool requestsChanged = false;
        if (batch.Count > 0)
        {
            var rows = new List<EventRow>(batch.Count);
            foreach (var e in batch)
            {
                var vm = Characters.FirstOrDefault(c => c.Agent.Id == e.AgentId);
                if (vm == null) continue;
                rows.Add(EventRow.From(e, vm.DisplayName));
                requestsChanged |= Requests.Apply(vm.Agent, vm.DisplayName, e);
            }
            Events.AddRange(rows);
        }
        if (requestsChanged) Requests.RefreshRunning();
        foreach (var c in Characters) c.Update();
        // Re-query command states only when something they depend on changed (a requery runs every command: never per frame).
        bool balloons = Characters.Any(c => c.Agent.Balloon.Visible);
        if (requestsChanged || balloons != lastBalloons) RelayCommand.Refresh();
        lastBalloons = balloons;
    }

    // ---- commands ----
    public RelayCommand OpenCommand { get; }
    public RelayCommand AddCommand { get; }
    public RelayCommand RemoveCommand { get; }
    public RelayCommand CloseAllCommand { get; }
    public RelayCommand ToggleDesktopCommand { get; }
    public RelayCommand ClearRecentCommand { get; }

    /// <summary>Ends the script instance, disposes the script host (its Script characters are unloaded), closes the Package, then unloads
    /// every character (speech and sounds stop) and stops listening to the host. The host itself belongs to the window.</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Script.End();
        ScriptHost.Dispose();
        ScriptHost.CharacterLoaded -= OnScriptCharacterLoaded; ScriptHost.CharacterUnloaded -= OnScriptCharacterUnloaded;
        Package.Close();
        Scenarios.Stop();
        CloseAll();
        Wpf.Ticked -= OnTicked;
    }
}
