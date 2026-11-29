using CharacterRuntime.Core;

namespace CharacterRuntime.Blazor;

/// <summary>How <see cref="BrowserSpeechProvider"/> times speech for the runtime.</summary>
public enum BrowserSpeechTiming
{
    /// <summary>Always the runtime's reading-time pacing (<see cref="SpeechText.Paced"/>): deterministic, independent of the browser.</summary>
    Paced,
    /// <summary>The pacing until an utterance of the voice was measured, then the measured speaking rate of that voice (milliseconds per
    /// text element, from the browser's <c>start</c>/<c>end</c> events); words keep their text positions.</summary>
    Measured,
}

/// <summary>Counters and the latest status of a <see cref="BrowserSpeechProvider"/>.</summary>
public readonly record struct BrowserSpeechStatistics(int Voices, long Prepared, long Spoken, long Cancelled, long Ended, long Errors, long Boundaries,
    int MeasuredVoices, double LastMeasuredMs, string Status);

/// <summary>
/// The browser's speech synthesis (Web Speech API, <c>speechSynthesis</c>) as an <see cref="ISpeechProvider"/>.
/// </summary>
/// <remarks>
/// <para><b>Contract choice</b> (conformance/specifications/Runtime.md §16.4): the Web Speech API
/// speaks directly to the speakers and cannot render to audio data, so <see cref="SynthesizeAsync"/> returns speech <b>without
/// <see cref="SpeechAudio.Audio"/></b> — the contract's "speech without audio" form — with the runtime's documented timing: the reading-time
/// pacing (<see cref="SpeechText.Paced"/>), or with <see cref="BrowserSpeechTiming.Measured"/> the speaking rate measured from earlier
/// utterances of the same voice. It reports <b>no visemes and no phonemes</b> (the browser reports none), so the runtime's lip-sync uses its
/// labelled <see cref="LipSyncSource.Approximate"/> source from the word marks; nothing is invented here. The browser's word boundaries arrive
/// only while it is already speaking, after the runtime fixed the speech's timeline, so they are counted and used for measurement, never
/// fed back into a running speech.</para>
/// <para>The browser speaks when the runtime starts the speech: the host passes every tick's events to <see cref="Process"/>, which starts
/// the utterance at the agent's <see cref="SpeechStartedEvent"/> (the speech's own request part has begun and the balloon appears) and
/// cancels it when the speech is stopped, interrupted or paused, or the agent is unloaded. The Web Speech API has one queue per page, so
/// a new utterance or a cancellation affects the browser speech of every agent on the page (documented limitation).</para>
/// </remarks>
public sealed class BrowserSpeechProvider : ISpeechProvider, IDisposable
{
    sealed record Prepared(int Utterance, string Text, SpeechVoice? Voice, int RatePercent, int Elements);
    sealed class Active(Prepared prepared, int agentId, long requestId)
    {
        public Prepared Prepared { get; } = prepared;
        public int AgentId { get; } = agentId;
        public long RequestId { get; } = requestId;
        public double? StartedAt;
    }
    /// <summary>Prepared utterances kept until their speech starts (older ones are dropped first).</summary>
    public const int MaxPrepared = 64;
    /// <summary>Measured utterances kept per voice for the rate estimate.</summary>
    public const int MeasurementsPerVoice = 5;
    readonly object gate = new();
    readonly IBrowserBridge bridge;
    readonly Dictionary<string, Prepared> prepared = new(StringComparer.Ordinal);
    readonly Queue<string> preparedOrder = new();
    readonly Dictionary<string, List<double>> measuredMsPerElement = new(StringComparer.Ordinal);
    IReadOnlyList<SpeechVoice> voices = [];
    Active? active;
    int nextUtterance;
    long preparedCount, spoken, cancelled, ended, errors, boundaries;
    double lastMeasured;
    string status = "Browser speech not initialized.";
    bool initialized, available, disposed;

