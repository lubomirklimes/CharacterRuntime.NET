using System.Buffers.Binary;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterRuntime.Blazor;

/// <summary>Budget of the Web Audio clip cache shared by every sink of one <see cref="BrowserAudio"/>.</summary>
/// <param name="MaxClipBytes">Accounted bytes of decoded AudioBuffers kept in the page (32-bit float samples × channels).</param>
/// <param name="MaxClips">AudioBuffers kept.</param>
public sealed record BrowserAudioOptions(long MaxClipBytes = 48L * 1024 * 1024, int MaxClips = 512);

/// <summary>Counters of a <see cref="BrowserAudio"/> (snapshot).</summary>
public readonly record struct BrowserAudioStatistics(int Clips, long Bytes, long PeakBytes, long BudgetBytes, long Loads, long Hits, long Evictions,
    long Plays, long Skipped, int Sinks);

/// <summary>
/// The page's Web Audio output: one AudioContext (created by the module on the first user gesture, the browser autoplay rule), a bounded
/// cache of AudioBuffers keyed by the runtime's immutable <see cref="WaveAudio"/> clips, and the voices of its <see cref="WebAudioSink"/>s.
/// The C# side decides everything — which clip, which voice, at which offset; the module only creates buffers, starts and stops them.
/// </summary>
/// <remarks>PCM clips (stored 8/16-bit PCM and the 16-bit PCM the runtime decodes from ADPCM, G.711 and float) are converted in the module
/// from one memory view, synchronously, so a cue starts in the frame it is due. MPEG Layer-3 clips are decoded by the browser
/// (<c>decodeAudioData</c>, asynchronous): their start is delayed by the decoding time, which the sink adds to the offset so the sound stays
/// aligned with the runtime clock. Evicting a clip releases the page's buffer; a voice that is playing it keeps it until it ends.</remarks>
public sealed class BrowserAudio : IDisposable
{
    sealed class Clip(int id, object audio, long cost)
    {
        public int Id { get; } = id;
        /// <summary>The cache key: a <see cref="WaveAudio"/> clip or an <see cref="EncodedAudio"/> speech (both immutable).</summary>
        public object Audio { get; } = audio;
        public long Cost { get; } = cost;
        public Task<bool>? Decoding;
        public bool Failed;
    }
    readonly IBrowserBridge bridge;
    readonly Action<string>? report;
    readonly Dictionary<object, LinkedListNode<Clip>> clips = new(ReferenceEqualityComparer.Instance);
    readonly LinkedList<Clip> order = new(); // first = most recently used
    readonly List<WebAudioSink> sinks = [];
    long bytes, peak, loads, hits, evictions, plays, skipped;
    int nextClip, nextVoice;
    bool disposed;

    public BrowserAudio(IBrowserBridge bridge, BrowserAudioOptions? options = null, Action<string>? report = null)
    {
        this.bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
        Options = options ?? new();
        if (Options.MaxClipBytes < 0 || Options.MaxClips < 1) throw new ArgumentOutOfRangeException(nameof(options));
        this.report = report;
    }
    public BrowserAudioOptions Options { get; }
    /// <summary>The AudioContext state: <c>running</c>; <c>suspended</c> until a user gesture on the page; <c>closed</c>; <c>unavailable</c>.</summary>
    public string State => disposed ? "closed" : bridge.AudioState();
    /// <summary>True when sounds can be heard now.</summary>
    public bool IsRunning => State == "running";
    /// <summary>Asks the browser to resume audio; call it from a user gesture handler (a click). Returns the state.</summary>
    public string Unlock() => disposed ? "closed" : bridge.AudioUnlock();
    public BrowserAudioStatistics Statistics => new(clips.Count, bytes, peak, Options.MaxClipBytes, loads, hits, evictions, plays, skipped, sinks.Count);

