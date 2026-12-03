using System.Globalization;
using CharacterRuntime.Acs;

namespace CharacterRuntime.Core;

public enum SpeechVoiceGender { Unknown, Female, Male, Neutral }

/// <summary>An installed (modern) voice of a speech provider. <see cref="Id"/> is the provider's own stable identifier; it is never
/// stored into ACS metadata.</summary>
/// <param name="Language">BCP 47 culture name, for example en-US or cs-CZ (empty when unknown).</param>
public sealed record SpeechVoice(string Id, string Name, string Language, SpeechVoiceGender Gender, string Provider);

/// <summary>A word of the spoken text: where it starts in the audio and in the text.</summary>
public readonly record struct SpeechWordMark(double OffsetMs, int TextStart, int TextLength);
/// <summary>A phoneme in IPA as reported by a provider.</summary>
public readonly record struct SpeechPhoneme(double OffsetMs, double DurationMs, string Ipa);

/// <summary>One synthesis request (provider input).</summary>
/// <param name="RatePercent">Speaking rate relative to the voice's normal rate (100 = normal).</param>
public sealed record SpeechSynthesisRequest(string Text, SpeechVoice? Voice, int RatePercent = 100);

/// <summary>Synthesized or recorded speech: audio (optional), duration and optional timing. Offsets are milliseconds from the start of
/// the audio.</summary>
/// <param name="Audio">Playable speech audio (PCM or another <see cref="WaveAudio.PlayableFormat"/>), or null for speech without audio.</param>
/// <param name="Visemes">Provider-supplied mouth timing already mapped to ACS shapes (null shape = closed/rest).</param>
public sealed record SpeechAudio(WaveAudio? Audio, double DurationMs, IReadOnlyList<SpeechWordMark> Words, IReadOnlyList<VisemeCue> Visemes,
    IReadOnlyList<SpeechPhoneme> Phonemes, SpeechVoice? Voice, string Note = "");

/// <summary>Pre-recorded speech for <see cref="CharacterAgent.Speak(SpeechContent, SpeakOptions?)"/>: the text for the balloon, the audio and
/// optional cues (word marks and mouth cues relative to the start of the audio).</summary>
public sealed record SpeechContent(string Text, WaveAudio? Audio, double? DurationMs = null, IReadOnlyList<SpeechWordMark>? Words = null,
    IReadOnlyList<VisemeCue>? Mouth = null);

