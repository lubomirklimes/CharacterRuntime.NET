using System.Globalization;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using Xunit;

namespace CharacterRuntime.Tests;

/// <summary>Extension R1: the timed Wait request (conformance/specifications/Runtime.md §4.6).</summary>
public sealed class TimedWaitTests
{
    static CharacterAgent Agent(ManualClock clock, bool idle = false, AgentOptions? options = null) => RuntimeCharacter.Agent(clock, options, idle: idle);

    [Fact]
    public void AWaitOccupiesTheQueueForItsDurationThenCompletes()
    {
        var clock = new ManualClock();
        using var agent = Agent(clock);
        var wait = agent.Wait(500);
        Assert.Equal(RequestStatus.Running, wait.Status);
        Assert.Equal(RequestKind.Wait, wait.Kind);
        var play = agent.Play("Wave");
        var events = RuntimeCharacter.Run(agent, clock, 1000);
        Assert.Equal(0, wait.StartedAtMs); Assert.Equal(500, wait.EndedAtMs); Assert.Equal(RequestStatus.Completed, wait.Status);
        Assert.Equal(500, play.StartedAtMs); Assert.Equal(700, play.EndedAtMs);
        // Lifecycle records of a request without an animation: queued, started (animation −1), completed.
        var own = events.Where(e => e is RequestQueuedEvent { RequestId: 1 } or RequestStartedEvent { RequestId: 1 } or RequestCompletedEvent { RequestId: 1 }).ToArray();
        Assert.Equal(3, own.Length);
        Assert.Equal(-1, own.OfType<RequestStartedEvent>().Single().AnimationIndex);
        Assert.DoesNotContain(events, e => e is AnimationStartedEvent { RequestId: 1 });
    }

    [Fact]
    public void AWaitAfterARequestStartsAtItsEnd()
    {
        var clock = new ManualClock();
        using var agent = Agent(clock);
        agent.Play("Greet"); var wait = agent.Wait(250); var wave = agent.Play("Wave");
        RuntimeCharacter.Run(agent, clock, 1000, step: 70);
        Assert.Equal(300, wait.StartedAtMs); Assert.Equal(550, wait.EndedAtMs);
        Assert.Equal(550, wave.StartedAtMs);
    }

    [Fact]
    public void WaitZeroCompletesInsideTheSubmissionWhenTheQueueIsEmpty()
    {
        var clock = new ManualClock(40);
        using var agent = Agent(clock);
        var wait = agent.Wait(0);
        Assert.True(wait.IsTerminal);
        Assert.Equal(RequestStatus.Completed, wait.Status);
        Assert.Equal(40, wait.StartedAtMs); Assert.Equal(40, wait.EndedAtMs);
        Assert.True(wait.Completion.IsCompleted);
        // Behind a running request it waits for its turn and completes at its start.
        agent.Play("Wave"); var later = agent.Wait(0);
        Assert.Equal(RequestStatus.Queued, later.Status);
        RuntimeCharacter.Run(agent, clock, 300);
        Assert.Equal(240, later.StartedAtMs); Assert.Equal(240, later.EndedAtMs);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(600_001)]
    [InlineData(int.MinValue)]
    public void ADurationOutsideTheRangeIsMisuseAndSubmitsNothing(int ms)
    {
        var clock = new ManualClock();
        using var agent = Agent(clock);
        Assert.Throws<ArgumentOutOfRangeException>(() => agent.Wait(ms));
        Assert.Null(agent.ActiveRequest);
        Assert.Empty(agent.Advance());
        Assert.Equal(RequestStatus.Running, agent.Wait(600_000).Status);
    }

    [Fact]
    public void CancelInterruptStopAllAndResetEndAWait()
    {
        var clock = new ManualClock();
        using var agent = Agent(clock);
        var a = agent.Wait(1000); clock.Advance(200); agent.Advance();
        Assert.True(a.Cancel()); Assert.False(a.Cancel());
        Assert.Equal((RequestStatus.Cancelled, RequestEndReason.CancelledByCaller, 200.0), (a.Status, a.Reason, a.EndedAtMs!.Value));

        var b = agent.Wait(1000); var queued = agent.Wait(1000);
        clock.Advance(100); agent.Advance();
        var greet = agent.Play("Greet", interrupt: true);
        Assert.Equal(RequestEndReason.Interrupted, b.Reason); Assert.Equal(RequestEndReason.Interrupted, queued.Reason);
        Assert.Equal(300, greet.StartedAtMs);

        RuntimeCharacter.Run(agent, clock, 400);
        var c = agent.Wait(1000); var d = agent.Wait(1000);
        Assert.Equal(2, agent.StopAll());                                   // the default mask includes Wait
        Assert.Equal(RequestEndReason.Stopped, c.Reason); Assert.Equal(RequestEndReason.Stopped, d.Reason);

        var e = agent.Wait(1000); agent.Reset();
        Assert.Equal(RequestEndReason.CancelledByCaller, e.Reason);
        Assert.Equal(1, agent.Wait(10).Id - e.Id);
    }

    [Fact]
    public void AWaitSubmittedWithInterruptCancelsTheQueueAndKeepsTheExitPathForTheNextAnimation()
    {
        var clock = new ManualClock();
        using var agent = Agent(clock);
        var forever = agent.Play("Forever"); var queued = agent.Play("Wave");
        clock.Advance(150); agent.Advance();
        var wait = agent.Wait(200, interrupt: true);
        Assert.Equal(RequestEndReason.Interrupted, forever.Reason); Assert.Equal(RequestEndReason.Interrupted, queued.Reason);
        Assert.Equal(150, wait.StartedAtMs);
        var greet = agent.Play("Greet");
        var events = RuntimeCharacter.Run(agent, clock, 1000);
        Assert.Equal(350, wait.EndedAtMs);
        // The interrupted frame's exit path plays (silently) inside the next request that plays an animation.
        Assert.Contains(events, x => x is AnimationStartedEvent { RequestId: 4, Cause: "interrupt-exit" } s && s.TimeMs == 350);
    }

