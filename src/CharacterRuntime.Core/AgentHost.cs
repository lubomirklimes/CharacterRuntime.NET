using CharacterRuntime.Acs;

namespace CharacterRuntime.Core;

/// <summary>
/// Several independent agents on one clock, advanced in a fixed order (conformance/specifications/Runtime.md §17). Each agent keeps its own
/// identity, queue, scheduler, random stream, idle, speech, audio, balloon and resources; the host only shares time and the update order,
/// which makes cross-agent <see cref="CharacterAgent.Wait"/> deterministic. Thread-safe.
/// </summary>
public sealed class AgentHost : IDisposable, IAsyncDisposable
{
    readonly object gate = new();
    readonly List<CharacterAgent> agents = [];
    bool disposed;

    public AgentHost(IAgentClock? clock = null) => Clock = clock ?? new SystemClock();
    public IAgentClock Clock { get; }
    public IReadOnlyList<CharacterAgent> Agents { get { lock (gate) return agents.ToArray(); } }
    /// <summary>Options for agents of this host: the host's clock (other settings as given).</summary>
    public AgentOptions Options(AgentOptions? options = null) => (options ?? new()) with { Clock = Clock };

    public async Task<CharacterAgent> LoadAsync(string path, AgentOptions? options = null, CancellationToken cancellation = default)
        => Add(await Agent.LoadAsync(path, Options(options), cancellation).ConfigureAwait(false));
    public CharacterAgent Load(ReadOnlySpan<byte> bytes, string sourceName, AgentOptions? options = null) => Add(Agent.Load(bytes, sourceName, Options(options)));
    public CharacterAgent Create(ICharacterSource source, AgentOptions? options = null) => Add(Agent.Create(source, Options(options)));

    /// <summary>Adds an agent created on this host's clock (advanced after the agents added before it).</summary>
    public CharacterAgent Add(CharacterAgent agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        if (!ReferenceEquals(agent.Clock, Clock)) throw new ArgumentException("The agent uses another clock; create it with AgentHost.Options.", nameof(agent));
        lock (gate) { ObjectDisposedException.ThrowIf(disposed, this); if (!agents.Contains(agent)) agents.Add(agent); }
        return agent;
    }
    /// <summary>Removes and disposes one agent (its requests are cancelled; requests of other agents that wait for them then continue).</summary>
    public bool Unload(CharacterAgent agent)
    {
        bool removed; lock (gate) removed = agents.Remove(agent);
        if (removed) agent.Dispose();
        return removed;
    }
    /// <summary>Advances every agent to the clock's current time, in the order they were added, and returns all their events.</summary>
    public IReadOnlyList<AgentEvent> Advance() => Advance(Clock.NowMs);
    public IReadOnlyList<AgentEvent> Advance(double now)
    {
        CharacterAgent[] list; lock (gate) { if (disposed) return []; list = agents.ToArray(); }
        var all = new List<AgentEvent>();
        foreach (var agent in list) all.AddRange(agent.Advance(now));
        return all;
    }
    /// <summary>The earliest <see cref="CharacterAgent.NextDueTime"/> of this host's agents, or null when none has scheduled work (extension
    /// R2, Runtime.md §4.7). A host that sleeps until this time (or until a call or an asynchronous completion) misses no work.</summary>
    public double? NextDueTime()
    {
        CharacterAgent[] list; lock (gate) { if (disposed) return null; list = agents.ToArray(); }
        double? due = null;
        foreach (var agent in list) if (agent.NextDueTime() is double t && (due == null || t < due)) due = t;
        return due;
    }
    /// <summary>Advances a manual clock in steps until <paramref name="done"/> holds or <paramref name="maxMs"/> passed (deterministic hosts).</summary>
    public void RunUntil(Func<bool> done, double stepMs = 10, double maxMs = 600_000)
    {
        if (Clock is not ManualClock manual) throw new InvalidOperationException("RunUntil needs a ManualClock.");
        double end = manual.NowMs + maxMs;
        Advance();
        while (!done() && manual.NowMs < end) { manual.Advance(stepMs); Advance(); }
    }
    public void Dispose()
    {
        CharacterAgent[] list; lock (gate) { if (disposed) return; disposed = true; list = agents.ToArray(); agents.Clear(); }
        foreach (var agent in list) agent.Dispose();
    }
    public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
}

/// <summary>Presents a <see cref="CharacterAgent"/>'s <see cref="CharacterAgent.CurrentFrame"/> through a bounded
/// <see cref="FramePresenter{TFrame}"/> over the agent's resources (the platform supplies the RGBA → <typeparamref name="TFrame"/>
/// conversion). Frames are composed on demand and the following frames prefetched, exactly like <see cref="Agent{TFrame}"/>.</summary>
public sealed class AgentPresenter<TFrame> : IDisposable where TFrame : class
{
    public AgentPresenter(CharacterAgent agent, Func<RgbaBitmap, TFrame> present, PresentationBudget? budget = null)
    {
        Agent = agent ?? throw new ArgumentNullException(nameof(agent));
        Frames = new FramePresenter<TFrame>(agent.Resources, present, budget);
    }
    public CharacterAgent Agent { get; }
    public FramePresenter<TFrame> Frames { get; }
    /// <summary>The last presentation problem (null when the last frame was presented).</summary>
    public string? Problem { get; private set; }
    /// <summary>The frame to show now, or null (hidden, blank, nothing played yet, or a frame that cannot be composed).</summary>
    public TFrame? Present() => Present(Agent.CurrentFrame);
    public TFrame? Present(AgentFrame frame)
    {
        if (!frame.HasImage) { Problem = null; return null; }
        try
        {
            var result = frame.Mouth is MouthShape shape ? Frames.Mouth(frame.Animation, frame.Frame, shape) : Frames.Frame(frame.Animation, frame.Frame);
            Frames.Prefetch(frame.Animation, frame.Frame + 1);
            Problem = null; return result;
        }
        catch (Exception ex) when (ex is AcsFormatException or ArgumentException or InvalidOperationException or NotSupportedException)
        { Problem = ex.Message; return null; }
    }
    public void Dispose() => Frames.Dispose();
}
