using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace CharacterRuntime.Blazor;

/// <summary>
/// <see cref="IBrowserBridge"/> over <c>_content/CharacterRuntime.Blazor/characterRuntime.js</c> through the .NET WebAssembly JavaScript interop
/// (<c>[JSImport]</c>, source-generated, trim- and AOT-safe). Pixels and PCM cross as memory views of the managed array: the module copies
/// them once (into the canvas ImageData or an AudioBuffer); no per-pixel or per-sample call crosses the boundary.
/// </summary>
[SupportedOSPlatform("browser")]
public sealed partial class JSBrowserBridge : IBrowserBridge
{
    const string Module = "CharacterRuntime.Blazor";
    /// <summary>The module's URL relative to the runtime's <c>_framework</c> folder (static web assets of this library).</summary>
    public const string DefaultModuleUrl = "../_content/CharacterRuntime.Blazor/characterRuntime.js";
    readonly string moduleUrl;
    Task? loading;
    bool disposed;

    public JSBrowserBridge(string? moduleUrl = null) => this.moduleUrl = moduleUrl ?? DefaultModuleUrl;

    /// <summary>A bridge when running in a browser, otherwise null (tests, server prerendering).</summary>
    public static IBrowserBridge? TryCreate(string? moduleUrl = null) => OperatingSystem.IsBrowser() ? new JSBrowserBridge(moduleUrl) : null;

    public Task InitializeAsync(CancellationToken cancellation = default) => loading ??= JSHost.ImportAsync(Module, moduleUrl, cancellation);
    public double Now() => Interop.Now();

    public void StartAnimationFrames(Action<double> onFrame) => Interop.StartFrames(onFrame);
    public void StopAnimationFrames() => Interop.StopFrames();

    public bool AttachCanvas(string canvasId) => Interop.AttachCanvas(canvasId);
    public void DetachCanvas(string canvasId) => Interop.DetachCanvas(canvasId);
    public bool DrawFrame(string canvasId, int width, int height, ReadOnlySpan<byte> rgba) => Interop.DrawFrame(canvasId, width, height, Writable(rgba));
    public void ClearCanvas(string canvasId) => Interop.ClearCanvas(canvasId);
    public void PlaceCanvas(string canvasId, double x, double y, double width, double height, bool visible, bool pixelated)
        => Interop.PlaceCanvas(canvasId, x, y, width, height, visible, pixelated);

    public string AudioState() => Interop.AudioState();
    public string AudioUnlock() => Interop.AudioUnlock();
    public bool AudioLoadPcm(int clipId, ReadOnlySpan<byte> pcm, int bitsPerSample, int channels, int sampleRate)
        => Interop.AudioLoadPcm(clipId, Writable(pcm), bitsPerSample, channels, sampleRate);
    public void AudioStoreEncoded(int clipId, ReadOnlySpan<byte> data) => Interop.AudioStoreEncoded(clipId, Writable(data));
    public Task<bool> AudioDecodeAsync(int clipId) => Interop.AudioDecode(clipId);
    public bool AudioPlay(int voiceId, int clipId, double offsetSeconds) => Interop.AudioPlay(voiceId, clipId, offsetSeconds);
    public void AudioStop(int voiceId) => Interop.AudioStop(voiceId);
    public void AudioRelease(int clipId) => Interop.AudioRelease(clipId);
    public void AudioClose() => Interop.AudioClose();

    public bool SpeechInitialize(Action<string, double> onEvent) => Interop.SpeechInitialize(onEvent);
    public string[] SpeechVoices() => Interop.SpeechVoices();
    public bool SpeechSpeak(int utteranceId, string text, string voiceUri, double rate) => Interop.SpeechSpeak(utteranceId, text, voiceUri, rate);
    public void SpeechCancel() => Interop.SpeechCancel();

    public double[] Memory() => Interop.Memory();

    /// <summary>Releases every JavaScript object of the module (frames loop, canvases, audio context and buffers, utterances).</summary>
    public ValueTask DisposeAsync()
    {
        if (disposed || loading is not { IsCompletedSuccessfully: true }) { disposed = true; return ValueTask.CompletedTask; }
        disposed = true;
        Interop.ReleaseAll();
        return ValueTask.CompletedTask;
    }

    // The module only reads these views (it copies them); the interop marshaller needs a Span.
    static Span<byte> Writable(ReadOnlySpan<byte> span) => MemoryMarshal.CreateSpan(ref MemoryMarshal.GetReference(span), span.Length);

    static partial class Interop
    {
        [JSImport("now", Module)] internal static partial double Now();
        [JSImport("startFrames", Module)] internal static partial void StartFrames([JSMarshalAs<JSType.Function<JSType.Number>>] Action<double> onFrame);
        [JSImport("stopFrames", Module)] internal static partial void StopFrames();
        [JSImport("attachCanvas", Module)] internal static partial bool AttachCanvas(string id);
        [JSImport("detachCanvas", Module)] internal static partial void DetachCanvas(string id);
        [JSImport("drawFrame", Module)] internal static partial bool DrawFrame(string id, int width, int height, [JSMarshalAs<JSType.MemoryView>] Span<byte> pixels);
        [JSImport("clearCanvas", Module)] internal static partial void ClearCanvas(string id);
        [JSImport("placeCanvas", Module)] internal static partial void PlaceCanvas(string id, double x, double y, double width, double height, bool visible, bool pixelated);
        [JSImport("audioState", Module)] internal static partial string AudioState();
        [JSImport("audioUnlock", Module)] internal static partial string AudioUnlock();
        [JSImport("audioLoadPcm", Module)] internal static partial bool AudioLoadPcm(int clipId, [JSMarshalAs<JSType.MemoryView>] Span<byte> pcm, int bits, int channels, int rate);
        [JSImport("audioStoreEncoded", Module)] internal static partial void AudioStoreEncoded(int clipId, [JSMarshalAs<JSType.MemoryView>] Span<byte> data);
        [JSImport("audioDecode", Module)] [return: JSMarshalAs<JSType.Promise<JSType.Boolean>>] internal static partial Task<bool> AudioDecode(int clipId);
        [JSImport("audioPlay", Module)] internal static partial bool AudioPlay(int voiceId, int clipId, double offsetSeconds);
        [JSImport("audioStop", Module)] internal static partial void AudioStop(int voiceId);
        [JSImport("audioRelease", Module)] internal static partial void AudioRelease(int clipId);
        [JSImport("audioClose", Module)] internal static partial void AudioClose();
        [JSImport("speechInitialize", Module)] internal static partial bool SpeechInitialize([JSMarshalAs<JSType.Function<JSType.String, JSType.Number>>] Action<string, double> onEvent);
        [JSImport("speechVoices", Module)] [return: JSMarshalAs<JSType.Array<JSType.String>>] internal static partial string[] SpeechVoices();
        [JSImport("speechSpeak", Module)] internal static partial bool SpeechSpeak(int id, string text, string voiceUri, double rate);
        [JSImport("speechCancel", Module)] internal static partial void SpeechCancel();
        [JSImport("memory", Module)] [return: JSMarshalAs<JSType.Array<JSType.Number>>] internal static partial double[] Memory();
        [JSImport("releaseAll", Module)] internal static partial void ReleaseAll();
    }
}