    [Fact]
    public void PauseShiftsTheEndOfARunningWait()
    {
        var clock = new ManualClock();
        using var agent = Agent(clock);
        var wait = agent.Wait(500);
        clock.Advance(200); agent.Advance(); agent.Pause();
        clock.Advance(1000); agent.Advance(); Assert.False(wait.IsTerminal);
        agent.Resume();
        RuntimeCharacter.Run(agent, clock, 1000);
        Assert.Equal(1500, wait.EndedAtMs);
        // A wait submitted while paused starts at resume.
        agent.Pause(); var late = agent.Wait(100); clock.Advance(300); agent.Advance(); agent.Resume();
        Assert.Equal(clock.NowMs, late.StartedAtMs);
    }

    [Fact]
    public void TheAgentDoesNotIdleWhileItWaits()
    {
        var clock = new ManualClock();
        using var agent = Agent(clock, idle: true, new AgentOptions { Idle = new(true, 1000, 500, 5) });
        var wait = agent.Wait(3000);
        var events = RuntimeCharacter.Run(agent, clock, 5000, step: 100);
        Assert.Equal(3000, wait.EndedAtMs);
        // The idle delay starts at the end of the wait (a request like any other).
        var idle = events.OfType<RequestStartedEvent>().First(e => e.Kind == RequestKind.Idle);
        Assert.Equal(4000, idle.TimeMs);
    }

    [Fact]
    public void TheQueueLimitAppliesToWaits()
    {
        var clock = new ManualClock();
        using var agent = Agent(clock);
        agent.Play("Forever");
        var waits = Enumerable.Range(0, 33).Select(_ => agent.Wait(10)).ToArray();
        Assert.All(waits.Take(32), w => Assert.Equal(RequestStatus.Queued, w.Status));
        Assert.Equal((RequestStatus.Failed, RequestFailureCodes.QueueLimit), (waits[32].Status, waits[32].FailureCode));
    }

    [Fact]
    public async Task WaitAsyncReturnsTheResultAndATokenCancelsTheWaitGracefully()
    {
        var clock = new ManualClock();
        using var agent = Agent(clock);
        using var cts = new CancellationTokenSource();
        var task = agent.WaitAsync(1000, cts.Token);
        cts.Cancel();
        var result = await task;
        Assert.Equal((RequestKind.Wait, RequestStatus.Cancelled, RequestEndReason.CancelledByCaller), (result.Kind, result.Status, result.Reason));
        Assert.Equal("Wait 1000 ms", result.Name);
    }
}

/// <summary>Extension R2: <see cref="AgentHost.NextDueTime"/> (Runtime.md §4.7). Every scenario runs twice — stepping the manual clock by
/// 1 ms (the oracle) and stepping it only to the next due time (and to the scenario's action times) — and must produce exactly the same
/// events; no request may become terminal at a time the due-time stepping skipped.</summary>
public sealed class NextDueTimeTests
{
    /// <summary>A scenario: agents on one host, calls at fixed whole-millisecond times, and an end time.</summary>
    sealed record Scenario(string Name, Func<AgentHost, ManualClock, CharacterAgent[]> Agents, (double At, Action<CharacterAgent[], Context> Call)[] Calls, double End);
    /// <summary>State a scenario's calls share within one run (handles they submitted, scripted platform services).</summary>
    sealed class Context { public readonly Dictionary<string, AgentRequest> Requests = []; public readonly DeferredProvider Provider = new(); }

    /// <summary>A provider whose synthesis completes only when the scenario says so (synchronously: no thread pool).</summary>
    sealed class DeferredProvider : ISpeechProvider
    {
        readonly Queue<(TaskCompletionSource<SpeechAudio> Task, SpeechSynthesisRequest Request)> pending = new();
        public string Name => "Deferred";
        public IReadOnlyList<SpeechVoice> GetVoices() => [FakeSpeechProvider.English];
        public Task<SpeechAudio> SynthesizeAsync(SpeechSynthesisRequest request, CancellationToken cancellation)
        { var tcs = new TaskCompletionSource<SpeechAudio>(); pending.Enqueue((tcs, request)); return tcs.Task; }
        public void Complete(double durationMs)
        {
            var (tcs, request) = pending.Dequeue();
            var words = SpeechText.Words(request.Text).Select((w, i) => new SpeechWordMark(i * 150, w.Start, w.Length)).ToArray();
            tcs.SetResult(new(null, durationMs, words, LipSync.Approximate(request.Text, words, durationMs), [], request.Voice));
        }
    }

