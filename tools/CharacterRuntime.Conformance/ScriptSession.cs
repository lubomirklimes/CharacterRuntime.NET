using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using static CharacterRuntime.Conformance.Canonical;

namespace CharacterRuntime.Conformance;

/// <summary>
/// Runs a command script against real agents on one <see cref="AgentHost"/> and a <see cref="ManualClock"/> and records the canonical
/// trace (fixture kind <c>script</c>; Conformance.md §6): typed events, request outcomes, presented frames with pixel hashes,
/// audio output, call results and the final state.
/// </summary>
public sealed class ScriptSession
{
    readonly IReadOnlyDictionary<string, object?> input;
    readonly Func<string, byte[]> character;
    readonly ManualClock clock = new();
    readonly List<Slot> slots = [];
    /// <summary>Agents with a later creation time (<c>at</c>, Conformance.md §6.1), in creation order.</summary>
    readonly List<(long At, IReadOnlyDictionary<string, object?> Input)> pending = [];
    readonly List<object?> events = [], frames = [], audio = [], calls = [];
    readonly SortedDictionary<string, object?> images = new(StringComparer.Ordinal);

    sealed class Slot(string id)
    {
        public readonly string Id = id;
        public CharacterAgent Agent = null!;
        public ScriptedSpeechProvider? Speech;
        public readonly Dictionary<long, AgentRequest> Requests = [];
        public readonly SortedDictionary<string, object?> Images = new(StringComparer.Ordinal);
        public string? Shown; // the canonical form of the last frame sample (without its time)
        public bool Unloaded;
    }

    public ScriptSession(IReadOnlyDictionary<string, object?> input, Func<string, byte[]> character)
    { this.input = input ?? throw new ArgumentNullException(nameof(input)); this.character = character ?? throw new ArgumentNullException(nameof(character)); }

    /// <summary>The clock time of the session in milliseconds (whole milliseconds by construction: script steps are integers).</summary>
    public double NowMs => clock.NowMs;

    public SortedDictionary<string, object?> Run()
    {
        using var host = new AgentHost(clock);
        long previous = 0; bool first = true;
        foreach (var a in In.List(input, "agents").Cast<IReadOnlyDictionary<string, object?>>())
        {
            long at = In.Int(a, "at", 0);
            if (at < previous || (first && at != 0)) throw new ConformanceException("fixture", "Agent creation times start at 0 and do not decrease.");
            if (at == 0) slots.Add(Load(host, a)); else pending.Add((at, a));
            previous = at; first = false;
        }
        var steps = In.List(input, "steps");
        for (int i = 0; i < steps.Count; i++) Step(host, i, (IReadOnlyDictionary<string, object?>)steps[i]!);
        if (pending.Count > 0) throw new ConformanceException("fixture", "The script never reaches an agent's creation time.");
        foreach (var slot in slots) if (slot.Images.Count > 0) images[slot.Id] = slot.Images;
        return Obj(
            ("events", events), ("frames", frames), ("images", images), ("audio", audio), ("calls", calls),
            ("requests", slots.SelectMany(s => s.Requests.Values.OrderBy(r => r.Id).Select(r => (object?)Request(s, r))).ToList()),
            ("final", new SortedDictionary<string, object?>(slots.ToDictionary(s => s.Id, s => (object?)Final(s)), StringComparer.Ordinal)),
            ("end", Milli(clock.NowMs)));
    }

