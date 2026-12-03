using CharacterRuntime.Core;
using CharacterRuntime.Tests;
using Xunit;

namespace CharacterRuntime.Blazor.Tests;

/// <summary>Encoded speech audio (R3, Runtime.md §16.5) through the Web Audio sink: the browser decodes it (decodeAudioData path); every
/// condition that keeps it silent is reported to the runtime, which raises at most one speech-audio error and keeps logical behavior.</summary>
public sealed class EncodedSpeechAudioTests
{
    static readonly byte[] Frames = [.. Frame(), .. Frame()];
    static byte[] Frame() { var f = new byte[36]; f[0] = 0xFF; f[1] = 0xF3; f[2] = 0x18; f[3] = 0xC4; return f; }
    static EncodedAudio Mp3(int ms = 1000) => new(Frames, EncodedAudio.Mpeg, ms);
    static void Settle(Func<bool> done)
    {
        for (int i = 0; i < 200 && !done(); i++) Thread.Sleep(5);
        Assert.True(done());
    }

    [Fact]
    public void EncodedAudioIsDecodedByTheBrowserOnceAndStartedWithTheDecodingDelay()
    {
        var bridge = new RecordingBridge();
        using var audio = new BrowserAudio(bridge);
        var sink = audio.CreateSink("speech");
        var mp3 = Mp3();
        var problems = new List<string>();
        bridge.Clock = 500;
        sink.PlayEncoded(mp3, 100, problems.Add);
        Assert.Contains("encoded 1 72B", bridge.Calls); Assert.Contains("decode 1", bridge.Calls);
        Assert.True(sink.IsPending);
        bridge.Clock = 620;                              // decoding took 120 ms
        bridge.Decode!.SetResult(true);
        Settle(() => !sink.IsPending);
        Assert.Equal((1, 0.22), bridge.Voices[sink.VoiceId]);
        // The same audio again (a resume): from the cache, started at once.
        sink.PlayEncoded(mp3, 400, problems.Add);
        Assert.Equal((1, 0.4), bridge.Voices[sink.VoiceId]);
        Assert.Equal(1, bridge.Count("decode "));
        Assert.Empty(problems);
        sink.Stop(); Assert.False(bridge.Voices.ContainsKey(sink.VoiceId));
    }

    [Fact]
    public void ADecodingFailureAndAutoplayBlockingAreReportedNotThrown()
    {
        var bridge = new RecordingBridge();
        using var audio = new BrowserAudio(bridge);
        var sink = audio.CreateSink("speech");
        var problems = new List<string>();
        sink.PlayEncoded(Mp3(), 0, problems.Add);
        bridge.Decode!.SetResult(false);
        Settle(() => problems.Count == 1);
        Assert.Contains("could not decode", problems[0]);
        bridge.State = "suspended";
        sink.PlayEncoded(Mp3(), 0, problems.Add);
        Assert.Contains("user gesture", problems[1]);
        // A stop while decoding cancels the start and reports nothing.
        bridge.State = "running"; bridge.Decode = null;
        sink.PlayEncoded(Mp3(), 0, problems.Add); sink.Stop();
        bridge.Decode!.SetResult(false);
        Thread.Sleep(50);
        Assert.Equal(2, problems.Count);
    }

    [Fact]
    public void AnAgentsEncodedSpeechGoesThroughItsSpeechVoiceAndFailsWithOneError()
    {
        var bridge = new RecordingBridge(); var clock = new ManualClock();
        using var host = new BlazorAgentHost(bridge, clock: clock);
        var agent = host.Load(RuntimeCharacter.Bytes(), "Runtime.acs", new AgentOptions { InitialVisibility = AgentVisibility.Visible, Idle = new(Enabled: false) });
        agent.Play("RestPose");
        var speak = agent.Speak("Mama papa", Mp3(800));
        var events = new List<AgentEvent>();
        agent.EventRaised += (_, e) => events.Add(e);
        clock.Set(100); host.Tick();
        Assert.Contains("decode 1", bridge.Calls);
        bridge.Decode!.SetResult(false);                 // the browser cannot decode it: reported later, at the processed time
        for (int i = 0; i < 200 && !events.Any(e => e is RuntimeErrorEvent); i++) { Thread.Sleep(5); clock.Advance(1); host.Tick(); }
        var error = Assert.Single(events.OfType<RuntimeErrorEvent>());
        Assert.Equal("speech-audio", error.Source);
        clock.Set(2000); host.Tick();
        Assert.Equal((RequestStatus.Completed, 900.0), (speak.Status, speak.EndedAtMs!.Value));   // timing from the declared duration
        Assert.Single(events.OfType<RuntimeErrorEvent>());
    }
}
