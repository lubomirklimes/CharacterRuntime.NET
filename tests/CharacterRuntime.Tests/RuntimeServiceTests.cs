using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterRuntime.Tests.Legacy;
using Xunit;
using static CharacterRuntime.Tests.RuntimeCharacter;

namespace CharacterRuntime.Tests;

/// <summary>RT-5 to RT-9: movement, gestures, speech, lip-sync, balloons, multiple agents, loading and disposal.</summary>
public sealed class RuntimeServiceTests
{
    [Fact]
    public void MoveToIsTimedByDistanceAndSpeedAndUsesTheCharacterRelativeMovingState()
    {
        var clock = new ManualClock(); using var agent = Agent(clock, new() { InitialPosition = new(0, 0) });
        var move = agent.MoveTo(400, 0, speed: 200); // 2,000 ms toward the screen's right = the character's left
        var events = Run(agent, clock, 1000);
        Assert.Equal(new AgentPoint(200, 0), agent.Position);
        Assert.Contains(events, e => e is AnimationStartedEvent { AnimationName: "WalkLeft", Cause: "animation" });
        events.AddRange(RunUntil(agent, clock, () => move.IsTerminal));
        Assert.Equal(new AgentPoint(400, 0), agent.Position);
        // The looping Moving animation leaves through its exit branch when the movement ends.
        Assert.Contains(events, e => e is AnimationStartedEvent { AnimationName: "WalkLeft", Cause: "release-exit", TimeMs: 2000 });
        Assert.Equal(2100, move.EndedAtMs);
        Assert.Contains(events, e => e is MoveEndedEvent { Completed: true });
        var up = agent.MoveTo(400, -300, speed: 300); events = RunUntil(agent, clock, () => up.IsTerminal);
        Assert.Contains(events, e => e is AnimationStartedEvent { AnimationName: "WalkUp" });
    }

    [Fact]
    public void MovementCancellationHiddenMovesAndMissingStatesAreDeterministic()
    {
        var clock = new ManualClock(); using var agent = Agent(clock);
        var move = agent.MoveTo(1000, 0, speed: 1000); Run(agent, clock, 300); move.Cancel();
        Assert.Equal(new AgentPoint(300, 0), agent.Position); Run(agent, clock, 500); Assert.Equal(new AgentPoint(300, 0), agent.Position);
        agent.Hide(fast: true);
        var hidden = agent.MoveTo(0, 0); Assert.Equal(RequestStatus.Completed, hidden.Status); Assert.Equal(new AgentPoint(0, 0), agent.Position);
        using var plain = Agent(clock, null, Source(withStates: false));
        var noState = plain.MoveTo(100, 0, speed: 100); var events = RunUntil(plain, clock, () => noState.IsTerminal);
        Assert.Equal(1000, noState.EndedAtMs!.Value - noState.StartedAtMs!.Value); // moves without an animation
        Assert.DoesNotContain(events, e => e is AnimationStartedEvent);
        var instant = agent.MoveTo(5, 5, speed: 0); Assert.Equal(RequestStatus.Completed, instant.Status);
        agent.SetPosition(10, 20); Assert.Equal(new AgentPoint(10, 20), agent.Position);
        agent.Scale = 2; Assert.Equal(2, agent.CurrentFrame.Scale);
    }

    [Theory]
    [InlineData(-500, 10, "PointRight")]   // left of the screen = the character's right
    [InlineData(500, 10, "PointLeft")]
    [InlineData(12, -400, "PointUp")]
    [InlineData(12, 400, "PointDown")]
    public void GestureAtMeasuresFromTheCentreAndMirrorsHorizontally(double x, double y, string expected)
    {
        foreach (bool spelling in new[] { false, true })
        {
            var clock = new ManualClock(); using var agent = Agent(clock, null, Source(gestureSpelling: spelling));
            var g = agent.GestureAt(x, y); var events = RunUntil(agent, clock, () => g.IsTerminal);
            Assert.Equal(expected, events.OfType<AnimationStartedEvent>().Single().AnimationName);
        }
    }

