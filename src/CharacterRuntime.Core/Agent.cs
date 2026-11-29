using CharacterRuntime.Acs;

namespace CharacterRuntime.Core;

/// <summary>
/// A host-neutral running character: one <see cref="AnimationScheduler"/> over a <see cref="ICharacterSource"/>, frames presented on demand
/// through a <see cref="FramePresenter{TFrame}"/> (over the bounded <see cref="CharacterResources"/>), sound effects through
/// <see cref="AgentAudio"/>, and the mapping from scheduler frame events to the frame to present. It has no clock, thread or UI of its
/// own: the host passes monotonic milliseconds, pumps <see cref="Advance"/> and presents frames. <typeparamref name="TFrame"/> is the
/// host's presentable frame (for example a frozen WPF bitmap, or <see cref="RgbaBitmap"/> headless).
/// </summary>
/// <remarks>
/// <para>Preparation: a request is accepted after its animations were checked exactly like a whole-animation decode (same refusals and
/// messages; no composition) and the target's first drawn frame is presented. Nothing else is composed up front, so neither the
/// animation length nor the number of animations in a session is limited; memory is bounded by the resource and presentation budgets.</para>
/// <para>Presentation: <see cref="TryPresent"/> composes a missing frame synchronously (bounded: one frame), then asks the presenter to
/// prepare the following frames in the background. Scheduler events, their timing and the image-less-frame rule do not depend on it.</para>
/// <para>The scheduler belongs to a <see cref="CharacterAgent"/> (<see cref="Runtime"/>, created with it), so the runtime services
/// (Show/Hide, Speak/Think, idle, movement) of the same agent are available through <see cref="Runtime"/>. The runtime starts visible with idle scheduling off, and this host processes its sound effects.</para>
/// </remarks>
public sealed class Agent<TFrame> : IDisposable where TFrame : class
{
    readonly HashSet<int> accepted = new();
    readonly bool ownsPresenter;
    CharacterContent? acceptedContent;

    /// <summary>An agent with its own resources and presenter (released by <see cref="Dispose"/>).</summary>
    public Agent(ICharacterSource source, Func<RgbaBitmap, TFrame> present, AgentAudio audio, AgentLimits? limits = null,
        ResourceBudget? resources = null, PresentationBudget? presentation = null)
        : this(new FramePresenter<TFrame>(new CharacterResources(source ?? throw new ArgumentNullException(nameof(source)), resources), present, presentation), audio, limits, owns: true) { }
    /// <summary>An agent presenting through a host-owned presenter (shared with the host's other previews of the same character; the
    /// host releases it).</summary>
    public Agent(FramePresenter<TFrame> presenter, AgentAudio audio, AgentLimits? limits = null) : this(presenter, audio, limits, owns: false) { }
    Agent(FramePresenter<TFrame> presenter, AgentAudio audio, AgentLimits? limits, bool owns)
    {
        Presenter = presenter ?? throw new ArgumentNullException(nameof(presenter));
        Audio = audio ?? throw new ArgumentNullException(nameof(audio));
        Limits = limits ?? new(); ownsPresenter = owns;
    }
    public FramePresenter<TFrame> Presenter { get; }
    public CharacterResources Resources => Presenter.Resources;
    public ICharacterSource Source => Presenter.Resources.Source;
    public AgentAudio Audio { get; }
    public AgentLimits Limits { get; }
    /// <summary>The request scheduler, created by <see cref="EnsureScheduler"/>; null before the first request.</summary>
    public AnimationScheduler? Scheduler => Runtime?.Scheduler;
    /// <summary>The runtime agent that owns the scheduler (created by <see cref="EnsureScheduler"/>).</summary>
    public CharacterAgent? Runtime { get; private set; }
    /// <summary>The clock of the runtime's own submissions (Show, Speak, …). Set before the first request; default: a new <see cref="SystemClock"/>.</summary>
    public IAgentClock Clock { get; set; } = new SystemClock();
    /// <summary>The scheduler's random source, created with the scheduler. Default: <c>new AgentRandom(0)</c>.</summary>
    public Func<IRandomSource>? RandomSource { get; set; }
    /// <summary>Creates the speech audio output of the runtime (a voice of its own, separate from the effect voice of <see cref="Audio"/>).
    /// Set before the first request. Null: speech is presented without audio and every speech reports that (RuntimeErrorEvent).</summary>
    public Func<IAudioSink>? SpeechAudio { get; set; }
    /// <summary>Animations accepted for playback in this session (checked, first frame presented).</summary>
    public int PreparedAnimations { get { lock (accepted) return accepted.Count; } }

