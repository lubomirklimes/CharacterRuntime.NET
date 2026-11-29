namespace CharacterRuntime.Blazor;

/// <summary>
/// The browser services the Blazor host uses — exactly what JavaScript is allowed to do for CharacterRuntime: forward animation-frame
/// timestamps, copy composed pixels to canvases, hold and start Web Audio buffers, and call <c>speechSynthesis</c>. Every decision (what
/// to show, when, which cue, at which offset) is made in C# before a call. <see cref="JSBrowserBridge"/> is the implementation over
/// <c>wwwroot/characterRuntime.js</c>; tests and non-browser hosts substitute their own.
/// </summary>
/// <remarks>All members are called on the browser's main thread (the thread of the Blazor renderer). Ids are assigned by C#.</remarks>
public interface IBrowserBridge : IAsyncDisposable
{
    /// <summary>Loads the JavaScript module (idempotent).</summary>
    Task InitializeAsync(CancellationToken cancellation = default);
    /// <summary>The page's monotonic time (<c>performance.now()</c>, milliseconds).</summary>
    double Now();

    // ---- animation frames ----
    /// <summary>Calls <paramref name="onFrame"/> with each <c>requestAnimationFrame</c> timestamp until <see cref="StopAnimationFrames"/>.</summary>
    void StartAnimationFrames(Action<double> onFrame);
    void StopAnimationFrames();

    // ---- canvases ----
    /// <summary>Binds the &lt;canvas&gt; element with this id (false when it is not in the document yet).</summary>
    bool AttachCanvas(string canvasId);
    void DetachCanvas(string canvasId);
    /// <summary>Copies one straight-alpha RGBA8 frame (top-down, no padding) into the canvas: one transfer per call.</summary>
    bool DrawFrame(string canvasId, int width, int height, ReadOnlySpan<byte> rgba);
    void ClearCanvas(string canvasId);
    /// <summary>Sets the canvas's CSS position and size inside its stage (CSS pixels) and whether it is shown.</summary>
    void PlaceCanvas(string canvasId, double x, double y, double width, double height, bool visible, bool pixelated);

    // ---- Web Audio ----
    /// <summary>The AudioContext state: <c>running</c>, <c>suspended</c> (waiting for a user gesture), <c>closed</c> or <c>unavailable</c>.</summary>
    string AudioState();
    /// <summary>Asks the AudioContext to resume (effective only inside a user gesture); returns the state.</summary>
    string AudioUnlock();
    /// <summary>Creates an AudioBuffer from interleaved little-endian PCM (8-bit unsigned or 16-bit signed).</summary>
    bool AudioLoadPcm(int clipId, ReadOnlySpan<byte> pcm, int bitsPerSample, int channels, int sampleRate);
    /// <summary>Keeps encoded audio (MPEG Layer-3) for <see cref="AudioDecodeAsync"/>.</summary>
    void AudioStoreEncoded(int clipId, ReadOnlySpan<byte> data);
    /// <summary>Decodes stored encoded audio with the browser's decoder (asynchronous by the Web Audio API).</summary>
    Task<bool> AudioDecodeAsync(int clipId);
    /// <summary>Starts a loaded clip on a voice at <paramref name="offsetSeconds"/>, replacing what the voice played. False when the context
    /// is not running or the clip is not loaded.</summary>
    bool AudioPlay(int voiceId, int clipId, double offsetSeconds);
    void AudioStop(int voiceId);
    void AudioRelease(int clipId);
    /// <summary>Stops every voice, releases every buffer and closes the AudioContext.</summary>
    void AudioClose();

    // ---- speech synthesis ----
    /// <summary>Registers the speech event callback: <c>kind|utteranceId|charIndex|detail</c> and the <c>performance.now()</c> time.
    /// Kinds: <c>voices</c>, <c>start</c>, <c>boundary</c>, <c>end</c>, <c>error</c>. False when the browser has no speechSynthesis.</summary>
    bool SpeechInitialize(Action<string, double> onEvent);
    /// <summary>The browser voices, flattened: voiceURI, name, lang, default (1/0), localService (1/0) per voice.</summary>
    string[] SpeechVoices();
    bool SpeechSpeak(int utteranceId, string text, string voiceUri, double rate);
    /// <summary>Cancels the browser's speech queue (the Web Speech API has one queue per page).</summary>
    void SpeechCancel();

    // ---- diagnostics ----
    /// <summary>[used JS heap, total JS heap, WebAssembly memory] in bytes; -1 where the browser does not report it.</summary>
    double[] Memory();
}