    [Fact]
    public void SpeakWithAVisemeProviderDrivesWordsMouthsAndTheBalloonUnderTheClock()
    {
        var clock = new ManualClock(); var log = new List<string>();
        using var agent = Agent(clock, new() { Speech = new FakeSpeechProvider { ProduceAudio = true }, SpeechAudio = () => new Sink(log, clock) });
        agent.SpeechEnabled = true; agent.BalloonEnabled = true;
        var rest = agent.Play("RestPose"); RunUntil(agent, clock, () => rest.IsTerminal);
        var speak = agent.Speak("Hello big world");
        var events = Run(agent, clock, 300);
        Assert.Contains(events, e => e is SpeechStartedEvent { LipSync: LipSyncSource.ProviderVisemes });
        Assert.DoesNotContain(events, e => e is AnimationStartedEvent); // the shown frame has mouths: no Speaking animation
        Assert.NotNull(agent.CurrentFrame.Mouth);
        Assert.True(agent.Balloon.Visible); Assert.Equal(BalloonKind.Speech, agent.Balloon.Kind);
        events.AddRange(RunUntil(agent, clock, () => speak.IsTerminal));
        Assert.Equal(15 * 60, speak.EndedAtMs!.Value - speak.StartedAtMs!.Value); // fake provider: 60 ms per character
        Assert.Equal(3, events.OfType<SpeechWordEvent>().Count());
        Assert.True(events.OfType<MouthChangedEvent>().Count() > 3);
        Assert.Null(events.OfType<MouthChangedEvent>().Last().Shape); // closed-mouth restoration
        Assert.Null(agent.CurrentFrame.Mouth);
        Assert.Equal("Hello big world", agent.Balloon.RevealedText);
        Assert.Contains($"{speak.StartedAtMs:0} play 900 @0", log); // speech audio: a second voice, from the start
        Run(agent, clock, 1600); Assert.False(agent.Balloon.Visible); // auto-hide after HideDelayMs
    }

    [Fact]
    public void SpeakOnAFrameWithoutMouthsPlaysTheSpeakingStateUntilTheSpeechEnds()
    {
        var clock = new ManualClock(); using var agent = Agent(clock, new() { Speech = new FakeSpeechProvider() });
        agent.SpeechEnabled = true;
        var greet = agent.Play("Greet"); RunUntil(agent, clock, () => greet.IsTerminal);
        var speak = agent.Speak("Hi there");
        var events = RunUntil(agent, clock, () => speak.IsTerminal);
        var talk = events.OfType<AnimationStartedEvent>().Where(e => e.AnimationName == "Talk").ToArray();
        Assert.Equal(["animation", "release-exit"], talk.Select(e => e.Cause));
        Assert.Equal(speak.StartedAtMs + 8 * 60, talk[1].TimeMs);
        Assert.Contains(events, e => e is MouthChangedEvent { Shape: not null });
    }

    /// <summary>A provider that throws from <c>SynthesizeAsync</c> instead of returning a faulted task.</summary>
    sealed class ThrowingSpeechProvider : ISpeechProvider
    {
        public string Name => "Throwing";
        public IReadOnlyList<SpeechVoice> GetVoices() => [FakeSpeechProvider.English];
        public Task<SpeechAudio> SynthesizeAsync(SpeechSynthesisRequest request, CancellationToken cancellation) => throw new InvalidOperationException("engine missing");
    }

    /// <summary>Runtime.md §16.1: a synchronous provider exception is a provider failure exactly like a faulted synthesis task: the same
    /// events (including the <c>speech</c> runtime error) at the same times, paced speech without audio, balloon and mouth cleanup, and
    /// the queue continues.</summary>
    [Fact]
    public void ASynchronousProviderExceptionFailsLikeAFaultedSynthesis()
    {
        static (List<string> Events, AgentRequest Speak, AgentRequest Next, CharacterAgent Agent) SpeakThenPlay(ISpeechProvider provider)
        {
            var clock = new ManualClock();
            var agent = Agent(clock, new() { Speech = provider });
            agent.SpeechEnabled = true; agent.BalloonEnabled = true;
            var speak = agent.Speak("Hello there"); var next = agent.Play("Greet");
            var events = RunUntil(agent, clock, () => next.IsTerminal);
            events.AddRange(Run(agent, clock, 5000));
            return (events.Select(e => e.Describe()).ToList(), speak, next, agent);
        }
        var thrown = SpeakThenPlay(new ThrowingSpeechProvider());
        var faulted = SpeakThenPlay(new FakeSpeechProvider { Failure = "engine missing" });
        try
        {
            Assert.Contains(thrown.Events, e => e.Contains("speech") && e.Contains("Speech synthesis failed (engine missing); paced without audio."));
            Assert.Equal(faulted.Events.Select(e => e.Replace("agent " + faulted.Agent.Id, "")),
                thrown.Events.Select(e => e.Replace("agent " + thrown.Agent.Id, "")));
            Assert.Equal((RequestStatus.Completed, RequestStatus.Completed), (thrown.Speak.Status, thrown.Next.Status));
            Assert.Equal((faulted.Speak.EndedAtMs, faulted.Next.EndedAtMs), (thrown.Speak.EndedAtMs, thrown.Next.EndedAtMs));
            Assert.False(thrown.Speak.SpeechHasAudio);
            Assert.Equal(SpeechProgress.Ended, thrown.Speak.SpeechProgress);
            Assert.False(thrown.Agent.Balloon.Visible);
            Assert.Null(thrown.Agent.CurrentFrame.Mouth);
        }
        finally { thrown.Agent.Dispose(); faulted.Agent.Dispose(); }
    }

