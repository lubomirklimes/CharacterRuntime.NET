using CharacterRuntime.Core;
using Xunit;
using static CharacterRuntime.Tests.RuntimeCharacter;

namespace CharacterRuntime.Tests;

/// <summary>RT-2/RT-3/RT-4: request lifecycle, visibility, states and idle scheduling.</summary>
public sealed class RequestLifecycleTests
{
    [Fact]
    public async Task SubmittingStartingAndCompletingAreSeparateObservations()
    {
        var clock = new ManualClock(); using var agent = Agent(clock);
        var greet = agent.Play("Greet"); var wave = agent.Play("Wave");
        Assert.Equal(RequestStatus.Running, greet.Status); Assert.Equal(RequestStatus.Queued, wave.Status);
        Assert.True(await greet.Started); Assert.False(wave.Started.IsCompleted);
        RunUntil(agent, clock, () => wave.IsTerminal);
        Assert.True(await wave.Started);
        var result = await wave.Completion;
        Assert.Equal((RequestStatus.Completed, RequestEndReason.Completed, 300.0, 500.0), (result.Status, result.Reason, result.StartedAtMs!.Value, result.EndedAtMs));
        Assert.Equal(300, (await greet.Completion).EndedAtMs);
    }

    [Fact]
    public async Task CancellingAQueuedRequestRemovesItAndRepeatedCancellationIsANoOp()
    {
        var clock = new ManualClock(); using var agent = Agent(clock);
        var greet = agent.Play("Greet"); var wave = agent.Play("Wave"); var chime = agent.Play("Chime");
        Assert.True(wave.Cancel()); Assert.False(wave.Cancel()); Assert.False(agent.Cancel(wave));
        Assert.False(await wave.Started);
        Assert.Equal((RequestStatus.Cancelled, RequestEndReason.CancelledByCaller), ((await wave.Completion).Status, (await wave.Completion).Reason));
        RunUntil(agent, clock, () => chime.IsTerminal);
        Assert.Equal(RequestStatus.Completed, greet.Status); Assert.Equal(300, chime.StartedAtMs); // Wave never played
    }

    [Fact]
    public void CancellingTheRunningRequestStopsGracefullyThroughItsExitBeforeTheNextAnimation()
    {
        var clock = new ManualClock(); using var agent = Agent(clock);
        var forever = agent.Play("Forever");
        Run(agent, clock, 250);
        Assert.True(forever.Cancel());
        Assert.Equal((RequestStatus.Cancelled, 250.0), (forever.Status, forever.EndedAtMs!.Value));
        var greet = agent.Play("Greet");
        var events = RunUntil(agent, clock, () => greet.IsTerminal);
        // Forever's frame 0 exits to frame 1 (silently, as for an interrupt), then Greet plays.
        Assert.Contains(events, e => e is AnimationStartedEvent { AnimationName: "Forever", Cause: "interrupt-exit", FrameIndex: 1 });
        Assert.Equal(350, events.OfType<AnimationStartedEvent>().Single(e => e.AnimationName == "Greet").TimeMs);
    }

    [Fact]
    public void InterruptCancelsTheRunningAndQueuedRequestsWithReasonInterrupted()
    {
        var clock = new ManualClock(); using var agent = Agent(clock);
        var forever = agent.Play("Forever"); var queued = agent.Play("Greet");
        Run(agent, clock, 120);
        var wave = agent.Play("Wave", interrupt: true);
        Assert.Equal(RequestEndReason.Interrupted, forever.Reason); Assert.Equal(RequestEndReason.Interrupted, queued.Reason);
        RunUntil(agent, clock, () => wave.IsTerminal);
        Assert.Equal(RequestStatus.Completed, wave.Status);
    }

    [Fact]
    public void StopAllKeepsVisibilityTransitionsUnlessTheyAreNamed()
    {
        var clock = new ManualClock(); using var agent = Agent(clock, hidden: true);
        var forever = agent.Play("Forever"); var show = agent.Show(); var greet = agent.Play("Greet"); var hide = agent.Hide();
        Assert.Equal(2, agent.StopAll());
        Assert.Equal((RequestEndReason.Stopped, RequestEndReason.Stopped), (forever.Reason, greet.Reason));
        RunUntil(agent, clock, () => hide.IsTerminal);
        Assert.Equal((RequestStatus.Completed, RequestStatus.Completed), (show.Status, hide.Status));
        Assert.Equal(AgentVisibility.Hidden, agent.Visibility);
        var again = agent.Show(); Assert.Equal(1, agent.StopAll(RequestKind.Show)); Assert.Equal(RequestEndReason.Stopped, again.Reason);
    }