    static AgentOptions Options(long seed = 0, bool idle = false, AgentPoint at = default, ISpeechProvider? speech = null, Func<IAudioSink>? speechAudio = null, bool hidden = false,
        IdleOptions? idleOptions = null)
        => new()
        {
            Seed = seed, InitialVisibility = hidden ? AgentVisibility.Hidden : AgentVisibility.Visible, InitialPosition = at,
            Idle = (idleOptions ?? new(true, 1000, 500, 2)) with { Enabled = idle },
            Speech = speech, SpeechOptions = new(Enabled: speech != null ? true : null), SpeechAudio = speechAudio,
        };
    static Func<AgentHost, ManualClock, CharacterAgent[]> One(AgentOptions? options = null, bool nostates = false)
        => (host, _) => [host.Create(RuntimeCharacter.Source(withStates: !nostates), options ?? Options())];
    static Func<AgentHost, ManualClock, CharacterAgent[]> Two(AgentOptions? a = null, AgentOptions? b = null)
        => (host, _) => [host.Create(RuntimeCharacter.Source(), a ?? Options()), host.Create(RuntimeCharacter.Source(), b ?? Options(seed: 1, at: new(100, 0)))];
    static (double, Action<CharacterAgent[], Context>) At(double t, Action<CharacterAgent[], Context> call) => (t, call);
    static (double, Action<CharacterAgent[], Context>) At(double t, Action<CharacterAgent> call) => (t, (a, _) => call(a[0]));
    static (double, Action<CharacterAgent[], Context>) Named(double t, string name, Func<CharacterAgent[], AgentRequest> call) => (t, (a, c) => c.Requests[name] = call(a));
    static (double, Action<CharacterAgent[], Context>) CancelNamed(double t, string name) => (t, (_, c) => c.Requests[name].Cancel());

    static readonly Func<IAudioSink> Silent = () => new EncodedTestSink(EncodedTestSink.Behavior.Plays);

    public static TheoryData<string> Names() { var d = new TheoryData<string>(); foreach (var s in All()) d.Add(s.Name); return d; }

    static IEnumerable<Scenario> All()
    {
        yield return new("empty host", (_, _) => [], [], 500);
        yield return new("no work", One(), [], 500);
        yield return new("animations, sound effect, FIFO", One(), [At(0, a => { a.Play("Greet"); a.Play("Chime"); a.Play("Wave"); })], 1500);
        yield return new("timed wait alone", One(), [At(0, a => a.Wait(500))], 1000);
        yield return new("timed wait after a request", One(), [At(0, a => { a.Play("Greet"); a.Wait(250); a.Play("Wave"); })], 1200);
        yield return new("timed wait zero", One(), [At(10, a => { a.Wait(0); a.Play("Wave"); a.Wait(0); a.Wait(0); })], 500);
        yield return new("timed wait cancelled", One(), [Named(0, "w", a => a[0].Wait(800)), At(0, a => a.Play("Wave")), CancelNamed(333, "w")], 1500);
        yield return new("timed wait interrupted", One(), [At(0, a => { a.Wait(800); a.Wait(300); }), At(250, a => a.Play("Greet", interrupt: true))], 1500);
        yield return new("timed wait stopped", One(), [At(0, a => { a.Play("Greet"); a.Wait(800); a.Hide(); }), At(450, a => a.StopAll())], 1500);
        yield return new("timed wait paused", One(), [At(0, a => a.Wait(500)), At(200, a => a.Pause()), At(900, a => a.Resume()), At(950, a => a.Play("Wave"))], 2000);
        yield return new("timed wait suppresses idle", One(Options(idle: true)), [At(0, a => a.Wait(2500))], 6000);
        yield return new("idle levels", One(Options(seed: 4, idle: true)), [], 7000);
        yield return new("idle after show; hidden agent never idles", One(Options(idle: true, hidden: true)), [At(1500, a => a.Show())], 6000);
        yield return new("request exactly when idle is due", One(Options(seed: 2, idle: true)), [At(1000, a => a.Play("Greet")), At(2300, a => a.Wait(0))], 5000);
        yield return new("interrupt, exit path, named return pending", One(), [At(0, a => { a.Play("Forever"); a.Play("Wave"); }), At(150, a => a.Play("Forever", interrupt: true)),
            At(470, a => a.Think("Hm")), At(480, a => a.Play("Greet"))], 4000);
        yield return new("cancel running and queued", One(), [Named(0, "f", a => a[0].Play("Forever")), Named(0, "w", a => a[0].Play("Wave")), CancelNamed(120, "w"), CancelNamed(250, "f"),
            At(400, a => a.Play("Greet"))], 1500);
        yield return new("reset", One(), [At(0, a => { a.Play("Forever"); a.Think("one two three"); }), At(370, a => a.Reset()), At(400, a => a.Play("Wave"))], 1200);
        yield return new("show and hide", One(Options(hidden: true)), [At(0, a => { a.Show(); a.Hide(); a.Show(fast: true); a.Hide(fast: true); a.Show(); })], 1500);
        yield return new("move, held animation, set position", One(), [At(0, a => { a.MoveTo(200, 0, 300); a.MoveTo(200, 150, 500); }), At(300, a => a.SetPosition(10, 10))], 2500);
        yield return new("move instant, hidden and without states", (host, _) => [host.Create(RuntimeCharacter.Source(withStates: false), Options()), host.Create(RuntimeCharacter.Source(), Options(hidden: true))],
            [At(0, (a, _) => { a[0].MoveTo(100, 0, 250); a[0].MoveTo(0, 0, 0); a[1].MoveTo(50, 50); })], 1000);
        yield return new("move cancelled while paused", One(), [Named(0, "m", a => a[0].MoveTo(300, 0, 200)), At(400, a => a.Pause()), CancelNamed(600, "m"), At(700, a => a.Resume())], 1500);
        yield return new("gestures", One(), [At(0, a => { a.GestureAt(-100, 10); a.GestureAt(12, 10); a.GestureAt(12, 200); })], 1000);
        yield return new("think pacing and balloon hide", One(), [At(0, a => { a.Think("One two three four five"); a.Think("Six"); })], 6000);
        yield return new("speak paced, approximate lip-sync, held Speaking animation", One(), [At(0, a => { a.Play("Greet"); a.Speak("Žluťoučký kůň úpěl"); })], 5000);
        yield return new("speak on a mouth frame with provider visemes and audio", One(Options(speech: new FakeSpeechProvider { ProduceAudio = true }, speechAudio: Silent)),
            [At(0, a => { a.Play("RestPose"); a.Speak("Hello there world"); })], 4000);
        yield return new("speech paused and cancelled", One(Options(speech: new FakeSpeechProvider { ProduceAudio = true }, speechAudio: Silent)),
            [At(0, a => { a.Play("RestPose"); a.Speak("Hello there world"); a.Speak("Second sentence here"); }), At(400, a => a.Pause()), At(777, a => a.Resume()),
             At(1500, a => a.StopAll())], 5000);
        yield return new("deferred synthesis ready while queued and late", (host, _) => [], [], 1);   // replaced below (needs the context's provider)
        yield return new("two agents, fractional times, several due items", Two(Options(seed: 3), Options(seed: 5, at: new(100, 0))),
            [At(0, (a, _) => { a[0].Speak("Mama papa"); a[1].Speak("Hello world again"); a[1].Play("Greet"); a[0].Wait(100); a[0].PlayState("Greetings"); })], 6000);
        yield return new("cross-agent wait, target advanced first", Two(),
            [At(0, (a, c) => { c.Requests["g"] = a[0].Play("Greet"); a[1].Wait(c.Requests["g"]); a[1].Play("Wave"); })], 1500);
        yield return new("cross-agent wait, target advanced later", Two(),
            [At(0, (a, c) => { c.Requests["g"] = a[1].Play("Greet"); a[0].Wait(c.Requests["g"]); a[0].Play("Wave"); a[0].Wait(0); a[0].Think("x"); })], 3000);
        yield return new("cross-agent wait released by cancellation", Two(),
            [At(0, (a, c) => { c.Requests["f"] = a[1].Play("Forever"); a[0].Wait(c.Requests["f"]); a[0].Play("Wave"); }), At(640, (_, c) => c.Requests["f"].Cancel())], 1500);
        yield return new("paused agent beside a running one", Two(),
            [At(0, (a, _) => { a[0].Play("Greet"); a[0].Play("Wave"); a[1].Play("Forever"); }), At(150, (a, _) => a[0].Pause()), At(900, (a, _) => a[0].Resume()), At(1000, (a, _) => a[1].StopAll())], 2000);
        yield return new("interrupt while paused", One(), [At(0, a => a.Play("Forever")), At(100, a => a.Pause()), At(300, a => a.Wait(200, interrupt: true)), At(800, a => a.Resume())], 1500);
        yield return new("balloon off, hidden speech", One(Options(hidden: true)), [At(0, a => { a.Speak("Hidden speech here"); a.Think("thought"); })], 4000);
        yield return new("encoded speech", One(Options(speechAudio: () => new EncodedTestSink(EncodedTestSink.Behavior.Longer))),
            [At(0, a => { a.Play("Greet"); a.Speak("Mama papa", EncodedTestSink.Mp3(1200)); a.Wait(100); }), At(700, a => a.Pause()), At(950, a => a.Resume())], 4000);
    }

