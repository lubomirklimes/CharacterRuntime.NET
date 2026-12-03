using System.Diagnostics;
using System.Globalization;
using CharacterRuntime.Blazor;
using CharacterRuntime.Core;

namespace CharacterPlayer.Blazor.Services;

/// <summary>Where a listed character comes from: an opened file, a Package (loaded by the user), or a Script (loaded by the running
/// script through <c>LoadCharacter</c>; the script owns it).</summary>
public enum CharacterOrigin { File, Package, Script }

/// <summary>One character of the list.</summary>
public sealed record CharacterItem(CharacterAgent Agent, string FileName, long Bytes, double LoadMs, CharacterOrigin Origin = CharacterOrigin.File, string? Label = null)
{
    public string Format => $"{Agent.Diagnostics.Format} {Agent.Diagnostics.Version}";
    /// <summary>The name shown in the list: the character's name, or for a Package character "Name (package-id/char-id)".</summary>
    public string DisplayName => Label ?? Agent.Name;
    public override string ToString() => Origin == CharacterOrigin.File ? $"{Agent.Name} ({FileName})" : DisplayName;
}

/// <summary>One row of the event log.</summary>
public sealed record EventRow(long Sequence, double TimeMs, string Agent, string Kind, string Text, bool Detail);

/// <summary>
/// The player's state over one <see cref="BlazorAgentHost"/>: opened characters, the selection the commands act on, the bounded event log
/// and request list, and the measurements. Every command is one public runtime API call; the player owns no scheduler, timer, compositor or
/// speech engine (architecture tests).
/// </summary>
public sealed class PlayerSession
{
    /// <summary>Rows kept in the log (the page shows the newest <see cref="ShownRows"/>).</summary>
    public const int MaxRows = 2000, ShownRows = 250, MaxRequests = 100;
    readonly List<CharacterItem> characters = [];
    readonly List<EventRow> rows = [];
    readonly List<AgentRequest> requests = [];
    long sequence;

    public PlayerSession(BlazorAgentHost host)
    {
        Host = host ?? throw new ArgumentNullException(nameof(host));
        Host.Ticked += (_, events) => Record(events);
    }
    public BlazorAgentHost Host { get; }
    public IReadOnlyList<CharacterItem> Characters => characters;
    public CharacterItem? Selected { get; set; }
    public CharacterAgent? Agent => Selected?.Agent;
    /// <summary>Frames, sound cues, mouth changes and words are logged only when this is on (they are many).</summary>
    public bool LogDetails { get; set; }
    public bool ShowWhenOpened { get; set; } = true;
    public double StageWidth { get; set; } = 720;
    public double StageHeight { get; set; } = 480;
    public string LastAction { get; set; } = "Open an ACS character (2.x or 1.5) or a Package with Open….";
    /// <summary>The seed of each character the player creates (fixed in tests).</summary>
    public Func<long> Seed { get; set; } = () => Environment.TickCount64;
    /// <summary>Why a character cannot be removed now (null: it can); set by <see cref="PlayerRuntime"/> from the script state.</summary>
    public Func<CharacterItem, string?>? RemoveGuard { get; set; }
    public IReadOnlyList<EventRow> Rows => rows;
    public IReadOnlyList<AgentRequest> Requests => requests;
    /// <summary>Raised after a tick added rows (the page re-renders at a bounded rate).</summary>
    public event EventHandler? Changed;

    /// <summary>Opens a character from a local file or a URL of the site (bytes only; nothing leaves the browser).</summary>
    public async Task<CharacterItem> OpenAsync(Stream stream, string fileName, long bytes, CancellationToken cancellation = default)
    {
        var sw = Stopwatch.StartNew();
        var counted = new CountingStream(stream);
        var agent = await Host.LoadAsync(counted, fileName, CharacterOptions(), cancellation: cancellation);
        if (bytes <= 0) bytes = counted.Count;
        double ms = Math.Round(sw.Elapsed.TotalMilliseconds, 1);
        return Added(new CharacterItem(agent, fileName, bytes, ms));
    }