    [Fact]
    public async Task FailuresAreDataAndAsyncCancellationReturnsAResult()
    {
        var clock = new ManualClock(); using var agent = Agent(clock);
        var missing = agent.Play("Missing");
        Assert.False(await missing.Started);
        var failed = await missing.Completion;
        Assert.Equal((RequestStatus.Failed, RequestEndReason.Failed, "Unknown animation: Missing"), (failed.Status, failed.Reason, failed.Detail));
        Assert.Throws<AgentRequestException>(() => failed.EnsureCompleted());
        Assert.Equal(RequestStatus.Failed, agent.PlayState("Nope").Status);
        using var cts = new CancellationTokenSource();
        var task = agent.PlayAsync("Forever", cts.Token);
        Run(agent, clock, 50); cts.Cancel();
        var result = await task;
        Assert.Equal((RequestStatus.Cancelled, RequestEndReason.CancelledByCaller), (result.Status, result.Reason));
    }

    [Fact]
    public async Task EveryAcceptedRequestReachesExactlyOneTerminalStateUnderRandomOperations()
    {
        for (int seed = 1; seed <= 40; seed++)
        {
            var clock = new ManualClock(); var agent = Agent(clock, new() { Speech = new FakeSpeechProvider(), Idle = new(true, 200, 100, 1), Seed = seed }, idle: true);
            agent.SpeechEnabled = true; agent.BalloonEnabled = true;
            var rng = new AgentRandom(seed * 31); var handles = new List<AgentRequest>(); var completions = new Dictionary<AgentRequest, int>();
            string[] animations = ["Greet", "Wave", "Forever", "Chime", "Talk", "Missing"];
            for (int step = 0; step < 300; step++)
            {
                switch (rng.NextInt(14))
                {
                    case 0: case 1: handles.Add(agent.Play(animations[rng.NextInt(animations.Length)], rng.NextInt(4) == 0)); break;
                    case 2: handles.Add(agent.Show(rng.NextInt(2) == 0)); break;
                    case 3: handles.Add(agent.Hide(rng.NextInt(2) == 0)); break;
                    case 4: handles.Add(agent.MoveTo(rng.NextInt(400), rng.NextInt(300))); break;
                    case 5: handles.Add(agent.Speak("Ahoj světe, jak se máš?")); break;
                    case 6: handles.Add(agent.Think("Hmm")); break;
                    case 7: if (handles.Count > 0) handles.Add(agent.Wait(handles[rng.NextInt(handles.Count)])); break;
                    case 8: if (handles.Count > 0) handles[rng.NextInt(handles.Count)].Cancel(); break;
                    case 9: agent.StopAll(); break;
                    case 10: if (rng.NextInt(2) == 0) agent.Pause(); else agent.Resume(); break;
                    case 11: handles.Add(agent.PlayState(rng.NextInt(2) == 0 ? "Greetings" : "Speaking")); break;
                    case 12: if (rng.NextInt(10) == 0) agent.Reset(); break;
                    default: handles.Add(agent.GestureAt(rng.NextInt(400) - 200, rng.NextInt(300) - 150)); break;
                }
                clock.Advance(rng.NextInt(200)); agent.Advance();
            }
            foreach (var h in handles) _ = h.Completion.ContinueWith(_ => { lock (completions) completions[h] = completions.GetValueOrDefault(h) + 1; }, TaskContinuationOptions.ExecuteSynchronously);
            agent.Resume(); Run(agent, clock, 2000, 50);
            agent.Dispose();
            Assert.All(handles, h => Assert.True(h.IsTerminal, $"seed {seed}: {h} {h.Detail} not terminal"));
            var results = await Task.WhenAll(handles.Select(h => h.Completion)).WaitAsync(TimeSpan.FromSeconds(5));
            // Continuations run asynchronously (never inside Advance): wait for all of them instead of a fixed delay, which is flaky under
            // load, then check that each handle completed exactly once.
            for (int wait = 0; wait < 500; wait++) { lock (completions) if (completions.Count == handles.Count) break; await Task.Delay(10); }
            await Task.Delay(10);
            lock (completions) Assert.All(handles, h => Assert.Equal(1, completions[h]));
            Assert.Equal(handles.Select(h => h.Status), results.Select(r => r.Status));
            Assert.True(agent.Scheduler.Requests.Count <= 128);
        }
    }