    /// <summary>The scenario whose provider completes synthesis by calls (completion is outside logical time: the next due time equals the
    /// processed time once it happened).</summary>
    static Scenario Deferred() => new("deferred synthesis ready while queued and late",
        (host, _) => [],
        [At(0, (a, c) => { a[0].Play("Greet"); a[0].Speak("Hello there world"); a[0].Speak("Again"); }), At(100, (_, c) => c.Provider.Complete(700)), At(1700, (_, c) => c.Provider.Complete(400))],
        3500);

    [Theory]
    [MemberData(nameof(Names))]
    public void SteppingToTheNextDueTimeProducesTheEventsOfOneMillisecondSteps(string name)
    {
        var scenario = name == Deferred().Name ? Deferred() : All().Single(s => s.Name == name);
        var oracle = Run(scenario, dueStepping: false);
        var due = Run(scenario, dueStepping: true);
        Assert.Equal(oracle.Sorted, due.Sorted);
        Assert.Equal(oracle.PerAgent, due.PerAgent);
        Assert.Equal(oracle.Requests, due.Requests);
        // Never skip a time at which a request becomes terminal (inside a call, or at a time the clock stopped at).
        var stops = due.Stops.Concat(scenario.Calls.Select(c => c.At)).ToHashSet();
        Assert.All(due.Ends, end => Assert.Contains(end, stops));
        Assert.True(due.Stops.Count < oracle.Stops.Count || scenario.End < 5, $"{due.Stops.Count} due stops, {oracle.Stops.Count} oracle stops");
    }

    sealed record Outcome(List<string> Events, List<string> Sorted, List<string> PerAgent, List<string> Requests, bool Integral, List<double> Stops, List<double> Ends);

