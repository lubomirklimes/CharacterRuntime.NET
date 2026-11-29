using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterRuntime.Tests;
using Xunit;

namespace CharacterRuntime.Blazor.Tests;

/// <summary>Web Audio sink bookkeeping and the browser speech provider, over a recording bridge.</summary>
public sealed class AudioAndSpeechTests
{
    static WaveAudio Clip(int ms = 250) => WaveAudio.Read(RuntimeCharacter.Pcm(ms));
    static WaveAudio Pcm16Stereo(int frames)
    {
        var samples = new short[frames * 2];
        for (int i = 0; i < samples.Length; i++) samples[i] = (short)(i * 100);
        return WaveAudio.Read(WaveAudio.Pcm16(samples, 2, 8000));
    }

    [Fact]
    public void AClipIsLoadedOnceAndStartedAtTheRuntimeOffset()
    {
        var bridge = new RecordingBridge();
        using var audio = new BrowserAudio(bridge);
        var sink = audio.CreateSink();
        var clip = Clip();
        sink.Play(clip, 40);
        Assert.Equal(1, bridge.Count("pcm "));
        Assert.Contains("pcm 1 2000B 8bit 1ch 8000Hz", bridge.Calls);
        Assert.Equal((1, 0.04), bridge.Voices[sink.VoiceId]);
        sink.Play(clip, 0);
        Assert.Equal(1, bridge.Count("pcm "));          // cached
        Assert.Equal(2, audio.Statistics.Plays);
        Assert.Equal(1, audio.Statistics.Hits);
        sink.Stop();
        Assert.False(bridge.Voices.ContainsKey(sink.VoiceId));
        Assert.Contains("Web Audio playing PCM 8000 Hz", sink.Status);
    }

    [Fact]
    public void SixteenBitStereoPcmIsHandedOverWithItsLayout()
    {
        var bridge = new RecordingBridge();
        using var audio = new BrowserAudio(bridge);
        audio.CreateSink("speech").Play(Pcm16Stereo(80), 0);
        Assert.Contains("pcm 1 320B 16bit 2ch 8000Hz", bridge.Calls);
        Assert.True(BrowserAudio.Pcm.TryRead(Pcm16Stereo(3).ToArray(), out var pcm, out _));
        Assert.Equal(12, pcm.Data.Length);
        Assert.Equal(100, BitConverter.ToInt16(pcm.Data.Span[2..]));
        Assert.False(BrowserAudio.Pcm.TryRead([1, 2, 3], out _, out string? problem));
        Assert.NotNull(problem);
    }

    [Fact]
    public void AutoplayBlockingIsAStatusNotAnError()
    {
        var bridge = new RecordingBridge { State = "suspended" };
        using var audio = new BrowserAudio(bridge);
        var sink = audio.CreateSink();
        sink.Play(Clip(), 0);                            // must not throw
        Assert.Contains("user gesture", sink.Status);
        Assert.Equal(0, bridge.Count("play "));
        Assert.Equal(1, audio.Statistics.Skipped);
        Assert.Equal("running", audio.Unlock());
        sink.Play(Clip(), 0);
        Assert.Equal(1, audio.Statistics.Plays);
    }

    [Fact]
    public void LateCuesAreSkippedAndTheBudgetEvictsAndReleasesBuffers()
    {
        var bridge = new RecordingBridge();
        using var audio = new BrowserAudio(bridge, new BrowserAudioOptions(MaxClipBytes: 9000, MaxClips: 8));
        var sink = audio.CreateSink();
        sink.Play(Clip(250), 250);
        Assert.Contains("late", sink.Status);
        Assert.Equal(0, bridge.Count("pcm "));
        // 250 ms at 8 kHz mono = 2,000 samples = 8,000 accounted bytes: a second clip evicts the first.
        var first = Clip(250); var second = Clip(250);
        sink.Play(first, 0); sink.Play(second, 0);
        Assert.Contains("release 1", bridge.Calls);
        Assert.Equal(1, audio.Statistics.Clips);
        Assert.Equal(1, audio.Statistics.Evictions);
        Assert.True(audio.Statistics.PeakBytes <= 9000);
        sink.Play(Clip(2000), 0);                        // larger than the whole budget
        Assert.Contains("exceeds the audio budget", sink.Status);
    }