    /// <summary>A new voice (an <see cref="IAudioSink"/>): one for each agent's effects and one for its speech.</summary>
    public WebAudioSink CreateSink(string role = "effects")
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var sink = new WebAudioSink(this, ++nextVoice, role);
        sinks.Add(sink);
        return sink;
    }
    internal IBrowserBridge Bridge => bridge;
    internal void Report(string status) => report?.Invoke(status);
    internal void Played() => plays++;
    internal void Skip() => skipped++;
    internal void Removed(WebAudioSink sink) => sinks.Remove(sink);
    internal bool Disposed => disposed;

    /// <summary>The page buffer of a clip: loaded now (PCM), being decoded (MPEG Layer-3), or failed.</summary>
    internal (int Id, Task<bool>? Pending, string? Problem) Ensure(WaveAudio clip)
    {
        if (clips.TryGetValue(clip, out var node))
        {
            hits++; order.Remove(node); order.AddFirst(node);
            var c = node.Value;
            return c.Failed ? (c.Id, null, "the browser could not decode this clip") : (c.Id, c.Decoding is { IsCompleted: false } d ? d : null, null);
        }
        long cost = Cost(clip);
        if (cost > Options.MaxClipBytes) return (0, null, $"clip of {cost / 1024} KiB exceeds the audio budget");
        while ((bytes + cost > Options.MaxClipBytes || clips.Count >= Options.MaxClips) && order.Last is { } last) Evict(last);
        var entry = new Clip(++nextClip, clip, cost);
        loads++;
        if (clip.PlayableFormat == WavePlayableFormat.MpegLayer3)
        {
            bridge.AudioStoreEncoded(entry.Id, clip.ToArray());
            entry.Decoding = bridge.AudioDecodeAsync(entry.Id);
            entry.Decoding.ContinueWith(t => entry.Failed = !t.IsCompletedSuccessfully || !t.Result, TaskScheduler.Default);
        }
        else if (Pcm.TryRead(clip.ToArray(), out var pcm, out string? problem))
        {
            if (!bridge.AudioLoadPcm(entry.Id, pcm.Data.Span, pcm.Bits, pcm.Channels, pcm.Rate)) entry.Failed = true;
        }
        else return (0, null, problem);
        var added = order.AddFirst(entry); clips.Add(clip, added);
        bytes += cost; if (bytes > peak) peak = bytes;
        return entry.Failed ? (entry.Id, null, "the browser could not create an audio buffer") : (entry.Id, entry.Decoding, null);
    }
    /// <summary>The page buffer of encoded speech audio (R3, Runtime.md §16.5): decoded by the browser (<c>decodeAudioData</c>,
    /// asynchronous). Its decoded size is unknown until then; it is accounted as 48 kHz stereo for the declared duration.</summary>
    internal (int Id, Task<bool>? Pending, string? Problem) Ensure(EncodedAudio encoded)
    {
        if (clips.TryGetValue(encoded, out var node))
        {
            hits++; order.Remove(node); order.AddFirst(node);
            var c = node.Value;
            return c.Failed ? (c.Id, null, "the browser could not decode this audio") : (c.Id, c.Decoding is { IsCompleted: false } d ? d : null, null);
        }
        long cost = (long)Math.Ceiling(encoded.DurationMs / 1000.0 * 48_000) * 2 * 4;
        if (cost > Options.MaxClipBytes) return (0, null, $"audio of {cost / 1024} KiB exceeds the audio budget");
        while ((bytes + cost > Options.MaxClipBytes || clips.Count >= Options.MaxClips) && order.Last is { } last) Evict(last);
        var entry = new Clip(++nextClip, encoded, cost);
        loads++;
        bridge.AudioStoreEncoded(entry.Id, encoded.Data.ToArray());
        entry.Decoding = bridge.AudioDecodeAsync(entry.Id);
        entry.Decoding.ContinueWith(t => entry.Failed = !t.IsCompletedSuccessfully || !t.Result, TaskScheduler.Default);
        clips.Add(encoded, order.AddFirst(entry));
        bytes += cost; if (bytes > peak) peak = bytes;
        return (entry.Id, entry.Decoding, null);
    }
    void Evict(LinkedListNode<Clip> node)
    {
        order.Remove(node); clips.Remove(node.Value.Audio); bytes -= node.Value.Cost; evictions++;
        bridge.AudioRelease(node.Value.Id);
    }
    /// <summary>Accounted size of a clip's AudioBuffer: samples × channels × 4 (Web Audio stores 32-bit floats).</summary>
    internal static long Cost(WaveAudio clip) => (long)Math.Ceiling(clip.DurationMs / 1000.0 * clip.SampleRate) * Math.Max(1, clip.Channels) * 4;

    /// <summary>Releases every buffer and closes the AudioContext; the sinks become silent.</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var sink in sinks.ToArray()) sink.Dispose();
        clips.Clear(); order.Clear(); bytes = 0;
        try { bridge.AudioClose(); } catch (Exception ex) when (ex is not OutOfMemoryException) { report?.Invoke("Audio close failed: " + ex.Message); }
    }

    /// <summary>Interleaved little-endian PCM of a RIFF/WAVE clip (the playable bytes of a <see cref="WavePlayableFormat.PcmWave"/> clip).</summary>
    internal readonly record struct Pcm(ReadOnlyMemory<byte> Data, int Bits, int Channels, int Rate)
    {
        public static bool TryRead(byte[] wave, out Pcm pcm, out string? problem)
        {
            pcm = default; problem = null;
            int bits = 0, channels = 0, rate = 0, tag = 0;
            if (wave.Length < 12) { problem = "truncated WAVE"; return false; }
            for (int p = 12; p + 8 <= wave.Length;)
            {
                uint size = BinaryPrimitives.ReadUInt32LittleEndian(wave.AsSpan(p + 4));
                int body = p + 8; long next = body + (long)size + (size & 1);
                if (body + (long)size > wave.Length) { problem = "truncated WAVE chunk"; return false; }
                var id = wave.AsSpan(p, 4);
                if (id.SequenceEqual("fmt "u8) && size >= 16)
                {
                    tag = BinaryPrimitives.ReadUInt16LittleEndian(wave.AsSpan(body)); channels = BinaryPrimitives.ReadUInt16LittleEndian(wave.AsSpan(body + 2));
                    rate = (int)BinaryPrimitives.ReadUInt32LittleEndian(wave.AsSpan(body + 4)); bits = BinaryPrimitives.ReadUInt16LittleEndian(wave.AsSpan(body + 14));
                }
                else if (id.SequenceEqual("data"u8))
                {
                    if (tag != 1 || bits is not (8 or 16) || channels < 1 || rate < 1) { problem = $"PCM {bits}-bit, {channels} channel(s) is not playable here"; return false; }
                    pcm = new(wave.AsMemory(body, (int)size), bits, channels, rate);
                    return true;
                }
                p = (int)next;
            }
            problem = "no WAVE data chunk"; return false;
        }
    }
}