    // ---------------------------------------------------------------- agents
    Slot Load(AgentHost host, IReadOnlyDictionary<string, object?> a)
    {
        var slot = new Slot(In.Text(a, "id"));
        if (slots.Any(s => s.Id == slot.Id)) throw new ConformanceException("fixture", "Duplicate agent id.");
        byte[] bytes = ConformanceRunner.Bytes(a, character);
        IRandomSource? scripted = a.GetValueOrDefault("samples") is IEnumerable<object?> list ? new ScriptedRandom(list.Select(v => (int)(long)v!).ToArray()) : null;
        IdleOptions idle = a.GetValueOrDefault("idle") switch
        {
            true => new(Enabled: true),
            IReadOnlyDictionary<string, object?> o => new(true, In.Int(o, "firstDelayMs", 4000), In.Int(o, "intervalMs", 4000), (int)In.Int(o, "plays", 10)),
            _ => new(Enabled: false),
        };
        if (In.Flag(a, "speechProvider")) slot.Speech = new ScriptedSpeechProvider();
        var options = new AgentOptions
        {
            Seed = In.Int(a, "seed", 0), Random = scripted, Name = slot.Id,
            InitialVisibility = In.Flag(a, "visible", true) ? AgentVisibility.Visible : AgentVisibility.Hidden,
            InitialPosition = new(In.Int(a, "x", 0), In.Int(a, "y", 0)),
            Idle = idle,
            SoundEffects = In.Flag(a, "soundEffects", true),
            Audio = () => new RecordingSink(this, slot.Id, "effects"),
            SpeechAudio = () => new RecordingSink(this, slot.Id, "speech"),
            Speech = slot.Speech,
            SpeechOptions = new(In.TextOrNull(a, "voice"), In.FlagOrNull(a, "speechEnabled")),
            Movement = new(In.Int(a, "speed", 400)),
        };
        slot.Agent = host.Load(bytes, slot.Id, options);
        if (In.FlagOrNull(a, "balloon") is bool balloon) slot.Agent.BalloonEnabled = balloon;
        return slot;
    }
    /// <summary>Moves the clock to <paramref name="target"/>; an agent whose creation time is passed is created at exactly that time on the
    /// way (no host advance there).</summary>
    void MoveClock(AgentHost host, double target)
    {
        while (pending.Count > 0 && pending[0].At <= target)
        {
            clock.Set(Math.Max(clock.NowMs, pending[0].At)); var a = pending[0].Input; pending.RemoveAt(0);
            slots.Add(Load(host, a));
        }
        clock.Set(target);
    }
    Slot Of(IReadOnlyDictionary<string, object?> step)
    {
        string id = In.TextOrNull(step, "agent") ?? slots[0].Id;
        return slots.FirstOrDefault(s => s.Id == id) ?? throw new ConformanceException("fixture", "Unknown agent: " + id);
    }
    AgentRequest RequestOf(IReadOnlyDictionary<string, object?> step, string key, Slot fallback)
    {
        Slot slot = fallback; long id;
        if (step.GetValueOrDefault(key) is IReadOnlyDictionary<string, object?> reference)
        { slot = slots.FirstOrDefault(s => s.Id == In.Text(reference, "agent")) ?? throw new ConformanceException("fixture", "Unknown agent in a request reference."); id = In.Int(reference, "request"); }
        else id = In.Int(step, key);
        return slot.Requests.GetValueOrDefault(id) ?? throw new ConformanceException("fixture", $"Request #{id} of agent {slot.Id} was not submitted by this script.");
    }