    [Fact]
    public void ShowAndHidePlayTheirStatesThenChangeVisibility()
    {
        var clock = new ManualClock(); using var agent = Agent(clock, hidden: true);
        var show = agent.Show();
        Assert.Equal(AgentVisibility.Showing, agent.Visibility);
        var events = RunUntil(agent, clock, () => show.IsTerminal);
        Assert.Equal(AgentVisibility.Visible, agent.Visibility); Assert.Equal(200, show.EndedAtMs);
        Assert.Contains(events, e => e is AnimationStartedEvent { AnimationName: "Appear" });
        Assert.Equal([AgentVisibility.Showing, AgentVisibility.Visible], events.OfType<VisibilityChangedEvent>().Select(e => e.Visibility));
        var again = agent.Show(); Assert.Equal(RequestStatus.Completed, again.Status); // already visible: at once
        var hide = agent.Hide(); Assert.Equal(AgentVisibility.Hiding, agent.Visibility);
        RunUntil(agent, clock, () => hide.IsTerminal);
        Assert.Equal(AgentVisibility.Hidden, agent.Visibility); Assert.False(agent.CurrentFrame.Visible);
        Assert.Equal(RequestStatus.Completed, agent.Hide().Status); // already hidden
        var fast = agent.Show(fast: true); Assert.Equal(AgentVisibility.Visible, agent.Visibility); Assert.Equal(RequestStatus.Completed, fast.Status);
    }

    [Fact]
    public void MissingTransitionsNeverPreventVisibilityChanges()
    {
        var clock = new ManualClock(); using var agent = Agent(clock, null, Source(withStates: false), hidden: true);
        var show = agent.Show(); Assert.Equal((RequestStatus.Completed, AgentVisibility.Visible), (show.Status, agent.Visibility));
        var hide = agent.Hide(); Assert.Equal((RequestStatus.Completed, AgentVisibility.Hidden), (hide.Status, agent.Visibility));
    }

    [Fact]
    public void ShowWhileHidePendingAndCancelledTransitionsFollowTheDocumentedRules()
    {
        var clock = new ManualClock(); using var agent = Agent(clock);
        var hide = agent.Hide(); var show = agent.Show();
        RunUntil(agent, clock, () => show.IsTerminal);
        Assert.Equal(AgentVisibility.Visible, agent.Visibility); Assert.Equal(400, show.EndedAtMs); // FIFO: Hide (200 ms), then Show
        var hide2 = agent.Hide(); Run(agent, clock, 50); agent.Reset();
        Assert.Equal((RequestStatus.Cancelled, AgentVisibility.Visible), (hide2.Status, agent.Visibility)); // the hide did not happen
        // Hide during a speech: queued after it (FIFO).
        agent.BalloonEnabled = true; var speak = agent.Speak("One two three"); var hide3 = agent.Hide();
        RunUntil(agent, clock, () => hide3.IsTerminal);
        Assert.True(hide3.StartedAtMs >= speak.EndedAtMs);
        Assert.False(agent.Balloon.Visible);
    }

    [Fact]
    public async Task StatesChooseWithTheAgentRandomStreamAndAreInterruptible()
    {
        var picks = new HashSet<string>();
        for (int seed = 0; seed < 12; seed++)
        {
            var clock = new ManualClock(); using var agent = Agent(clock, new() { Seed = seed });
            var state = agent.PlayState("greetings");
            var events = RunUntil(agent, clock, () => state.IsTerminal);
            picks.Add(events.OfType<AnimationStartedEvent>().First().AnimationName);
            Assert.Contains(events, e => e is StateRequestedEvent { StateName: "GREETINGS" });
        }
        Assert.Equal(["Greet", "Wave"], picks.Order()); // "Missing" is never chosen
        var c = new ManualClock(); using var a = Agent(c);
        var s = a.PlayState("Greetings"); Run(a, c, 50);
        var play = a.Play("Chime"); // explicit requests preempt a running state request
        Assert.Equal(RequestEndReason.Interrupted, s.Reason);
        // A state request that would start while later requests are queued is skipped.
        var first = a.Play("Greet"); var queuedState = a.PlayState("Greetings"); var after = a.Play("Wave");
        RunUntil(a, c, () => after.IsTerminal);
        Assert.Equal((RequestStatus.Cancelled, RequestEndReason.Interrupted, false), (queuedState.Status, queuedState.Reason, await queuedState.Started));
    }