/// <summary>
/// One Web Audio voice for <see cref="AudioEventPlayer"/> (sound effects) or for an agent's speech: <see cref="Play"/> stops the voice and
/// starts the clip at the runtime's offset; <see cref="Stop"/> stops it (and cancels a start that waits for decoding). Never throws for
/// platform conditions: autoplay blocking, a missing decoder or an unsupported clip is reported in <see cref="Status"/> and the cue is skipped.
/// </summary>
public sealed class WebAudioSink : IEncodedAudioSink
{
    readonly BrowserAudio audio;
    long generation;
    bool disposed;

    internal WebAudioSink(BrowserAudio audio, int voiceId, string role) { this.audio = audio; VoiceId = voiceId; Role = role; }
    public int VoiceId { get; }
    /// <summary>"effects" or "speech" (diagnostics).</summary>
    public string Role { get; }
    /// <summary>What happened to the latest cue.</summary>
    public string Status { get; private set; } = "No sound yet.";
    /// <summary>True while a start waits for the browser to decode the clip. It turns false only after the start was issued or the cue
    /// skipped, so a host on another thread that sees false also sees the outcome.</summary>
    public bool IsPending { get => Volatile.Read(ref isPending); private set => Volatile.Write(ref isPending, value); }
    bool isPending;

    public void Play(WaveAudio clip, double offsetMs)
    {
        ArgumentNullException.ThrowIfNull(clip);
        ObjectDisposedException.ThrowIf(disposed, this);
        Stop();
        if (!double.IsFinite(offsetMs) || offsetMs < 0) offsetMs = 0;
        if (offsetMs >= clip.DurationMs) { Skip($"{Role}: cue skipped, it is {offsetMs:0} ms late (clip {clip.DurationMs:0} ms)."); return; }
        string state = audio.State;
        if (state != "running")
        {
            Skip(state == "suspended" ? $"{Role}: audio is waiting for a user gesture (browser autoplay policy); click or press a key on the page to enable sound. Cue skipped."
                : $"{Role}: Web Audio is {state}; cue skipped.");
            return;
        }
        var (id, pending, problem) = audio.Ensure(clip);
        if (problem != null) { Skip($"{Role}: {clip.CodecName} {clip.SampleRate} Hz not played: {problem}."); return; }
        if (pending == null) { Start(id, clip, offsetMs); return; }
        long token = generation; double requested = audio.Bridge.Now(); IsPending = true;
        pending.ContinueWith(t =>
        {
            if (token != generation || disposed || audio.Disposed) return;
            if (!t.IsCompletedSuccessfully || !t.Result) Skip($"{Role}: the browser could not decode {clip.CodecName}; cue skipped.");
            else
            {
                // The decoding delay is added so the sound stays where the runtime clock is (as the Windows sink does for MediaOpened).
                double offset = offsetMs + Math.Max(0, audio.Bridge.Now() - requested);
                if (offset >= clip.DurationMs) Skip($"{Role}: decoded too late ({offset:0} ms); cue skipped.");
                else Start(id, clip, offset);
            }
            IsPending = false;
        }, CurrentScheduler());
    }
    void Start(int id, WaveAudio clip, double offsetMs)
        => Start(id, $"{clip.CodecName}{(clip.IsDecoded ? " (decoded to 16-bit PCM)" : clip.PlayableFormat == WavePlayableFormat.MpegLayer3 ? " (browser MPEG decoder)" : "")} {clip.SampleRate} Hz", offsetMs);
    bool Start(int id, string what, double offsetMs)
    {
        if (audio.Bridge.AudioPlay(VoiceId, id, offsetMs / 1000.0))
        {
            audio.Played();
            Status = $"{Role}: Web Audio playing {what} from {offsetMs:0} ms.";
            audio.Report(Status);
            return true;
        }
        Skip($"{Role}: Web Audio refused the start (context {audio.State}); cue skipped.");
        return false;
    }