    [Fact]
    public void RecordedSpeechApproximateFallbackFailuresAndSlowProvidersAreHandled()
    {
        var clock = new ManualClock();
        using (var agent = Agent(clock))
        {
            var cues = new[] { new VisemeCue(0, MouthShape.Wide2), new VisemeCue(200, MouthShape.Narrow), new VisemeCue(400, null) };
            var recorded = agent.Speak(new SpeechContent("Ahoj", WaveAudio.Read(Pcm(500)), Mouth: cues));
            var events = RunUntil(agent, clock, () => recorded.IsTerminal);
            Assert.Contains(events, e => e is SpeechStartedEvent { LipSync: LipSyncSource.RecordedCues, DurationMs: 500 });
            // No provider: approximate lip-sync, reading-time pacing, no audio.
            var paced = agent.Speak("Dobrý den, pane");
            events = RunUntil(agent, clock, () => paced.IsTerminal);
            var started = events.OfType<SpeechStartedEvent>().Single();
            Assert.Equal(LipSyncSource.Approximate, started.LipSync); Assert.Contains("No speech provider", started.Note);
            Assert.Equal(SpeakActivity.Paced("Dobrý den, pane", new()).Duration, started.DurationMs);
        }
        using (var failing = Agent(clock, new() { Speech = new FakeSpeechProvider { Failure = "engine missing" } }))
        {
            failing.SpeechEnabled = true;
            var r = failing.Speak("Test"); var events = RunUntil(failing, clock, () => r.IsTerminal);
            Assert.Equal(RequestStatus.Completed, r.Status);
            Assert.Contains(events, e => e is RuntimeErrorEvent { Source: "speech" });
        }
        var gate = new TaskCompletionSource();
        using (var slow = Agent(clock, new() { Speech = new FakeSpeechProvider { Latency = gate.Task } }))
        {
            slow.SpeechEnabled = true;
            var r = slow.Speak("Slow"); Run(slow, clock, 500);
            Assert.Equal(RequestStatus.Running, r.Status); Assert.Null(slow.SpeechState?.Voice);
            double readyAt = clock.NowMs; gate.SetResult();
            // The provider continuation runs on the thread pool: advance without moving the clock until speech starts (bounded wall time),
            // so a loaded machine cannot let the clock run past readyAt first.
            var events = new List<AgentEvent>(); var wait = System.Diagnostics.Stopwatch.StartNew();
            while (!events.OfType<SpeechStartedEvent>().Any() && wait.ElapsedMilliseconds < 10_000) { events.AddRange(slow.Advance()); Thread.Sleep(5); }
            events.AddRange(RunUntil(slow, clock, () => r.IsTerminal));
            Assert.Equal(readyAt, events.OfType<SpeechStartedEvent>().Single().TimeMs);
            Assert.Equal(readyAt + 4 * 60, events.OfType<SpeechEndedEvent>().Single().TimeMs);
        }
    }