    [Fact]
    public void IdleProgressesThroughLevelsResetsOnActivityAndStopsWhenHidden()
    {
        var clock = new ManualClock();
        using var agent = Agent(clock, new() { Idle = new(Enabled: true, FirstDelayMs: 1000, IntervalMs: 500, PlaysBeforeNextLevel: 2) }, idle: true);
        var events = Run(agent, clock, 6000);
        var idle = events.OfType<RequestStartedEvent>().Where(e => e.Kind == RequestKind.Idle).ToArray();
        // Level 1 at 1,000 and 1,600 (100 ms animation + 500 ms gap), level 2 twice, then level 3 persists.
        Assert.Equal([1000.0, 1600, 2200, 2800, 3400, 4000, 4600, 5200, 5800], idle.Select(e => e.TimeMs));
        Assert.Equal(["IDLINGLEVEL1", "IDLINGLEVEL1", "IDLINGLEVEL2", "IDLINGLEVEL2", "IDLINGLEVEL3", "IDLINGLEVEL3"], idle.Take(6).Select(e => e.Name));
        Assert.Equal([2, 3], events.OfType<IdleLevelChangedEvent>().Select(e => e.Level));
        // An explicit request preempts the idle animation and resets the progression.
        var greet = agent.Play("Greet"); Run(agent, clock, 1000);
        Assert.Equal(1, agent.IdleLevel);
        var later = Run(agent, clock, 1000).OfType<RequestStartedEvent>().Where(e => e.Kind == RequestKind.Idle).ToArray();
        Assert.Equal(greet.EndedAtMs + 1000, later[0].TimeMs);
        var hide = agent.Hide(); RunUntil(agent, clock, () => hide.IsTerminal);
        Assert.DoesNotContain(Run(agent, clock, 5000), e => e is RequestStartedEvent { Kind: RequestKind.Idle });
        agent.IdleEnabled = false; var show = agent.Show(); RunUntil(agent, clock, () => show.IsTerminal);
        Assert.DoesNotContain(Run(agent, clock, 5000), e => e is RequestStartedEvent { Kind: RequestKind.Idle });
    }

    [Fact]
    public void IdleWaitsDuringPauseAndCharactersWithoutIdleStatesNeverIdle()
    {
        var clock = new ManualClock();
        using var agent = Agent(clock, new() { Idle = new(true, 1000, 500, 3) }, idle: true);
        Run(agent, clock, 500); agent.Pause(); Run(agent, clock, 2000); agent.Resume();
        var events = Run(agent, clock, 1000);
        Assert.Equal(3000, events.OfType<RequestStartedEvent>().First(e => e.Kind == RequestKind.Idle).TimeMs);
        using var none = Agent(clock, new() { Idle = new(true, 10, 10, 1) }, Source(withStates: false), idle: true);
        Assert.Equal(0, none.IdleLevel);
        Assert.DoesNotContain(Run(none, clock, 2000), e => e is RequestStartedEvent);
    }
    [Fact]
    public void IdleCountsFromTheAgentsCreationNotFromTimeZero()
    {
        // An agent created visible at 10,000 ms that never had a request: the first idle is due 4,000 ms after its creation (the processed
        // time before the first advance, Runtime.md §4.7), never at a time before it existed (Runtime.md §2, §12).
        var clock = new ManualClock(10_000);
        using var late = Agent(clock, idle: true);
        Assert.Equal(14_000, late.NextDueTime());
        var events = Run(late, clock, 5000);
        Assert.Equal([14_000.0], events.OfType<RequestStartedEvent>().Where(e => e.Kind == RequestKind.Idle).Select(e => e.TimeMs));
        Assert.All(events, e => Assert.True(e.TimeMs >= 10_000));
        // Created at 1,000 ms and paused for 2,000 ms before its first request: 1,000 + 4,000 + 2,000.
        var early = new ManualClock(1000);
        using var paused = Agent(early, idle: true);
        Run(paused, early, 500); paused.Pause(); Run(paused, early, 2000); paused.Resume();
        Assert.Equal(7000, Run(paused, early, 4000).OfType<RequestStartedEvent>().First(e => e.Kind == RequestKind.Idle).TimeMs);
    }
}
