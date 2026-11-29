using System.Diagnostics;
using CharacterRuntime.Core;

namespace CharacterRuntime.Blazor;

/// <summary>Settings of a <see cref="BlazorAgentHost"/>.</summary>
/// <param name="Presentation">Budget of each agent's presented frames. The default has no lookahead: browser WebAssembly runs on one
/// thread, so background preparation would compete with the frame being presented.</param>
/// <param name="Audio">The Web Audio clip cache.</param>
/// <param name="SpeechTiming">Timing of the default <see cref="BrowserSpeechProvider"/>.</param>
public sealed record BlazorAgentHostOptions(PresentationBudget? Presentation = null, BrowserAudioOptions? Audio = null,
    BrowserSpeechTiming SpeechTiming = BrowserSpeechTiming.Measured)
{
    public static PresentationBudget DefaultPresentation { get; } = new(Lookahead: 0);
}

/// <summary>Tick timing of a <see cref="BlazorAgentHost"/> over its recent ticks (milliseconds).</summary>
public readonly record struct BlazorTickStatistics(long Ticks, int Window, double AdvanceMedianMs, double PresentMedianMs, double PresentP95Ms,
    double PresentMaxMs, double TickP95Ms, long Draws);

/// <summary>
/// The browser platform services for agents (the counterpart of <c>CharacterRuntime.Wpf.WpfAgentHost</c>): one <see cref="AgentHost"/> on a
/// clock, the <see cref="AgentStage"/> component that presents its agents on canvases, Web Audio output (<see cref="BrowserAudio"/>, one
/// voice for effects and one for speech per agent) and the browser speech provider. With the default clock it advances the host once per
/// <c>requestAnimationFrame</c>, using the frame's timestamp as runtime time (<see cref="AnimationFrameClock"/>); with a
/// <see cref="ManualClock"/> it is deterministic and the caller advances the clock and calls <see cref="Tick"/>.
/// </summary>
/// <remarks>Everything runs on the browser's main thread. The host advances the C# runtime; JavaScript never schedules anything. Characters
/// come from bytes (a local file input or a URL of the application); there is no file system and nothing is uploaded.</remarks>
public sealed class BlazorAgentHost : IAsyncDisposable, IDisposable
{
    const int Window = 600;
    readonly List<AgentView> views = [];
    readonly List<string> audioStatus = [];
    readonly double[] advanceMs = new double[Window], presentMs = new double[Window], tickMs = new double[Window];
    readonly bool ownsBridge, ownsSpeech;
    readonly BlazorAgentHostOptions options;
    long ticks;
    bool started, disposed;
    AgentStage? stage;

    /// <param name="bridge">The browser services (<see cref="JSBrowserBridge"/> in a browser; a test double elsewhere).</param>
    /// <param name="speech">The speech provider (null = <see cref="BrowserSpeechProvider"/>).</param>
    /// <param name="clock">The host clock (null = <see cref="AnimationFrameClock"/>). A <see cref="ManualClock"/> makes the host
    /// deterministic: no animation frames are requested; call <see cref="Tick"/> after advancing it.</param>
    /// <param name="ownsBridge">Dispose the bridge (and with it every JavaScript object of the module) with the host.</param>
    public BlazorAgentHost(IBrowserBridge bridge, ISpeechProvider? speech = null, IAgentClock? clock = null, BlazorAgentHostOptions? options = null, bool ownsBridge = false)
    {
        Bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
        this.options = options ?? new();
        this.ownsBridge = ownsBridge; ownsSpeech = speech == null;
        FrameClock = clock == null ? new AnimationFrameClock() : clock as AnimationFrameClock;
        Host = new AgentHost(clock ?? FrameClock);
        Audio = new BrowserAudio(bridge, this.options.Audio, Report);
        BrowserSpeech = speech == null ? new BrowserSpeechProvider(bridge, null, this.options.SpeechTiming) : speech as BrowserSpeechProvider;
        Speech = speech ?? BrowserSpeech!;
        if (BrowserSpeech != null) BrowserSpeech.VoicesChanged += OnVoicesChanged;
    }
    /// <summary>A host over the JavaScript bridge, owning it; started (module loaded, speech registered, frames requested).</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("browser")]
    public static async Task<BlazorAgentHost> CreateAsync(ISpeechProvider? speech = null, IAgentClock? clock = null, BlazorAgentHostOptions? options = null)
    {
        var host = new BlazorAgentHost(new JSBrowserBridge(), speech, clock, options, ownsBridge: true);
        await host.StartAsync();
        return host;
    }