    [Fact]
    public void CancellingOrPausingSpeechStopsAudioAndRestoresTheMouth()
    {
        var clock = new ManualClock(); var log = new List<string>();
        using var agent = Agent(clock, new() { Speech = new FakeSpeechProvider { ProduceAudio = true }, SpeechAudio = () => new Sink(log, clock) });
        agent.SpeechEnabled = true; agent.BalloonEnabled = true;
        var rest = agent.Play("RestPose"); RunUntil(agent, clock, () => rest.IsTerminal);
        var speak = agent.Speak("A rather long sentence to interrupt");
        Run(agent, clock, 200); agent.Pause(); Run(agent, clock, 400); agent.Resume();
        Assert.Contains(log, l => l == "300 stop"); Assert.Contains(log, l => l.StartsWith("700 play") && l.EndsWith("@200"));
        Run(agent, clock, 100); speak.Cancel(); var events = agent.Advance();
        Assert.Contains(events, e => e is SpeechEndedEvent { Completed: false });
        Assert.Contains(events, e => e is MouthChangedEvent { Shape: null });
        Assert.False(agent.Balloon.Visible); Assert.Null(agent.CurrentFrame.Mouth);
        Assert.Equal("800 stop", log.Last(l => l.EndsWith("stop")));
    }

    [Fact]
    public void ThinkUsesAThoughtBalloonWithoutAudioOrMouth()
    {
        var clock = new ManualClock(); using var agent = Agent(clock, new() { Speech = new FakeSpeechProvider() });
        agent.BalloonEnabled = true; agent.SpeechEnabled = true;
        var think = agent.Think("Co dál?");
        var events = Run(agent, clock, 100);
        Assert.Equal(BalloonKind.Thought, agent.Balloon.Kind);
        events.AddRange(RunUntil(agent, clock, () => think.IsTerminal));
        Assert.DoesNotContain(events, e => e is MouthChangedEvent);
        Assert.Empty(((FakeSpeechProvider)agent.SpeechProvider!).Requests);
        Assert.Equal(SpeakActivity.Paced("Co dál?", new()).Duration, think.EndedAtMs!.Value - think.StartedAtMs!.Value);
        agent.BalloonEnabled = false; var silent = agent.Think("x"); RunUntil(agent, clock, () => silent.IsTerminal);
        Assert.NotEqual("x", agent.Balloon.Text); // balloons disabled for the session: the thought is paced but not shown
        Assert.Throws<ArgumentException>(() => agent.Speak(new string('a', 5000)));
    }

    [Fact]
    public void BalloonWrapsUnicodeTextScrollsAndHonoursStyleBits()
    {
        var lines = BalloonLayout.Wrap("Příliš žluťoučký kůň úpěl ďábelské ódy\nnový řádek supercalifragilistic", 10).Select(l => l.Text).ToArray();
        Assert.Equal(["Příliš", "žluťoučký", "kůň úpěl", "ďábelské", "ódy", "nový řádek", "supercalif", "ragilistic"], lines);
        var style = BalloonStyle.For(CharacterStyle.BalloonOn | CharacterStyle.NoAutoHide | CharacterStyle.NoAutoPace,
            new BalloonMetadata(3, 20, 0x0000FF, 0xFFFFFF, 0x00FF00, "Arial", -12, 700, 0, 1));
        Assert.Equal((3, 20, false, false, 700, "Arial", 0x0000FFu), (style.Lines, style.CharsPerLine, style.AutoHide, style.AutoPace, (int)style.FontWeight, style.FontName, style.ForeColor));
        var events = new List<AgentEvent>(); var controller = new BalloonController(events.Add);
        controller.Show(0, 1, BalloonKind.Speech, "one two three four five six seven eight nine ten", BalloonStyle.Default with { Lines = 2, CharsPerLine = 10 }, default, false);
        controller.Reveal(10, 1, 50);
        Assert.Equal(["eight nine", "ten"], controller.State.VisibleLines);
        controller.Finish(20, 1, true, 100); controller.Tick(119); Assert.True(controller.State.Visible); controller.Tick(120); Assert.False(controller.State.Visible);
    }

