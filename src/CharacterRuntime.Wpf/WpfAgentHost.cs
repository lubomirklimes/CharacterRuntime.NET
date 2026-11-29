using System.Windows;
using CharacterRuntime.Core;

namespace CharacterRuntime.Wpf;

/// <summary>Where a <see cref="WpfAgentHost"/> presents an agent.</summary>
public enum AgentPresentation
{
    /// <summary>On the embeddable <see cref="WpfAgentHost.Stage"/> (inside the application's window).</summary>
    Embedded,
    /// <summary>In its own transparent window on the Windows desktop (<see cref="WpfAgentHost.Desktop"/>).</summary>
    Desktop,
}

/// <summary>
/// The WPF platform services for agents: one host on a clock, an embeddable <see cref="AgentStage"/>, a <see cref="DesktopStage"/>, the
/// Windows audio output (<see cref="WindowsAudioSink"/>, one voice for effects and one for speech per agent) and the SAPI 5 speech
/// provider. It advances the host once per rendered frame and presents both surfaces from that one tick (<see cref="Ticked"/>). Create it
/// on the UI thread; it disposes everything it created. Session settings (voice, idle, balloon) stay on each <see cref="CharacterAgent"/>.
/// </summary>
public sealed class WpfAgentHost : IDisposable
{
    readonly List<string> audioStatus = [];
    RenderTick? tick;
    bool disposed;

    /// <param name="speech">The speech provider (null = SAPI 5, <see cref="SystemSpeechProvider"/>).</param>
    /// <param name="clock">The host clock (null = <see cref="SystemClock"/>). A <see cref="ManualClock"/> makes the host deterministic for
    /// tests and recordings: call <see cref="Tick"/> after advancing it.</param>
    public WpfAgentHost(ISpeechProvider? speech = null, IAgentClock? clock = null)
    {
        Host = new AgentHost(clock ?? new SystemClock());
        Stage = new AgentStage(Host, drivesHost: false);
        Desktop = new DesktopStage(Host, drivesHost: false);
        Speech = speech ?? new SystemSpeechProvider();
        tick = new RenderTick(Tick);
    }
    public AgentHost Host { get; }
    /// <summary>The embeddable surface: put it into any window or panel.</summary>
    public AgentStage Stage { get; }
    /// <summary>The desktop surface: one transparent top-level window per desktop agent.</summary>
    public DesktopStage Desktop { get; }
    public ISpeechProvider Speech { get; }
    /// <summary>The events of every agent, once per tick, after both surfaces were redrawn (UI thread).</summary>
    public event EventHandler<IReadOnlyList<AgentEvent>>? Ticked;
    /// <summary>The latest audio backend status texts (bounded).</summary>
    public IReadOnlyList<string> AudioStatus { get { lock (audioStatus) return audioStatus.ToArray(); } }

    /// <summary>The options a WPF agent gets: the host clock, Windows audio for effects and speech, and the speech provider (each only
    /// where <paramref name="options"/> leaves it unset).</summary>
    public AgentOptions Options(AgentOptions? options = null) => Host.Options(options) with
    {
        Audio = options?.Audio ?? (() => new WindowsAudioSink(Report)),
        SpeechAudio = options?.SpeechAudio ?? (() => new WindowsAudioSink(Report)),
        Speech = options?.Speech ?? Speech,
    };

    /// <summary>Loads a character file (ACS 2.x or 1.5) and presents it.</summary>
    public async Task<CharacterAgent> LoadAsync(string path, AgentOptions? options = null, AgentPresentation presentation = AgentPresentation.Embedded, CancellationToken cancellation = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var agent = await Agent.LoadAsync(path, Options(options), cancellation);
        if (disposed) { agent.Dispose(); throw new ObjectDisposedException(nameof(WpfAgentHost)); }
        return Add(agent, presentation);
    }
    /// <summary>Loads a character from bytes (ACS 2.x or 1.5) and presents it.</summary>
    public CharacterAgent Load(ReadOnlySpan<byte> bytes, string sourceName, AgentOptions? options = null, AgentPresentation presentation = AgentPresentation.Embedded)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return Add(Agent.Load(bytes, sourceName, Options(options)), presentation);
    }
    /// <summary>Presents an existing agent (adding it to the host).</summary>
    public CharacterAgent Add(CharacterAgent agent, AgentPresentation presentation = AgentPresentation.Embedded)
    {
        if (!Host.Agents.Contains(agent)) Host.Add(agent);
        if (presentation == AgentPresentation.Desktop) Desktop.Add(agent); else Stage.Add(agent);
        return agent;
    }
    /// <summary>Where the agent is presented (null when it is not on either surface).</summary>
    public AgentPresentation? PresentationOf(CharacterAgent agent)
        => Stage.Views.Any(v => ReferenceEquals(v.Agent, agent)) ? AgentPresentation.Embedded
         : Desktop.WindowOf(agent) != null ? AgentPresentation.Desktop : null;

    /// <summary>Moves an agent between the embedded stage and the desktop. The same <see cref="CharacterAgent"/> keeps running: its
    /// requests, speech, balloon, random stream and resources are untouched. When the stage is on screen, the character keeps its screen
    /// position (converted between stage DIPs and desktop logical units); otherwise its logical position is kept.</summary>
    public void Present(CharacterAgent agent, AgentPresentation presentation)
    {
        var current = PresentationOf(agent) ?? throw new InvalidOperationException($"{agent} is not presented by this host.");
        if (current == presentation) return;
        var p = agent.Position;
        bool onScreen = PresentationSource.FromVisual(Stage) != null;
        if (presentation == AgentPresentation.Desktop)
        {
            Stage.Remove(agent, unload: false);
            if (onScreen) { var s = Desktop.Layout.FromPhysical(Stage.PointToScreen(new(p.X, p.Y))); agent.SetPosition(Math.Round(s.X, 2), Math.Round(s.Y, 2)); }
            Desktop.Add(agent);
        }
        else
        {
            Desktop.Remove(agent, unload: false);
            if (onScreen) { var s = Stage.PointFromScreen(Desktop.Layout.ToPhysical(new Point(p.X, p.Y))); agent.SetPosition(Math.Round(s.X, 2), Math.Round(s.Y, 2)); }
            Stage.Add(agent);
        }
    }

    /// <summary>Removes the agent from its surface and unloads it (its requests end with reason Disposed; speech and sounds stop).</summary>
    public bool Unload(CharacterAgent agent)
    {
        bool presented = Stage.Remove(agent, unload: false) | Desktop.Remove(agent, unload: false);
        return Host.Unload(agent) || presented;
    }

    /// <summary>Advances the host once and redraws both surfaces (called once per WPF render frame; with a manual clock call it after
    /// advancing the clock).</summary>
    public void Tick()
    {
        if (disposed) return;
        var events = Host.Advance();
        Stage.Present(events); Desktop.Present(events);
        Ticked?.Invoke(this, events);
    }
    void Report(string status) { lock (audioStatus) { audioStatus.Add(status); if (audioStatus.Count > 50) audioStatus.RemoveAt(0); } }

    /// <summary>Stops the tick, closes every desktop window, and unloads every agent (speech and sounds stop).</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true; tick?.Dispose(); tick = null;
        Desktop.Dispose(); Stage.Dispose(); Host.Dispose();
    }
}