    // ---------------------------------------------------------------- steps
    void Step(AgentHost host, int index, IReadOnlyDictionary<string, object?> step)
    {
        string op = In.Text(step, "op");
        switch (op)
        {
            case "advance": MoveClock(host, clock.NowMs + In.Int(step, "ms")); Tick(host); return;
            case "run":
            {
                long remaining = In.Int(step, "ms"), size = In.Int(step, "step", 10);
                if (size < 1) throw new ConformanceException("fixture", "A run step is at least 1 ms.");
                while (remaining > 0) { long d = Math.Min(size, remaining); MoveClock(host, clock.NowMs + d); remaining -= d; Tick(host); }
                return;
            }
            case "runUntilIdle":
            {
                long size = In.Int(step, "step", 10); double end = clock.NowMs + In.Int(step, "maxMs", 30_000);
                Tick(host);
                while (clock.NowMs < end && slots.Any(s => !s.Unloaded && (s.Agent.ActiveRequest != null || s.Agent.QueuedRequests.Count > 0))) { MoveClock(host, clock.NowMs + size); Tick(host); }
                return;
            }
            case "nextDue":
            {
                // R2 (Runtime.md §4.7): the host's earliest due time, or one agent's.
                double? due = step.ContainsKey("agent") ? (Of(step).Unloaded ? null : Of(step).Agent.NextDueTime()) : host.NextDueTime();
                calls.Add(Obj(("step", index), ("op", op), ("result", due is double d ? Milli(d) : null)));
                return;
            }
            case "runDue": RunDue(host, index, In.Int(step, "ms")); return;
        }
        var slot = Of(step); var agent = slot.Agent;
        try
        {
            switch (op)
            {
                case "play": Track(slot, agent.Play(In.Text(step, "animation"), In.Flag(step, "interrupt"))); break;
                case "playState": Track(slot, agent.PlayState(In.Text(step, "state"), In.Flag(step, "interrupt"))); break;
                case "show": Track(slot, agent.Show(In.Flag(step, "fast"))); break;
                case "hide": Track(slot, agent.Hide(In.Flag(step, "fast"))); break;
                case "moveTo": Track(slot, agent.MoveTo(In.Int(step, "x"), In.Int(step, "y"), step.GetValueOrDefault("speed") is long v ? v : null)); break;
                case "gestureAt": Track(slot, agent.GestureAt(In.Int(step, "x"), In.Int(step, "y"))); break;
                case "think": Track(slot, agent.Think(In.Text(step, "text"), In.Flag(step, "interrupt"))); break;
                case "speak": Speak(slot, step); break;
                case "speechReady": (slot.Speech ?? throw new ConformanceException("fixture", "The agent has no speech provider.")).CompleteDeferred(); break;
                case "wait": Track(slot, agent.Wait(RequestOf(step, "target", slot))); break;
                case "timedWait":
                {
                    long ms = In.Int(step, "ms");
                    Track(slot, agent.Wait(ms is < int.MinValue or > int.MaxValue ? -1 : (int)ms, In.Flag(step, "interrupt")));
                    break;
                }
                case "cancel": calls.Add(Obj(("step", index), ("op", op), ("result", RequestOf(step, "request", slot).Cancel()))); break;
                case "stopAll": calls.Add(Obj(("step", index), ("op", op), ("result", agent.StopAll(Kinds(step))))); break;
                case "reset": agent.Reset(); break;
                case "pause": agent.Pause(); break;
                case "resume": agent.Resume(); break;
                case "setPosition": agent.SetPosition(In.Int(step, "x"), In.Int(step, "y")); break;
                case "dismissBalloon": agent.DismissBalloon(); break;
                case "set":
                    if (In.FlagOrNull(step, "idle") is bool idle) agent.IdleEnabled = idle;
                    if (In.FlagOrNull(step, "soundEffects") is bool effects) agent.SoundEffects = effects;
                    if (In.FlagOrNull(step, "balloon") is bool balloon) agent.BalloonEnabled = balloon;
                    if (step.ContainsKey("speechEnabled")) agent.SpeechEnabled = In.FlagOrNull(step, "speechEnabled");
                    break;
                case "unload": host.Unload(agent); slot.Unloaded = true; break;
                default: throw new ConformanceException("fixture", "Unknown script operation: " + op);
            }
        }
        // Misuse of the API throws (Runtime.md §4.2); a script may contain such a call on purpose: it is recorded, not hidden.
        catch (ArgumentException) { calls.Add(Obj(("step", index), ("op", op), ("throws", "invalid-argument"))); }
        catch (ObjectDisposedException) { calls.Add(Obj(("step", index), ("op", op), ("throws", "disposed"))); }
    }
    static RequestKind Kinds(IReadOnlyDictionary<string, object?> step)
    {
        if (step.GetValueOrDefault("kinds") is not IEnumerable<object?> names) return In.TextOrNull(step, "kinds") == "all" ? RequestKind.All : RequestKind.StopAllDefault;
        var kinds = RequestKind.None;
        foreach (string name in names.Cast<string>())
            kinds |= KindNames.FirstOrDefault(k => k.Value == name) is { Value: not null } pair ? pair.Key : throw new ConformanceException("fixture", "Unknown request kind: " + name);
        return kinds;
    }
    void Track(Slot slot, AgentRequest request) => slot.Requests[request.Id] = request;
    /// <summary>The <c>runDue</c> step (R2): advances the host only at the times <see cref="AgentHost.NextDueTime"/> names until
    /// <paramref name="ms"/> passed, then at the end. A due time equal to the processed time (asynchronously due work) is advanced at once;
    /// naming the same time again after that is a runner error (the query would never progress).</summary>
    void RunDue(AgentHost host, int index, long ms)
    {
        if (ms < 0) throw new ConformanceException("fixture", "A runDue step is at least 0 ms.");
        double end = clock.NowMs + ms; var times = new List<object?>(); bool again = false;
        while (true)
        {
            double now = clock.NowMs;
            double? due = host.NextDueTime();
            if (due < now) throw new ConformanceException("runtime", "NextDueTime is before the processed time.");
            double target = Math.Min(due ?? double.PositiveInfinity, end);
            if (target <= now)
            {
                if (due != now) break;                                      // at the end
                if (again) throw new ConformanceException("runtime", "NextDueTime names the processed time again after advancing to it.");
                again = true;
            }
            else again = false;
            MoveClock(host, target); times.Add(Milli(target)); Tick(host);
            if (target >= end && host.NextDueTime() != target) break;
        }
        calls.Add(Obj(("step", index), ("op", "runDue"), ("result", times)));
    }
    void Speak(Slot slot, IReadOnlyDictionary<string, object?> step)
    {
        string text = In.Text(step, "text");
        var speak = new SpeakOptions(In.FlagOrNull(step, "balloon"), In.Flag(step, "interrupt"));
        var spec = In.Map(step, "speech");
        if (In.Map(step, "encoded") is { } encoded)
        {
            // R3 (Runtime.md §16.5): encoded audio with a declared duration; "sink" scripts what the platform output does with it.
            byte[] data = FixtureInputs.Base64(In.Text(encoded, "data"));
            long declared = In.Int(encoded, "durationMs");
            var audio = new EncodedAudio(data, In.Text(encoded, "type"), declared is < int.MinValue or > int.MaxValue ? -1 : (int)declared);
            string behavior = In.TextOrNull(encoded, "sink") ?? "plays";
            if (behavior is not ("plays" or "unsupported" or "decoder-error" or "playback-error"))
                throw new ConformanceException("fixture", "Unknown encoded sink behavior: " + behavior);
            outputs[audio] = (behavior, In.Int(encoded, "decodedMs", audio.DurationMs));
            Track(slot, slot.Agent.Speak(text, audio, speak));
            return;
        }
        if (In.Flag(step, "recorded"))
        {
            if (spec == null) throw new ConformanceException("fixture", "Recorded speech needs a 'speech' object.");
            var s = ScriptedSpeechProvider.Build(spec, null);
            Track(slot, slot.Agent.Speak(new SpeechContent(text, s.Audio, s.DurationMs, spec.ContainsKey("words") ? s.Words : null, spec.ContainsKey("visemes") ? s.Visemes : null), speak));
            return;
        }
        if (slot.Speech != null) slot.Speech.Next = spec;
        try { Track(slot, slot.Agent.Speak(text, speak)); }
        finally { if (slot.Speech != null) slot.Speech.Next = null; }
    }