    static Outcome Run(Scenario scenario, bool dueStepping)
    {
        var clock = new ManualClock();
        using var host = new AgentHost(clock);
        var context = new Context();
        var agents = scenario.Name == Deferred().Name
            ? [host.Create(RuntimeCharacter.Source(), Options(speech: context.Provider))]
            : scenario.Agents(host, clock);
        foreach (var agent in agents) agent.BalloonEnabled = !scenario.Name.StartsWith("balloon off", StringComparison.Ordinal);
        var events = new List<AgentEvent>(); var stops = new List<double>(); var handles = new List<AgentRequest>();
        void Track() { foreach (var agent in agents) foreach (var r in agent.QueuedRequests.Append(agent.ActiveRequest)) if (r != null && !handles.Contains(r)) handles.Add(r); }
        void Step(double t) { clock.Set(t); stops.Add(t); events.AddRange(host.Advance()); Track(); }
        var calls = scenario.Calls.OrderBy(c => c.At).ToList();
        int next = 0, guard = 0;
        void Calls(double t)
        {
            while (next < calls.Count && calls[next].At == t)
            {
                calls[next++].Call(agents, context);
                foreach (var r in context.Requests.Values) if (!handles.Contains(r)) handles.Add(r);
                Track();
            }
        }
        Step(0); Calls(0);
        while (clock.NowMs < scenario.End || (dueStepping && host.NextDueTime() == clock.NowMs))
        {
            Assert.True(++guard < 200_000, "stepping does not progress");
            double now = clock.NowMs, target;
            if (dueStepping)
            {
                double? due = host.NextDueTime();
                Assert.True(due == null || due >= now, $"NextDueTime {due} before the processed time {now}");
                double nextCall = next < calls.Count ? calls[next].At : double.PositiveInfinity;
                target = Math.Min(Math.Min(due ?? double.PositiveInfinity, nextCall), scenario.End);
                if (due == now)
                {
                    // Work that became due without time passing (asynchronous completion): advancing at the same time processes it.
                    Step(now);
                    Assert.True(host.NextDueTime() is not double again || again > now, "the same due time after advancing to it");
                    continue;
                }
            }
            else target = Math.Min(Math.Floor(now) + 1, scenario.End);
            Step(target); Calls(target);
        }
        string D(AgentEvent e) => DescribeAs(e, Array.FindIndex(agents, a => a.Id == e.AgentId));
        var described = events.Select(D).ToList();
        var perAgent = events.GroupBy(e => Array.FindIndex(agents, a => a.Id == e.AgentId)).OrderBy(g => g.Key).SelectMany(g => g.Select(D)).ToList();
        var sorted = events.Select((e, i) => (e, i)).OrderBy(p => p.e.TimeMs).ThenBy(p => p.i).Select(p => D(p.e)).ToList();
        var requests = handles.Select(r => FormattableString.Invariant($"{Array.IndexOf(agents, r.Agent)}#{r.Id} {r.Kind} {r.Status} {r.Reason} {r.FailureCode} {r.StartedAtMs:R} {r.EndedAtMs:R}")).OrderBy(s => s, StringComparer.Ordinal).ToList();
        var ends = handles.Where(r => r.EndedAtMs != null).Select(r => r.EndedAtMs!.Value).ToList();
        return new(described, sorted, perAgent, requests, events.All(e => e.TimeMs == Math.Floor(e.TimeMs)), stops, ends);
    }

    /// <summary>Every member of an event that the canonical trace uses (exact times).</summary>
    internal static string Describe(AgentEvent e) => DescribeAs(e, 0);
    internal static string DescribeAs(AgentEvent e, int agent)
    {
        string extra = e switch
        {
            BalloonChangedEvent b => $" {b.Balloon.Visible} {b.Balloon.Kind} {b.Balloon.RevealedLength} {b.Balloon.Complete} {string.Join("|", b.Balloon.VisibleLines)} {b.Balloon.Anchor}",
            RuntimeErrorEvent r => " " + r.Source,
            SpeechStartedEvent s => $" {s.Text} {s.LipSync} {s.DurationMs.ToString("R", CultureInfo.InvariantCulture)}",
            SpeechWordEvent w => $" {w.TextStart} {w.TextLength}",
            FrameChangedEvent f => $" {f.IsResting}",
            RequestFailedEvent f => " " + f.Code,
            MoveStartedEvent m => FormattableString.Invariant($" {m.From.X:R},{m.From.Y:R} {m.To.X:R},{m.To.Y:R} {m.DurationMs:R}"),
            MoveEndedEvent m => FormattableString.Invariant($" {m.Position.X:R},{m.Position.Y:R}"),
            _ => "",
        };
        return FormattableString.Invariant($"{agent} {e.TimeMs:R} {e.GetType().Name} {e.Describe()}{extra}");
    }

    [Fact]
    public void TheNextDueTimeNamesEachKindOfScheduledWork()
    {
        var clock = new ManualClock();
        using var host = new AgentHost(clock);
        Assert.Null(host.NextDueTime());                                    // no agents
        var agent = host.Create(RuntimeCharacter.Source(), Options());
        agent.BalloonEnabled = true;
        Assert.Null(host.NextDueTime());                                    // nothing scheduled
        agent.Play("Chime");                                                // 2 frames of 100 ms, a 250 ms clip on frame 0
        Assert.Equal(0, host.NextDueTime());                                // the call's events and sound cue: delivered by an advance
        host.Advance(); Assert.Equal(100, host.NextDueTime());
        clock.Set(100); host.Advance(); Assert.Equal(200, host.NextDueTime());
        clock.Set(200); host.Advance(); Assert.Equal(250, host.NextDueTime());   // the animation ended; completion waits for the clip
        clock.Set(250); host.Advance(); Assert.Null(host.NextDueTime());
        agent.Wait(400); host.Advance(); Assert.Equal(650, host.NextDueTime());   // a timed wait's end
        clock.Set(650); host.Advance();
        agent.Think("One two");                                             // reading-time pacing: word 2 at 120 + 3 × 45 = 255 ms
        host.Advance(); Assert.Equal(650 + 255, host.NextDueTime());
        clock.Set(905); host.Advance(); Assert.Equal(650 + 1200, host.NextDueTime());   // the 1,200 ms minimum
        clock.Set(1850); host.Advance(); Assert.Equal(1850 + 1500, host.NextDueTime()); // the balloon's hide timer
        agent.IdleEnabled = true;                                           // idle due 1,000 ms after enabling (these options)
        Assert.Equal(2850, host.NextDueTime());
        agent.MoveTo(100, 0, 0);                                            // instant move: completes inside the call
        host.Advance(); Assert.Equal(1850 + 1000, host.NextDueTime());
        agent.Pause(); Assert.Equal(1850, agent.NextDueTime());             // the paused event is undelivered
        host.Advance(); Assert.Null(host.NextDueTime()); Assert.Null(agent.NextDueTime());
        agent.Resume(); host.Advance(); Assert.Equal(2850, agent.NextDueTime());
        agent.Dispose(); Assert.Null(agent.NextDueTime());
    }

