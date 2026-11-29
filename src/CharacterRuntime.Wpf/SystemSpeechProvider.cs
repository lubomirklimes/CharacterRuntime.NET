using System.IO;
using System.Speech.Synthesis;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterRuntime.Wpf;

/// <summary>
/// The Windows speech provider: SAPI 5 through System.Speech (Microsoft's .NET package). It lists the installed voices (classic SAPI
/// voices such as Microsoft David/Zira Desktop and the OneCore voices SAPI exposes), synthesizes to an in-memory 16-bit PCM WAVE stream
/// and reports word boundaries (SpeakProgress), SAPI visemes (VisemeReached, mapped by <see cref="LipSync.Shape"/>) and IPA phonemes,
/// all as offsets into the audio. Each synthesis uses its own synthesizer on a worker thread; cancellation stops it.
/// </summary>
/// <remarks>Chosen over Windows.Media.SpeechSynthesis because it reports visemes (WinRT reports words and sentences only) and needs no
/// Windows SDK target framework; see conformance/specifications/Runtime.md §16.4. Legacy SAPI 4 engines named by ACS files are not
/// available through it and are never claimed.</remarks>
public sealed class SystemSpeechProvider : ISpeechProvider
{
    IReadOnlyList<SpeechVoice>? voices;
    public string Name => "Windows SAPI 5 (System.Speech)";

    public IReadOnlyList<SpeechVoice> GetVoices()
    {
        if (voices != null) return voices;
        using var synthesizer = new SpeechSynthesizer();
        return voices = synthesizer.GetInstalledVoices().Where(v => v.Enabled).Select(v => new SpeechVoice(v.VoiceInfo.Id, v.VoiceInfo.Name, v.VoiceInfo.Culture?.Name ?? "",
            v.VoiceInfo.Gender switch { VoiceGender.Female => SpeechVoiceGender.Female, VoiceGender.Male => SpeechVoiceGender.Male, VoiceGender.Neutral => SpeechVoiceGender.Neutral, _ => SpeechVoiceGender.Unknown },
            "SAPI 5")).ToArray();
    }

    public Task<SpeechAudio> SynthesizeAsync(SpeechSynthesisRequest request, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.Run(() => Synthesize(request, cancellation), cancellation);
    }

    static SpeechAudio Synthesize(SpeechSynthesisRequest request, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        using var synthesizer = new SpeechSynthesizer();
        SpeechVoice? used = null;
        if (request.Voice != null)
        {
            var installed = synthesizer.GetInstalledVoices().FirstOrDefault(v => v.Enabled && v.VoiceInfo.Id == request.Voice.Id);
            if (installed != null) { synthesizer.SelectVoice(installed.VoiceInfo.Name); used = request.Voice; }
        }
        // SAPI rate is -10..10 (each step about ±10 %).
        synthesizer.Rate = Math.Clamp((int)Math.Round((request.RatePercent - 100) / 10.0), -10, 10);
        var words = new List<SpeechWordMark>(); var visemes = new List<VisemeCue>(); var phonemes = new List<SpeechPhoneme>();
        object gate = new();
        synthesizer.SpeakProgress += (_, e) => { lock (gate) words.Add(new(e.AudioPosition.TotalMilliseconds, e.CharacterPosition, e.CharacterCount)); };
        synthesizer.VisemeReached += (_, e) => { lock (gate) visemes.Add(new(e.AudioPosition.TotalMilliseconds, LipSync.Shape(e.Viseme))); };
        synthesizer.PhonemeReached += (_, e) => { lock (gate) phonemes.Add(new(e.AudioPosition.TotalMilliseconds, e.Duration.TotalMilliseconds, e.Phoneme)); };
        using var stream = new MemoryStream();
        synthesizer.SetOutputToWaveStream(stream);
        using var done = new ManualResetEventSlim();
        Exception? error = null;
        synthesizer.SpeakCompleted += (_, e) => { error = e.Error; done.Set(); };
        var prompt = synthesizer.SpeakAsync(request.Text);
        using (cancellation.Register(() => { try { synthesizer.SpeakAsyncCancel(prompt); } catch (InvalidOperationException) { } }))
            done.Wait(TimeSpan.FromMinutes(2));
        cancellation.ThrowIfCancellationRequested();
        if (error != null) throw new InvalidOperationException("SAPI synthesis failed: " + error.Message, error);
        synthesizer.SetOutputToNull();
        var audio = WaveAudio.Read(stream.ToArray());
        lock (gate)
            return new(audio, audio.DurationMs, words.ToArray(), visemes.ToArray(), phonemes.ToArray(),
                used ?? new SpeechVoice(synthesizer.Voice.Id, synthesizer.Voice.Name, synthesizer.Voice.Culture?.Name ?? "", SpeechVoiceGender.Unknown, "SAPI 5"));
    }
}
