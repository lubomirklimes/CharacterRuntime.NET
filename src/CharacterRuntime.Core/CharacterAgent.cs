using CharacterRuntime.Acs;

namespace CharacterRuntime.Core;

/// <summary>
/// One running character: the SDK object of CharacterRuntime. It owns the request scheduler
/// (<see cref="AnimationScheduler"/>, one FIFO queue for every request kind), the agent's random stream, visibility, position, scale,
/// idle scheduling, speech, lip-sync, the word balloon and typed events. It has no frame type and no thread: hosts call
/// <see cref="Advance()"/> from their render loop and present <see cref="CurrentFrame"/> (WPF: <c>CharacterRuntime.Wpf.AgentStage</c>;
/// headless: <see cref="ComposeFrame"/>).
/// </summary>
/// <remarks>Threading: every member is thread-safe (one lock); events are raised on the thread that calls <see cref="Advance()"/>; request
/// tasks complete asynchronously. Behavior rules: conformance/specifications/Runtime.md.</remarks>
public sealed class CharacterAgent : IDisposable, IAsyncDisposable
{
    static int nextId;
    readonly object gate = new();
    readonly AgentOptions options;
    readonly bool ownsResources, ownsAudio, processEffects;
    readonly List<(AgentEvent Event, int Position)> pending = [];
    readonly BalloonController balloon;
    readonly IdleBehavior idle;
    IAudioSink? speechSink;
    AgentVisibility visibility;
    AgentPoint position;
    double scale, now, pausedAt;
    bool disposed, paused;
    internal MoveActivity? Move;
    internal SpeakActivity? Speech;
    AgentFrame frame;
    IReadOnlyList<AnimationEvent> lastTrace = [];
    ISpeechProvider? provider;
    SpeechVoiceDecision? voiceDecision;
    string? voiceId;
    bool? speechEnabled;
    bool balloonEnabled;

    CharacterAgent(ICharacterSource source, AgentOptions options, CharacterResources? sharedResources, AgentAudio? hostAudio, IRandomSource? random)
    {
        Source = source ?? throw new ArgumentNullException(nameof(source));
        this.options = options;
        options.Idle.Validate();
        if (!double.IsFinite(options.Scale) || options.Scale <= 0) throw new ArgumentOutOfRangeException(nameof(options), "Scale must be positive.");
        Id = Interlocked.Increment(ref nextId);
        Clock = options.Clock ?? new SystemClock();
        Name = options.Name ?? source.Character.Names.FirstOrDefault()?.Name ?? Path.GetFileNameWithoutExtension(source.Source);
        ownsResources = sharedResources == null;
        Resources = sharedResources ?? new CharacterResources(source, options.Resources);
        processEffects = hostAudio == null; ownsAudio = hostAudio == null;
        Audio = hostAudio ?? new AgentAudio(options.Audio ?? (() => NullAudioSink.Instance), false, () => Source.Character, options.Limits) { Enabled = options.SoundEffects };
        Scheduler = AcsScheduler.Create(source.Character, random ?? options.Random ?? new AgentRandom(options.Seed), source.UnavailableAnimations);
        Scheduler.EffectDurationMs = Audio.EffectDuration;
        Scheduler.RequestChanged = OnRequestChanged;
        Scheduler.PrepareAnimation = PrepareForStart;
        balloon = new(Raise);
        idle = new(this, options.Idle);
        Scheduler.Idle = idle;
        visibility = options.InitialVisibility; position = options.InitialPosition; scale = options.Scale;
        provider = options.Speech; voiceId = options.SpeechOptions.VoiceId; speechEnabled = options.SpeechOptions.Enabled;
        Info = Describe(source.Character, out var ttsProblem, out var balloonProblem);
        balloonEnabled = Info.HasBalloon;
        Diagnostics = new(source switch { AcsCharacterSource => CharacterFormat.Acs2, Acs15CharacterSource => CharacterFormat.Acs15, _ => CharacterFormat.Unknown },
            $"{source.Character.Major}.{source.Character.Minor}", source.Character.Warnings, source.UnavailableAnimations, ttsProblem, balloonProblem);
        now = Clock.NowMs;
        Scheduler.StartIdleReference(now);   // idle counts from the agent's creation, not from time 0 (Runtime.md §12)
        UpdateFrame();
    }

    /// <summary>An agent for an existing source (caller-owned). It creates its own bounded resources unless <paramref name="sharedResources"/> is given.</summary>
    internal static CharacterAgent Create(ICharacterSource source, AgentOptions? options, CharacterResources? sharedResources)
        => new(source, options ?? new(), sharedResources, null, null);
    /// <summary>The runtime of a presentation host (<see cref="Agent{TFrame}"/>): shared resources, the host's effect audio (processed by
    /// the host), initially visible, idle off.</summary>
    internal static CharacterAgent ForHost(ICharacterSource source, CharacterResources resources, AgentAudio audio, IAgentClock clock, IRandomSource random,
        Func<IAudioSink>? speechAudio)
        => new(source, new AgentOptions { Clock = clock, InitialVisibility = AgentVisibility.Visible, Idle = new(Enabled: false), SpeechAudio = speechAudio }, resources, audio, random);