    /// <summary>Creates the scheduler on first use (seed 0) and connects effect durations to <see cref="Audio"/>.
    /// Throws <see cref="NotSupportedException"/> for characters request playback refuses.</summary>
    public AnimationScheduler EnsureScheduler()
    {
        Runtime ??= CharacterAgent.ForHost(Source, Resources, Audio, Clock, RandomSource?.Invoke() ?? new AgentRandom(0), SpeechAudio);
        var scheduler = Runtime.Scheduler;
        scheduler.EffectDurationMs = Audio.EffectDuration;
        return scheduler;
    }

    /// <summary>The animation a request plays and, for a named return (return type 0), the animation it returns to.</summary>
    public IReadOnlyList<int> RequiredAnimations(int target)
    {
        var required = new List<int> { target };
        var animation = Source.Character.Animations[target];
        if (animation.ReturnType == 0)
        {
            int ret = Array.FindIndex(Source.Character.Animations, a => a.Name.Equals(animation.ReturnName, StringComparison.OrdinalIgnoreCase));
            if (ret >= 0 && ret != target) required.Add(ret);
        }
        return required;
    }

    /// <summary>Accepts the animations that are not accepted yet, one at a time on the thread pool: each is checked like a
    /// whole-animation decode (its refusals propagate unchanged, for example <see cref="AcsFormatException"/>) and its first drawn frame is
    /// presented. Returns false when cancelled or when <paramref name="stillCurrent"/> reports that the host moved on; continuations
    /// resume on the caller's synchronization context.</summary>
    public async Task<bool> PrepareFramesAsync(IEnumerable<int> animations, Func<bool> stillCurrent, CancellationToken token)
    {
        int? first = null;
        foreach (int index in animations.ToArray())
        {
            first ??= index;
            SyncGeneration();
            lock (accepted) if (accepted.Contains(index)) continue;
            await Task.Run(() =>
            {
                Resources.CheckAnimation(index, token);
                int drawn = Array.FindIndex(Source.Character.Animations[index].Frames, f => f.Layers.Length > 0);
                if (drawn >= 0) Presenter.Frame(index, drawn, token);
            }, token);
            if (token.IsCancellationRequested || !stillCurrent()) return false;
            lock (accepted) accepted.Add(index);
        }
        if (first is int target) Presenter.Prefetch(target, 0);
        return true;
    }
    /// <summary>Accepted animations belong to one content revision (their checks were made against its metadata).</summary>
    void SyncGeneration()
    {
        var content = Resources.Current().Content;
        lock (accepted) if (!ReferenceEquals(content, acceptedContent)) { accepted.Clear(); acceptedContent = content; }
    }

    /// <summary>Plays an animation by name: queued after current requests, or interrupting them (through the current frame's exit path).</summary>
    public long Request(string animation, double now, bool interrupt = false) => EnsureScheduler().Request(animation, now, interrupt);
    /// <summary>Plays the animation a state selection resolved to, as an interrupting state request.</summary>
    public long Dispatch(StateSelection selection, double now) => StateCatalog.Dispatch(EnsureScheduler(), selection, now);

    /// <summary>Advances the scheduler to <paramref name="now"/> and returns the events since the previous call (empty before the first request).</summary>
    public IReadOnlyList<AnimationEvent> Advance(double now)
    {
        if (Runtime == null) return [];
        LastEvents = Runtime.Advance(now); return Runtime.LastTrace;
    }
    /// <summary>The typed events of the latest <see cref="Advance"/> (scheduler records and runtime services).</summary>
    public IReadOnlyList<AgentEvent> LastEvents { get; private set; } = [];

    /// <summary>Plays the sound cue of these events, if any (see <see cref="AgentAudio.Process"/>).</summary>
    public void ProcessAudio(IReadOnlyList<AnimationEvent> events, double now) => Audio.Process(events, now);