    public AgentHost Host { get; }
    public IBrowserBridge Bridge { get; }
    public IAgentClock Clock => Host.Clock;
    /// <summary>The animation-frame clock (null when the host was created with another clock).</summary>
    public AnimationFrameClock? FrameClock { get; }
    public BrowserAudio Audio { get; }
    public ISpeechProvider Speech { get; }
    /// <summary>The browser speech provider when <see cref="Speech"/> is one (null otherwise).</summary>
    public BrowserSpeechProvider? BrowserSpeech { get; }
    public IReadOnlyList<AgentView> Views => views;
    /// <summary>The stage component presenting this host (set by <see cref="AgentStage"/>).</summary>
    public AgentStage? Stage => stage;
    public bool IsStarted => started;
    /// <summary>The events of every agent, once per tick, after the stage was presented.</summary>
    public event EventHandler<IReadOnlyList<AgentEvent>>? Ticked;
    /// <summary>The latest audio status texts (bounded).</summary>
    public IReadOnlyList<string> AudioStatus => audioStatus.ToArray();

    /// <summary>Loads the JavaScript module, registers the speech provider and, with the animation-frame clock, starts the frame loop.</summary>
    public async Task StartAsync(CancellationToken cancellation = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (started) return;
        await Bridge.InitializeAsync(cancellation);
        BrowserSpeech?.Initialize();
        started = true;
        if (FrameClock != null) Bridge.StartAnimationFrames(OnAnimationFrame);
    }
    void OnAnimationFrame(double timestamp)
    {
        if (disposed) return;
        FrameClock!.OnFrame(timestamp);
        Tick();
    }

    /// <summary>The options a browser agent gets: the host clock, Web Audio for effects and speech, and the speech provider (each only
    /// where <paramref name="agentOptions"/> leaves it unset).</summary>
    public AgentOptions Options(AgentOptions? agentOptions = null) => Host.Options(agentOptions) with
    {
        Audio = agentOptions?.Audio ?? (() => Audio.CreateSink("effects")),
        SpeechAudio = agentOptions?.SpeechAudio ?? (() => Audio.CreateSink("speech")),
        Speech = agentOptions?.Speech ?? Speech,
    };