    // ---------------------------------------------------------------- observation
    void Tick(AgentHost host)
    {
        foreach (var e in host.Advance())
        {
            var slot = slots.FirstOrDefault(s => s.Agent.Id == e.AgentId);
            if (slot != null) events.Add(TraceEvents.Describe(e, slot.Id));
        }
        foreach (var slot in slots)
        {
            if (slot.Unloaded) continue;
            var frame = slot.Agent.CurrentFrame;
            string? key = null;
            if (frame.HasImage)
            {
                key = frame.Animation + "/" + frame.Frame + (frame.Mouth is { } m ? "/" + (int)m : "");
                if (!slot.Images.ContainsKey(key)) slot.Images[key] = Compose(slot.Agent);
            }
            // A sample is recorded when any of its canonical members differs from the agent's previous sample (Conformance.md §6.2).
            var sample = Obj(("agent", slot.Id), ("animation", frame.Animation), ("frame", frame.Frame),
                ("mouth", frame.Mouth is { } shape ? (long)(int)shape : null), ("blank", frame.Blank), ("visible", frame.Visible),
                ("x", Milli(frame.Position.X)), ("y", Milli(frame.Position.Y)), ("image", key));
            string text = Serialize(sample);
            if (slot.Shown == text) continue;
            slot.Shown = text;
            sample["t"] = Milli(clock.NowMs);
            frames.Add(sample);
        }
    }
    static string Compose(CharacterAgent agent)
    {
        try { return agent.ComposeFrame() is { } bitmap ? Sha256(bitmap.Pixels) : "none"; }
        catch (Exception ex) when (ConformanceRunner.ErrorCode(ex) is { } code) { return "error:" + code; }
    }
    /// <summary>What the scripted platform output does with each encoded audio a <c>speak</c> step sent (R3).</summary>
    readonly Dictionary<EncodedAudio, (string Behavior, long DecodedMs)> outputs = new(ReferenceEqualityComparer.Instance);
    internal (string Behavior, long DecodedMs) OutputOf(EncodedAudio audio) => outputs.GetValueOrDefault(audio, ("plays", audio.DurationMs));
    internal void Encoded(string agent, EncodedAudio sent, double offsetMs) => audio.Add(Obj(("t", Milli(clock.NowMs)), ("agent", agent), ("channel", "speech"),
        ("op", "play"), ("encoded", Sha256(sent.Data.Span)), ("type", sent.MediaType), ("duration", Milli(sent.DurationMs)), ("offset", Milli(offsetMs))));
    internal void Audio(string agent, string channel, string op, WaveAudio? clip, double offsetMs)
        => audio.Add(clip == null ? Obj(("t", Milli(clock.NowMs)), ("agent", agent), ("channel", channel), ("op", op))
            : Obj(("t", Milli(clock.NowMs)), ("agent", agent), ("channel", channel), ("op", op), ("pcm16", Pcm.Hash(clip)),
                ("duration", Milli(clip.DurationMs)), ("offset", Milli(offsetMs))));