    /// <summary>True for a <c>frame</c> event of an accepted animation (an event <see cref="TryPresent"/> presents). Lets a host present
    /// only the last such event of a batch.</summary>
    public bool Presents(AnimationEvent e)
    {
        if (e.Kind == "clear") return true;
        if (e.Kind is not ("frame" or "rest")) return false;
        lock (accepted) return accepted.Contains(e.AnimationIndex);
    }
    /// <summary>The frame to present for a <c>frame</c> event whose animation is accepted. Request playback shows nothing (null) for a
    /// positive-duration frame without image layers (the native blank-sample rule).
    /// A frame that is not prepared yet is composed now (one frame); the next frames are then prepared in the background.</summary>
    public bool TryPresent(AnimationEvent e, out TFrame? frame)
    {
        frame = null;
        if (!Presents(e)) return false;
        if (e.Kind == "clear") return true; // Show without a Showing animation: nothing is presented (Runtime.md §7)
        var animation = Source.Character.Animations[e.AnimationIndex];
        if ((uint)e.FrameIndex >= (uint)animation.Frames.Length) return false;
        if (animation.Frames[e.FrameIndex].Layers.Length == 0) return true;
        frame = Presenter.Frame(e.AnimationIndex, e.FrameIndex);
        Presenter.Prefetch(e.AnimationIndex, e.FrameIndex + 1);
        return true;
    }

    /// <summary>The frame the runtime services override, when they do: nothing while the runtime is hidden, the mouth frame while it
    /// speaks on a frame with that overlay. False when the frame of the scheduler events (<see cref="TryPresent"/>) stands.</summary>
    public bool TryPresentRuntime(out TFrame? frame)
    {
        frame = null;
        if (Runtime is not { } runtime) return false;
        var current = runtime.CurrentFrame;
        if (!current.Visible) return true;
        if (current.Mouth is not MouthShape shape || !current.HasImage) return false;
        lock (accepted) if (!accepted.Contains(current.Animation)) return false;
        frame = Presenter.Mouth(current.Animation, current.Frame, shape);
        return true;
    }

    /// <summary>Cancels every request and background preparation and forgets the accepted animations. An agent that owns its presenter
    /// also releases its presented and cached frames; a shared presenter keeps them for the host. Sounds: <see cref="AgentAudio.Reset"/>.</summary>
    public void Reset(double now)
    {
        Runtime?.Reset(now);
        lock (accepted) accepted.Clear();
        if (ownsPresenter) { Presenter.Clear(); Resources.Invalidate(); } else Presenter.CancelPrefetch();
    }
    /// <summary>Releases what the agent owns (its presenter and resources, when it created them). The audio session is the host's.</summary>
    public void Dispose()
    {
        Runtime?.Dispose();
        lock (accepted) accepted.Clear();
        if (ownsPresenter) { Presenter.Dispose(); Resources.Dispose(); } else Presenter.CancelPrefetch();
    }
}

/// <summary>Factories: <see cref="CharacterAgent"/> from a file, bytes, a stream or a character source, and the headless
/// <see cref="Agent{TFrame}"/> over RGBA frames.</summary>
public static class Agent
{
    /// <summary>Opens an ACS 2.x or ACS 1.5 file on the thread pool and creates an agent that owns it.</summary>
    /// <exception cref="AcsFormatException">The file is not a readable character.</exception>
    /// <exception cref="NotSupportedException">Request playback refuses the character (uninterpreted animation tails).</exception>
    public static async Task<CharacterAgent> LoadAsync(string path, AgentOptions? options = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        var source = await Task.Run(() => CharacterFile.Open(path), cancellation).ConfigureAwait(false);
        return CharacterAgent.Create(source, options, null);
    }
    /// <summary>Creates an agent from the bytes of an ACS 2.x or ACS 1.5 file (browser hosts load this way).</summary>
    public static CharacterAgent Load(ReadOnlySpan<byte> bytes, string sourceName, AgentOptions? options = null)
        => CharacterAgent.Create(CharacterFile.Open(bytes, sourceName), options, null);
    /// <summary>Creates an agent from a stream (read to its end, not closed).</summary>
    public static CharacterAgent Load(Stream stream, string sourceName, AgentOptions? options = null)
        => CharacterAgent.Create(CharacterFile.Open(stream, sourceName), options, null);
    /// <summary>Creates an agent over an existing source (owned by the caller, for example an editor's project). The agent
    /// creates its own bounded resources unless <paramref name="sharedResources"/> (of the same source) is given.</summary>
    public static CharacterAgent Create(ICharacterSource source, AgentOptions? options = null, CharacterResources? sharedResources = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (sharedResources != null && !ReferenceEquals(sharedResources.Source, source)) throw new ArgumentException("The resources belong to another source.", nameof(sharedResources));
        return CharacterAgent.Create(source, options, sharedResources);
    }

    public static Agent<RgbaBitmap> Rgba(ICharacterSource source, AgentAudio audio, AgentLimits? limits = null,
        ResourceBudget? resources = null, PresentationBudget? presentation = null) =>
        new(source, frame => frame, audio, limits, resources, presentation);
}
