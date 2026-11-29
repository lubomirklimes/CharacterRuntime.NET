using System.Security.Cryptography;
using System.Text;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterRuntime.Tests.Baseline;
using Xunit;

namespace CharacterRuntime.Tests;

/// <summary>The runtime runs headless: injected clock, fake audio sink, no window, dispatcher, editor or audio device.</summary>
public sealed class AgentTests
{
    sealed class Sink(List<string> log) : IAudioSink
    {
        public void Play(WaveAudio clip, double offsetMs) => log.Add($"play {clip.CodecName} {offsetMs:0.#}");
        public void Stop() => log.Add("stop");
        public void Dispose() => log.Add("dispose");
    }

    static AcsCharacterSource Open() => new(AcsDocument.Open(SyntheticAcs.Character(), "Baseline.acs"));
    static string H(RgbaBitmap? b) => b == null ? "blank" : Convert.ToHexString(SHA256.HashData(b.ToArray()))[..16];
    static int Index(ICharacterSource s, string name) => Array.FindIndex(s.Character.Animations, a => a.Name == name);

    static async Task<long> Submit(Agent<RgbaBitmap> agent, string name, double now, bool interrupt = false)
    {
        agent.EnsureScheduler();
        var required = agent.RequiredAnimations(Index(agent.Source, name));
        Assert.True(await agent.PrepareFramesAsync(required, () => true, CancellationToken.None));
        await agent.Audio.PrepareAsync(agent.Source, required, CancellationToken.None);
        return agent.Request(name, now, interrupt);
    }

    [Fact]
    public async Task AgentDrivesTheSameSchedulerTraceAsTheEngineAlone()
    {
        var source = Open(); var log = new List<string>();
        using var audio = new AgentAudio(() => new Sink(log), hostOwnsSink: false, () => source.Character);
        var agent = Agent.Rgba(source, audio);
        var trace = new StringBuilder(); var frames = new StringBuilder();
        Assert.Equal(1, await Submit(agent, "Layers", 0));
        Assert.Equal(2, await Submit(agent, "Branchy", 1));
        Assert.Equal(3, await Submit(agent, "NamedReturn", 2));
        for (double t = 5; t <= 1500; t += 5)
        {
            if (t == 700) await Submit(agent, "Hold", t, interrupt: true);
            foreach (var e in agent.Advance(t))
            {
                trace.AppendLine($"{e.TimeMs} #{e.RequestId} {e.Kind} {e.AnimationIndex}/{e.FrameIndex} {e.Detail}");
                if (agent.TryPresent(e, out var frame)) frames.Append(' ').Append(H(frame));
            }
        }
        // The same requests on the bare engine (the scheduler the agent creates is AcsScheduler.Create(character), seed 0).
        var engine = AcsScheduler.Create(source.Character); var expected = new StringBuilder();
        engine.Request("Layers", 0); engine.Request("Branchy", 1); engine.Request("NamedReturn", 2);
        foreach (var e in engine.DrainEvents()) expected.AppendLine($"{e.TimeMs} #{e.RequestId} {e.Kind} {e.AnimationIndex}/{e.FrameIndex} {e.Detail}");
        for (double t = 5; t <= 1500; t += 5)
        {
            if (t == 700) engine.Request("Hold", t, interrupt: true);
            engine.Update(t);
            foreach (var e in engine.DrainEvents()) expected.AppendLine($"{e.TimeMs} #{e.RequestId} {e.Kind} {e.AnimationIndex}/{e.FrameIndex} {e.Detail}");
        }
        // Agent.Advance drains after each operation; the request submissions drained their events into the first Advance.
        Assert.Equal(expected.ToString(), trace.ToString());
        Assert.Contains("blank", frames.ToString()); // image-less positive-duration frames of Layers and Hold present nothing
        Assert.Equal(5, agent.PreparedAnimations); // Layers, Branchy, NamedReturn and its named return Rest, then Hold
        Assert.All(agent.Scheduler!.Requests, r => Assert.NotEqual(RequestStatus.Failed, r.Status));
    }

    [Fact]
    public async Task PresentedFramesAreTheComposedFramesExceptImageLessOnes()
    {
        var source = Open(); using var audio = new AgentAudio(() => throw new InvalidOperationException("no sound expected"), false, () => source.Character);
        var agent = Agent.Rgba(source, audio);
        await Submit(agent, "Hold", 0);
        var composed = source.DecodeAnimation(Index(source, "Hold"));
        var shown = new List<string>();
        for (double t = 0; t <= 300; t += 5)
            foreach (var e in agent.Advance(t))
                if (agent.TryPresent(e, out var frame)) shown.Add($"{e.FrameIndex}:{H(frame)}");
        // Hold: frame 0 (image-less, 50 ms) blank, 1 drawn, 2 (image-less) blank, 3 zero-duration (control event, never shown), 4 drawn.
        Assert.Equal(new[] { "0:blank", $"1:{H(composed.Frames[1])}", "2:blank", $"4:{H(composed.Frames[4])}" }, shown);
    }