    static SortedDictionary<string, object?> Request(Slot slot, AgentRequest r) => Obj(
        ("agent", slot.Id), ("id", r.Id), ("kind", KindNames[r.Kind]), ("status", r.Status.ToString().ToLowerInvariant()),
        ("reason", TraceEvents.Reason(r.Reason)), ("code", r.FailureCode.Length > 0 ? r.FailureCode : null),
        ("started", r.StartedAtMs is double s ? Milli(s) : null), ("ended", r.EndedAtMs is double e ? Milli(e) : null));
    static SortedDictionary<string, object?> Final(Slot slot)
    {
        if (slot.Unloaded) return Obj(("unloaded", true));
        var a = slot.Agent; var f = a.CurrentFrame;
        return Obj(("visibility", a.Visibility.ToString().ToLowerInvariant()), ("x", Milli(a.Position.X)), ("y", Milli(a.Position.Y)),
            ("idleLevel", a.IdleLevel), ("animation", f.Animation), ("frame", f.Frame), ("blank", f.Blank),
            ("active", a.ActiveRequest?.Id), ("queued", a.QueuedRequests.Count), ("paused", a.IsPaused), ("balloon", a.Balloon.Visible));
    }

    internal static readonly IReadOnlyDictionary<RequestKind, string> KindNames = new Dictionary<RequestKind, string>
    {
        [RequestKind.Play] = "play", [RequestKind.State] = "state", [RequestKind.Show] = "show", [RequestKind.Hide] = "hide", [RequestKind.Move] = "move",
        [RequestKind.Gesture] = "gesture", [RequestKind.Speak] = "speak", [RequestKind.Think] = "think", [RequestKind.Wait] = "wait", [RequestKind.Idle] = "idle",
    };