    /// <summary>The player's normal options of a character it creates (the platform host adds its clock, audio and speech).</summary>
    public AgentOptions CharacterOptions() => new() { InitialPosition = Place(), Seed = Seed() };

    /// <summary>Presents a character of a Package (<c>pack.OpenCharacter(id)</c>) like an opened file; the player owns it, so it stays
    /// when the package is closed (its bytes belong to the character, CharacterPack.md §12).</summary>
    /// <param name="fileName">"package-id/char-id".</param>
    /// <param name="name">The manifest's name of the character (null: the character's own name).</param>
    public CharacterItem AddFromPackage(ICharacterSource source, string fileName, string? name, long bytes)
    {
        var sw = Stopwatch.StartNew();
        var agent = Host.Add(CharacterRuntime.Core.Agent.Create(source, Host.Options(CharacterOptions())));
        return Added(new CharacterItem(agent, fileName, bytes, Math.Round(sw.Elapsed.TotalMilliseconds, 1), CharacterOrigin.Package, $"{name ?? agent.Name} ({fileName})"));
    }

    CharacterItem Added(CharacterItem item)
    {
        var agent = item.Agent;
        agent.SpeechEnabled = true; // speech audio on for every opened character (as CharacterPlayer.Wpf; characters without a TTS block would otherwise be silent)
        Fit(agent);
        characters.Add(item); Selected = item;
        if (ShowWhenOpened) Track(agent.Show());
        LastAction = $"Opened {item} — {item.Format}, {agent.Character.Width}×{agent.Character.Height}, {agent.Animations.Count} animations, {item.Bytes / 1024.0:0} KiB in {item.LoadMs:0} ms.";
        return item;
    }

    /// <summary>Lists a character the running script loaded (already presented by the host; the script positions and shows it).</summary>
    public CharacterItem AddScriptCharacter(CharacterAgent agent, string id)
    {
        agent.SpeechEnabled = true;
        var item = new CharacterItem(agent, id, 0, 0, CharacterOrigin.Script, $"{id} (script)");
        characters.Add(item);
        Selected ??= item;
        return item;
    }

    /// <summary>Removes the list entry of a script character the script host unloaded (the host already removed the agent).</summary>
    public void RemoveScriptCharacter(CharacterAgent agent)
    {
        var item = characters.FirstOrDefault(c => ReferenceEquals(c.Agent, agent));
        if (item == null) return;
        characters.Remove(item);
        if (ReferenceEquals(Selected, item)) Selected = characters.LastOrDefault();
    }
    AgentPoint Place() => new(20 + characters.Count * 150 % Math.Max(150, StageWidth - 140), 60);
    /// <summary>A character larger than the stage opens at the largest quarter-step scale that fits (as CharacterPlayer.Wpf).</summary>
    void Fit(CharacterAgent agent)
    {
        double fit = Math.Min((StageWidth - 20) / agent.Character.Width, (StageHeight - 60) / agent.Character.Height);
        if (fit < 1) agent.Scale = Math.Max(0.25, Math.Floor(fit * 4) / 4);
    }
    /// <summary>Why <paramref name="item"/> cannot be removed now, or null.</summary>
    public string? RemoveBlockedReason(CharacterItem item) => RemoveGuard?.Invoke(item);
    public void Remove(CharacterItem item)
    {
        if (RemoveBlockedReason(item) is { } reason) { LastAction = $"{item} cannot be removed: {reason}."; return; }
        if (!characters.Remove(item)) return;
        Host.Unload(item.Agent);
        if (ReferenceEquals(Selected, item)) Selected = characters.LastOrDefault();
        LastAction = $"Removed {item}.";
    }