    [Fact]
    public async Task BudgetsAndRefusalsKeepTheirMessages()
    {
        var source = Open(); using var audio = new AgentAudio(() => new Sink([]), false, () => source.Character);
        // Frames are composed on demand, so there is no limit on the number or size of animations per session. Tiny resource and
        // presentation budgets still accept and play every animation: only what is kept is bounded.
        using var tiny = Agent.Rgba(source, audio, resources: new ResourceBudget(ImageCacheBytes: 1, FrameCacheBytes: 1), presentation: new PresentationBudget(FrameBytes: 1, Lookahead: 0));
        for (int a = 0; a < source.Character.Animations.Length; a++) Assert.True(await tiny.PrepareFramesAsync(tiny.RequiredAnimations(a), () => true, CancellationToken.None));
        Assert.Equal(source.Character.Animations.Length, tiny.PreparedAnimations);
        var stats = tiny.Resources.Statistics;
        Assert.Equal(0, stats.Frames.Bytes); Assert.Equal(0, stats.Images.Bytes); Assert.True(stats.Frames.Bypassed > 0);
        Assert.False(await Agent.Rgba(source, audio).PrepareFramesAsync([0], () => false, CancellationToken.None));
        Assert.Equal("Mouth cache exceeds 0 MiB policy.", Assert.Throws<NotSupportedException>(() => MouthPreparation.CheckBudget(source.Character, new AgentLimits(MaxMouthBytes: 1000))).Message);
        MouthPreparation.CheckBudget(source.Character);
    }

    [Fact]
    public async Task SoundEffectsUseTheFakeSinkAndNominalDurations()
    {
        var source = Open(); var log = new List<string>();
        using var audio = new AgentAudio(() => new Sink(log), hostOwnsSink: false, () => source.Character) { Enabled = true };
        var agent = Agent.Rgba(source, audio);
        var notices = new List<AudioPreparationNotice>();
        await audio.PrepareAsync(source, [Index(source, "Sounds")], CancellationToken.None, notices.Add);
        Assert.Empty(notices); Assert.True(audio.HasClip(0) && audio.HasClip(1) && audio.HasClip(2));
        int sounds = Index(source, "Sounds");
        Assert.Equal(150, audio.EffectDuration(sounds, 0)); Assert.Equal(200, audio.EffectDuration(sounds, 1)); Assert.Equal(135, audio.EffectDuration(sounds, 2));
        await Submit(agent, "Sounds", 0);
        double completed = -1;
        for (double t = 0; t <= 1000; t += 5)
        {
            var events = agent.Advance(t); agent.ProcessAudio(events, t);
            foreach (var e in events) if (e.Kind == "completed") completed = e.TimeMs;
        }
        Assert.Equal(new[] { "stop", "play PCM 0", "stop", "play Microsoft ADPCM 0", "stop", "play IMA ADPCM 0", "stop", "play PCM 0" }, log);
        Assert.Equal(450, completed); // the last frame starts at 300 ms; completion waits for its 150 ms effect
        audio.Reset(); Assert.Null(audio.Player); Assert.False(audio.HasClip(0));
        audio.Enabled = false; Assert.Equal(0, audio.EffectDuration(sounds, 0));
    }

    [Fact]
    public void MouthFramesArePreparedForEveryRequestedShape()
    {
        var source = Open(); int rest = Index(source, "Rest");
        var shapes = Enum.GetValues<MouthShape>();
        using var presenter = new FramePresenter<RgbaBitmap>(new CharacterResources(source), b => b, new PresentationBudget(Lookahead: 0));
        var prepared = MouthPreparation.Prepare(presenter, rest, 0, shapes, CancellationToken.None);
        Assert.Equal(7, prepared.Count);
        foreach (var shape in shapes) Assert.Equal(H(source.DecodeMouthFrame(rest, 0, shape).Bitmap), H(prepared[shape]));
        Assert.Throws<OperationCanceledException>(() => MouthPreparation.Prepare(presenter, rest, 0, shapes, new CancellationToken(true)));
    }

    [Fact]
    public void StateDispatchGoesThroughTheAgent()
    {
        var source = Open(); using var audio = new AgentAudio(() => new Sink([]), false, () => source.Character);
        var agent = Agent.Rgba(source, audio);
        var states = new StateCatalog(source.Character.States, source.Character.Animations.Select(a => a.Name));
        var selection = states.Select("SPEAKING");
        Assert.Equal("Rest", selection.AnimationName);
        long id = agent.Dispatch(selection, 0);
        var events = agent.Advance(0);
        Assert.Contains(events, e => e.Kind == "state" && e.Detail == "SPEAKING" && e.RequestId == id);
        agent.Request("Layers", 10); // an explicit play request interrupts a running state request (existing preview rule)
        Assert.Contains(agent.Advance(10), e => e.Kind == "cancelled" && e.RequestId == id);
        agent.Reset(20);
        Assert.All(agent.Scheduler!.Requests, r => Assert.NotEqual(RequestStatus.Running, r.Status));
        Assert.Equal(0, agent.PreparedAnimations);
    }
}