    /// <summary>An output that plays nothing and records what the runtime sends to it: every clip started (with its offset) and every
    /// stop that cuts a clip still sounding (stops of a silent voice are the sink protocol, not behavior, and are not recorded).</summary>
    sealed class RecordingSink(ScriptSession session, string agent, string channel) : IEncodedAudioSink
    {
        double soundingUntil = -1;
        /// <summary>Encoded speech (R3): recorded as sent; the scripted behavior then plays it for its decoded length or reports a
        /// problem synchronously (an output that does not sound records no stop).</summary>
        public void PlayEncoded(EncodedAudio audio, double offsetMs, Action<string> problem)
        {
            session.Encoded(agent, audio, offsetMs);
            var (behavior, decodedMs) = session.OutputOf(audio);
            switch (behavior)
            {
                case "plays": soundingUntil = session.NowMs + decodedMs - offsetMs; break;
                case "unsupported": soundingUntil = -1; problem("the output cannot play " + audio.MediaType); break;
                case "decoder-error": soundingUntil = -1; problem("the decoder rejected the audio"); break;
                default: soundingUntil = -1; problem("the output failed"); break;
            }
        }
        public void Play(WaveAudio clip, double offsetMs)
        {
            session.Audio(agent, channel, "play", clip, offsetMs);
            soundingUntil = session.NowMs + clip.DurationMs - offsetMs;
        }
        public void Stop()
        {
            if (soundingUntil > session.NowMs) session.Audio(agent, channel, "stop", null, 0);
            soundingUntil = -1;
        }
        public void Dispose() { }
    }
}

/// <summary>A random source that returns the samples a fixture lists (percent samples in [0, 100)); bounded integers use the documented
/// rejection over percent samples (<see cref="IRandomSource.NextInt"/>). Running out of samples is a fixture error.</summary>
public sealed class ScriptedRandom(IReadOnlyList<int> samples) : IRandomSource
{
    int next;
    public int Drawn => next;
    public int NextPercent() => next < samples.Count ? samples[next++] : throw new ConformanceException("random-exhausted", "The script drew more random samples than the fixture supplies.");
}