    // ---- commands: each is one runtime API call on the selected character ----
    public void Play(string animation, bool interrupt) => Act(a => Track(a.Play(animation, interrupt)), $"Play(\"{animation}\"{(interrupt ? ", interrupt: true" : "")})");
    public void PlayState(string state, bool interrupt) => Act(a => Track(a.PlayState(state, interrupt)), $"PlayState(\"{state}\"{(interrupt ? ", interrupt: true" : "")})");
    public void Show(bool fast) => Act(a => Track(a.Show(fast)), $"Show({(fast ? "fast: true" : "")})");
    public void Hide(bool fast) => Act(a => Track(a.Hide(fast)), $"Hide({(fast ? "fast: true" : "")})");
    public void Speak(string text) => Act(a => Track(a.Speak(text)), $"Speak(\"{Short(text)}\")");
    public void Think(string text) => Act(a => Track(a.Think(text)), $"Think(\"{Short(text)}\")");
    public void MoveTo(double x, double y) => Act(a => Track(a.MoveTo(x, y)), Invariant($"MoveTo({x:0}, {y:0})"));
    public void GestureAt(double x, double y) => Act(a => Track(a.GestureAt(x, y)), Invariant($"GestureAt({x:0}, {y:0})"));
    public void SetPosition(double x, double y) => Act(a => a.SetPosition(x, y), Invariant($"SetPosition({x:0}, {y:0})"));
    public void SetScale(double scale) => Act(a => a.Scale = scale, Invariant($"Scale = {scale:0.##}"));
    public void StopCurrent() => Act(a => { if (a.ActiveRequest is { } r) r.Cancel(); }, "ActiveRequest?.Cancel()");
    public void StopAll() => Act(a => a.StopAll(), "StopAll()");
    public void Pause() => Act(a => a.Pause(), "Pause()");
    public void Resume() => Act(a => a.Resume(), "Resume()");
    public void Reset() => Act(a => a.Reset(), "Reset()");
    void Act(Action<CharacterAgent> action, string code)
    {
        if (Agent is not { } agent) { LastAction = "Open or select a character first."; return; }
        try { action(agent); LastAction = $"{agent.Name}.{code}"; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or ObjectDisposedException) { LastAction = $"{agent.Name}.{code} refused: {ex.Message}"; }
    }
    /// <summary>Adds a request to the request list (manual commands, and requests a script submitted).</summary>
    public void Track(AgentRequest request) { requests.Add(request); if (requests.Count > MaxRequests) requests.RemoveAt(0); }
    static string Short(string text) => text.Length > 30 ? text[..30] + "…" : text;
    static string Invariant(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    public void ClearLog() { rows.Clear(); requests.RemoveAll(r => r.IsTerminal); }

    /// <summary>Adds a row of the player itself (package and script lifecycle notes) to the event log.</summary>
    public void Note(string who, string text)
    {
        rows.Add(new(++sequence, Host.Clock.NowMs, who, "Player", text, false));
        if (rows.Count > MaxRows) rows.RemoveRange(0, rows.Count - MaxRows);
    }

    /// <summary>Logs runtime events: those of the host's own tick (subscribed) and those the script host's advance returned.</summary>
    public void Record(IReadOnlyList<AgentEvent> events)
    {
        if (events.Count == 0) return;
        foreach (var e in events)
        {
            bool detail = e is FrameChangedEvent or SoundCueEvent or MouthChangedEvent or SpeechWordEvent or BalloonChangedEvent;
            if (detail && !LogDetails) continue;
            string agent = characters.FirstOrDefault(c => c.Agent.Id == e.AgentId)?.DisplayName ?? $"#{e.AgentId}";
            rows.Add(new(++sequence, e.TimeMs, agent, e.GetType().Name.Replace("Event", ""), e.Describe(), detail));
        }
        if (rows.Count > MaxRows) rows.RemoveRange(0, rows.Count - MaxRows);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>Counts the bytes read (a fetched response may not state its length).</summary>
sealed class CountingStream(Stream inner) : Stream
{
    public long Count { get; private set; }
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => Count; set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) { int n = inner.Read(buffer, offset, count); Count += n; return n; }
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    { int n = await inner.ReadAsync(buffer, cancellationToken); Count += n; return n; }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}