    public int Id { get; }
    public string Name { get; }
    /// <summary>Advanced: the character input this agent plays.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Advanced)]
    public ICharacterSource Source { get; }
    public Character Character => Source.Character;
    public AgentCharacterInfo Info { get; }
    public AgentLoadDiagnostics Diagnostics { get; }
    /// <summary>The names of the animations the character can play, in file order (one list for the agent's lifetime).</summary>
    public IReadOnlyList<string> Animations => animationNames ??= Array.AsReadOnly(Character.Animations.Select(a => a.Name).ToArray());
    IReadOnlyList<string>? animationNames;
    public IReadOnlyDictionary<string, string[]> States => Character.States;
    // The members below are the advanced/diagnostic surface: implementation objects that editors, players and diagnostics use.
    // They are not part of the portable runtime contract (conformance/specifications/Runtime.md §20).
    /// <summary>Advanced: the bounded image and frame caches of this agent.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Advanced)]
    public CharacterResources Resources { get; }
    /// <summary>Advanced: the request scheduler (diagnostic trace, queue inspection).</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Advanced)]
    public AnimationScheduler Scheduler { get; }
    /// <summary>Advanced: the sound-effect clips and voice (the session switch is <see cref="SoundEffects"/>).</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Advanced)]
    public AgentAudio Audio { get; }
    public IAgentClock Clock { get; }
    /// <summary>Raised for every event, in time order, on the thread that calls <see cref="Advance()"/>.</summary>
    public event EventHandler<AgentEvent>? EventRaised;

    // ---- state ----
    public AgentVisibility Visibility { get { lock (gate) return visibility; } }
    public AgentPoint Position { get { lock (gate) return Move?.PositionAt(Shown) ?? position; } }
    /// <summary>The time presentation is evaluated at: the pause time while paused, otherwise the current time (a paused
    /// agent's position is frozen and its mouth is the frame's own, Runtime.md §15.3).</summary>
    double Shown => paused ? pausedAt : now;
    /// <summary>The time an activity that ends now is evaluated at (the pause time while paused).</summary>
    internal double Frozen(double time) => paused ? Math.Min(time, pausedAt) : time;
    public double Scale
    {
        get { lock (gate) return scale; }
        set
        {
            if (!double.IsFinite(value) || value <= 0) throw new ArgumentOutOfRangeException(nameof(value));
            lock (gate) { if (scale == value) return; scale = value; Raise(new ScaleChangedEvent(now, value)); UpdateFrame(); }
        }
    }
    public bool IsPaused { get { lock (gate) return paused; } }
    public BalloonState Balloon { get { lock (gate) return balloon.State; } }
    public AgentFrame CurrentFrame { get { lock (gate) return frame; } }
    /// <summary>The idle level the next idle animation uses (1–3), or 0 when the character has no idle states.</summary>
    public int IdleLevel { get { lock (gate) return idle.Level; } }
    public AgentRequest? ActiveRequest { get { lock (gate) return Scheduler.PlanOf(Scheduler.ActiveRequestId)?.Tag as AgentRequest; } }
    public IReadOnlyList<AgentRequest> QueuedRequests
    { get { lock (gate) return Scheduler.QueuedIds.Select(id => Scheduler.PlanOf(id)?.Tag as AgentRequest).OfType<AgentRequest>().ToArray(); } }
    /// <summary>The scheduler records of the latest <see cref="Advance()"/> (the diagnostic trace format).</summary>
    public IReadOnlyList<AnimationEvent> LastTrace { get { lock (gate) return lastTrace; } }
    /// <summary>The speech currently presented (null when not speaking).</summary>
    public SpeechState? SpeechState { get { lock (gate) return Speech?.State(Shown) is { } state ? paused ? state with { Mouth = null } : state : null; } }

    // ---- session settings ----
    public bool IdleEnabled
    {
        get { lock (gate) return idle.Enabled; }
        set { lock (gate) idle.SetEnabled(value, now); }
    }
    public IdleOptions IdleOptions { get { lock (gate) return idle.Options; } set { ArgumentNullException.ThrowIfNull(value); value.Validate(); lock (gate) idle.Options = value; } }
    /// <summary>Frame sound effects play (session setting, default <see cref="AgentOptions.SoundEffects"/>). The same switch as
    /// <c>Audio.Enabled</c>, beside the other session settings; like <c>Audio.Enabled</c>, effect durations count only while it is on.</summary>
    public bool SoundEffects { get => Audio.Enabled; set => Audio.Enabled = value; }
    /// <summary>Word balloons for Speak/Think (default: the character's Style <see cref="CharacterStyle.BalloonOn"/>). Session-only.</summary>
    public bool BalloonEnabled { get { lock (gate) return balloonEnabled; } set { lock (gate) balloonEnabled = value; } }
    public ISpeechProvider? SpeechProvider { get { lock (gate) return provider; } set { lock (gate) { provider = value; voiceDecision = null; } } }
    /// <summary>Explicit modern voice for this session (null = choose by the character's legacy language and gender). Never stored in the ACS.</summary>
    public string? VoiceId { get { lock (gate) return voiceId; } set { lock (gate) { voiceId = value; voiceDecision = null; } } }
    /// <summary>Speak synthesizes audio (null = follow the character's Style <see cref="CharacterStyle.VoiceTts"/>).</summary>
    public bool? SpeechEnabled { get { lock (gate) return speechEnabled; } set { lock (gate) speechEnabled = value; } }
    /// <summary>The voice Speak uses now, and why (reports the legacy TTS fallback decision).</summary>
    public SpeechVoiceDecision VoiceDecision { get { lock (gate) return Decide(); } }