/// <summary>The scripted speech provider of conformance scripts: it returns exactly the speech a step describes (duration, word marks,
/// mouth cues or phonemes, optional silent audio), so the runtime's use of the provider contract is tested without any speech engine.</summary>
public sealed class ScriptedSpeechProvider : ISpeechProvider
{
    public static readonly SpeechVoice English = new("conformance-en-US-female", "Conformance English", "en-US", SpeechVoiceGender.Female, "Conformance");
    public static readonly SpeechVoice Czech = new("conformance-cs-CZ-male", "Conformance Czech", "cs-CZ", SpeechVoiceGender.Male, "Conformance");
    readonly Queue<(TaskCompletionSource<SpeechAudio> Task, SpeechAudio Result)> deferred = new();
    internal IReadOnlyDictionary<string, object?>? Next { get; set; }
    public string Name => "Conformance";
    public IReadOnlyList<SpeechVoice> GetVoices() => [English, Czech];
    public Task<SpeechAudio> SynthesizeAsync(SpeechSynthesisRequest request, CancellationToken cancellation)
    {
        var spec = Next ?? throw new ConformanceException("fixture", "A Speak step of an agent with a speech provider needs a 'speech' object.");
        if (In.Flag(spec, "fail")) return Task.FromException<SpeechAudio>(new InvalidOperationException("scripted failure"));
        var result = Build(spec, request.Voice);
        if (!In.Flag(spec, "deferred")) return Task.FromResult(result);
        var pending = new TaskCompletionSource<SpeechAudio>(); deferred.Enqueue((pending, result));
        return pending.Task;
    }
    /// <summary>Completes the oldest deferred synthesis (script step <c>speechReady</c>).</summary>
    public void CompleteDeferred()
    {
        if (deferred.Count == 0) throw new ConformanceException("fixture", "No deferred synthesis is pending.");
        var (task, result) = deferred.Dequeue(); task.SetResult(result);
    }
    internal static SpeechAudio Build(IReadOnlyDictionary<string, object?> spec, SpeechVoice? voice)
    {
        long duration = In.Int(spec, "durationMs");
        static long N(object? v) => (long)v!;
        var words = In.ListOrEmpty(spec, "words").Select(w => ((IEnumerable<object?>)w!).ToArray()).Select(w => new SpeechWordMark(N(w[0]), (int)N(w[1]), (int)N(w[2]))).ToArray();
        var visemes = In.ListOrEmpty(spec, "visemes").Select(c => ((IEnumerable<object?>)c!).ToArray()).Select(c => new VisemeCue(N(c[0]), c[1] is long s ? (MouthShape)(int)s : null)).ToArray();
        var phonemes = In.ListOrEmpty(spec, "phonemes").Select(p => ((IEnumerable<object?>)p!).ToArray()).Select(p => new SpeechPhoneme(N(p[0]), N(p[1]), (string)p[2]!)).ToArray();
        return new(In.Flag(spec, "audio") ? Silence(duration) : null, duration, words, visemes, phonemes, voice);
    }
    /// <summary>Silent 8 kHz, 8-bit, mono PCM of <paramref name="durationMs"/> milliseconds (8 samples of value 0x80 per millisecond).</summary>
    public static WaveAudio Silence(long durationMs)
    {
        int samples = checked((int)(durationMs * 8)); var b = new byte[44 + samples];
        void U32(int at, uint v) { b[at] = (byte)v; b[at + 1] = (byte)(v >> 8); b[at + 2] = (byte)(v >> 16); b[at + 3] = (byte)(v >> 24); }
        void U16(int at, ushort v) { b[at] = (byte)v; b[at + 1] = (byte)(v >> 8); }
        "RIFF"u8.CopyTo(b); U32(4, (uint)(36 + samples)); "WAVE"u8.CopyTo(b.AsSpan(8)); "fmt "u8.CopyTo(b.AsSpan(12)); U32(16, 16);
        U16(20, 1); U16(22, 1); U32(24, 8000); U32(28, 8000); U16(32, 1); U16(34, 8); "data"u8.CopyTo(b.AsSpan(36)); U32(40, (uint)samples);
        b.AsSpan(44).Fill(0x80);
        return WaveAudio.Read(b);
    }
}

/// <summary>The canonical form of typed runtime events (Conformance.md §6.3).</summary>
public static class TraceEvents
{
    public static string Reason(RequestEndReason reason) => reason switch
    {
        RequestEndReason.None => "none", RequestEndReason.Completed => "completed", RequestEndReason.CancelledByCaller => "cancelled-by-caller",
        RequestEndReason.Interrupted => "interrupted", RequestEndReason.Stopped => "stopped", RequestEndReason.Disposed => "disposed", _ => "failed",
    };
    static string LipSyncName(LipSyncSource source) => source switch
    {
        LipSyncSource.ProviderVisemes => "provider-visemes", LipSyncSource.Phonemes => "phonemes", LipSyncSource.RecordedCues => "recorded-cues",
        LipSyncSource.Approximate => "approximate", _ => "none",
    };
    static List<object?> Point(AgentPoint p) => List(Milli(p.X), Milli(p.Y));
    static string Kind(RequestKind kind) => ScriptSession.KindNames.GetValueOrDefault(kind, "none");