    /// <summary>Encoded speech (R3, Runtime.md §16.5): the browser decodes it (<c>decodeAudioData</c>); the start waits for the decoding and
    /// adds its delay to the offset, as for MPEG clips. Every condition that keeps it silent goes to <paramref name="problem"/> (the runtime
    /// raises at most one <c>speech-audio</c> error per speech); the runtime stops the voice at the speech end, so longer audio is cut there.</summary>
    public void PlayEncoded(EncodedAudio encoded, double offsetMs, Action<string> problem)
    {
        ArgumentNullException.ThrowIfNull(encoded); ArgumentNullException.ThrowIfNull(problem);
        ObjectDisposedException.ThrowIf(disposed, this);
        Stop();
        if (!double.IsFinite(offsetMs) || offsetMs < 0) offsetMs = 0;
        void Fail(string status) { Skip(status); problem(status); }
        string state = audio.State;
        if (state != "running")
        {
            Fail(state == "suspended" ? $"{Role}: audio is waiting for a user gesture (browser autoplay policy); speech audio skipped." : $"{Role}: Web Audio is {state}; speech audio skipped.");
            return;
        }
        var (id, pending, trouble) = audio.Ensure(encoded);
        string what = $"{encoded.MediaType} (browser decoder, declared {encoded.DurationMs} ms)";
        if (trouble != null) { Fail($"{Role}: {encoded.MediaType} not played: {trouble}."); return; }
        if (pending == null) { if (!Start(id, what, offsetMs)) problem(Status); return; }
        long token = generation; double requested = audio.Bridge.Now(); IsPending = true;
        pending.ContinueWith(t =>
        {
            if (token != generation || disposed || audio.Disposed) return;
            if (!t.IsCompletedSuccessfully || !t.Result) Fail($"{Role}: the browser could not decode {encoded.MediaType}; speech audio skipped.");
            else
            {
                double offset = offsetMs + Math.Max(0, audio.Bridge.Now() - requested);
                if (offset >= encoded.DurationMs) Skip($"{Role}: decoded too late ({offset:0} ms); speech audio skipped.");
                else if (!Start(id, what, offset)) problem(Status);
            }
            IsPending = false;
        }, CurrentScheduler());
    }
    void Skip(string status) { audio.Skip(); Status = status; audio.Report(status); }
    /// <summary>The renderer's context in Blazor (continuations stay on the browser main thread); the default scheduler elsewhere.</summary>
    static TaskScheduler CurrentScheduler() => SynchronizationContext.Current != null ? TaskScheduler.FromCurrentSynchronizationContext() : TaskScheduler.Default;

    public void Stop()
    {
        generation++; IsPending = false;
        if (disposed || audio.Disposed) return;
        audio.Bridge.AudioStop(VoiceId);
    }
    /// <summary>Stops the voice. Buffers belong to the shared cache of <see cref="BrowserAudio"/>. Idempotent.</summary>
    public void Dispose()
    {
        if (disposed) return;
        Stop(); disposed = true; audio.Removed(this);
    }
}