    [Fact]
    public void AsynchronousCompletionIsDueAtTheProcessedTime()
    {
        var clock = new ManualClock();
        using var host = new AgentHost(clock);
        var provider = new DeferredProvider();
        var agent = host.Create(RuntimeCharacter.Source(withStates: false), Options(speech: provider));   // no Speaking animation
        var speak = agent.Speak("Hello there");
        Assert.Equal(RequestStatus.Running, speak.Status);
        host.Advance(); Assert.Null(host.NextDueTime());                    // waiting for the provider: outside logical time
        clock.Set(300); host.Advance(); Assert.Null(host.NextDueTime());
        provider.Complete(500);
        Assert.Equal(300, host.NextDueTime());                              // due now: advancing at the same time processes it
        host.Advance();
        Assert.Equal(300, speak.Agent.SpeechState!.StartedAtMs);
        Assert.InRange(host.NextDueTime()!.Value, 300.001, 450);           // a mouth change or the second word (at 450)
    }
}

/// <summary>A speech output for encoded audio with scripted platform behavior (R3 tests): it records what the runtime sends.</summary>
public sealed class EncodedTestSink(EncodedTestSink.Behavior behavior) : IEncodedAudioSink
{
    public enum Behavior { Plays, CannotDecode, DecoderError, PlaybackError, Throws, Shorter, Longer, FailsLater, NotEncoded }
    public readonly List<string> Log = [];
    public Action<string>? Later;
    public static EncodedAudio Mp3(int durationMs) => new(FakeMp3, EncodedAudio.Mpeg, durationMs);
    /// <summary>Two MPEG-2 Layer III frames (16 kHz, 8 kbit/s, mono) of silence.</summary>
    public static readonly byte[] FakeMp3 = [.. Frame(), .. Frame()];
    static byte[] Frame() { var f = new byte[36]; f[0] = 0xFF; f[1] = 0xF3; f[2] = 0x18; f[3] = 0xC4; return f; }
    public void Play(WaveAudio clip, double offsetMs) => Log.Add(FormattableString.Invariant($"play wave {offsetMs:R}"));
    public void PlayEncoded(EncodedAudio audio, double offsetMs, Action<string> problem)
    {
        Log.Add(FormattableString.Invariant($"play {audio.MediaType} {audio.DurationMs} {offsetMs:R}"));
        switch (behavior)
        {
            case Behavior.CannotDecode: problem("no decoder for " + audio.MediaType); break;
            case Behavior.DecoderError: problem("decoder error"); break;
            case Behavior.PlaybackError: problem("output device lost"); problem("a second report of the same failure"); break;
            case Behavior.Throws: throw new InvalidOperationException("platform failure");
            case Behavior.FailsLater: Later = problem; break;
        }
    }
    public void Stop() => Log.Add("stop");
    public void Dispose() { }
}

/// <summary>Extension R3: recorded speech from encoded audio with a declared duration (Runtime.md §16.5; CharacterPack.md §8.1).</summary>
public sealed class EncodedSpeechTests
{
    static (CharacterAgent Agent, EncodedTestSink Sink) Agent(ManualClock clock, EncodedTestSink.Behavior behavior, bool withOutput = true)
    {
        var sink = new EncodedTestSink(behavior);
        Func<IAudioSink>? output = !withOutput ? null : behavior == EncodedTestSink.Behavior.NotEncoded ? () => new RuntimeCharacter.Sink([], clock) : () => sink;
        var agent = RuntimeCharacter.Agent(clock, new AgentOptions { SpeechAudio = output });
        agent.BalloonEnabled = true;
        return (agent, sink);
    }

    /// <summary>The logical events (everything but speech-audio runtime errors) of the reference scenario under one platform behavior.</summary>
    static (List<string> Logical, List<AgentEvent> All, EncodedTestSink Sink, AgentRequest Speak) Scenario(EncodedTestSink.Behavior behavior, bool pause = false, bool cancel = false,
        double step = 10, bool withOutput = true)
    {
        var clock = new ManualClock();
        var (agent, sink) = Agent(clock, behavior, withOutput);
        using (agent)
        {
            agent.Play("RestPose");
            var speak = agent.Speak("Mama papa world", EncodedTestSink.Mp3(1300));
            agent.Wait(200);
            var events = new List<AgentEvent>(agent.Advance());
            while (clock.NowMs < 3500)
            {
                clock.Advance(step); events.AddRange(agent.Advance());
                if (pause && clock.NowMs == 500) agent.Pause();
                if (pause && clock.NowMs == 900) agent.Resume();
                if (behavior == EncodedTestSink.Behavior.FailsLater && clock.NowMs == 300) sink.Later?.Invoke("decoding failed later");
                if (cancel && clock.NowMs == 800) speak.Cancel();
            }
            var logical = events.Where(e => e is not RuntimeErrorEvent { Source: "speech-audio" }).Select(NextDueTimeTests.Describe).ToList();
            return (logical, events, sink, speak);
        }
    }