    /// <param name="pacing">The pacing options (the runtime's defaults when null); use the agents' <see cref="AgentOptions.Balloon"/>.</param>
    public BrowserSpeechProvider(IBrowserBridge bridge, BalloonOptions? pacing = null, BrowserSpeechTiming timing = BrowserSpeechTiming.Measured)
    {
        this.bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
        Pacing = pacing ?? new(); Timing = timing;
    }
    public string Name => "Browser speech synthesis (Web Speech API)";
    public BalloonOptions Pacing { get; }
    public BrowserSpeechTiming Timing { get; }
    /// <summary>False when the browser has no <c>speechSynthesis</c> (speech is then paced without audio, the runtime's fallback).</summary>
    public bool IsAvailable { get { lock (gate) return available; } }
    /// <summary>Raised when the browser's voice list changed (browsers load voices asynchronously). The host resets the agents' voice
    /// decisions so they choose again.</summary>
    public event EventHandler? VoicesChanged;
    public BrowserSpeechStatistics Statistics
    { get { lock (gate) return new(voices.Count, preparedCount, spoken, cancelled, ended, errors, boundaries, measuredMsPerElement.Count, lastMeasured, status); } }

    /// <summary>Registers for the browser's speech events and reads the voices (idempotent; after the bridge was initialized).</summary>
    public void Initialize()
    {
        lock (gate) { if (initialized || disposed) return; initialized = true; }
        bool ok = bridge.SpeechInitialize(OnBrowserEvent);
        lock (gate) { available = ok; status = ok ? "Browser speech ready." : "This browser has no speech synthesis; speech is paced without audio."; }
        RefreshVoices();
    }
    /// <summary>Reads the browser's voice list again (the default voice first).</summary>
    public IReadOnlyList<SpeechVoice> RefreshVoices()
    {
        if (!IsAvailable) return GetVoices();
        var flat = bridge.SpeechVoices();
        var list = new List<(SpeechVoice Voice, bool Default)>();
        for (int i = 0; i + 4 < flat.Length; i += 5)
            list.Add((new SpeechVoice(flat[i], flat[i + 1], flat[i + 2], SpeechVoiceGender.Unknown, "Web Speech"), flat[i + 3] == "1"));
        var ordered = list.Where(v => v.Default).Concat(list.Where(v => !v.Default)).Select(v => v.Voice).ToArray();
        lock (gate) voices = ordered;
        return ordered;
    }
    public IReadOnlyList<SpeechVoice> GetVoices() { lock (gate) return voices; }