    [Fact]
    public void DisposingClosesTheContextAndSilencesTheSinks()
    {
        var bridge = new RecordingBridge();
        var audio = new BrowserAudio(bridge);
        var a = audio.CreateSink(); var b = audio.CreateSink("speech");
        a.Play(Clip(), 0);
        b.Dispose();
        Assert.Equal(1, audio.Statistics.Sinks);
        audio.Dispose();
        Assert.Contains("audio:close", bridge.Calls);
        Assert.Equal("closed", audio.State);
        Assert.Equal(0, audio.Statistics.Sinks);
        Assert.Throws<ObjectDisposedException>(() => a.Play(Clip(), 0));
        Assert.Throws<ObjectDisposedException>(() => audio.CreateSink());
        a.Stop(); a.Dispose(); audio.Dispose();          // idempotent, no bridge calls after close
        Assert.Equal(1, bridge.Count("audio:close"));
    }

    [Fact]
    public void AnAgentsSoundEffectsGoThroughItsWebAudioVoice()
    {
        var bridge = new RecordingBridge(); var clock = new ManualClock();
        using var host = new BlazorAgentHost(bridge, clock: clock);
        var agent = host.Load(RuntimeCharacter.Bytes(), "Runtime.acs", new AgentOptions { InitialVisibility = AgentVisibility.Visible, Idle = new(Enabled: false) });
        agent.Play("Chime");
        clock.Advance(16); host.Tick();
        Assert.Equal(1, host.Audio.Statistics.Plays);
        Assert.Contains(bridge.Calls, c => c.StartsWith("play voice", StringComparison.Ordinal) && c.EndsWith("@0.016s", StringComparison.Ordinal));
        agent.StopAll(); host.Tick();
        Assert.Contains(bridge.Calls, c => c.StartsWith("stop voice", StringComparison.Ordinal));
    }

    /// <summary>A RIFF/WAVE MPEG Layer-3 clip of silent MPEG-1 frames (128 kbps, 44.1 kHz, mono: 417 bytes, 1,152 samples each).</summary>
    static WaveAudio Mp3(int frames)
    {
        var frame = new byte[417]; frame[0] = 0xFF; frame[1] = 0xFB; frame[2] = 0x90; frame[3] = 0xC4;
        using var s = new MemoryStream(); using var w = new BinaryWriter(s);
        int data = frames * frame.Length;
        w.Write("RIFF"u8); w.Write(4 + 8 + 30 + 8 + data); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(30); w.Write((ushort)0x55); w.Write((ushort)1); w.Write(44100); w.Write(16000); w.Write((ushort)1); w.Write((ushort)0); w.Write((ushort)12);
        w.Write((ushort)1); w.Write(2); w.Write((ushort)417); w.Write((ushort)1); w.Write((ushort)1393);
        w.Write("data"u8); w.Write(data); for (int i = 0; i < frames; i++) w.Write(frame);
        w.Flush(); return WaveAudio.Read(s.ToArray());
    }

    [Fact]
    public void MpegClipsAreDecodedByTheBrowserAndStartWithTheDecodingDelayAdded()
    {
        var bridge = new RecordingBridge();
        using var audio = new BrowserAudio(bridge);
        var sink = audio.CreateSink();
        var clip = Mp3(40);                              // about 1,045 ms
        Assert.Equal(WavePlayableFormat.MpegLayer3, clip.PlayableFormat);
        bridge.Clock = 1000;
        sink.Play(clip, 100);
        Assert.True(sink.IsPending);
        Assert.Contains("encoded 1 16680B", bridge.Calls);
        Assert.Equal(0, bridge.Count("play "));
        bridge.Clock = 1250;                             // the browser took 250 ms to decode
        bridge.Decode!.SetResult(true);
        Settle(() => !sink.IsPending);
        Assert.Equal((1, 0.35), bridge.Voices[sink.VoiceId]);
        // A stop while decoding cancels the start.
        bridge.Decode = null; var other = Mp3(42);
        sink.Play(other, 0); sink.Stop();
        bridge.Decode!.SetResult(true);
        Thread.Sleep(50);
        Assert.False(bridge.Voices.ContainsKey(sink.VoiceId));
        // A clip the browser cannot decode is reported, not thrown.
        bridge.Decode = null; var bad = Mp3(44);
        sink.Play(bad, 0); bridge.Decode!.SetResult(false);
        Settle(() => sink.Status.Contains("could not decode"));
    }
    /// <summary>Waits for a continuation (the sink resumes on the caller's context; in the browser that is the main thread).</summary>
    static void Settle(Func<bool> done)
    {
        for (int i = 0; i < 200 && !done(); i++) Thread.Sleep(5);
        Assert.True(done());
    }

    // ---- speech ----

