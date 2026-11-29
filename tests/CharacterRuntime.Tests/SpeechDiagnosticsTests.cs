using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using Xunit;

namespace CharacterRuntime.Tests;

/// <summary>A Speak without audio is never reported as successful playback; speech progress is visible on the handle.</summary>
public sealed class SpeechDiagnosticsTests
{
    sealed class Sink : IAudioSink { public int Plays; public void Play(WaveAudio clip, double offsetMs) => Plays++; public void Stop() { } public void Dispose() { } }

    /// <summary>A mouth record whose image index is not below the character's image count is not drawn: the shape is not published in
    /// <c>CurrentFrame</c>, so composing the frame cannot fail with <c>image-index</c>.</summary>
    [Fact]
    public void AMouthRecordWhoseImageDoesNotExistIsNotDrawn()
    {
        byte[] mouths = Enumerable.Range(0, 7).SelectMany(t => CharacterRuntime.Tests.Baseline.SyntheticAcs.Mouth(t, t == 2 ? 200 : 1, 2, 2)).ToArray();   // Wide2 names image 200
        byte[] body = CharacterRuntime.Tests.Baseline.SyntheticAcs.Image(8, 6, Enumerable.Repeat((byte)1, 48).ToArray(), 0, false, false);
        byte[] mouth = CharacterRuntime.Tests.Baseline.SyntheticAcs.Image(4, 2, Enumerable.Repeat((byte)2, 8).ToArray(), 0, false, false);
        byte[] acs = CharacterRuntime.Tests.Baseline.SyntheticAcs.Build(24, 20, 0, [0x00ff00ff, 0x00102030, 0x00c04010], [],
            [new("RestPose", 2, "", [new(10, [(0, 0, 0)], Mouth: mouths)])], [body, mouth], [], new Guid("a5b2c3d4-0000-4000-8000-000000001111"));
        var clock = new ManualClock();
        using var agent = RuntimeCharacter.Agent(clock, source: new AcsCharacterSource(AcsDocument.Open(acs, "Range.acs")));
        agent.Play("RestPose");
        agent.Speak(new SpeechContent("a", null, 400, null, [new VisemeCue(0, MouthShape.Wide1), new VisemeCue(100, MouthShape.Wide2), new VisemeCue(200, MouthShape.Wide3), new VisemeCue(300, null)]));
        RuntimeCharacter.Run(agent, clock, 150);                       // 100 ms of RestPose, then 50 ms into the speech
        Assert.Equal(MouthShape.Wide1, agent.CurrentFrame.Mouth);
        Assert.NotNull(agent.ComposeFrame());
        RuntimeCharacter.Run(agent, clock, 100);                       // the Wide2 cue: its record cannot be drawn
        Assert.Null(agent.CurrentFrame.Mouth);
        Assert.NotNull(agent.ComposeFrame());                          // threw AcsFormatException(image-index) before the fix
        RuntimeCharacter.Run(agent, clock, 100);
        Assert.Equal(MouthShape.Wide3, agent.CurrentFrame.Mouth);
    }

    [Fact]
    public void SpeechAudioProblemNamesEveryCauseOfSilentSpeech()
    {
        var clock = new ManualClock(); var sink = new Sink();
        using var agent = RuntimeCharacter.Agent(clock, new AgentOptions { Speech = new FakeSpeechProvider { ProduceAudio = true }, SpeechAudio = () => sink });
        Assert.False(agent.Info.HasTts);
        Assert.Contains("Style has TTS off", agent.SpeechAudioProblem);           // the default follows the historical Style
        agent.SpeechEnabled = false; Assert.Contains("SpeechEnabled = false", agent.SpeechAudioProblem);
        agent.SpeechEnabled = true; Assert.Null(agent.SpeechAudioProblem);
        agent.SpeechProvider = null; Assert.Contains("No speech provider", agent.SpeechAudioProblem);
        using var noOutput = RuntimeCharacter.Agent(clock, new AgentOptions { Speech = new FakeSpeechProvider(), SpeechOptions = new(Enabled: true) });
        Assert.Contains("no speech audio output", noOutput.SpeechAudioProblem);
    }

    [Fact]
    public void SilentSpeechRaisesASpeechAudioEventAndSetsTheStatus()
    {
        var clock = new ManualClock(); var sink = new Sink();
        using var agent = RuntimeCharacter.Agent(clock, new AgentOptions { Speech = new FakeSpeechProvider { ProduceAudio = true }, SpeechAudio = () => sink });
        var speak = agent.Speak("hello there");
        Assert.Equal(SpeechProgress.Speaking, speak.SpeechProgress);             // nothing to synthesize; an idle agent starts at once
        var events = RuntimeCharacter.RunUntil(agent, clock, () => speak.IsTerminal);
        Assert.False(speak.SpeechHasAudio); Assert.Equal(0, sink.Plays);
        Assert.Contains(events, e => e is RuntimeErrorEvent { Source: "speech-audio" } r && r.Message.Contains("Style has TTS off"));
        Assert.StartsWith($"No speech audio for #{speak.Id}", agent.SpeechAudioStatus);
        Assert.Equal(SpeechProgress.Ended, speak.SpeechProgress);
        // Explicitly off: stated in the status and the note, but not an error.
        agent.SpeechEnabled = false;
        var off = agent.Speak("off");
        events = RuntimeCharacter.RunUntil(agent, clock, () => off.IsTerminal);
        Assert.DoesNotContain(events, e => e is RuntimeErrorEvent);
        Assert.Contains("SpeechEnabled = false", off.SpeechNote);
        // Enabled: synthesizing → ready → speaking with audio → ended.
        agent.SpeechEnabled = true;
        var on = agent.Speak("with audio");
        RuntimeCharacter.RunUntil(agent, clock, () => on.SpeechProgress == SpeechProgress.Speaking);
        Assert.True(on.SpeechHasAudio); Assert.Equal(1, sink.Plays);
        RuntimeCharacter.RunUntil(agent, clock, () => on.IsTerminal);
        Assert.Equal(SpeechProgress.Ended, on.SpeechProgress);
        // Think is silent and not a problem.
        var think = agent.Think("hmm");
        events = RuntimeCharacter.RunUntil(agent, clock, () => think.IsTerminal);
        Assert.DoesNotContain(events, e => e is RuntimeErrorEvent); Assert.Equal(1, sink.Plays);
    }
}
