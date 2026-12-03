using CharacterRuntime.Blazor;

namespace CharacterRuntime.Blazor.Tests;

/// <summary>An <see cref="IBrowserBridge"/> that records every call (no browser). Canvases attach unless listed in <see cref="Missing"/>.</summary>
sealed class RecordingBridge : IBrowserBridge
{
    public readonly List<string> Calls = [];
    public readonly Dictionary<string, byte[]> Canvas = new();
    public readonly HashSet<string> Missing = [];
    public readonly HashSet<int> Clips = [];
    public readonly Dictionary<int, (int Clip, double Offset)> Voices = new();
    public string State = "running";
    public bool SpeechAvailable = true;
    public string[] VoiceList = ["uri-a", "Voice A", "en-US", "0", "1", "uri-b", "Voice B", "cs-CZ", "1", "1"];
    public Action<double>? Frames;
    public Action<string, double>? SpeechEvents;
    public TaskCompletionSource<bool>? Decode;
    public double Clock { get; set; }
    public int Draws, Initialized;
    public bool Disposed;

    public Task InitializeAsync(CancellationToken cancellation = default) { Initialized++; return Task.CompletedTask; }
    public double Now() => Clock;
    public void StartAnimationFrames(Action<double> onFrame) { Frames = onFrame; Calls.Add("frames:start"); }
    public void StopAnimationFrames() { Frames = null; Calls.Add("frames:stop"); }
    public bool AttachCanvas(string canvasId) { Calls.Add("attach " + canvasId); return !Missing.Contains(canvasId); }
    public void DetachCanvas(string canvasId) { Calls.Add("detach " + canvasId); Canvas.Remove(canvasId); }
    public bool DrawFrame(string canvasId, int width, int height, ReadOnlySpan<byte> rgba)
    {
        if (rgba.Length != width * height * 4) throw new ArgumentException("size");
        Draws++; Canvas[canvasId] = rgba.ToArray(); Calls.Add($"draw {canvasId} {width}x{height}"); return true;
    }
    public void ClearCanvas(string canvasId) => Calls.Add("clear " + canvasId);
    public void PlaceCanvas(string canvasId, double x, double y, double width, double height, bool visible, bool pixelated)
        => Calls.Add(FormattableString.Invariant($"place {canvasId} {x:0.##},{y:0.##} {width:0.##}x{height:0.##} {(visible ? "shown" : "hidden")}{(pixelated ? " pixelated" : "")}"));
    public string AudioState() => State;
    public string AudioUnlock() { Calls.Add("audio:unlock"); if (State == "suspended") State = "running"; return State; }
    public bool AudioLoadPcm(int clipId, ReadOnlySpan<byte> pcm, int bitsPerSample, int channels, int sampleRate)
    { Calls.Add($"pcm {clipId} {pcm.Length}B {bitsPerSample}bit {channels}ch {sampleRate}Hz"); Clips.Add(clipId); return true; }
    public void AudioStoreEncoded(int clipId, ReadOnlySpan<byte> data) => Calls.Add($"encoded {clipId} {data.Length}B");
    public Task<bool> AudioDecodeAsync(int clipId) { Calls.Add($"decode {clipId}"); Clips.Add(clipId); return (Decode ??= new()).Task; }
    public bool AudioPlay(int voiceId, int clipId, double offsetSeconds)
    {
        Calls.Add(FormattableString.Invariant($"play voice {voiceId} clip {clipId} @{offsetSeconds:0.###}s"));
        if (State != "running" || !Clips.Contains(clipId)) return false;
        Voices[voiceId] = (clipId, offsetSeconds); return true;
    }
    public void AudioStop(int voiceId) { Voices.Remove(voiceId); Calls.Add($"stop voice {voiceId}"); }
    public void AudioRelease(int clipId) { Clips.Remove(clipId); Calls.Add($"release {clipId}"); }
    public void AudioClose() { Voices.Clear(); Clips.Clear(); Calls.Add("audio:close"); State = "closed"; }
    public bool SpeechInitialize(Action<string, double> onEvent) { SpeechEvents = onEvent; return SpeechAvailable; }
    public string[] SpeechVoices() => VoiceList;
    public bool SpeechSpeak(int utteranceId, string text, string voiceUri, double rate) { Calls.Add(FormattableString.Invariant($"speak {utteranceId} '{text}' {voiceUri} x{rate:0.##}")); return true; }
    public void SpeechCancel() => Calls.Add("speech:cancel");
    public double[] Memory() => [-1, -1, -1];
    public ValueTask DisposeAsync() { Disposed = true; Calls.Add("bridge:dispose"); return ValueTask.CompletedTask; }

    public int Count(string prefix) => Calls.Count(c => c.StartsWith(prefix, StringComparison.Ordinal));
}