    static BrowserSpeechProvider Provider(RecordingBridge bridge, BrowserSpeechTiming timing = BrowserSpeechTiming.Measured)
    {
        var p = new BrowserSpeechProvider(bridge, null, timing); p.Initialize(); return p;
    }

    [Fact]
    public void VoicesComeFromTheBrowserWithTheDefaultFirst()
    {
        var bridge = new RecordingBridge();
        using var p = Provider(bridge);
        Assert.True(p.IsAvailable);
        Assert.Equal(["uri-b", "uri-a"], p.GetVoices().Select(v => v.Id));
        Assert.Equal("cs-CZ", p.GetVoices()[0].Language);
        Assert.Equal("Web Speech", p.GetVoices()[0].Provider);
        int changed = 0; p.VoicesChanged += (_, _) => changed++;
        bridge.VoiceList = ["uri-c", "Voice C", "de-DE", "0", "0"];
        bridge.SpeechEvents!("voices|0|0|", 0);
        Assert.Equal(1, changed);
        Assert.Equal("uri-c", Assert.Single(p.GetVoices()).Id);
    }

    [Fact]
    public async Task SynthesisReportsNoAudioAndTheRuntimePacingWithoutInventedMouthData()
    {
        var bridge = new RecordingBridge();
        using var p = Provider(bridge);
        string text = "Dobrý den, světe";
        var result = await p.SynthesizeAsync(new(text, p.GetVoices()[0]), CancellationToken.None);
        var paced = SpeechText.Paced(text, new BalloonOptions());
        Assert.Null(result.Audio);
        Assert.Equal(paced.Duration, result.DurationMs);
        Assert.Equal(paced.Words, result.Words);
        Assert.Empty(result.Visemes);
        Assert.Empty(result.Phonemes);
        Assert.Contains("paced", result.Note);
        Assert.Equal(0, bridge.Count("speak"));          // nothing is spoken before the runtime starts the speech
    }

    [Fact]
    public async Task TheBrowserSpeaksWhenTheRuntimeStartsTheSpeechAndStopsWithIt()
    {
        var bridge = new RecordingBridge(); var clock = new ManualClock();
        using var host = new BlazorAgentHost(bridge, clock: clock);
        await host.StartAsync();
        var agent = host.Load(RuntimeCharacter.Bytes(), "Runtime.acs", new AgentOptions { InitialVisibility = AgentVisibility.Visible, Idle = new(Enabled: false) });
        agent.SpeechEnabled = true;
        agent.Play("Greet");                               // the speech waits in the queue
        var speak = agent.Speak("Hello browser");
        host.Tick();
        Assert.Equal(0, bridge.Count("speak"));
        for (int i = 0; i < 40 && agent.SpeechState == null; i++) { clock.Advance(10); host.Tick(); }
        Assert.Equal(1, bridge.Count("speak"));
        Assert.Contains("speak 1 'Hello browser' uri-b x1", bridge.Calls);
        Assert.Equal(LipSyncSource.Approximate, agent.SpeechState!.LipSync); // the runtime's labelled fallback
        Assert.False(agent.SpeechState.HasAudio);
        Assert.Contains("the browser speaks directly", agent.SpeechAudioStatus);
        speak.Cancel(); host.Tick();
        Assert.Equal(1, bridge.Count("speech:cancel"));
        Assert.Equal(1, host.BrowserSpeech!.Statistics.Cancelled);
        // A completed speech is not cut off: the utterance ends by itself.
        agent.Speak("Again"); host.Tick();
        for (int i = 0; i < 400 && !agent.QueuedRequests.Any() && agent.ActiveRequest != null; i++) { clock.Advance(10); host.Tick(); }
        Assert.Equal(2, bridge.Count("speak"));
        Assert.Equal(1, bridge.Count("speech:cancel"));
    }