    [Fact]
    public void VoiceSelectionReportsTheLegacyFallbackAndNeverEditsMetadata()
    {
        var legacy = new TtsMetadata(new Guid("CA141FD0-AC7F-11D1-97A3-006008273000"), new Guid("CA141FD0-AC7F-11D1-97A3-006008273001"), -1, -1,
            new TtsVoice(0x0405, "", 2, 0, ""));
        var voices = new[] { FakeSpeechProvider.English, FakeSpeechProvider.Czech };
        var d = SpeechVoiceSelector.Select(voices, legacy, null);
        Assert.Equal(FakeSpeechProvider.Czech, d.Voice); Assert.False(d.LegacyVoiceReproduced);
        Assert.Contains("{ca141fd0-ac7f-11d1-97a3-006008273000}", d.Reason); Assert.Contains("does not provide", d.Reason);
        Assert.Equal(FakeSpeechProvider.English, SpeechVoiceSelector.Select(voices, legacy, "fake-en-US-female").Voice);
        Assert.Contains("not installed", SpeechVoiceSelector.Select(voices, legacy, "missing").Reason);
        Assert.Null(SpeechVoiceSelector.Select([], legacy, null).Voice);
        Assert.Equal("cs-CZ", SpeechVoiceSelector.Culture(0x0405));
        var clock = new ManualClock(); using var agent = Agent(clock, new() { Speech = new FakeSpeechProvider() });
        byte[] before = agent.Character.RetainedBlocks.SelectMany(b => b.Bytes).ToArray();
        agent.VoiceId = "fake-cs-CZ-male"; agent.SpeechEnabled = true;
        var r = agent.Speak("Ahoj"); RunUntil(agent, clock, () => r.IsTerminal);
        Assert.Equal("Fake Czech", ((FakeSpeechProvider)agent.SpeechProvider!).Requests.Single().Voice!.Name);
        Assert.Equal(before, agent.Character.RetainedBlocks.SelectMany(b => b.Bytes).ToArray());
    }

    [Fact]
    public void LipSyncMappingIsDefinedForEveryPath()
    {
        Assert.Equal(21, LipSync.VisemeOfPhoneme("p")); Assert.Equal(7, LipSync.VisemeOfPhoneme("uː")); Assert.Equal(16, LipSync.VisemeOfPhoneme("tʃ"));
        Assert.Equal(MouthShape.Closed, LipSync.Shape(21)); Assert.Null(LipSync.Shape(0)); Assert.Equal(MouthShape.Narrow, LipSync.Shape(8));
        Assert.Equal(LipSync.LetterClass('a'), LipSync.LetterClass('á')); Assert.Equal(LipSync.LetterClass('u'), LipSync.LetterClass('ů'));
        var many = Enumerable.Range(0, 10_000).Select(i => new VisemeCue(i, (MouthShape)(i % 7))).ToArray();
        var bounded = LipSync.Bound(many, 10_000);
        Assert.True(bounded.Count <= LipSync.MaxCues); Assert.Null(bounded[^1].Shape);
        var (cues, source) = LipSync.Build(new SpeechAudio(null, 1000, [], [], [new(0, 100, "h"), new(100, 200, "ɛ"), new(300, 200, "l"), new(500, 300, "oʊ")], null), "hello", false);
        Assert.Equal(LipSyncSource.Phonemes, source); Assert.Equal(MouthShape.Narrow, cues[3].Shape);
        var approx = LipSync.Approximate("mama", [], 1000);
        Assert.Equal([MouthShape.Closed, MouthShape.Wide4, MouthShape.Closed, MouthShape.Wide4], approx.Take(4).Select(c => c.Shape));
    }

    [Fact]
    public void TwoAgentsOfTheSameCharacterAreIndependentAndCanWaitForEachOther()
    {
        var clock = new ManualClock(); using var host = new AgentHost(clock);
        byte[] acs = Bytes();
        var a = host.Load(acs, "A.acs", new() { InitialVisibility = AgentVisibility.Visible, Idle = new(false), Seed = 1 });
        var b = host.Load(acs, "B.acs", new() { InitialVisibility = AgentVisibility.Visible, Idle = new(false), Seed = 2 });
        Assert.NotSame(a.Resources, b.Resources); Assert.NotEqual(a.Id, b.Id);
        var forever = a.Play("Forever"); var moveA = a.MoveTo(100, 0, 100);
        var wait = b.Wait(moveA); var greet = b.Play("Greet"); var moveB = b.MoveTo(0, 100, 100);
        host.RunUntil(() => wait.IsTerminal || clock.NowMs > 500);
        Assert.Equal(RequestStatus.Running, forever.Status); // a's queue is blocked by its own looping animation, b waits
        Assert.False(wait.IsTerminal);
        forever.Cancel(); // independent interruption: only a is affected
        host.RunUntil(() => moveB.IsTerminal);
        Assert.True(wait.EndedAtMs >= moveA.EndedAtMs); Assert.True(greet.StartedAtMs >= wait.EndedAtMs);
        Assert.Equal(new AgentPoint(100, 0), a.Position); Assert.Equal(new AgentPoint(0, 100), b.Position);
        // Unloading one agent resolves waits on it and leaves the other running.
        var longA = a.Play("Forever"); var waitB = b.Wait(longA); var afterB = b.Play("Wave");
        host.RunUntil(() => clock.NowMs > 6000, 50, 2000);
        Assert.True(host.Unload(a));
        host.RunUntil(() => afterB.IsTerminal);
        Assert.Equal((RequestEndReason.Disposed, RequestStatus.Completed, RequestStatus.Completed), (longA.Reason, waitB.Status, afterB.Status));
        Assert.Single(host.Agents);
        var last = b.Play("Forever"); host.Dispose();
        Assert.Equal(RequestEndReason.Disposed, last.Reason);
        Assert.Throws<ObjectDisposedException>(() => b.Play("Greet"));
    }

