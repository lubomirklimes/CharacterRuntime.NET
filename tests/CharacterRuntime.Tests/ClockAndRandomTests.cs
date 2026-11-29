using System.Text.Json;
using CharacterRuntime.Core;
using Xunit;
using static CharacterRuntime.Tests.RuntimeCharacter;

namespace CharacterRuntime.Tests;

/// <summary>RT-1: the specified generator, the clock contract and typed events.</summary>
public sealed class ClockAndRandomTests
{
    static JsonElement Vectors() => JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "RandomVectors.json"))).RootElement.GetProperty("random");

    [Fact]
    public void GeneratorMatchesTheIndependentlyComputedVectors()
    {
        var v = Vectors(); ulong state = 0;
        foreach (var expected in v.GetProperty("splitmix64FromZero").EnumerateArray())
            Assert.Equal(ulong.Parse(expected.GetString()!), AgentRandom.SplitMix64(ref state));
        ulong fromZero = 0; Assert.Equal(0xE220A8397B1DCDAFUL, AgentRandom.SplitMix64(ref fromZero)); // the widely published first output
        foreach (var seed in v.GetProperty("seeds").EnumerateArray())
        {
            long s = long.Parse(seed.GetProperty("seed").GetString()!);
            var g = new AgentRandom(s);
            Assert.Equal(seed.GetProperty("state").EnumerateArray().Select(e => e.GetUInt32()), new[] { g.State.S0, g.State.S1, g.State.S2, g.State.S3 });
            Assert.Equal(seed.GetProperty("nextUInt32").EnumerateArray().Select(e => e.GetUInt32()), Enumerable.Range(0, 8).Select(_ => g.NextUInt32()));
            g = new AgentRandom(s);
            Assert.Equal(seed.GetProperty("nextPercent").EnumerateArray().Select(e => e.GetInt32()), Enumerable.Range(0, 16).Select(_ => g.NextPercent()));
            g = new AgentRandom(s);
            foreach (var pair in seed.GetProperty("nextInt").EnumerateArray())
                Assert.Equal(pair[1].GetInt32(), g.NextInt(pair[0].GetInt32()));
        }
    }

    [Fact]
    public void BoundedSamplingIsExactRejection()
    {
        // 2^32 mod 3 = 1: the single word 0 is rejected, everything else maps r mod 3.
        var g = new AgentRandom(9); var copy = new AgentRandom(9);
        for (int i = 0; i < 1000; i++)
        {
            int sample = g.NextInt(3); uint word;
            do word = copy.NextUInt32(); while (word < 1);
            Assert.Equal((int)(word % 3), sample);
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => g.NextInt(0));
        Assert.Equal(0, g.NextInt(1));
    }
    sealed class Scripted(params int[] values) : IRandomSource
    {
        int next;
        public int NextPercent() => values[next++ % values.Length];
    }

    [Fact]
    public void ScriptedSourcesRejectOnlyTheBiasedTail()
    {
        IRandomSource s = new Scripted(99, 98, 97, 5); // bound 7: limit = 98 → 99 and 98 are rejected, 97 % 7 = 6
        Assert.Equal(6, s.NextInt(7));
        Assert.Equal(5 % 7, s.NextInt(7));
    }

    [Fact]
    public void ManualClockIsMonotonicAndSystemClockNeverDecreases()
    {
        var clock = new ManualClock(5); clock.Advance(10); Assert.Equal(15, clock.NowMs);
        Assert.Throws<ArgumentOutOfRangeException>(() => clock.Set(14));
        Assert.Throws<ArgumentOutOfRangeException>(() => clock.Advance(-1));
        var system = new SystemClock(); double last = system.NowMs;
        for (int i = 0; i < 1000; i++) { double t = system.NowMs; Assert.True(t >= last); last = t; }
    }

    [Fact]
    public void FractionalStartTimesDoNotAccumulateRoundingError()
    {
        // 10,000 frames of 100 ms started at 0.1 ms: each deadline is exactly anchor + integer offset.
        var s = new AnimationScheduler([new PlaybackAnimation("A", 2, "", Enumerable.Repeat(new BranchFrame(100, -1, []), 10_000).ToArray())]);
        var list = new List<AnimationEvent>(); s.Request("A", 0.1);
        for (int t = 1000; t <= 1_001_000; t += 1000) { s.Update(t); list.AddRange(s.DrainEvents().Where(e => e.Kind == "frame")); }
        var frames = list.ToArray();
        Assert.Equal(10_000, frames.Length);
        for (int i = 0; i < frames.Length; i++) Assert.Equal(0.1 + i * 100L, frames[i].TimeMs);
    }

    [Fact]
    public void RuntimeTraceDoesNotDependOnHostTickRateOrLateTicks()
    {
        string Trace(double step)
        {
            var clock = new ManualClock();
            using var agent = Agent(clock, new() { Speech = new FakeSpeechProvider(), Idle = new(Enabled: true, FirstDelayMs: 700, IntervalMs: 300, PlaysBeforeNextLevel: 2), Seed = 3 }, idle: true);
            agent.SpeechEnabled = true; agent.BalloonEnabled = true;
            var all = new List<AgentEvent>(agent.Advance());
            agent.Play("Greet"); agent.MoveTo(200, 50); agent.GestureAt(-100, 0); agent.Speak("Hello there, how are you?"); agent.PlayState("Greetings");
            agent.Think("Hmm."); agent.Hide(); agent.Show();
            for (double t = 0; t < 30_000; t += step) { clock.Advance(step); all.AddRange(agent.Advance()); }
            return string.Join("\n", all.Select(e => e.Describe()));
        }
        string fine = Trace(1);
        Assert.Equal(fine, Trace(16.666));
        Assert.Equal(fine, Trace(250));
        Assert.Equal(fine, Trace(1000));   // late host ticks: the same logical times
        Assert.Contains("idle level 2", fine);
        Assert.Contains("move", fine);
    }

    [Fact]
    public void PauseShiftsEveryLogicalTimeByThePausedDuration()
    {
        var clock = new ManualClock(); using var agent = Agent(clock);
        var greet = agent.Play("Greet");
        Run(agent, clock, 150); agent.Pause(); Run(agent, clock, 1000); agent.Resume();
        RunUntil(agent, clock, () => greet.IsTerminal);
        Assert.Equal(1300, greet.EndedAtMs); // 300 ms of frames + 1,000 ms paused
    }

    /// <summary>While paused, the presented position is frozen and the mouth is the frame's own (Runtime.md §15.3; conformance trace
    /// C13-pause-resume-move): the character neither slides toward its target nor jumps back on resume, the mouth does not move
    /// through the cues, and a move cancelled while paused ends where it was paused.</summary>
    [Fact]
    public void APausedAgentKeepsItsPositionAndShowsNoMouthUntilResume()
    {
        var clock = new ManualClock(); using var agent = Agent(clock);
        var move = agent.MoveTo(200, 0, 400);                       // 500 ms
        Run(agent, clock, 200); agent.Pause();
        Assert.Equal(80, agent.Position.X, 6);
        Run(agent, clock, 700);
        Assert.Equal(80, agent.Position.X, 6);                       // was 200 before the fix
        Assert.Equal(80, agent.CurrentFrame.Position.X, 6);
        agent.Resume(); Run(agent, clock, 100);
        Assert.Equal(120, agent.Position.X, 6);
        agent.Pause(); Run(agent, clock, 1000); move.Cancel();
        Assert.Equal(120, agent.Position.X, 6);                      // cancelled while paused: stays where it was paused
        agent.Resume(); Run(agent, clock, 100);
        Assert.Equal(120, agent.Position.X, 6);

        var speechClock = new ManualClock();
        using var speaker = Agent(speechClock, new AgentOptions { Speech = new FakeSpeechProvider { CharacterMs = 100 }, SpeechOptions = new(Enabled: true) });
        speaker.Play("RestPose"); var speak = speaker.Speak("mama mama");
        Run(speaker, speechClock, 150);
        var mouth = speaker.CurrentFrame.Mouth;
        Assert.NotNull(mouth);
        speaker.Pause();
        Assert.Null(speaker.CurrentFrame.Mouth);                     // paused: the frame's own mouth, at once (before: the next cues)
        Assert.Null(speaker.SpeechState!.Mouth);
        Run(speaker, speechClock, 5000);
        Assert.Null(speaker.CurrentFrame.Mouth);
        speaker.Resume();
        Assert.Equal(mouth, speaker.CurrentFrame.Mouth);             // resumed at the same point of the speech
        speaker.Resume(); RunUntil(speaker, speechClock, () => speak.IsTerminal);
        Assert.Equal(RequestStatus.Completed, speak.Status);
    }

    [Fact]
    public void SchedulerRecordsMapToTypedEventsAndKeepTheirTrace()
    {
        var clock = new ManualClock(); using var agent = Agent(clock);
        var r = agent.Play("Chime"); var events = RunUntil(agent, clock, () => r.IsTerminal);
        Assert.IsType<RequestQueuedEvent>(events[0]);
        Assert.Contains(events, e => e is RequestStartedEvent { Kind: RequestKind.Play, Name: "Chime" });
        Assert.Contains(events, e => e is AnimationStartedEvent { AnimationName: "Chime", Cause: "animation" });
        Assert.Contains(events, e => e is FrameChangedEvent { FrameIndex: 1 });
        Assert.Contains(events, e => e is SoundCueEvent { SoundIndex: 0 });
        Assert.Contains(events, e => e is RequestCompletedEvent);
        Assert.All(events, e => Assert.Equal(agent.Id, e.AgentId));
        Assert.All(events.Where(e => e is not SoundCueEvent), e => Assert.NotNull(e.Trace));
        // The nominal sound duration (250 ms) extends the request beyond its 200 ms of frames, without an audio device.
        Assert.Equal(250, r.EndedAtMs);
    }
}