    [Fact]
    public async Task MeasuredTimingReplacesPacingAfterAnUtteranceOfTheVoiceEnded()
    {
        var bridge = new RecordingBridge();
        using var p = Provider(bridge);
        var voice = p.GetVoices()[0];
        var first = await p.SynthesizeAsync(new("abcd efgh", voice), CancellationToken.None); // 9 text elements
        p.Process([new SpeechStartedEvent(0, 1, "abcd efgh", voice.Name, LipSyncSource.Approximate, first.DurationMs, first.Note) { AgentId = 5 }]);
        bridge.SpeechEvents!("start|1|0|", 1000);
        bridge.SpeechEvents!("boundary|1|5|word", 1400);
        bridge.SpeechEvents!("end|1|0|", 1900);            // 900 ms for 9 elements = 100 ms per element
        Assert.Equal(1, p.Statistics.Boundaries);
        Assert.Equal(900, p.Statistics.LastMeasuredMs);
        var second = await p.SynthesizeAsync(new("abcd", voice, RatePercent: 200), CancellationToken.None);
        Assert.Equal(200, second.DurationMs);              // 4 elements x 100 ms at double rate
        Assert.Contains("measured", second.Note);
        var other = await p.SynthesizeAsync(new("abcd", p.GetVoices()[1]), CancellationToken.None);
        Assert.Contains("paced", other.Note);              // another voice is not measured yet
        using var paced = Provider(new RecordingBridge(), BrowserSpeechTiming.Paced);
        Assert.Contains("paced", (await paced.SynthesizeAsync(new("abcd", voice), CancellationToken.None)).Note);
    }

    [Fact]
    public async Task CancelledOrUnknownSpeechIsNeverSpokenAndPreparedUtterancesAreBounded()
    {
        var bridge = new RecordingBridge();
        using var p = Provider(bridge);
        using var cts = new CancellationTokenSource();
        var audio = await p.SynthesizeAsync(new("x", null), cts.Token);
        cts.Cancel();
        p.Process([new SpeechStartedEvent(0, 1, "x", null, LipSyncSource.Approximate, 1, audio.Note)]);
        Assert.Equal(0, bridge.Count("speak"));
        p.Process([new SpeechStartedEvent(0, 1, "x", null, LipSyncSource.Approximate, 1, "another provider's note")]);
        Assert.Equal(0, bridge.Count("speak"));
        var notes = new List<string>();
        for (int i = 0; i < BrowserSpeechProvider.MaxPrepared + 5; i++) notes.Add((await p.SynthesizeAsync(new("t" + i, null), CancellationToken.None)).Note);
        p.Process([new SpeechStartedEvent(0, 1, "t0", null, LipSyncSource.Approximate, 1, notes[0])]);
        Assert.Equal(0, bridge.Count("speak"));            // dropped (oldest first)
        p.Process([new SpeechStartedEvent(0, 1, "t", null, LipSyncSource.Approximate, 1, notes[^1])]);
        Assert.Equal(1, bridge.Count("speak"));
        await Assert.ThrowsAsync<TaskCanceledException>(() => p.SynthesizeAsync(new("x", null), new CancellationToken(true)));
    }

    [Fact]
    public async Task WithoutBrowserSpeechTheRuntimeFallsBackToPacingAndSaysWhy()
    {
        var bridge = new RecordingBridge { SpeechAvailable = false }; var clock = new ManualClock();
        using var host = new BlazorAgentHost(bridge, clock: clock);
        await host.StartAsync();
        Assert.False(host.BrowserSpeech!.IsAvailable);
        Assert.Empty(host.Speech.GetVoices());
        var agent = host.Load(RuntimeCharacter.Bytes(), "Runtime.acs", new AgentOptions { InitialVisibility = AgentVisibility.Visible, Idle = new(Enabled: false) });
        agent.SpeechEnabled = true;
        var events = new List<AgentEvent>();
        agent.Speak("No speech here"); events.AddRange(host.Tick());
        for (int i = 0; i < 400 && agent.ActiveRequest != null; i++) { clock.Advance(10); events.AddRange(host.Tick()); }
        Assert.Contains(events, e => e is SpeechEndedEvent { Completed: true });
        Assert.Equal(0, bridge.Count("speak"));
    }

    [Fact]
    public async Task PausingOrUnloadingStopsTheBrowserSpeech()
    {
        var bridge = new RecordingBridge(); var clock = new ManualClock();
        using var host = new BlazorAgentHost(bridge, clock: clock);
        await host.StartAsync();
        var agent = host.Load(RuntimeCharacter.Bytes(), "Runtime.acs", new AgentOptions { InitialVisibility = AgentVisibility.Visible, Idle = new(Enabled: false) });
        agent.SpeechEnabled = true;
        agent.Speak("One two three four five six"); host.Tick();
        Assert.Equal(1, bridge.Count("speak"));
        agent.Pause(); host.Tick();
        Assert.Equal(1, bridge.Count("speech:cancel"));
        agent.Resume(); host.Tick();
        agent.Speak("Seven eight", new SpeakOptions(Interrupt: true)); host.Tick();
        Assert.Equal(2, bridge.Count("speak"));
        host.Unload(agent);
        Assert.Equal(2, bridge.Count("speech:cancel"));
    }
}