    [Fact]
    public async Task Acs21AndAcs15CharactersLoadFromPathsBytesAndStreams()
    {
        string dir = Path.Combine(Path.GetTempPath(), "characterruntime-tests-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "Runtime.acs"); File.WriteAllBytes(path, Bytes());
            var clock = new ManualClock();
            await using var fromPath = await Core.Agent.LoadAsync(path, new() { Clock = clock });
            using var fromStream = Core.Agent.Load(new MemoryStream(Bytes()), "s.acs", new() { Clock = clock });
            Assert.Equal((CharacterFormat.Acs2, "2.1", AgentVisibility.Hidden), (fromPath.Diagnostics.Format, fromPath.Diagnostics.Version, fromPath.Visibility));
            Assert.Equal(fromPath.Animations, fromStream.Animations);
            var show = fromPath.Show(); var greet = fromPath.Play("Greet");
            RunUntil(fromPath, clock, () => greet.IsTerminal);
            Assert.True(fromPath.ComposeFrame() is { Width: 24, Height: 20 });
            foreach (var fixture in Acs15Fixtures.All())
            {
                using var legacy = Core.Agent.Load(fixture.Bytes, fixture.Name, new() { Clock = clock, InitialVisibility = AgentVisibility.Visible, Idle = new(false) });
                Assert.Equal(CharacterFormat.Acs15, legacy.Diagnostics.Format);
                int completed = 0;
                foreach (var name in legacy.Animations.Where(n => !legacy.Diagnostics.UnavailableAnimations.ContainsKey(n)))
                {
                    var r = legacy.Play(name); RunUntil(legacy, clock, () => r.IsTerminal, max: 20_000);
                    if (r.Status == RequestStatus.Completed) completed++;
                    else if (!r.IsTerminal) r.Cancel(); // looping animations
                    else Assert.True(r.Detail.Contains("unavailable") || r.Detail.Contains("named return"), $"{fixture.Name} {name}: {r.Status} {r.Detail}"); // damaged or invalid named returns
                }
                Assert.True(completed > 0, fixture.Name);
                foreach (var damaged in legacy.Diagnostics.UnavailableAnimations.Keys)
                    Assert.Equal(RequestStatus.Failed, legacy.Play(damaged).Status); // partial legacy characters: explicit failure
            }
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void DisposalReleasesOwnedResourcesAndKeepsMemoryBounded()
    {
        var clock = new ManualClock(); var weak = new List<WeakReference>();
        for (int i = 0; i < 20; i++)
        {
            var agent = Agent(clock);
            var r = agent.Play("Greet"); RunUntil(agent, clock, () => r.IsTerminal); agent.ComposeFrame();
            Assert.True(agent.Resources.Statistics.Frames.Bytes > 0);
            agent.Dispose(); Assert.Equal(0, agent.Resources.Statistics.Frames.Bytes);
            weak.Add(new(agent));
        }
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        Assert.True(weak.Count(w => w.IsAlive) <= 1);
    }

    /// <summary>Speech audio without an output is reported, never silently dropped.</summary>
    [Fact]
    public void SpeechAudioWithoutAnOutputIsReported()
    {
        var clock = new ManualClock(); using var agent = Agent(clock, new() { Speech = new FakeSpeechProvider { ProduceAudio = true } });
        agent.SpeechEnabled = true; Assert.False(agent.HasSpeechOutput);
        var r = agent.Speak("Hello"); var events = RunUntil(agent, clock, () => r.IsTerminal);
        Assert.Contains(events, e => e is RuntimeErrorEvent { Source: "speech-audio" } x && x.Message.Contains("no speech audio output"));
        Assert.Contains("no speech audio output", agent.SpeechAudioStatus);
    }
}