    SpeechVoiceDecision Decide()
    {
        if (voiceDecision != null) return voiceDecision;
        if (provider == null) return voiceDecision = new(null, "No speech provider is configured; Speak shows the balloon and approximate mouth movement without audio.");
        IReadOnlyList<SpeechVoice> voices;
        try { voices = provider.GetVoices(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return voiceDecision = new(null, $"Speech provider {provider.Name} failed to list voices: {ex.Message}"); }
        return voiceDecision = SpeechVoiceSelector.Select(voices, Info.Tts, voiceId);
    }

    // ---- requests ----
    public AgentRequest Play(string animation, bool interrupt = false)
    {
        ArgumentNullException.ThrowIfNull(animation);
        return Submit(RequestKind.Play, animation, h => new RequestPlan { Kind = RequestKind.Play, Name = animation, Animation = animation, Tag = h, Refusal = Check(animation), RefusalCode = RequestFailureCodes.Resource }, interrupt);
    }
    /// <summary>Plays one animation of a state, chosen when the request starts (one random draw when the state lists several usable
    /// animations). State requests are interruptible: a later request preempts them.</summary>
    public AgentRequest PlayState(string state, bool interrupt = false)
    {
        ArgumentNullException.ThrowIfNull(state);
        string? key = StateKey(state);
        return Submit(RequestKind.State, state, h => new RequestPlan
        {
            Kind = RequestKind.State, Name = state, StateName = key ?? state, Tag = h, Interruptible = true,
            Refusal = key == null ? "Unknown state: " + state : UsableAnimations(key).Count == 0 ? $"State {key} has no usable animation." : null,
            RefusalCode = key == null ? RequestFailureCodes.UnknownState : RequestFailureCodes.StateUnusable,
            ChooseAnimation = _ => ChooseState(key!),
        }, interrupt);
    }
    /// <summary>Shows the character: the Showing state animation (unless <paramref name="fast"/> or missing), then visible. A visible
    /// character completes at once.</summary>
    public AgentRequest Show(bool fast = false) => SubmitVisibility(true, fast);
    /// <summary>Hides the character: the Hiding state animation (unless <paramref name="fast"/> or missing), then hidden.</summary>
    public AgentRequest Hide(bool fast = false) => SubmitVisibility(false, fast);
    AgentRequest SubmitVisibility(bool show, bool fast)
    {
        var activity = new VisibilityActivity(this, show);
        return Submit(show ? RequestKind.Show : RequestKind.Hide, show ? "Show" : "Hide", h => new RequestPlan
        {
            Kind = show ? RequestKind.Show : RequestKind.Hide, Name = show ? "Show" : "Hide", Tag = h, Activity = activity,
            ChooseAnimation = _ => activity.Choose(fast),
        }, false);
    }
    /// <summary>Moves the top-left corner to (<paramref name="x"/>, <paramref name="y"/>) in logical units at <paramref name="speed"/>
    /// units per second (null = <see cref="MovementOptions.Speed"/>; ≤ 0 = instantly), playing the directional Moving state.</summary>
    public AgentRequest MoveTo(double x, double y, double? speed = null)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y)) throw new ArgumentOutOfRangeException(nameof(x));
        double v = speed ?? options.Movement.Speed;
        if (double.IsNaN(v)) throw new ArgumentOutOfRangeException(nameof(speed));
        var activity = new MoveActivity(this, new(x, y), v, options.Movement.MaxDurationMs);
        string name = FormattableString.Invariant($"MoveTo {x:0.##},{y:0.##}"); // display name: invariant culture
        return Submit(RequestKind.Move, name, h => new RequestPlan
        {
            Kind = RequestKind.Move, Name = name, Tag = h, Activity = activity, HoldUntilActivityDone = true,
            ChooseAnimation = ctx => activity.Choose(ctx.TimeMs),
        }, false);
    }
    /// <summary>Gestures toward (<paramref name="x"/>, <paramref name="y"/>) in logical units, measured from the character's centre, with
    /// the character-relative Gesturing state (a point on the screen's left is the character's right).</summary>
    public AgentRequest GestureAt(double x, double y)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y)) throw new ArgumentOutOfRangeException(nameof(x));
        string name = FormattableString.Invariant($"GestureAt {x:0.##},{y:0.##}");
        return Submit(RequestKind.Gesture, name, h => new RequestPlan
        {
            Kind = RequestKind.Gesture, Name = name, Tag = h,
            ChooseAnimation = ctx => { var state = GestureState(new(x, y), ctx.TimeMs); return state == null || visibility == AgentVisibility.Hidden ? null : ChooseState(state); },
        }, false);
    }
    /// <summary>Speaks <paramref name="text"/>: synthesized audio when speech is enabled and a provider is configured, lip-sync, the
    /// speech balloon, and the Speaking state when the shown frame has no mouth overlays.</summary>
    public AgentRequest Speak(string text, SpeakOptions? speak = null)
    {
        ArgumentNullException.ThrowIfNull(text); CheckText(text);
        return SpeakCore(text, null, speak ?? new(), BalloonKind.Speech);
    }
    /// <summary>Speaks pre-recorded audio with optional cues.</summary>
    public AgentRequest Speak(SpeechContent content, SpeakOptions? speak = null)
    {
        ArgumentNullException.ThrowIfNull(content); CheckText(content.Text);
        return SpeakCore(content.Text, content, speak ?? new(), BalloonKind.Speech);
    }
    /// <summary>Speaks recorded speech from encoded audio with a declared duration (extension R3, Runtime.md §16.5): the speech is timed by
    /// <see cref="EncodedAudio.DurationMs"/> only (balloon, completion, the held Speaking animation, idle), the mouth follows the spelling
    /// approximation, and the encoded audio goes to the speech output (<see cref="IEncodedAudioSink"/>). A platform that cannot decode or play
    /// it changes nothing logical: the speech is silent and one <c>speech-audio</c> runtime error is raised.</summary>
    public AgentRequest Speak(string text, EncodedAudio audio, SpeakOptions? speak = null)
    {
        ArgumentNullException.ThrowIfNull(text); ArgumentNullException.ThrowIfNull(audio); CheckText(text);
        return SpeakCore(text, null, speak ?? new(), BalloonKind.Speech, audio);
    }
    /// <summary>Shows <paramref name="text"/> in a thought balloon (no audio, no lip-sync), paced by reading time.</summary>
    public AgentRequest Think(string text, bool interrupt = false)
    {
        ArgumentNullException.ThrowIfNull(text); CheckText(text);
        return SpeakCore(text, null, new(Interrupt: interrupt), BalloonKind.Thought);
    }
    AgentRequest SpeakCore(string text, SpeechContent? content, SpeakOptions speak, BalloonKind kind, EncodedAudio? encoded = null)
    {
        RequestKind requestKind = kind == BalloonKind.Thought ? RequestKind.Think : RequestKind.Speak;
        string name = (kind == BalloonKind.Thought ? "Think: " : "Speak: ") + (text.Length > 40 ? text[..40] + "…" : text);
        return Submit(requestKind, name, h =>
        {
            var activity = new SpeakActivity(this, h, text, kind, content, speak.Balloon ?? balloonEnabled, options.Balloon, encoded);
            if (kind == BalloonKind.Speech && content == null && encoded == null) activity.StartSynthesis(UsesSpeech() ? provider : null, Decide().Voice, options.SpeechOptions.RatePercent);
            return new RequestPlan
            {
                Kind = requestKind, Name = name, Tag = h, Activity = activity, HoldUntilActivityDone = true,
                ChooseAnimation = ctx => kind == BalloonKind.Thought || visibility == AgentVisibility.Hidden || CanSpeakOn(ctx.ShownAnimation, ctx.ShownFrame) ? null
                    : StateKey("Speaking") is { } s ? ChooseState(s) : null,
            };
        }, speak.Interrupt);
    }
    bool UsesSpeech() => provider != null && (speechEnabled ?? Info.HasTts);
    /// <summary>Why Speak would present speech without audio now (null when it synthesizes audio and has a speech output). The setting
    /// <see cref="SpeechEnabled"/> = null follows the character's Style TTS flag: a character without it (for example one with no TTS
    /// block) speaks without audio unless the host enables speech.</summary>
    public string? SpeechAudioProblem { get { lock (gate) return SpeechAudioProblemCore(); } }
    string? SpeechAudioProblemCore()
        => provider == null ? "No speech provider is configured (speech audio off); paced without audio."
         : speechEnabled == false ? "Speech audio off for this session (SpeechEnabled = false); paced without audio."
         : speechEnabled == null && !Info.HasTts ? "Speech audio off: the character's Style has TTS off and SpeechEnabled is not set; paced without audio."
         : !HasSpeechOutput ? "Speech audio off: no speech audio output is configured (AgentOptions.SpeechAudio/Audio)."
         : null;
    /// <summary>A Speak started without audio: the status says so, and causes the host did not choose (no provider, the Style default, no
    /// output) are runtime errors, so silence is never reported as successful playback.</summary>
    internal void ReportNoSpeechAudio(double time, long requestId, string note)
    {
        speechAudioStatus = $"No speech audio for #{requestId}: {note}";
        if (speechEnabled != false && (provider == null || speechEnabled == null && !Info.HasTts))
            Raise(new RuntimeErrorEvent(time, "speech-audio", speechAudioStatus));
    }
    void CheckText(string text)
    {
        if (text.Length > options.Balloon.MaxTextLength) throw new ArgumentException($"Text exceeds {options.Balloon.MaxTextLength} characters.", nameof(text));
    }
    /// <summary>Holds this agent's queue until <paramref name="request"/> (of any agent) is terminal. Cycles cannot form: a Wait can only
    /// name an existing request and every queue is FIFO (conformance/specifications/Runtime.md §4.4).</summary>
    public AgentRequest Wait(AgentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var activity = new WaitActivity(request);
        return Submit(RequestKind.Wait, $"Wait #{request.Id} ({request.Agent.Name})", h => new RequestPlan
        { Kind = RequestKind.Wait, Name = $"Wait #{request.Id} ({request.Agent.Name})", Tag = h, Activity = activity }, false, request);
    }
    /// <summary>The longest timed wait (<see cref="Wait(int, bool)"/>), in milliseconds.</summary>
    public const int MaxWaitMs = 600_000;
    /// <summary>A timed Wait request (extension R1, Runtime.md §4.6): occupies this agent's queue for <paramref name="milliseconds"/> from its
    /// start, then completes (kind <see cref="RequestKind.Wait"/>, no animation). <c>Wait(0)</c> on an empty queue completes inside this call.
    /// Like every request it can be cancelled, interrupted, stopped and paused; the agent does not idle while it waits.</summary>
    /// <param name="milliseconds">0 … <see cref="MaxWaitMs"/>; another value is misuse (the call throws and submits nothing).</param>
    /// <param name="interrupt">Cancel the running request and the queue first (Runtime.md §4.2).</param>
    public AgentRequest Wait(int milliseconds, bool interrupt = false)
    {
        if (milliseconds is < 0 or > MaxWaitMs) throw new ArgumentOutOfRangeException(nameof(milliseconds), $"A timed wait lasts 0 to {MaxWaitMs} ms.");
        string name = FormattableString.Invariant($"Wait {milliseconds} ms");
        return Submit(RequestKind.Wait, name, h => new RequestPlan { Kind = RequestKind.Wait, Name = name, Tag = h, Activity = new TimedWaitActivity(milliseconds) }, interrupt);
    }

    public Task<RequestResult> PlayAsync(string animation, CancellationToken cancellation = default) => Await(Play(animation), cancellation);
    public Task<RequestResult> PlayStateAsync(string state, CancellationToken cancellation = default) => Await(PlayState(state), cancellation);
    public Task<RequestResult> ShowAsync(bool fast = false, CancellationToken cancellation = default) => Await(Show(fast), cancellation);
    public Task<RequestResult> HideAsync(bool fast = false, CancellationToken cancellation = default) => Await(Hide(fast), cancellation);
    public Task<RequestResult> MoveToAsync(double x, double y, double? speed = null, CancellationToken cancellation = default) => Await(MoveTo(x, y, speed), cancellation);
    public Task<RequestResult> GestureAtAsync(double x, double y, CancellationToken cancellation = default) => Await(GestureAt(x, y), cancellation);
    // Source compatibility: SpeakAsync(text, null) keeps binding here, not to the encoded-audio overload (R3) added after it.
    [System.Runtime.CompilerServices.OverloadResolutionPriority(1)]
    public Task<RequestResult> SpeakAsync(string text, SpeakOptions? speak = null, CancellationToken cancellation = default) => Await(Speak(text, speak), cancellation);
    /// <summary>Speaks pre-recorded audio and waits for the result (the asynchronous form of <see cref="Speak(SpeechContent, SpeakOptions?)"/>).</summary>
    public Task<RequestResult> SpeakAsync(SpeechContent content, SpeakOptions? speak = null, CancellationToken cancellation = default) => Await(Speak(content, speak), cancellation);
    public Task<RequestResult> ThinkAsync(string text, CancellationToken cancellation = default) => Await(Think(text), cancellation);
    public Task<RequestResult> WaitAsync(AgentRequest request, CancellationToken cancellation = default) => Await(Wait(request), cancellation);
    /// <summary>The asynchronous form of <see cref="Wait(int, bool)"/>.</summary>
    public Task<RequestResult> WaitAsync(int milliseconds, CancellationToken cancellation = default) => Await(Wait(milliseconds), cancellation);
    /// <summary>The asynchronous form of <see cref="Speak(string, EncodedAudio, SpeakOptions?)"/>.</summary>
    public Task<RequestResult> SpeakAsync(string text, EncodedAudio audio, SpeakOptions? speak = null, CancellationToken cancellation = default)
        => Await(Speak(text, audio, speak), cancellation);
    static async Task<RequestResult> Await(AgentRequest request, CancellationToken cancellation)
    {
        using (cancellation.Register(static r => ((AgentRequest)r!).Cancel(), request))
            return await request.Completion.ConfigureAwait(false);
    }

    AgentRequest Submit(RequestKind kind, string name, Func<AgentRequest, RequestPlan> build, bool interrupt, AgentRequest? waitTarget = null)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            double t = Now();
            var handle = new AgentRequest(this, kind, name, waitTarget);
            Scheduler.Submit(build(handle), t, interrupt);
            Scheduler.Update(t); // work due at the submission time (a request with nothing to wait for completes now)
            UpdateFrame();
            return handle;
        }
    }
    /// <summary>Cancels one request of this agent (see <see cref="AnimationScheduler.Cancel"/>).</summary>
    public bool Cancel(AgentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!ReferenceEquals(request.Agent, this)) throw new ArgumentException("The request belongs to another agent.", nameof(request));
        lock (gate) { if (disposed || request.Id == 0) return false; bool done = Scheduler.Cancel(request.Id, Now()); UpdateFrame(); return done; }
    }
    /// <summary>Gracefully cancels queued and running requests of <paramref name="kinds"/> (default: all but Show/Hide).</summary>
    public int StopAll(RequestKind kinds = RequestKind.StopAllDefault)
    { lock (gate) { if (disposed) return 0; int n = Scheduler.StopAll(Now(), kinds); UpdateFrame(); return n; } }
    public void Pause()
    {
        lock (gate)
        {
            if (disposed || paused) return;
            double t = Now(); Scheduler.Pause(t); paused = true; pausedAt = t;
            Speech?.Pause();
            UpdateFrame();
        }
    }
    public void Resume()
    {
        lock (gate)
        {
            if (disposed || !paused) return;
            double t = Now(); Scheduler.Resume(t); paused = false;
            balloon.Shift(t - pausedAt); Speech?.Resume(t);
            UpdateFrame();
        }
    }
    /// <summary>Cancels every request immediately (no exit path, no return), stops speech and sounds and hides the balloon. Visibility,
    /// position and scale are kept.</summary>
    public void Reset() { lock (gate) { if (!disposed) ResetCore(Now(), RequestEndReason.CancelledByCaller); } }
    /// <summary><see cref="Reset()"/> at an explicit time (hosts that pass time explicitly).</summary>
    public void Reset(double time) { lock (gate) { if (!disposed) ResetCore(Math.Max(time, Scheduler.ClockMs), RequestEndReason.CancelledByCaller); } }
    void ResetCore(double t, RequestEndReason reason)
    {
        now = t;
        Scheduler.CancelAll(t, reason);
        paused = false;
        try { if (processEffects) Audio.Player?.Stop(); } catch (Exception ex) when (ex is not OutOfMemoryException) { }
        StopSpeechAudio();
        balloon.Hide(t);
        UpdateFrame();
    }

    /// <summary>Sets the position immediately (not queued). A running MoveTo continues from here to its target.</summary>
    public void SetPosition(double x, double y)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y)) throw new ArgumentOutOfRangeException(nameof(x));
        lock (gate)
        {
            double t = Now(); position = new(x, y); Move?.Restart(t, position);
            Raise(new PositionChangedEvent(t, position)); UpdateFrame();
        }
    }
    /// <summary>Hides the balloon now (for balloons that do not hide by themselves).</summary>
    public void DismissBalloon() { lock (gate) balloon.Hide(Now()); }

    // ---- time ----
    public IReadOnlyList<AgentEvent> Advance() => Advance(Clock.NowMs);
    /// <summary>Advances the agent to <paramref name="time"/> (monotonic) and returns the events since the previous call, in time order.</summary>
    public IReadOnlyList<AgentEvent> Advance(double time)
    {
        List<AgentEvent> batch;
        lock (gate)
        {
            if (disposed) return [];
            now = Math.Max(time, Scheduler.ClockMs);
            Scheduler.Update(now);
            var trace = Scheduler.DrainEvents(); lastTrace = trace;
            if (processEffects && trace.Count > 0) Audio.Process(trace, now);
            if (!paused) { Speech?.Tick(now); balloon.Tick(now); }
            balloon.Move(BalloonAnchor());
            // Causal order: a service event follows the scheduler records emitted before it; then a stable sort by logical time.
            batch = new List<AgentEvent>(trace.Count + pending.Count);
            int next = 0;
            for (int i = 0; i <= trace.Count; i++)
            {
                while (next < pending.Count && pending[next].Position <= i) batch.Add(pending[next++].Event);
                if (i < trace.Count) batch.AddRange(AgentEvents.FromTrace(trace[i], Scheduler, Character, Id));
            }
            while (next < pending.Count) batch.Add(pending[next++].Event);
            pending.Clear();
            batch = batch.OrderBy(e => e.TimeMs).ToList();
            UpdateFrame();
            if (EventRaised is { } handler) foreach (var e in batch) handler(this, e);
        }
        return batch;
    }
    double Now() { double t = Clock.NowMs; return now = Math.Max(Math.Max(t, now), Scheduler.ClockMs); }

    /// <summary>
    /// The earliest logical time at which this agent has scheduled work that it has not processed, or null when it has none (extension R2,
    /// Runtime.md §4.7). Work is: the end of the frame being shown (also on exit paths, returns and held animations), the end of the
    /// sound-effect clips a finished animation waits for, a request's activity (a movement's end, a timed wait's end, a speech word, mouth
    /// change or end, a speech that is ready to start after its synthesis finished), the due time of the next idle request and the balloon's
    /// hide time; and, at the processed time, the events and sound cues a call recorded that only <see cref="Advance(double)"/> delivers
    /// and starts. A paused agent has only the last; a disposed agent has none (a scheduler unpaused by an interrupting request is reported
    /// as it runs).
    /// </summary>
    /// <remarks>The <b>processed time</b> of an agent is the latest time it has been advanced to or that a call on it has read from its
    /// clock (a submission, cancellation or pause processes the scheduler up to the clock's time). Every value is at least that time; it
    /// equals it only when work became due without logical time passing — a call recorded events (a submission, cancellation, pause), a
    /// speech provider or another agent's request finished after this agent processed that time — and <see cref="Advance(double)"/> at that
    /// time processes it. Otherwise the value is strictly later. It is
    /// a read-only query: stepping a manual clock only to these times produces exactly the events of stepping it in 1 ms steps.</remarks>
    public double? NextDueTime()
    {
        lock (gate)
        {
            if (disposed) return null;
            if (pending.Count > 0 || Scheduler.PendingEventCount > 0) return now;   // undelivered events and unstarted sound cues
            double? due = Scheduler.NextDue();
            if (!paused)
            {
                if (Speech?.NextDue() is double speech && (due == null || speech < due)) due = speech;
                if (balloon.HideAt is double hide && (due == null || hide < due)) due = hide;
            }
            return due is double d ? Math.Max(d, now) : null;
        }
    }
    internal double HostNow => now;

    // ---- presentation ----
    void UpdateFrame()
    {
        int a = Scheduler.PresentedAnimationIndex, f = Scheduler.PresentedFrameIndex;
        bool valid = a >= 0 && a < Character.Animations.Length && f >= 0 && f < Character.Animations[a].Frames.Length;
        bool blank = valid && Character.Animations[a].Frames[f].Layers.Length == 0;
        // While paused the mouth is the frame's own (no overlay): the speech audio is stopped (Runtime.md §15.3).
        MouthShape? mouth = valid && !blank && !paused && Speech?.MouthAt(now) is MouthShape s && CanDrawMouth(a, f, s) ? s : null;
        frame = new(valid ? a : -1, valid ? f : -1, mouth, blank, visibility != AgentVisibility.Hidden, Move?.PositionAt(Shown) ?? position, scale,
            Character.Width, Character.Height);
    }
    /// <summary>Composes <see cref="CurrentFrame"/> (headless hosts; null when nothing is shown).</summary>
    public RgbaBitmap? ComposeFrame(CancellationToken cancellation = default)
    {
        var f = CurrentFrame;
        if (!f.HasImage) return null;
        return f.Mouth is MouthShape m ? Resources.ComposeMouthFrame(f.Animation, f.Frame, m, cancellation) : Resources.ComposeFrame(f.Animation, f.Frame, cancellation);
    }
    AgentPoint BalloonAnchor() { var p = Move?.PositionAt(Shown) ?? position; return new(p.X + Character.Width * scale / 2, p.Y); }

    // ---- services used by activities (called under the lock, inside scheduler updates) ----
    internal void Raise(AgentEvent e) => pending.Add((e with { AgentId = Id }, Scheduler.PendingEventCount));
    internal void SetVisibility(double time, AgentVisibility value)
    {
        if (visibility == value) return;
        visibility = value; Raise(new VisibilityChangedEvent(time, value));
        if (value == AgentVisibility.Hidden) balloon.Hide(time);
    }
    internal AgentVisibility VisibilityState => visibility;
    internal AgentPoint PositionAt(double time) => Move?.PositionAt(time) ?? position;
    internal void EndMove(MoveActivity move, AgentPoint at) { if (ReferenceEquals(Move, move)) Move = null; position = at; }
    internal BalloonController BalloonController => balloon;
    internal BalloonStyle BalloonStyle => BalloonStyle.For(Character.Style, Info.Balloon);
    internal AgentPoint Anchor => BalloonAnchor();
    internal string? StateKey(string state) => Character.States.Keys.FirstOrDefault(k => k.Equals(state, StringComparison.OrdinalIgnoreCase));
    internal IReadOnlyList<string> UsableAnimations(string stateKey)
        => Character.States.TryGetValue(stateKey, out var list)
            ? list.Select(n => Scheduler.IndexOf(n)).Where(i => i >= 0).Distinct().Select(i => Character.Animations[i].Name).ToArray() : [];
    /// <summary>One animation of a state: the only usable one, or one random draw among several (the agent's random stream).</summary>
    internal string? ChooseState(string stateKey)
    {
        var usable = UsableAnimations(stateKey);
        return usable.Count switch { 0 => null, 1 => usable[0], _ => usable[Scheduler.Random.NextInt(usable.Count)] };
    }
    /// <summary>Character-relative gesture direction (a target on the screen's left is the character's right), with the
    /// Gesture* spelling some characters use as fallback.</summary>
    internal string? GestureState(AgentPoint target, double time)
    {
        var p = PositionAt(time); double dx = target.X - (p.X + Character.Width * scale / 2), dy = target.Y - (p.Y + Character.Height * scale / 2);
        if (dx == 0 && dy == 0) return null;
        string direction = Math.Abs(dx) >= Math.Abs(dy) ? (dx > 0 ? "Left" : "Right") : (dy < 0 ? "Up" : "Down");
        return StateKey("Gesturing" + direction) ?? StateKey("Gesture" + direction);
    }
    internal string? Check(string animation)
    {
        int index = Scheduler.IndexOf(animation);
        if (index < 0) return null; // the scheduler reports the unknown or unavailable animation
        // A named return that cannot be prepared does not refuse the animation; the next request skips it (return-skipped).
        return PrepareForStart(index);
    }
    /// <summary>The resource check of a whole-animation decode (memoized) and the sound clips of one animation, synchronously.</summary>
    string? PrepareForStart(int animation)
    {
        try
        {
            Resources.CheckAnimation(animation);
            if (ownsAudio) Audio.Prepare(Source, [animation]);
            return null;
        }
        catch (Exception ex) when (ex is AcsFormatException or ArgumentException or NotSupportedException or InvalidOperationException)
        { return $"Cannot prepare {Character.Animations[animation].Name}: {ex.Message}"; }
    }
    internal bool CanSpeakOn(int animation, int frameIndex)
        => animation >= 0 && frameIndex >= 0 && Enum.GetValues<MouthShape>().Any(s => CanDrawMouth(animation, frameIndex, s));
    internal bool CanDrawMouth(int animation, int frameIndex, MouthShape shape)
    {
        if ((uint)animation >= (uint)Character.Animations.Length || (uint)frameIndex >= (uint)Character.Animations[animation].Frames.Length) return false;
        var f = Character.Animations[animation].Frames[frameIndex];
        if (f.MouthOverlayBytes.Length == 0) return false;
        // The image index is checked against the character's full image count, not the 16-bit range: a record whose image does not
        // exist is not drawn, as in Microsoft Agent 6.1.
        try { return MouthEligibility.Check(MouthOverlayRecords.Read(f.MouthOverlayBytes), shape, f.Layers.Length, Character.Images.Length).CanDraw; }
        catch (AcsFormatException) { return false; }
    }
    /// <summary>Whether speech audio has an output (<see cref="AgentOptions.SpeechAudio"/> or <see cref="AgentOptions.Audio"/>).</summary>
    public bool HasSpeechOutput => options.SpeechAudio != null || options.Audio != null;
    /// <summary>What happened to the latest speech audio: played (with the offset), skipped, or why it could not be played.</summary>
    public string SpeechAudioStatus { get { lock (gate) return speechAudioStatus; } }
    string speechAudioStatus = "No speech audio yet.";
    internal void PlaySpeech(WaveAudio clip, double start)
    {
        try
        {
            speechSink ??= (options.SpeechAudio ?? options.Audio)?.Invoke();
            if (speechSink == null)
            {
                // Never silent without a trace: synthesized audio exists but this agent has no output to play it on.
                speechAudioStatus = "Speech audio not played: no speech audio output is configured (AgentOptions.SpeechAudio/Audio).";
                Raise(new RuntimeErrorEvent(start, "speech-audio", speechAudioStatus));
                return;
            }
            double offset = Math.Max(0, now - start);
            if (offset < clip.DurationMs) { speechSink.Stop(); speechSink.Play(clip, offset); speechAudioStatus = $"Speech audio sent to the output: {clip.CodecName} {clip.SampleRate} Hz, {clip.DurationMs:0} ms, from {offset:0} ms."; }
            else { speechAudioStatus = $"Speech audio skipped: it started {offset:0} ms late, after its end."; Raise(new RuntimeErrorEvent(start, "speech-audio", speechAudioStatus)); }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { speechAudioStatus = "Speech audio failed: " + ex.Message; Raise(new RuntimeErrorEvent(start, "speech-audio", speechAudioStatus)); }
    }
    /// <summary>Stops the speech voice. A failure is a <c>speech-audio</c> runtime error; for encoded speech (<paramref name="encoded"/>) at most
    /// one per speech (R3).</summary>
    internal void StopSpeechAudio(SpeakActivity? encoded = null)
    {
        try { speechSink?.Stop(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (encoded != null) ReportEncodedProblem(encoded, now, "stopping the speech audio failed: " + ex.Message);
            else Raise(new RuntimeErrorEvent(now, "speech-audio", ex.Message));
        }
    }
    /// <summary>Sends encoded speech audio to the speech output at the offset of the logical time (R3). <paramref name="time"/> is the
    /// logical time of this start (the speech start, or the resume time). Nothing here changes logical behavior: a problem only makes the
    /// speech silent and raises at most one <c>speech-audio</c> runtime error per speech.</summary>
    internal void PlayEncodedSpeech(SpeakActivity speech, EncodedAudio audio, double start, double time)
    {
        if (speech.DurationMs <= 0) return;   // nothing to hear: a declared duration of 0 sends nothing and reports nothing
        string? problem;
        try
        {
            speechSink ??= (options.SpeechAudio ?? options.Audio)?.Invoke();
            double offset = Math.Max(0, now - start);
            if (speechSink == null) problem = "no speech audio output is configured (AgentOptions.SpeechAudio/Audio)";
            else if (offset >= speech.DurationMs) problem = FormattableString.Invariant($"it would start {offset:0} ms late, after the end of the speech; skipped");
            else if (speechSink is not IEncodedAudioSink output) problem = $"the speech output cannot play encoded {audio.MediaType} audio";
            else
            {
                var playback = new EncodedPlayback(this, speech);
                speechSink.Stop();
                output.PlayEncoded(audio, offset, playback.Report);
                problem = playback.EndCall();
                if (problem == null) speechAudioStatus = FormattableString.Invariant($"Encoded {audio.MediaType} speech audio sent to the output from {offset:0} ms (declared {audio.DurationMs} ms).");
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { problem = ex.Message; }
        if (problem != null) ReportEncodedProblem(speech, time, problem);
    }
    void ReportEncodedProblem(SpeakActivity speech, double time, string problem)
    {
        speechAudioStatus = "Encoded speech audio not played: " + problem;
        if (speech.AudioProblemReported) return;
        speech.AudioProblemReported = true;
        Raise(new RuntimeErrorEvent(time, "speech-audio", speechAudioStatus));
    }
    /// <summary>A problem the speech output reported after its play call returned (any thread): raised at the time this agent has
    /// processed, at most once per speech, and only while that speech is presented.</summary>
    void ReportEncodedProblemLater(SpeakActivity speech, string problem)
    {
        lock (gate) { if (!disposed && speech.IsPresenting) ReportEncodedProblem(speech, now, problem); }
    }
    /// <summary>The problem callback of one encoded play call: a report during the call belongs to the call's logical time; a later one
    /// (asynchronous decoding or playback) to the time processed when it arrives.</summary>
    sealed class EncodedPlayback(CharacterAgent agent, SpeakActivity speech)
    {
        readonly object sync = new();
        bool inCall = true;
        string? immediate;
        public void Report(string problem)
        {
            problem ??= "the speech output reported a problem";
            lock (sync) { if (inCall) { immediate ??= problem; return; } }
            agent.ReportEncodedProblemLater(speech, problem);
        }
        public string? EndCall() { lock (sync) { inCall = false; return immediate; } }
    }

    void OnRequestChanged(AnimationRequest record)
    {
        if (Scheduler.PlanOf(record.Id)?.Tag is AgentRequest handle) handle.Update(record);
    }

    static AgentCharacterInfo Describe(Character c, out string? ttsProblem, out string? balloonProblem)
    {
        var name = c.Names.FirstOrDefault(n => n.Language == 0x0409) ?? c.Names.FirstOrDefault();
        var tts = CharacterMetadataCodec.Tts(c, out ttsProblem);
        var b = CharacterMetadataCodec.Balloon(c, out balloonProblem);
        return new(name?.Name ?? "", name?.Description ?? "", c.Width, c.Height, c.Style, tts, b);
    }

    /// <summary>Cancels every request (reason <see cref="RequestEndReason.Disposed"/>), completes every handle, stops speech and
    /// sounds and releases what the agent owns. Idempotent.</summary>
    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            ResetCore(Now(), RequestEndReason.Disposed);
            disposed = true;
            try { speechSink?.Dispose(); } catch (Exception ex) when (ex is not OutOfMemoryException) { }
            speechSink = null;
            if (ownsAudio) Audio.Dispose();
            if (ownsResources) Resources.Dispose();
        }
    }
    public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    public override string ToString() => $"Agent {Id} {Name}";
}

/// <summary>The speech an agent presents now.</summary>
public sealed record SpeechState(long RequestId, string Text, double StartedAtMs, double DurationMs, string? Voice, LipSyncSource LipSync, MouthShape? Mouth,
    int RevealedLength, bool HasAudio);

/// <summary>An output that plays nothing (agents without audio still time their sound effects).</summary>
sealed class NullAudioSink : IAudioSink
{
    public static readonly NullAudioSink Instance = new();
    public void Play(WaveAudio clip, double offsetMs) { }
    public void Stop() { }
    public void Dispose() { }
}