/// <summary>Encoded audio that the portable runtime does not decode: recorded speech from encoded audio with a declared duration
/// (extension R3, Runtime.md §16.5; CharacterPack.md §8.1). The runtime times the speech by <see cref="DurationMs"/> only and hands the bytes
/// to the speech output (<see cref="IEncodedAudioSink"/>); decoding is a platform service and its result never changes logical behavior.
/// Immutable (the bytes are copied).</summary>
/// <remarks>Media types: <c>audio/mpeg</c> (MPEG-1/2 Layer III). WAVE audio (<c>audio/wav</c>) is decoded portably instead: it is spoken as
/// recorded speech with <see cref="WaveAudio"/> (<see cref="CharacterAgent.Speak(SpeechContent, SpeakOptions?)"/>), timed by its decoded
/// duration.</remarks>
public sealed class EncodedAudio
{
    /// <summary>The media type of MPEG Layer III audio.</summary>
    public const string Mpeg = "audio/mpeg";
    /// <summary>The longest declared duration (the speech duration limit, Runtime.md §19).</summary>
    public const int MaxDurationMs = 600_000;
    readonly byte[] data;
    /// <param name="data">The encoded bytes, as stored (copied).</param>
    /// <param name="mediaType"><see cref="Mpeg"/> (compared without regard to case); another type is misuse.</param>
    /// <param name="durationMs">The declared logical duration, 0 … <see cref="MaxDurationMs"/> milliseconds; another value is misuse.</param>
    public EncodedAudio(ReadOnlySpan<byte> data, string mediaType, int durationMs)
    {
        ArgumentNullException.ThrowIfNull(mediaType);
        if (!string.Equals(mediaType, Mpeg, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Encoded speech audio must be {Mpeg} (audio/wav is decoded portably: speak it as SpeechContent).", nameof(mediaType));
        if (durationMs is < 0 or > MaxDurationMs) throw new ArgumentOutOfRangeException(nameof(durationMs), $"The declared duration is 0 to {MaxDurationMs} ms.");
        this.data = data.ToArray(); MediaType = Mpeg; DurationMs = durationMs;
    }
    /// <summary>The encoded bytes.</summary>
    public ReadOnlyMemory<byte> Data => data;
    public int Length => data.Length;
    /// <summary>The media type in its canonical lowercase form.</summary>
    public string MediaType { get; }
    /// <summary>The declared logical duration in milliseconds: the speech's duration on every platform, whatever the decoded length.</summary>
    public int DurationMs { get; }
}

/// <summary>A speech output that can also play <see cref="EncodedAudio"/> (extension R3, Runtime.md §16.5). An output without this interface
/// cannot play encoded audio: the speech is then silent with one <c>speech-audio</c> runtime error.</summary>
public interface IEncodedAudioSink : IAudioSink
{
    /// <summary>Stops what the voice plays and starts <paramref name="audio"/> <paramref name="offsetMs"/> milliseconds into it (decoding as the
    /// platform does). Never throws for platform conditions: a problem — no decoder for the media type, a decoder error, a playback failure —
    /// is reported through <paramref name="problem"/>, during the call or later from any thread, and the voice stays silent from that point.
    /// The runtime calls <see cref="IAudioSink.Stop"/> at the end of the speech (decoded audio longer than the declared duration is cut
    /// there) and when the speech is cancelled, interrupted or paused; it restarts the audio at the logical offset on resume.</summary>
    void PlayEncoded(EncodedAudio audio, double offsetMs, Action<string> problem);
}

/// <summary>
/// The narrow, portable speech-provider contract (conformance/specifications/Runtime.md §16). A provider synthesizes text to audio with
/// whatever timing it can report. The runtime depends on no speech technology: WPF hosts use <c>CharacterRuntime.Wpf.SystemSpeechProvider</c>
/// (SAPI 5 through System.Speech), tests use <see cref="FakeSpeechProvider"/>, and future hosts can add Web Speech, AVSpeechSynthesizer
/// or a cloud service behind the same interface.
/// </summary>
public interface ISpeechProvider
{
    string Name { get; }
    /// <summary>The voices the provider can use now.</summary>
    IReadOnlyList<SpeechVoice> GetVoices();
    /// <summary>Synthesizes <paramref name="request"/>. May complete synchronously. Cancellation stops the work; the runtime treats a
    /// faulted task as a provider failure and presents the speech without audio.</summary>
    Task<SpeechAudio> SynthesizeAsync(SpeechSynthesisRequest request, CancellationToken cancellation);
}

/// <summary>Session speech settings (never written to the character's TTS metadata).</summary>
/// <param name="VoiceId">Explicit modern voice; null selects by the character's legacy language and gender.</param>
/// <param name="Enabled">Speak synthesizes audio. Null (default) follows the character's Style (<see cref="CharacterStyle.VoiceTts"/>).</param>
public sealed record SpeechOptions(string? VoiceId = null, bool? Enabled = null, int RatePercent = 100);

/// <summary>Per-call Speak settings.</summary>
/// <param name="Balloon">Show the word balloon for this call (null = the agent's <see cref="CharacterAgent.BalloonEnabled"/>).</param>
public sealed record SpeakOptions(bool? Balloon = null, bool Interrupt = false);

/// <summary>Which voice a session uses and why. <see cref="LegacyVoiceReproduced"/> is always false: CharacterRuntime never claims that a
/// historical SAPI 4 voice (engine/mode GUIDs in the ACS) is reproduced.</summary>
public sealed record SpeechVoiceDecision(SpeechVoice? Voice, string Reason, bool LegacyVoiceReproduced = false);

/// <summary>Chooses a modern voice for a character (conformance/specifications/Runtime.md §16.2).</summary>
public static class SpeechVoiceSelector
{
    /// <summary>Explicit voice when installed; otherwise the first voice matching the legacy language and gender, then the language,
    /// then the provider's first voice. The legacy engine/mode GUIDs are reported, never changed.</summary>
    public static SpeechVoiceDecision Select(IReadOnlyList<SpeechVoice> voices, TtsMetadata? legacy, string? explicitVoiceId)
    {
        ArgumentNullException.ThrowIfNull(voices);
        string legacyText = legacy == null ? "The character has no TTS metadata"
            : $"The character's TTS metadata names engine {legacy.Engine:B} mode {legacy.Mode:B}" + (legacy.Voice is { } v ? $" (language 0x{v.Language:X4}, gender {v.Gender})" : "");
        if (voices.Count == 0) return new(null, legacyText + "; no installed voice is available, so speech has no audio.");
        if (explicitVoiceId != null)
        {
            var chosen = voices.FirstOrDefault(v => v.Id.Equals(explicitVoiceId, StringComparison.OrdinalIgnoreCase));
            if (chosen != null) return new(chosen, $"Host-selected voice '{chosen.Name}'. {legacyText}; it is kept unchanged and not reproduced.");
            var first = voices[0];
            return new(first, $"Host-selected voice '{explicitVoiceId}' is not installed; using '{first.Name}'. {legacyText}; it is kept unchanged and not reproduced.");
        }
        string? language = legacy?.Voice is { } lv ? Culture(lv.Language) : null;
        var gender = legacy?.Voice?.Gender switch { 1 => SpeechVoiceGender.Female, 2 => SpeechVoiceGender.Male, _ => SpeechVoiceGender.Unknown };
        bool SameLanguage(SpeechVoice v) => language != null && v.Language.Equals(language, StringComparison.OrdinalIgnoreCase);
        bool SameBase(SpeechVoice v) => language != null && v.Language.Split('-')[0].Equals(language.Split('-')[0], StringComparison.OrdinalIgnoreCase);
        var pick = voices.FirstOrDefault(v => SameLanguage(v) && gender != SpeechVoiceGender.Unknown && v.Gender == gender)
            ?? voices.FirstOrDefault(SameLanguage) ?? voices.FirstOrDefault(SameBase);
        if (pick != null)
            return new(pick, $"{legacyText}, which CharacterRuntime does not provide; using installed voice '{pick.Name}' ({pick.Language}, {pick.Gender}) chosen by language{(pick.Gender == gender && gender != SpeechVoiceGender.Unknown ? " and gender" : "")}.");
        return new(voices[0], $"{legacyText}; no installed voice matches {(language ?? "its language")}, using '{voices[0].Name}' ({voices[0].Language}).");
    }

    /// <summary>The culture name of a Windows LANGID (empty when unknown). Common identifiers are tabulated so that hosts with invariant
    /// globalization (browser) give the same answer.</summary>
    public static string Culture(ushort langId)
    {
        string? known = langId switch
        {
            0x0409 => "en-US", 0x0809 => "en-GB", 0x0405 => "cs-CZ", 0x0407 => "de-DE", 0x040C => "fr-FR", 0x0410 => "it-IT", 0x0C0A => "es-ES",
            0x040A => "es-ES", 0x0411 => "ja-JP", 0x0412 => "ko-KR", 0x0404 => "zh-TW", 0x0804 => "zh-CN", 0x0416 => "pt-BR", 0x0816 => "pt-PT",
            0x0413 => "nl-NL", 0x0419 => "ru-RU", 0x0415 => "pl-PL", 0x041B => "sk-SK", 0x0406 => "da-DK", 0x041D => "sv-SE", 0x0414 => "nb-NO",
            0x040B => "fi-FI", 0x040E => "hu-HU", 0x0408 => "el-GR", 0x041F => "tr-TR", 0x040D => "he-IL", 0x0401 => "ar-SA", _ => null,
        };
        if (known != null) return known;
        try { return CultureInfo.GetCultureInfo(langId).Name; } catch (CultureNotFoundException) { return ""; } catch (ArgumentException) { return ""; }
    }
}

/// <summary>
/// Deterministic speech provider for automated tests and headless hosts: fixed per-character timing, word marks, optional mouth cues or
/// phonemes, and optional silent PCM audio. Synthesis completes synchronously unless <see cref="Latency"/> is set.
/// </summary>
public sealed class FakeSpeechProvider : ISpeechProvider
{
    public static readonly SpeechVoice English = new("fake-en-US-female", "Fake English", "en-US", SpeechVoiceGender.Female, "Fake");
    public static readonly SpeechVoice Czech = new("fake-cs-CZ-male", "Fake Czech", "cs-CZ", SpeechVoiceGender.Male, "Fake");
    readonly List<SpeechSynthesisRequest> requests = [];
    public string Name => "Fake";
    public IReadOnlyList<SpeechVoice> Voices { get; init; } = [English, Czech];
    /// <summary>Milliseconds of speech per text element (letters, digits, punctuation, spaces).</summary>
    public double CharacterMs { get; init; } = 60;
    /// <summary>Report mouth cues (as a viseme-capable provider would).</summary>
    public bool ReportVisemes { get; init; } = true;
    /// <summary>Produce silent 8 kHz PCM audio of the speech duration (to exercise the audio path).</summary>
    public bool ProduceAudio { get; init; }
    /// <summary>When set, synthesis completes only when this task completes (simulates a slow provider).</summary>
    public Task? Latency { get; init; }
    /// <summary>When set, synthesis fails with this message.</summary>
    public string? Failure { get; init; }
    public IReadOnlyList<SpeechSynthesisRequest> Requests { get { lock (requests) return requests.ToArray(); } }
    public IReadOnlyList<SpeechVoice> GetVoices() => Voices;

    public Task<SpeechAudio> SynthesizeAsync(SpeechSynthesisRequest request, CancellationToken cancellation)
    {
        lock (requests) requests.Add(request);
        if (Latency != null) return Delayed(request, cancellation);
        return Failure != null ? Task.FromException<SpeechAudio>(new InvalidOperationException(Failure)) : Task.FromResult(Synthesize(request));
    }
    async Task<SpeechAudio> Delayed(SpeechSynthesisRequest request, CancellationToken cancellation)
    {
        await Latency!.WaitAsync(cancellation).ConfigureAwait(false);
        if (Failure != null) throw new InvalidOperationException(Failure);
        return Synthesize(request);
    }
    SpeechAudio Synthesize(SpeechSynthesisRequest request)
    {
        double scale = 100.0 / Math.Clamp(request.RatePercent, 10, 1000);
        var words = SpeechText.Words(request.Text);
        var marks = words.Select(w => new SpeechWordMark(w.Start * CharacterMs * scale, w.Start, w.Length)).ToArray();
        double duration = Math.Max(CharacterMs * scale, SpeechText.Length(request.Text) * CharacterMs * scale);
        var mouth = ReportVisemes ? LipSync.Approximate(request.Text, marks, duration) : [];
        WaveAudio? audio = ProduceAudio ? Silence(duration) : null;
        return new(audio, audio?.DurationMs ?? duration, marks, mouth, [], request.Voice);
    }
    static WaveAudio Silence(double durationMs)
    {
        int samples = (int)Math.Ceiling(Math.Min(durationMs, 60_000) * 8);
        var bytes = new byte[44 + samples];
        void U32(int at, uint v) { bytes[at] = (byte)v; bytes[at + 1] = (byte)(v >> 8); bytes[at + 2] = (byte)(v >> 16); bytes[at + 3] = (byte)(v >> 24); }
        void U16(int at, ushort v) { bytes[at] = (byte)v; bytes[at + 1] = (byte)(v >> 8); }
        "RIFF"u8.CopyTo(bytes); U32(4, (uint)(36 + samples)); "WAVE"u8.CopyTo(bytes.AsSpan(8)); "fmt "u8.CopyTo(bytes.AsSpan(12)); U32(16, 16);
        U16(20, 1); U16(22, 1); U32(24, 8000); U32(28, 8000); U16(32, 1); U16(34, 8); "data"u8.CopyTo(bytes.AsSpan(36)); U32(40, (uint)samples);
        bytes.AsSpan(44).Fill(0x80);
        return WaveAudio.Read(bytes);
    }
}

/// <summary>Text segmentation shared by pacing, balloons and approximate lip-sync: words are maximal runs of non-whitespace text
/// elements (grapheme clusters, so Czech diacritics and other combining sequences count once).</summary>
public static class SpeechText
{
    public readonly record struct Word(int Start, int Length);
    /// <summary>Text elements (user-perceived characters) of <paramref name="text"/>.</summary>
    public static int Length(string text) => new StringInfo(text).LengthInTextElements;
    public static IReadOnlyList<Word> Words(string text)
    {
        var words = new List<Word>(); int start = -1;
        for (int i = 0; i <= text.Length; i++)
        {
            bool space = i == text.Length || char.IsWhiteSpace(text[i]);
            if (!space && start < 0) start = i;
            else if (space && start >= 0) { words.Add(new(start, i - start)); start = -1; }
        }
        return words;
    }
    /// <summary>The runtime's reading-time pacing (CharacterRuntime behavior, conformance/specifications/Runtime.md §14): each word starts after the
    /// previous words' <see cref="BalloonOptions.WordMs"/> + <see cref="BalloonOptions.CharacterMs"/> per text element; the duration is at
    /// least <see cref="BalloonOptions.MinimumMs"/>. This is the timing of Think and of every Speak without speech timing; public so that providers that speak directly without audio (browser speech synthesis) report exactly this documented fallback.</summary>
    public static (double Duration, IReadOnlyList<SpeechWordMark> Words) Paced(string text, BalloonOptions options)
    {
        ArgumentNullException.ThrowIfNull(text); ArgumentNullException.ThrowIfNull(options);
        var marks = new List<SpeechWordMark>(); double t = 0;
        foreach (var w in Words(text)) { marks.Add(new(t, w.Start, w.Length)); t += options.WordMs + options.CharacterMs * Length(text.Substring(w.Start, w.Length)); }
        return (Math.Max(options.MinimumMs, t), marks);
    }
}