    public static SortedDictionary<string, object?> Describe(AgentEvent e, string agent)
    {
        var o = e switch
        {
            RequestQueuedEvent x => Obj(("type", "request-queued"), ("request", x.RequestId), ("kind", Kind(x.Kind))),
            RequestStartedEvent x => Obj(("type", "request-started"), ("request", x.RequestId), ("kind", Kind(x.Kind)), ("animation", x.AnimationIndex)),
            RequestCompletedEvent x => Obj(("type", "request-completed"), ("request", x.RequestId), ("kind", Kind(x.Kind))),
            RequestCancelledEvent x => Obj(("type", "request-cancelled"), ("request", x.RequestId), ("kind", Kind(x.Kind)), ("reason", Reason(x.Reason))),
            RequestFailedEvent x => Obj(("type", "request-failed"), ("request", x.RequestId), ("kind", Kind(x.Kind)), ("code", x.Code)),
            AnimationStartedEvent x => Obj(("type", "animation-started"), ("request", x.RequestId), ("animation", x.AnimationIndex), ("frame", x.FrameIndex), ("cause", x.Cause)),
            FrameChangedEvent x => Obj(("type", "frame"), ("request", x.RequestId), ("animation", x.AnimationIndex), ("frame", x.FrameIndex), ("return", x.IsReturn), ("resting", x.IsResting)),
            SoundCueEvent x => Obj(("type", "sound-cue"), ("request", x.RequestId), ("animation", x.AnimationIndex), ("frame", x.FrameIndex), ("sound", x.SoundIndex)),
            StateRequestedEvent x => Obj(("type", "state-requested"), ("request", x.RequestId), ("state", x.StateName)),
            PlaybackPausedEvent => Obj(("type", "paused")),
            PlaybackResumedEvent => Obj(("type", "resumed")),
            VisibilityChangedEvent x => Obj(("type", "visibility"), ("value", x.Visibility.ToString().ToLowerInvariant())),
            IdleLevelChangedEvent x => Obj(("type", "idle-level"), ("level", x.Level)),
            MoveStartedEvent x => Obj(("type", "move-started"), ("request", x.RequestId), ("from", Point(x.From)), ("to", Point(x.To)), ("duration", Milli(x.DurationMs))),
            MoveEndedEvent x => Obj(("type", "move-ended"), ("request", x.RequestId), ("position", Point(x.Position)), ("completed", x.Completed)),
            PositionChangedEvent x => Obj(("type", "position"), ("position", Point(x.Position))),
            ScaleChangedEvent x => Obj(("type", "scale"), ("scale", Milli(x.Scale))),
            SpeechStartedEvent x => Obj(("type", "speech-started"), ("request", x.RequestId), ("text", x.Text), ("voice", x.Voice), ("lipSync", LipSyncName(x.LipSync)), ("duration", Milli(x.DurationMs))),
            SpeechWordEvent x => Obj(("type", "speech-word"), ("request", x.RequestId), ("word", x.WordIndex), ("start", x.TextStart), ("length", x.TextLength)),
            SpeechEndedEvent x => Obj(("type", "speech-ended"), ("request", x.RequestId), ("completed", x.Completed)),
            MouthChangedEvent x => Obj(("type", "mouth"), ("request", x.RequestId), ("shape", x.Shape is { } s ? (long)(int)s : null)),
            // A hidden balloon has no other normative content.
            BalloonChangedEvent { Balloon.Visible: false } => Obj(("type", "balloon"), ("visible", false)),
            BalloonChangedEvent x => Obj(("type", "balloon"), ("request", x.Balloon.RequestId), ("visible", x.Balloon.Visible),
                ("kind", x.Balloon.Kind == BalloonKind.Thought ? "thought" : "speech"), ("revealed", x.Balloon.RevealedLength), ("complete", x.Balloon.Complete),
                ("lines", x.Balloon.Lines.Count), ("visibleLines", ListOf(x.Balloon.VisibleLines)), ("anchor", Point(x.Balloon.Anchor))),
            RuntimeErrorEvent x => Obj(("type", "runtime-error"), ("source", x.Source)),
            _ => Obj(("type", "unknown:" + e.GetType().Name)),
        };
        o["t"] = Milli(e.TimeMs); o["agent"] = agent;
        return o;
    }
}