    /// <summary>Returns the speech's timing at once (no audio; see the class remarks). The browser speaks later, when the runtime starts it.</summary>
    public Task<SpeechAudio> SynthesizeAsync(SpeechSynthesisRequest request, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (cancellation.IsCancellationRequested) return Task.FromCanceled<SpeechAudio>(cancellation);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!available) return Task.FromException<SpeechAudio>(new InvalidOperationException("This browser has no speech synthesis."));
            int elements = Math.Max(1, SpeechText.Length(request.Text));
            var p = new Prepared(++nextUtterance, request.Text, request.Voice, request.RatePercent, elements);
            var (duration, words, how) = Time(request, elements);
            string note = $"Browser speech #{p.Utterance}: the browser speaks directly (no audio data); {how}.";
            prepared[note] = p; preparedOrder.Enqueue(note); preparedCount++;
            while (preparedOrder.Count > MaxPrepared) prepared.Remove(preparedOrder.Dequeue());
            if (cancellation.CanBeCanceled) cancellation.Register(() => { lock (gate) prepared.Remove(note); });
            return Task.FromResult(new SpeechAudio(null, duration, words, [], [], request.Voice, note));
        }
    }
    (double Duration, IReadOnlyList<SpeechWordMark> Words, string How) Time(SpeechSynthesisRequest request, int elements)
    {
        string key = VoiceKey(request.Voice);
        if (Timing == BrowserSpeechTiming.Measured && measuredMsPerElement.TryGetValue(key, out var samples) && samples.Count > 0)
        {
            double perElement = samples.Average() * 100.0 / Math.Clamp(request.RatePercent, 10, 1000);
            var words = SpeechText.Words(request.Text).Select(w => new SpeechWordMark(SpeechText.Length(request.Text[..w.Start]) * perElement, w.Start, w.Length)).ToArray();
            return (Math.Max(perElement, elements * perElement), words, $"timing measured from {samples.Count} earlier utterance(s) of this voice ({perElement:0.#} ms per character), words placed by text position");
        }
        var paced = SpeechText.Paced(request.Text, Pacing);
        return (paced.Duration, paced.Words, "timing paced by the CharacterRuntime reading-time rule");
    }
    static string VoiceKey(SpeechVoice? voice) => voice?.Id ?? "";

    /// <summary>Starts and stops the browser's speech from the runtime's events (call once per tick with every event of the tick).</summary>
    public void Process(IReadOnlyList<AgentEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        foreach (var e in events)
            switch (e)
            {
                case SpeechStartedEvent s: Start(s); break;
                case SpeechEndedEvent { Completed: false } x: CancelIf(a => a.AgentId == x.AgentId && a.RequestId == x.RequestId, "stopped"); break;
                case PlaybackPausedEvent p: CancelIf(a => a.AgentId == p.AgentId, "paused (the browser cannot resume an utterance where the runtime resumes)"); break;
            }
    }
    void Start(SpeechStartedEvent s)
    {
        Prepared? p;
        lock (gate) { if (disposed || !prepared.Remove(s.Note, out p)) return; }
        // One browser voice for the page: a new speech replaces the previous utterance (as a new speech replaces a playing clip).
        if (active != null) { bridge.SpeechCancel(); lock (gate) cancelled++; }
        var a = new Active(p, s.AgentId, s.RequestId);
        active = a;
        bool ok = bridge.SpeechSpeak(p.Utterance, p.Text, p.Voice?.Id ?? "", Math.Clamp(p.RatePercent, 10, 1000) / 100.0);
        lock (gate) { if (ok) spoken++; status = ok ? $"Speaking #{p.Utterance} with {p.Voice?.Name ?? "the browser's default voice"}." : $"The browser refused utterance #{p.Utterance}."; }
        if (!ok) active = null;
    }
    void CancelIf(Func<Active, bool> match, string why)
    {
        if (active is not { } a || !match(a)) return;
        active = null;
        bridge.SpeechCancel();
        lock (gate) { cancelled++; status = $"Utterance #{a.Prepared.Utterance} {why}."; }
    }
    /// <summary>Stops the browser speech of one agent (the host calls it when the agent is unloaded or reset).</summary>
    public void Stop(int agentId) => CancelIf(a => a.AgentId == agentId, "stopped (agent unloaded)");
    /// <summary>Stops the browser speech of every agent.</summary>
    public void StopAll() => CancelIf(_ => true, "stopped");

    /// <summary>The browser's speech events (main thread): measurement of the voice's speaking rate and status.</summary>
    void OnBrowserEvent(string info, double nowMs)
    {
        var parts = info.Split('|');
        if (parts.Length < 2) return;
        string kind = parts[0];
        if (kind == "voices") { RefreshVoices(); VoicesChanged?.Invoke(this, EventArgs.Empty); return; }
        _ = int.TryParse(parts[1], out int id);
        var a = active is { } current && current.Prepared.Utterance == id ? current : null;
        lock (gate)
        {
            switch (kind)
            {
                case "start": if (a != null) a.StartedAt = nowMs; break;
                case "boundary": boundaries++; break;
                case "end":
                    ended++;
                    if (a?.StartedAt is double started && nowMs > started)
                    {
                        double ms = nowMs - started; lastMeasured = Math.Round(ms, 1);
                        // Normalized to rate 100 % so that one estimate serves every rate of the voice.
                        double perElement = ms / a.Prepared.Elements * Math.Clamp(a.Prepared.RatePercent, 10, 1000) / 100.0;
                        string key = VoiceKey(a.Prepared.Voice);
                        if (!measuredMsPerElement.TryGetValue(key, out var list)) measuredMsPerElement[key] = list = [];
                        list.Add(perElement); if (list.Count > MeasurementsPerVoice) list.RemoveAt(0);
                        status = $"Utterance #{id} ended after {ms:0} ms (measured).";
                    }
                    break;
                case "error":
                    if (parts.Length > 3 && parts[3] is "interrupted" or "canceled") break; // our own cancellation
                    errors++; status = $"Browser speech error for #{id}: {(parts.Length > 3 ? parts[3] : "unknown")}.";
                    break;
            }
        }
        if (kind is "end" or "error" && a != null && ReferenceEquals(active, a)) active = null;
    }

    public void Dispose()
    {
        lock (gate) { if (disposed) return; disposed = true; prepared.Clear(); preparedOrder.Clear(); }
        if (active != null) { active = null; try { bridge.SpeechCancel(); } catch (Exception ex) when (ex is not OutOfMemoryException) { } }
    }
}