    /// <summary>Loads a character from bytes (ACS 2.x or 1.5) and presents it.</summary>
    public CharacterAgent Load(ReadOnlySpan<byte> bytes, string sourceName, AgentOptions? agentOptions = null, PresentationBudget? budget = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return Add(Agent.Load(bytes, sourceName, Options(agentOptions)), budget);
    }
    /// <summary>Reads a stream (a browser file or an HTTP response of the application) and loads the character.</summary>
    public async Task<CharacterAgent> LoadAsync(Stream stream, string sourceName, AgentOptions? agentOptions = null, PresentationBudget? budget = null,
        long maxBytes = 64L * 1024 * 1024, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ObjectDisposedException.ThrowIf(disposed, this);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920]; int read;
        while ((read = await stream.ReadAsync(chunk, cancellation)) > 0)
        {
            if (buffer.Length + read > maxBytes) throw new InvalidDataException($"{sourceName} is larger than {maxBytes / (1024 * 1024)} MiB.");
            buffer.Write(chunk, 0, read);
        }
        ObjectDisposedException.ThrowIf(disposed, this);
        return Load(buffer.GetBuffer().AsSpan(0, (int)buffer.Length), sourceName, agentOptions, budget);
    }
    /// <summary>Presents an existing agent (adding it to the host).</summary>
    public CharacterAgent Add(CharacterAgent agent, PresentationBudget? budget = null)
    {
        ArgumentNullException.ThrowIfNull(agent);
        ObjectDisposedException.ThrowIf(disposed, this);
        if (views.Any(v => ReferenceEquals(v.Agent, agent))) throw new InvalidOperationException($"{agent} is already presented.");
        if (!Host.Agents.Contains(agent)) Host.Add(agent);
        views.Add(new AgentView(agent, budget ?? options.Presentation ?? BlazorAgentHostOptions.DefaultPresentation));
        stage?.Refresh();
        return agent;
    }
    public AgentView? ViewOf(CharacterAgent agent) => views.FirstOrDefault(v => ReferenceEquals(v.Agent, agent));
    /// <summary>The agent whose visible pixel is at the stage point, topmost first, or null.</summary>
    public CharacterAgent? AgentAt(double x, double y)
    {
        for (int i = views.Count - 1; i >= 0; i--) if (views[i].HitTest(x, y)) return views[i].Agent;
        return null;
    }
    /// <summary>Removes the agent's view and unloads it (its requests end with reason Disposed; speech and sounds stop).</summary>
    public bool Unload(CharacterAgent agent)
    {
        var view = ViewOf(agent);
        if (view != null) { views.Remove(view); view.Detach(Bridge); view.Dispose(); stage?.Refresh(); }
        BrowserSpeech?.Stop(agent.Id);
        return Host.Unload(agent) || view != null;
    }

    /// <summary>Advances the host once, starts or stops browser speech for the tick's events, presents every view and raises
    /// <see cref="Ticked"/>. Called once per animation frame; with a manual clock call it after advancing the clock.</summary>
    public IReadOnlyList<AgentEvent> Tick()
    {
        if (disposed) return [];
        long t0 = Stopwatch.GetTimestamp();
        var events = Host.Advance();
        long t1 = Stopwatch.GetTimestamp();
        if (events.Count > 0) BrowserSpeech?.Process(events);
        Present();
        long t2 = Stopwatch.GetTimestamp();
        int slot = (int)(ticks++ % Window);
        advanceMs[slot] = Ms(t0, t1); presentMs[slot] = Ms(t1, t2);
        Ticked?.Invoke(this, events);
        tickMs[slot] = Ms(t0, Stopwatch.GetTimestamp());
        return events;
    }
    static double Ms(long a, long b) => (b - a) * 1000.0 / Stopwatch.Frequency;
    /// <summary>Presents every view without advancing (after the stage rendered new canvases).</summary>
    public void Present()
    {
        if (disposed) return;
        bool rerender = false;
        double w = stage?.Width ?? 0, h = stage?.Height ?? 0;
        foreach (var view in views) rerender |= view.Present(Bridge, w, h);
        if (rerender) stage?.Refresh();
    }
    internal void Attach(AgentStage component)
    {
        if (stage != null && !ReferenceEquals(stage, component)) throw new InvalidOperationException("The host is already presented by another AgentStage.");
        stage = component;
    }
    internal void Detach(AgentStage component)
    {
        if (!ReferenceEquals(stage, component)) return;
        stage = null;
        foreach (var view in views) view.Detach(Bridge);
    }

    public BlazorTickStatistics Statistics
    {
        get
        {
            int n = (int)Math.Min(ticks, Window);
            static double Q(double[] values, int count, double q) { if (count == 0) return 0; var s = values.Take(count).Order().ToArray(); return Math.Round(s[Math.Min(count - 1, (int)(q * count))], 3); }
            return new(ticks, n, Q(advanceMs, n, 0.5), Q(presentMs, n, 0.5), Q(presentMs, n, 0.95), n == 0 ? 0 : Math.Round(presentMs.Take(n).Max(), 3), Q(tickMs, n, 0.95),
                views.Sum(v => v.Statistics.Draws));
        }
    }

    void OnVoicesChanged(object? sender, EventArgs e)
    {
        // Agents chose their voice from the list they saw; assigning the provider again makes them choose from the new list.
        foreach (var agent in Host.Agents) if (ReferenceEquals(agent.SpeechProvider, sender)) agent.SpeechProvider = (ISpeechProvider)sender!;
    }
    void Report(string status) { audioStatus.Add(status); if (audioStatus.Count > 50) audioStatus.RemoveAt(0); }

    /// <summary>Stops the frame loop, unloads every agent (speech and sounds stop), closes audio and releases the canvases; disposes the
    /// bridge when the host owns it.</summary>
    public async ValueTask DisposeAsync()
    {
        if (disposed) return;
        DisposeCore();
        if (ownsBridge) await Bridge.DisposeAsync();
    }
    public void Dispose()
    {
        if (disposed) return;
        DisposeCore();
        if (ownsBridge) Bridge.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }
    void DisposeCore()
    {
        disposed = true;
        if (started && FrameClock != null) try { Bridge.StopAnimationFrames(); } catch (Exception ex) when (ex is not OutOfMemoryException) { }
        if (BrowserSpeech != null) { BrowserSpeech.VoicesChanged -= OnVoicesChanged; }
        foreach (var view in views) { view.Detach(Bridge); view.Dispose(); }
        views.Clear();
        Host.Dispose();
        if (ownsSpeech) BrowserSpeech?.Dispose(); else BrowserSpeech?.StopAll();
        Audio.Dispose();
        stage?.Refresh();
    }
}