    [Fact]
    public void TheDeclaredDurationTimesTheSpeech()
    {
        var (_, events, sink, speak) = Scenario(EncodedTestSink.Behavior.Plays);
        var started = events.OfType<SpeechStartedEvent>().Single();
        Assert.Equal((100.0, 1300.0, LipSyncSource.Approximate), (started.TimeMs, started.DurationMs, started.LipSync));
        Assert.Equal(1400, speak.EndedAtMs);
        Assert.True(speak.SpeechHasAudio); Assert.Equal(1300, speak.SpeechDurationMs);
        Assert.Empty(events.OfType<SpeechWordEvent>());                     // recorded speech without word marks
        Assert.True(events.Any(e => e is BalloonChangedEvent { Balloon: { Complete: true, RevealedLength: 15 } } b && b.TimeMs == 1400),
            string.Join("\n", events.OfType<BalloonChangedEvent>().Select(NextDueTimeTests.Describe)));
        Assert.Contains(events, e => e is MouthChangedEvent { Shape: not null });
        Assert.DoesNotContain(events, e => e is RuntimeErrorEvent);
        // Sent at the start (offset 0), stopped at the end so that longer decoded audio is cut there (the last stop: disposal).
        Assert.Equal(["stop", "play audio/mpeg 1300 0", "stop", "stop"], sink.Log);
        var wait = events.OfType<RequestCompletedEvent>().Single(e => e.Kind == RequestKind.Wait);
        Assert.Equal(1600, wait.TimeMs);
    }

    [Theory]
    [InlineData(EncodedTestSink.Behavior.CannotDecode)]
    [InlineData(EncodedTestSink.Behavior.DecoderError)]
    [InlineData(EncodedTestSink.Behavior.PlaybackError)]
    [InlineData(EncodedTestSink.Behavior.Throws)]
    [InlineData(EncodedTestSink.Behavior.Shorter)]
    [InlineData(EncodedTestSink.Behavior.Longer)]
    [InlineData(EncodedTestSink.Behavior.FailsLater)]
    [InlineData(EncodedTestSink.Behavior.NotEncoded)]
    public void APlatformProblemNeverChangesLogicalBehavior(EncodedTestSink.Behavior behavior)
    {
        foreach (var (pause, cancel) in new[] { (false, false), (true, false), (false, true), (true, true) })
        {
            var reference = Scenario(EncodedTestSink.Behavior.Plays, pause, cancel);
            var actual = Scenario(behavior, pause, cancel);
            Assert.Equal(reference.Logical, actual.Logical);
            int errors = actual.All.Count(e => e is RuntimeErrorEvent { Source: "speech-audio" });
            bool fails = behavior is not (EncodedTestSink.Behavior.Shorter or EncodedTestSink.Behavior.Longer);
            Assert.Equal(fails ? 1 : 0, errors);                            // at most one per speech, also across pause and resume
        }
    }

    [Fact]
    public void ProblemsDuringThePlayCallAreAtTheSpeechStartLaterOnesAtTheProcessedTime()
    {
        var now = Scenario(EncodedTestSink.Behavior.DecoderError);
        Assert.Equal(100, now.All.OfType<RuntimeErrorEvent>().Single().TimeMs);
        var later = Scenario(EncodedTestSink.Behavior.FailsLater);
        Assert.Equal(300, later.All.OfType<RuntimeErrorEvent>().Single().TimeMs);
        var none = Scenario(EncodedTestSink.Behavior.Plays, withOutput: false);
        Assert.Contains("no speech audio output", now.All.Concat(none.All).OfType<RuntimeErrorEvent>().Last().Message);
    }

    [Fact]
    public void PauseStopsTheAudioAndResumeRestartsItAtTheLogicalOffset()
    {
        var (_, _, sink, speak) = Scenario(EncodedTestSink.Behavior.Plays, pause: true);
        Assert.Equal(["stop", "play audio/mpeg 1300 0", "stop", "stop", "play audio/mpeg 1300 400", "stop", "stop"], sink.Log);
        Assert.Equal(1800, speak.EndedAtMs);
        var cancelled = Scenario(EncodedTestSink.Behavior.Plays, cancel: true);
        Assert.Equal(["stop", "play audio/mpeg 1300 0", "stop", "stop"], cancelled.Sink.Log);
        Assert.Equal(RequestEndReason.CancelledByCaller, cancelled.Speak.Reason);
    }

    [Fact]
    public void ALateStartSkipsTheAudioWithOneErrorAndKeepsTheLogicalTimes()
    {
        var fine = Scenario(EncodedTestSink.Behavior.Plays, step: 10);
        var coarse = Scenario(EncodedTestSink.Behavior.Plays, step: 3500);
        Assert.Equal(fine.Logical.Where(e => !e.Contains("Balloon")), coarse.Logical.Where(e => !e.Contains("Balloon")));
        var error = Assert.Single(coarse.All.OfType<RuntimeErrorEvent>());
        Assert.Equal(("speech-audio", 100.0), (error.Source, error.TimeMs));
        Assert.DoesNotContain(coarse.Sink.Log, l => l.StartsWith("play", StringComparison.Ordinal));
        var late = Scenario(EncodedTestSink.Behavior.Plays, step: 500);   // advanced at 500: 400 ms into the speech
        Assert.Contains("play audio/mpeg 1300 400", late.Sink.Log);
    }

    [Fact]
    public void EncodedAudioValidatesItsArgumentsAndCopiesTheBytes()
    {
        byte[] bytes = [1, 2, 3];
        var audio = new EncodedAudio(bytes, "AUDIO/MPEG", 0);
        bytes[0] = 9;
        Assert.Equal((byte)1, audio.Data.Span[0]); Assert.Equal("audio/mpeg", audio.MediaType);
        Assert.Throws<ArgumentException>(() => new EncodedAudio(bytes, "audio/wav", 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => new EncodedAudio(bytes, EncodedAudio.Mpeg, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new EncodedAudio(bytes, EncodedAudio.Mpeg, 600_001));
        var clock = new ManualClock();
        using var agent = RuntimeCharacter.Agent(clock);
        Assert.Throws<ArgumentException>(() => agent.Speak(new string('a', 4097), audio));
        var zero = agent.Speak("x", audio);
        var events = RuntimeCharacter.Run(agent, clock, 1000);
        Assert.Equal((RequestStatus.Completed, 0), (zero.Status, zero.SpeechDurationMs));     // a declared duration of 0
        var speech = events.OfType<SpeechStartedEvent>().Single();
        Assert.Equal(speech.TimeMs, events.OfType<SpeechEndedEvent>().Single().TimeMs);
    }

    [Fact]
    public void AWaveResourceIsRecordedSpeechTimedByItsPortableDecode()
    {
        var clock = new ManualClock();
        using var agent = RuntimeCharacter.Agent(clock, new AgentOptions { SpeechAudio = () => new RuntimeCharacter.Sink([], clock) });
        var wave = WaveAudio.Read(RuntimeCharacter.Pcm(700));
        var speak = agent.Speak(new SpeechContent("Mama papa", wave));
        RuntimeCharacter.Run(agent, clock, 1000);
        Assert.Equal(700, speak.SpeechDurationMs);
    }
    // ---------------------------------------------------------------- mouth cues at logical times (Runtime.md §15.3, §4.7)
    /// <summary>Runs one speech to its end, stepping a manual clock either only to <see cref="CharacterAgent.NextDueTime"/> or every whole
    /// millisecond; returns the mouth events and the sequence of presented mouths (consecutive repeats removed).</summary>
    static (List<(double Time, MouthShape? Shape)> Events, List<MouthShape?> Shown) RunMouth(double start, Func<CharacterAgent, AgentRequest> speak, bool due)
    {
        var clock = new ManualClock(start);
        using var agent = RuntimeCharacter.Agent(clock);
        var request = speak(agent);
        var events = new List<(double, MouthShape?)>(); var shown = new List<MouthShape?>();
        void Step()
        {
            foreach (var e in agent.Advance()) if (e is MouthChangedEvent m) events.Add((m.TimeMs, m.Shape));
            var mouth = agent.CurrentFrame.Mouth; if (shown.Count == 0 || shown[^1] != mouth) shown.Add(mouth);
        }
        Step();
        for (int i = 0; i < 100_000 && !request.IsTerminal; i++)
        {
            if (due) { double next = agent.NextDueTime() ?? throw new InvalidOperationException("nothing due"); if (next > clock.NowMs) clock.Set(next); }
            else clock.Set(Math.Floor(clock.NowMs) + 1);
            Step();
        }
        Assert.True(request.IsTerminal);
        return (events, shown);
    }

    [Fact]
    public void EstimatedMouthCuesTakeEffectAtStartPlusOffsetInDueAndMillisecondSteps()
    {
        // "Mama papa world" with a declared 1,300 ms (approximate lip-sync, Runtime.md §15.2) started at 100: (100 + c) − 100 rounds below c for
        // several fractional offsets c, which must not lose or delay a change.
        var cues = LipSync.Approximate("Mama papa world", [], 1300);
        Func<CharacterAgent, AgentRequest> speak = a => a.Speak("Mama papa world", new EncodedAudio(new byte[] { 0xFF, 0xF3, 0x18, 0xC4 }, EncodedAudio.Mpeg, 1300));
        var byDue = RunMouth(100, speak, due: true); var byMs = RunMouth(100, speak, due: false);
        Assert.Equal(cues.Select(c => (100 + c.TimeMs, c.Shape)), byDue.Events);
        Assert.Equal(byMs.Events, byDue.Events);
        Assert.Equal(byMs.Shown, byDue.Shown);
        Assert.Equal(cues.Select(c => c.Shape), byDue.Shown);
    }

    [Fact]
    public void RecordedWholeMillisecondCuesAfterAFractionalStartAreNotLost()
    {
        // Started at 1,000.7 ms: (1000.7 + 1999) − 1000.7 < 1999 in binary64.
        VisemeCue[] mouth = [new(0, MouthShape.Wide2), new(1999, MouthShape.Medium), new(2500, null)];
        Assert.True((1000.7 + 1999) - 1000.7 < 1999);
        Func<CharacterAgent, AgentRequest> speak = a => a.Speak(new SpeechContent("Hello world", null, 3000, Mouth: mouth));
        var byDue = RunMouth(1000.7, speak, due: true); var byMs = RunMouth(1000.7, speak, due: false);
        Assert.Equal([(1000.7, MouthShape.Wide2), (1000.7 + 1999, MouthShape.Medium), (1000.7 + 2500, null)], byDue.Events);
        Assert.Equal(byMs.Events, byDue.Events);
        Assert.Equal(byMs.Shown, byDue.Shown);
        Assert.Equal([MouthShape.Wide2, MouthShape.Medium, null], byDue.Shown);
    }
}
