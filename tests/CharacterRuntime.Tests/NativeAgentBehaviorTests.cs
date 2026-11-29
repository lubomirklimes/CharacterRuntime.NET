using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterRuntime.Tests.Baseline;
using Xunit;
using static CharacterRuntime.Tests.RuntimeCharacter;
using static CharacterRuntime.Tests.Baseline.SyntheticAcs;

namespace CharacterRuntime.Tests;

/// <summary>Original synthetic characters for the native agent-level behavior tests (every byte made by SyntheticAcs). 1 tick = 10 ms.</summary>
static class BehaviorCharacter
{
    static byte[] Fill(int w, int h, byte value) => Enumerable.Repeat(value, w * h).ToArray();
    static readonly byte[] AllMouths = Enumerable.Range(0, 7).SelectMany(t => Mouth(t, 1 + t % 2, 2, 2)).ToArray();

    /// <summary>A frame with one image.</summary>
    public static SFrame Img(ushort ticks = 10, short exit = -1, params (int Target, int Percent)[] branches)
        => new(ticks, [(0, 0, 0)], -1, exit, branches.Length == 0 ? null : branches);
    /// <summary>A frame without images.</summary>
    public static SFrame Blank(ushort ticks = 10, short exit = -1, params (int Target, int Percent)[] branches)
        => new(ticks, [], -1, exit, branches.Length == 0 ? null : branches);
    public static SAnimation Simple(string name, params SFrame[] frames) => new(name, 2, "", frames);

    public static AcsCharacterSource Source(IEnumerable<SAnimation> animations, params (string, string[])[] states)
    {
        var images = new List<byte[]>
        {
            Image(8, 6, Fill(8, 6, 1), 0, compressed: false, region: false),  // 0 body
            Image(4, 2, Fill(4, 2, 2), 0, compressed: true, region: false),   // 1 mouth A
            Image(4, 2, Fill(4, 2, 3), 0, compressed: false, region: false),  // 2 mouth B
        };
        return new(AcsDocument.Open(Build(24, 20, 0, [0x00ff00ff, 0x00102030, 0x00c04010, 0x0020a040], states, animations.ToList(), images, [Pcm(250)],
            new Guid("a5b2c3d4-0000-4000-8000-000000008000")), "Behavior.acs"));
    }

    /// <summary>
    /// Still, Other: two 100 ms frames. Long: frame 0 lasts 1,000 ms and exits to 1; frame 1 exits −2; frame 2 exits −1; frame 3 is not on
    /// the exit path. WithReturn: named return to Ret. Talk and Walk loop on frame 0 (exit to frame 1). Idle animations last 500 ms.
    /// </summary>
    public static List<SAnimation> Animations() =>
    [
        Simple("Still", Img(), Img()), Simple("Other", Img(), Img()),
        Simple("Long", Img(100, 1), Img(10, -2), Img(10, -1), Img()),
        new("WithReturn", 0, "Ret", [Img(), Img()]), Simple("Ret", Img(), Img()),
        Simple("Appear", Img(), Img()), Simple("Vanish", Img(), Img()),
        Simple("Talk", new SFrame(10, [(0, 0, 0)], -1, 1, [(0, 100)], AllMouths), Img()),
        Simple("Walk", Img(10, 1, (0, 100)), Img()), Simple("Point", Img(), Img()),
        Simple("I1", Img(50)), Simple("I2", Img(50)), Simple("I3", Img(50)),
    ];
    public static (string, string[])[] States(Func<string, bool>? keep = null)
    {
        (string, string[])[] all =
        [
            ("SHOWING", ["Appear"]), ("HIDING", ["Vanish"]), ("SPEAKING", ["Talk"]),
            ("MOVINGLEFT", ["Walk"]), ("MOVINGRIGHT", ["Walk"]), ("MOVINGUP", ["Walk"]), ("MOVINGDOWN", ["Walk"]),
            ("GESTURINGLEFT", ["Point"]), ("GESTURINGRIGHT", ["Point"]), ("GESTURINGUP", ["Point"]), ("GESTURINGDOWN", ["Point"]),
            ("IDLINGLEVEL1", ["I1"]), ("IDLINGLEVEL2", ["I2"]), ("IDLINGLEVEL3", ["I3"]),
        ];
        return keep == null ? all : all.Where(s => keep(s.Item1)).ToArray();
    }
    /// <summary>The standard character with every state.</summary>
    public static AcsCharacterSource WithStates() => Source(Animations(), States());
    /// <summary>The standard character without any state (no Showing/Hiding/Speaking/Moving/Gesturing/Idling animation).</summary>
    public static AcsCharacterSource WithoutStates() => Source(Animations());

    /// <summary>The timed frames a request played, by animation name.</summary>
    public static (string Animation, int Frame)[] Frames(IEnumerable<AgentEvent> events, AgentRequest request)
        => events.OfType<FrameChangedEvent>().Where(e => e.RequestId == request.Id).Select(e => (request.Agent.Animations[e.AnimationIndex], e.FrameIndex)).ToArray();
    /// <summary>The animations a request played, in order (consecutive frames of one animation collapsed).</summary>
    public static string[] Segments(IEnumerable<AgentEvent> events, AgentRequest request)
    {
        var result = new List<string>();
        foreach (var (animation, _) in Frames(events, request)) if (result.Count == 0 || result[^1] != animation) result.Add(animation);
        return result.ToArray();
    }
    public static (string Animation, int Frame) Shown(CharacterAgent agent)
        => agent.CurrentFrame.HasImage ? (agent.Animations[agent.CurrentFrame.Animation], agent.CurrentFrame.Frame) : ("", -1);
    /// <summary>Plays Long and stops it at 250 ms, in its first frame (exit path: frames 1 and 2).</summary>
    public static AgentRequest StopLong(CharacterAgent agent, ManualClock clock)
    {
        var request = agent.Play("Long"); Run(agent, clock, 250);
        Assert.True(request.Cancel());
        Assert.Equal((RequestStatus.Cancelled, clock.NowMs), (request.Status, request.EndedAtMs!.Value)); // at once
        Assert.Equal(("Long", 0), Shown(agent));                                                         // the stopped frame stays
        return request;
    }
}

/// <summary>
/// Verified native Microsoft Agent 6.1 behavior at agent level (<see cref="CharacterAgent"/> on a manual clock): returns and deferred
/// exit paths per request kind, Show/Hide, resting presentation through <see cref="CharacterAgent.CurrentFrame"/>, idle timing and the
/// request lifecycle.
/// </summary>
public sealed class NativeAgentBehaviorTests
{
    static readonly (string, int)[] LongExit = [("Long", 1), ("Long", 2)];
    static readonly (string, int)[] Still = [("Still", 0), ("Still", 1)];

    // ---------------------------------------------------------------- named returns per request kind

    [Fact] // Native: "natural completion: the last frame stays; no return played", "next request Play: return played first, inside it"
    public void NamedReturnPlaysInsideTheNextPlay()
    {
        var clock = new ManualClock(); using var agent = Agent(clock, null, BehaviorCharacter.WithStates());
        var first = agent.Play("WithReturn");
        RunUntil(agent, clock, () => first.IsTerminal);
        Assert.Equal((RequestStatus.Completed, 200.0), (first.Status, first.EndedAtMs!.Value));
        Assert.DoesNotContain(Run(agent, clock, 5000), e => e is FrameChangedEvent or AnimationStartedEvent);
        Assert.Equal(("WithReturn", 1), BehaviorCharacter.Shown(agent));
        var next = agent.Play("Still");
        var events = RunUntil(agent, clock, () => next.IsTerminal);
        Assert.Equal([("Ret", 0), ("Ret", 1), .. Still], BehaviorCharacter.Frames(events, next));
        int started = events.FindIndex(e => e is RequestStartedEvent s && s.RequestId == next.Id);
        Assert.True(started >= 0 && started < events.FindIndex(e => e is FrameChangedEvent));
        Assert.Equal(next.StartedAtMs + 400, next.EndedAtMs); // full durations of the return, then its own frames
        Assert.Equal(("Still", 1), BehaviorCharacter.Shown(agent));
    }

    [Fact] // Native: "next request Speak (Speaking animation used) / MoveTo (Moving state) / GestureAt: return, then the state animation"
    public void SpeakMoveToAndGestureAtConsumeTheNamedReturn()
    {
        (string Expected, Func<CharacterAgent, AgentRequest> Submit)[] cases =
        [
            ("Talk", a => a.Speak("Hello there")), ("Walk", a => a.MoveTo(200, 0)), ("Point", a => a.GestureAt(500, 10)),
        ];
        foreach (var (expected, submit) in cases)
        {
            var clock = new ManualClock(); using var agent = Agent(clock, null, BehaviorCharacter.WithStates());
            var first = agent.Play("WithReturn"); RunUntil(agent, clock, () => first.IsTerminal);
            var request = submit(agent);
            var events = RunUntil(agent, clock, () => request.IsTerminal);
            Assert.True(RequestStatus.Completed == request.Status, $"{expected}: {request.Status} {request.Detail}");
            Assert.Equal(["Ret", expected], BehaviorCharacter.Segments(events, request));
            Assert.Equal([("Ret", 0), ("Ret", 1)], BehaviorCharacter.Frames(events, request).Take(2));
            // Consumed: the following Play has only its own frames.
            var after = agent.Play("Still");
            Assert.Equal(["Still"], BehaviorCharacter.Segments(RunUntil(agent, clock, () => after.IsTerminal), after));
        }
    }

    [Fact] // Native: "next request Think (no animation): not consumed", "Hide/Show without states in between: not consumed"
    public void ThinkAndShowHideWithoutStateAnimationsDoNotConsumeTheNamedReturn()
    {
        var clock = new ManualClock(); using var agent = Agent(clock, null, BehaviorCharacter.WithoutStates());
        var first = agent.Play("WithReturn"); RunUntil(agent, clock, () => first.IsTerminal);
        var think = agent.Think("Hmm");
        var events = RunUntil(agent, clock, () => think.IsTerminal);
        Assert.Equal(RequestStatus.Completed, think.Status); Assert.Empty(BehaviorCharacter.Frames(events, think));
        var hide = agent.Hide(); var show = agent.Show();
        events = RunUntil(agent, clock, () => show.IsTerminal);
        Assert.Equal((RequestStatus.Completed, RequestStatus.Completed), (hide.Status, show.Status));
        Assert.DoesNotContain(events, e => e is FrameChangedEvent);
        var next = agent.Play("Still");
        Assert.Equal([("Ret", 0), ("Ret", 1), .. Still], BehaviorCharacter.Frames(RunUntil(agent, clock, () => next.IsTerminal), next));
    }

    [Fact] // Native: "return names a missing animation: nothing played, no error"
    public async Task A6_MissingReturnNameCompletesNormally()
    {
        var clock = new ManualClock();
        using var agent = Agent(clock, null, BehaviorCharacter.Source([new("Lost", 0, "Nowhere", [BehaviorCharacter.Img(), BehaviorCharacter.Img()]), .. BehaviorCharacter.Animations()]));
        var lost = agent.Play("Lost");
        RunUntil(agent, clock, () => lost.IsTerminal);
        var result = await lost.Completion;
        Assert.True(result.IsCompleted, result.Detail);
        Assert.Equal(200, result.EndedAtMs);
        var next = agent.Play("Still");
        var events = RunUntil(agent, clock, () => next.IsTerminal);
        Assert.Equal(Still, BehaviorCharacter.Frames(events, next));
        Assert.Equal(RequestStatus.Completed, next.Status);
        Assert.DoesNotContain(events, e => e is RequestFailedEvent);
    }

    // ---------------------------------------------------------------- unusual exit values and exit cycles through a compiled character

    [Fact] // Exit values below −2, out-of-range exit and branch targets and sums above 100 % are accepted, not refused
    public void UnusualExitAndBranchValuesAreAcceptedFromAnAcsFile()
    {
        var clock = new ManualClock();
        using var agent = Agent(clock, new() { Random = new SchedulerTestKit.Script(0, 99) }, BehaviorCharacter.Source(
        [
            BehaviorCharacter.Simple("Odd", BehaviorCharacter.Img(10, -3, (9, 100), (2, 100)), BehaviorCharacter.Img(10, 9), BehaviorCharacter.Img(10, -32768), BehaviorCharacter.Img()),
            BehaviorCharacter.Simple("Still", BehaviorCharacter.Img(), BehaviorCharacter.Img()),
        ]));
        var odd = agent.Play("Odd");
        var events = RunUntil(agent, clock, () => odd.IsTerminal);
        Assert.True(RequestStatus.Completed == odd.Status, odd.Detail);
        // 9:100, 2:100: the invalid record takes every sample, so playback is sequential.
        Assert.Equal([("Odd", 0), ("Odd", 1), ("Odd", 2), ("Odd", 3)], BehaviorCharacter.Frames(events, odd));
        // Stopped in frame 0 (exit −3 = −1): no exit frames.
        var again = agent.Play("Odd"); Run(agent, clock, 50); again.Cancel();
        var next = agent.Play("Still");
        Assert.Equal(Still, BehaviorCharacter.Frames(RunUntil(agent, clock, () => next.IsTerminal), next));
    }

    [Fact] // The native exit cycle never ends; CharacterRuntime ends the path and reports "exit-cycle"
    public void ExitCycleIsReportedAndTheNextRequestCompletes()
    {
        var clock = new ManualClock();
        using var agent = Agent(clock, null, BehaviorCharacter.Source(
        [
            BehaviorCharacter.Simple("Cycle", BehaviorCharacter.Img(100, 1), BehaviorCharacter.Img(1, 2), BehaviorCharacter.Img(1, 1)), // 1 → 2 → 1
            BehaviorCharacter.Simple("Still", BehaviorCharacter.Img(), BehaviorCharacter.Img()),
        ]));
        var cycle = agent.Play("Cycle"); Run(agent, clock, 250); cycle.Cancel();
        var next = agent.Play("Still");
        var events = RunUntil(agent, clock, () => next.IsTerminal, step: 500, max: 3_000_000);
        Assert.True(RequestStatus.Completed == next.Status, $"{next.Status} {next.Detail}");
        Assert.Contains(events, e => e is RuntimeErrorEvent { Source: "exit-cycle" });
        Assert.Equal(Still, BehaviorCharacter.Frames(events, next)[^2..]);
        var after = agent.Play("Still");
        Assert.Equal(Still, BehaviorCharacter.Frames(RunUntil(agent, clock, () => after.IsTerminal), after));
    }

    // ---------------------------------------------------------------- Show and Hide

    [Fact] // Native: "none: nothing drawn" (also Show(1))
    public void ShowWithoutAShowingAnimationIsVisibleAndPresentsNothing()
    {
        foreach (bool fast in new[] { false, true })
        {
            var clock = new ManualClock(); using var agent = Agent(clock, null, BehaviorCharacter.WithoutStates(), hidden: true);
            var show = agent.Show(fast);
            Assert.Equal((RequestStatus.Completed, AgentVisibility.Visible), (show.Status, agent.Visibility));
            Assert.True(agent.CurrentFrame.Visible); Assert.False(agent.CurrentFrame.HasImage);
            Assert.Equal(-1, agent.Scheduler.PresentedFrameIndex); // nothing was ever presented
            Assert.Null(agent.ComposeFrame());
        }
    }

    [Fact] // Native: "also after Hide"; "after an animation and Hide, slow and fast Show draw nothing" (2.0 showed the last frame)
    public void ShowAfterHideFollowingAPlayedAnimationPresentsNothing()
    {
        foreach (bool fast in new[] { false, true })
        {
            var clock = new ManualClock(); using var agent = Agent(clock, null, BehaviorCharacter.WithoutStates());
            var play = agent.Play("Still"); RunUntil(agent, clock, () => play.IsTerminal);
            Assert.Equal(("Still", 1), BehaviorCharacter.Shown(agent));
            var hide = agent.Hide(); RunUntil(agent, clock, () => hide.IsTerminal);
            Assert.Equal(AgentVisibility.Hidden, agent.Visibility);
            var show = agent.Show(fast); RunUntil(agent, clock, () => show.IsTerminal);
            Assert.Equal((RequestStatus.Completed, AgentVisibility.Visible), (show.Status, agent.Visibility));
            Assert.False(agent.CurrentFrame.HasImage);
            Run(agent, clock, 3000); Assert.False(agent.CurrentFrame.HasImage); // until an animation draws
            var again = agent.Play("Other"); RunUntil(agent, clock, () => again.IsTerminal);
            Assert.Equal(("Other", 1), BehaviorCharacter.Shown(agent));
        }
    }

    [Fact] // Native: "valid: Show(1) → last frame of the Showing animation, without playing"
    public void FastShowPresentsTheFinalFrameOfTheShowingAnimationWithoutPlayingIt()
    {
        var clock = new ManualClock(1000);
        using var agent = Agent(clock, new() { Random = new SchedulerTestKit.Script() }, BehaviorCharacter.WithStates(), hidden: true); // any draw throws
        var show = agent.Show(fast: true);
        Assert.Equal((RequestStatus.Completed, 1000.0, AgentVisibility.Visible), (show.Status, show.EndedAtMs!.Value, agent.Visibility));
        Assert.Equal(("Appear", 1), BehaviorCharacter.Shown(agent));
        var events = Run(agent, clock, 2000);
        Assert.DoesNotContain(events, e => e.Trace is { Kind: "frame" }); // no timed frame at all
        Assert.DoesNotContain(events, e => e is AnimationStartedEvent);
        Assert.Equal(("Appear", 1), BehaviorCharacter.Shown(agent));
    }

    /// <summary>Showing animations and the frame a fast Show rests on (−1 = nothing): the resting-presentation rule over the frames in physical order.</summary>
    static readonly (string Name, SFrame[] Frames, int Resting)[] FastShowCases =
    [
        ("R, G, empty(0 ms) → G", [BehaviorCharacter.Img(), BehaviorCharacter.Img(), BehaviorCharacter.Blank(0)], 1),
        ("R, G(0 ms) → G", [BehaviorCharacter.Img(), BehaviorCharacter.Img(0)], 1),
        ("R, empty → nothing", [BehaviorCharacter.Img(), BehaviorCharacter.Blank()], -1),
        ("only image-less frames → nothing", [BehaviorCharacter.Blank(), BehaviorCharacter.Blank()], -1),
        ("branches are not followed: R →3, G, B, empty(0 ms) → B", [BehaviorCharacter.Img(10, -1, (3, 100)), BehaviorCharacter.Img(), BehaviorCharacter.Img(), BehaviorCharacter.Blank(0)], 2),
    ];

    [Theory] [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    // Native: "present the resting presentation of the Showing animation (no playback, no events)"
    public void FastShowRestsOnTheShowingAnimationWalkedInPhysicalOrder(int index)
    {
        var (name, frames, resting) = FastShowCases[index];
        var clock = new ManualClock();
        using var agent = Agent(clock, new() { Random = new SchedulerTestKit.Script() }, BehaviorCharacter.Source([BehaviorCharacter.Simple("Appear", frames)], ("SHOWING", ["Appear"])), hidden: true);
        var show = agent.Show(fast: true);
        Assert.True(RequestStatus.Completed == show.Status, name);
        Assert.Equal(0.0, show.EndedAtMs);
        Assert.Equal(AgentVisibility.Visible, agent.Visibility);
        Assert.True(resting >= 0 == agent.CurrentFrame.HasImage, $"{name}: presented {agent.Scheduler.PresentedFrameIndex}");
        if (resting < 0) Assert.Null(agent.ComposeFrame());
        if (resting >= 0) Assert.Equal(("Appear", resting), BehaviorCharacter.Shown(agent));
        Assert.DoesNotContain(Run(agent, clock, 1000), e => e.Trace is { Kind: "frame" });
    }

    [Fact] // Native: "lists a missing animation: nothing drawn, AGENTERR_ANIMATIONNOTFOUND" but visible
    public async Task A9_ShowingStateNamingAMissingAnimationStillShows()
    {
        var clock = new ManualClock();
        using var agent = Agent(clock, null, BehaviorCharacter.Source(BehaviorCharacter.Animations(), ("SHOWING", ["Nowhere"])), hidden: true);
        var show = agent.Show();
        RunUntil(agent, clock, () => show.IsTerminal);
        var result = await show.Completion;
        Assert.True(result.IsCompleted, $"{result.Status} {result.Detail}");
        Assert.NotEqual(RequestStatus.Failed, show.Status);
        Assert.False(string.IsNullOrWhiteSpace(result.Detail)); // the problem is described
        Assert.Equal(AgentVisibility.Visible, agent.Visibility);
        Assert.False(agent.CurrentFrame.HasImage);
        var play = agent.Play("Still"); RunUntil(agent, clock, () => play.IsTerminal); // the queue continues normally
        Assert.Equal(RequestStatus.Completed, play.Status);
    }

    [Fact] // Native: "animation with 0 frames: nothing, AGENTERR_INVALIDANIMATION" but visible
    public async Task A9_ShowingAnimationWithoutFramesStillShows()
    {
        var clock = new ManualClock();
        using var agent = Agent(clock, null, BehaviorCharacter.Source([BehaviorCharacter.Simple("Nothing"), .. BehaviorCharacter.Animations()], ("SHOWING", ["Nothing"])), hidden: true);
        var show = agent.Show();
        RunUntil(agent, clock, () => show.IsTerminal);
        var result = await show.Completion;
        Assert.True(result.IsCompleted, $"{result.Status} {result.Detail}");
        Assert.False(string.IsNullOrWhiteSpace(result.Detail));
        Assert.Equal(AgentVisibility.Visible, agent.Visibility);
        Assert.False(agent.CurrentFrame.HasImage);
    }

    [Fact] // Native: "animation with only image-less frames: transparent for its duration, S_OK"
    public void ShowingAnimationWithOnlyImagelessFramesPlaysTransparently()
    {
        var clock = new ManualClock();
        using var agent = Agent(clock, null, BehaviorCharacter.Source([BehaviorCharacter.Simple("Appear", BehaviorCharacter.Blank(), BehaviorCharacter.Blank())], ("SHOWING", ["Appear"])), hidden: true);
        var show = agent.Show();
        Run(agent, clock, 50); Assert.False(agent.CurrentFrame.HasImage);
        RunUntil(agent, clock, () => show.IsTerminal);
        Assert.Equal((RequestStatus.Completed, 200.0, AgentVisibility.Visible), (show.Status, show.EndedAtMs!.Value, agent.Visibility));
        Assert.Equal("", show.Detail);
        Assert.False(agent.CurrentFrame.HasImage);
    }

    [Fact] // Native: "Show while visible / Hide while hidden: S_OK at once, no animation"
    public void ShowWhileVisibleAndHideWhileHiddenCompleteAtOnceWithoutAnimation()
    {
        var clock = new ManualClock(500); using var visible = Agent(clock, null, BehaviorCharacter.WithStates());
        var show = visible.Show();
        Assert.Equal((RequestStatus.Completed, 500.0), (show.Status, show.EndedAtMs!.Value));
        Assert.DoesNotContain(Run(visible, clock, 1000), e => e is AnimationStartedEvent or FrameChangedEvent or VisibilityChangedEvent);
        using var hidden = Agent(clock, null, BehaviorCharacter.WithStates(), hidden: true);
        var hide = hidden.Hide();
        Assert.Equal((RequestStatus.Completed, clock.NowMs), (hide.Status, hide.EndedAtMs!.Value));
        Assert.DoesNotContain(Run(hidden, clock, 1000), e => e is AnimationStartedEvent or FrameChangedEvent or VisibilityChangedEvent);
        Assert.Equal(AgentVisibility.Hidden, hidden.Visibility);
    }

    // ---------------------------------------------------------------- resting presentation through CurrentFrame (compiled character)

    static SFrame R => BehaviorCharacter.Img();
    static SFrame RTo3 => BehaviorCharacter.Img(10, -1, (3, 100));
    static SFrame E => BehaviorCharacter.Blank();

    /// <summary>The nine native resting-presentation cases as ACS frames: resting frame (−1 = nothing) and the completion time.</summary>
    static readonly (string Name, SFrame[] Frames, int Resting, double EndsAt)[] RestingCases =
    [
        ("case 1: R, G → G", [R, R], 1, 200),
        ("case 2: R, empty → empty", [R, E], -1, 200),
        ("case 3: R, G(0 ms) → G", [R, BehaviorCharacter.Img(0)], 1, 100),
        ("case 4: R, empty(0 ms) → R", [R, BehaviorCharacter.Blank(0)], 0, 100),
        ("case 5: R, empty, empty(0 ms) → empty", [R, E, BehaviorCharacter.Blank(0)], -1, 200),
        ("case 6: R, empty, C(0 ms) → C", [R, E, BehaviorCharacter.Img(0)], 2, 200),
        ("case 7: R →3, G, B, empty(0 ms) → R", [RTo3, R, R, BehaviorCharacter.Blank(0)], 0, 100),
        ("case 8: R →3, G, B, empty → empty", [RTo3, R, R, E], -1, 200),
        ("case 9: R →3, G, empty, Y(0 ms) → Y", [RTo3, R, E, BehaviorCharacter.Img(0)], 3, 100),
    ];

    [Theory] [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)] [InlineData(7)] [InlineData(8)]
    // The presentation state machine over the reached path (index = case number − 1)
    public void CurrentFrameRestsOnWhatTheReachedPathPresentedLast(int index)
    {
        var (name, frames, resting, endsAt) = RestingCases[index];
        var clock = new ManualClock();
        using var agent = Agent(clock, null, BehaviorCharacter.Source([BehaviorCharacter.Simple("Case", frames), BehaviorCharacter.Simple("Still", R, R)]));
        var play = agent.Play("Case");
        RunUntil(agent, clock, () => play.IsTerminal);
        Assert.True(RequestStatus.Completed == play.Status, $"{name}: {play.Detail}");
        Assert.True(endsAt == play.EndedAtMs, $"{name}: ended at {play.EndedAtMs}");
        void Check(string when)
        {
            var frame = agent.CurrentFrame;
            Assert.True(resting >= 0 == frame.HasImage, $"{name} ({when}): HasImage {frame.HasImage}, presented {agent.Scheduler.PresentedFrameIndex}");
            if (resting >= 0) { Assert.Equal(("Case", resting), BehaviorCharacter.Shown(agent)); Assert.False(frame.Blank); Assert.NotNull(agent.ComposeFrame()); }
            else Assert.Null(agent.ComposeFrame());
        }
        Check("at completion");
        Run(agent, clock, 5000);
        Check("5 s later");
        var next = agent.Play("Still"); RunUntil(agent, clock, () => next.IsTerminal); // the next request draws again
        Assert.Equal(("Still", 1), BehaviorCharacter.Shown(agent));
    }

    [Fact] // Native: "plus Genie Greet (terminal 0 ms image-less frame, exit −2) stays visible" (ReturnType 1 or 2)
    public void TerminalZeroDurationImagelessFrameKeepsThePreviousImage()
    {
        foreach (byte returnType in new byte[] { 1, 2 })
            foreach (short exit in new short[] { -1, -2 })
            {
                var clock = new ManualClock();
                using var agent = Agent(clock, null, BehaviorCharacter.Source([new("Greet", returnType, "", [R, R, BehaviorCharacter.Blank(0, exit)])]));
                var play = agent.Play("Greet"); RunUntil(agent, clock, () => play.IsTerminal); Run(agent, clock, 2000);
                Assert.Equal((RequestStatus.Completed, 200.0), (play.Status, play.EndedAtMs!.Value));
                Assert.Equal(("Greet", 1), BehaviorCharacter.Shown(agent));
            }
    }

    [Fact] // Native: "zero-duration last frame (image): becomes the resting image"; contract: typed FrameChangedEvent for the "rest" record
    public void ZeroDurationRestingImageRaisesAFrameChangedEventAtCompletion()
    {
        var clock = new ManualClock();
        using var agent = Agent(clock, null, BehaviorCharacter.Source([BehaviorCharacter.Simple("Case", R, BehaviorCharacter.Img(0))]));
        var play = agent.Play("Case");
        var events = RunUntil(agent, clock, () => play.IsTerminal);
        Assert.Contains(events, e => e is FrameChangedEvent { FrameIndex: 1, TimeMs: 100 } f && f.RequestId == play.Id && f.Trace is { Kind: "rest" });
        Assert.Equal(("Case", 1), BehaviorCharacter.Shown(agent));
    }

    [Fact] // Native: "image-less middle frame: fully transparent for the frame's duration; then the next image"
    public void CurrentFrameIsBlankDuringAnImagelessPositiveFrame()
    {
        var clock = new ManualClock();
        using var agent = Agent(clock, null, BehaviorCharacter.Source([BehaviorCharacter.Simple("Case", R, E, R)]));
        agent.Play("Case");
        Run(agent, clock, 50); Assert.Equal(("Case", 0), BehaviorCharacter.Shown(agent));
        Run(agent, clock, 100); Assert.False(agent.CurrentFrame.HasImage); Assert.Null(agent.ComposeFrame());
        Run(agent, clock, 100); Assert.Equal(("Case", 2), BehaviorCharacter.Shown(agent));
    }

    // ---------------------------------------------------------------- idle

    [Fact] // Defaults 4,000 / 4,000 / 10
    public void IdleDefaults()
    {
        var options = new IdleOptions();
        Assert.Equal((4000.0, 4000.0, 10), (options.FirstDelayMs, options.IntervalMs, options.PlaysBeforeNextLevel));
        Assert.Equal(options, new AgentOptions().Idle);
    }

    static RequestStartedEvent[] IdleStarts(IEnumerable<AgentEvent> events) => events.OfType<RequestStartedEvent>().Where(e => e.Kind == RequestKind.Idle).ToArray();

    [Fact] // Native: "start: 4.0 s after the last request completes", "interval: 4.0 s after the previous idle animation ends (4.5 s grid
    // for 0.5 s animations)", "level 2 from the 11th pick, level 3 from the 21st pick, level 3 persists"
    public void FirstIdleAfterFourSecondsThenFourSecondsAfterEachEndTenPicksPerLevel()
    {
        var clock = new ManualClock(); using var agent = Agent(clock, null, BehaviorCharacter.WithStates(), idle: true);
        var play = agent.Play("Still");
        var events = Run(agent, clock, 200 + 4000 + 27 * 4500 - 100, step: 50);
        Assert.Equal(200, play.EndedAtMs);
        var idle = IdleStarts(events);
        Assert.Equal(27, idle.Length);
        Assert.Equal(Enumerable.Range(0, 27).Select(k => 4200.0 + k * 4500), idle.Select(e => e.TimeMs));
        Assert.Equal(Enumerable.Repeat("IDLINGLEVEL1", 10).Concat(Enumerable.Repeat("IDLINGLEVEL2", 10)).Concat(Enumerable.Repeat("IDLINGLEVEL3", 7)), idle.Select(e => e.Name));
        var ends = events.OfType<RequestCompletedEvent>().Where(e => e.Kind == RequestKind.Idle).Select(e => e.TimeMs).ToArray();
        Assert.Equal(idle.Skip(1).Select(e => e.TimeMs), ends.Take(26).Select(t => t + 4000)); // measured from the end of the previous idle animation
        Assert.Equal([2, 3], events.OfType<IdleLevelChangedEvent>().Select(e => e.Level));
        Assert.Equal(3, agent.IdleLevel);
    }

    [Fact] // Native: "explicit request during idle: the idle animation is cut, the request starts; afterwards idle restarts at level 1
    // 4.0 s after completion (also after reaching level 2)"
    public void AnExplicitRequestCutsTheIdleAnimationAndResetsToLevelOne()
    {
        var clock = new ManualClock(); using var agent = Agent(clock, null, BehaviorCharacter.WithStates(), idle: true);
        agent.Play("Still");
        // Picks 1–10 are level 1 (the 10th starts at 44,700); the 11th (level 2) starts at 49,200. Request in the middle of it.
        var before = Run(agent, clock, 49_300, step: 50);
        Assert.Equal("IDLINGLEVEL2", IdleStarts(before)[^1].Name); Assert.Equal(49_200, IdleStarts(before)[^1].TimeMs);
        Assert.Equal(2, agent.IdleLevel);
        var play = agent.Play("Still");
        Assert.Equal((RequestStatus.Running, 49_300.0), (play.Status, play.StartedAtMs!.Value)); // starts at once
        var events = Run(agent, clock, 6000, step: 50);
        Assert.Contains(events, e => e is RequestCancelledEvent { Kind: RequestKind.Idle, TimeMs: 49_300 });
        Assert.Equal(49_500, play.EndedAtMs);
        var idle = IdleStarts(events);
        Assert.Equal(("IDLINGLEVEL1", 53_500.0), (idle[0].Name, idle[0].TimeMs));
        Assert.Single(idle);
    }

    [Fact] // Native: "hidden: no idle while hidden; idle 4.0 s after Show"
    public void NoIdleWhileHiddenAndIdleFourSecondsAfterShow()
    {
        var clock = new ManualClock(); using var agent = Agent(clock, null, BehaviorCharacter.WithStates(), idle: true);
        var hide = agent.Hide(); RunUntil(agent, clock, () => hide.IsTerminal);
        Assert.Equal(AgentVisibility.Hidden, agent.Visibility);
        Assert.Empty(IdleStarts(Run(agent, clock, 30_000, step: 50)));
        var show = agent.Show();
        var events = Run(agent, clock, 9000, step: 50);
        Assert.Equal(RequestStatus.Completed, show.Status);
        var idle = IdleStarts(events);
        Assert.Equal(show.EndedAtMs + 4000, idle[0].TimeMs);
        Assert.Equal("IDLINGLEVEL1", idle[0].Name);
    }

    [Fact] // Native: "Think / MoveTo / Speak: they are requests: idle 4.0 s after their completion"
    public void ThinkAndMoveToAreRequestsForIdleTiming()
    {
        foreach (var submit in new Func<CharacterAgent, AgentRequest>[] { a => a.Think("Hmm"), a => a.MoveTo(200, 0) })
        {
            var clock = new ManualClock(); using var agent = Agent(clock, null, BehaviorCharacter.WithStates(), idle: true);
            Run(agent, clock, 3000, step: 50); // an idle delay almost over: the request restarts it
            var request = submit(agent);
            var events = RunUntil(agent, clock, () => request.IsTerminal);
            events.AddRange(Run(agent, clock, 4100, step: 50));
            Assert.Equal(RequestStatus.Completed, request.Status);
            var idle = IdleStarts(events);
            Assert.Equal(request.EndedAtMs + 4000, Assert.Single(idle).TimeMs);
        }
    }

    [Fact] // A missing level is skipped (CharacterRuntime behavior; natively, "no IdlingLevel1 state: no idle animation at all")
    public void AMissingIdleLevelIsSkipped()
    {
        // No level 1: idle starts with level 2.
        var clock = new ManualClock(); using var noLevel1 = Agent(clock, null, BehaviorCharacter.Source(BehaviorCharacter.Animations(), BehaviorCharacter.States(s => s != "IDLINGLEVEL1")), idle: true);
        var play = noLevel1.Play("Still");
        var idle = IdleStarts(Run(noLevel1, clock, 4300, step: 50));
        Assert.Equal(("IDLINGLEVEL2", play.EndedAtMs!.Value + 4000), (Assert.Single(idle).Name, idle[0].TimeMs));
        // No level 2: after ten level-1 picks the 11th is level 3.
        var clock2 = new ManualClock(); using var noLevel2 = Agent(clock2, null, BehaviorCharacter.Source(BehaviorCharacter.Animations(), BehaviorCharacter.States(s => s != "IDLINGLEVEL2")), idle: true);
        noLevel2.Play("Still");
        idle = IdleStarts(Run(noLevel2, clock2, 200 + 4000 + 11 * 4500, step: 50));
        Assert.Equal(Enumerable.Repeat("IDLINGLEVEL1", 10).Append("IDLINGLEVEL3"), idle.Take(11).Select(e => e.Name));
    }

    // ---------------------------------------------------------------- deferred exit path per request kind

    [Fact] // Exit frames play inside the next request with an animation, after its RequestStart
    public void ExitFramesBelongToTheNextPlay()
    {
        var clock = new ManualClock(); using var agent = Agent(clock, null, BehaviorCharacter.WithStates());
        BehaviorCharacter.StopLong(agent, clock);
        Assert.DoesNotContain(Run(agent, clock, 5000), e => e is FrameChangedEvent or AnimationStartedEvent); // nothing until a request
        Assert.Equal(("Long", 0), BehaviorCharacter.Shown(agent));
        var next = agent.Play("Still");
        var events = RunUntil(agent, clock, () => next.IsTerminal);
        Assert.Equal([.. LongExit, .. Still], BehaviorCharacter.Frames(events, next));
        Assert.All(events.OfType<FrameChangedEvent>(), e => Assert.Equal(next.Id, e.RequestId));
        Assert.True(events.FindIndex(e => e is RequestStartedEvent s && s.RequestId == next.Id) < events.FindIndex(e => e is FrameChangedEvent));
        Assert.Equal(next.StartedAtMs + 400, next.EndedAtMs); // full durations
    }

    [Fact] // Native: "Speak on a character without a Speaking animation completes with the stopped frame and balloon; the exit path then
    // plays in the following Play"; Think: same class of request ("Think … stays pending")
    public void SpeakWithoutSpeakingAnimationAndThinkDoNotConsumeTheExitPath()
    {
        var clock = new ManualClock(); using var agent = Agent(clock, null, BehaviorCharacter.WithoutStates());
        agent.BalloonEnabled = true;
        BehaviorCharacter.StopLong(agent, clock);
        var speak = agent.Speak("Hello there");
        Run(agent, clock, 100);
        Assert.True(agent.Balloon.Visible);
        var events = RunUntil(agent, clock, () => speak.IsTerminal);
        Assert.Equal(RequestStatus.Completed, speak.Status); Assert.Empty(BehaviorCharacter.Frames(events, speak));
        Assert.Equal(("Long", 0), BehaviorCharacter.Shown(agent));
        var think = agent.Think("Hmm");
        events = RunUntil(agent, clock, () => think.IsTerminal);
        Assert.Equal(RequestStatus.Completed, think.Status); Assert.Empty(BehaviorCharacter.Frames(events, think));
        Assert.Equal(("Long", 0), BehaviorCharacter.Shown(agent));
        var next = agent.Play("Still");
        Assert.Equal([.. LongExit, .. Still], BehaviorCharacter.Frames(RunUntil(agent, clock, () => next.IsTerminal), next));
    }

    [Fact] // Native: "Hide(1) and Show(1) do not consume it either"
    public void FastHideAndFastShowDoNotConsumeTheExitPath()
    {
        var clock = new ManualClock(); using var agent = Agent(clock, null, BehaviorCharacter.WithStates());
        BehaviorCharacter.StopLong(agent, clock);
        var hide = agent.Hide(fast: true); var show = agent.Show(fast: true);
        var events = RunUntil(agent, clock, () => show.IsTerminal);
        Assert.Equal((RequestStatus.Completed, RequestStatus.Completed, AgentVisibility.Visible), (hide.Status, show.Status, agent.Visibility));
        Assert.DoesNotContain(events, e => e.Trace is { Kind: "frame" });
        var next = agent.Play("Still");
        Assert.Equal([.. LongExit, .. Still], BehaviorCharacter.Frames(RunUntil(agent, clock, () => next.IsTerminal), next));
    }

    [Fact] // Native: "Hide(0) with a Hiding animation consumes it: the exit frames play first, then the Hiding animation"
    public void HideWithAHidingAnimationPlaysTheExitFramesFirst()
    {
        var clock = new ManualClock(); using var agent = Agent(clock, null, BehaviorCharacter.WithStates());
        BehaviorCharacter.StopLong(agent, clock);
        var hide = agent.Hide();
        var events = RunUntil(agent, clock, () => hide.IsTerminal);
        Assert.Equal([.. LongExit, ("Vanish", 0), ("Vanish", 1)], BehaviorCharacter.Frames(events, hide));
        Assert.Equal((RequestStatus.Completed, AgentVisibility.Hidden), (hide.Status, agent.Visibility));
        Assert.Equal(hide.StartedAtMs + 400, hide.EndedAtMs);
        // Consumed: after a fast Show the next Play has only its own frames.
        var show = agent.Show(fast: true); var next = agent.Play("Still");
        Assert.Equal(Still, BehaviorCharacter.Frames(RunUntil(agent, clock, () => next.IsTerminal), next));
        Assert.Equal(RequestStatus.Completed, show.Status);
    }

    [Fact] // Native: "the next request with an animation (… Speak with Speaking animation, MoveTo/GestureAt with state animations …) plays it first"
    public void SpeakMoveToAndGestureAtWithStateAnimationsConsumeTheExitPath()
    {
        (string Expected, Func<CharacterAgent, AgentRequest> Submit)[] cases =
        [
            ("Talk", a => a.Speak("Hello there")), ("Walk", a => a.MoveTo(200, 0)), ("Point", a => a.GestureAt(500, 10)),
        ];
        foreach (var (expected, submit) in cases)
        {
            var clock = new ManualClock(); using var agent = Agent(clock, null, BehaviorCharacter.WithStates());
            BehaviorCharacter.StopLong(agent, clock);
            var request = submit(agent);
            var events = RunUntil(agent, clock, () => request.IsTerminal);
            Assert.True(RequestStatus.Completed == request.Status, $"{expected}: {request.Status} {request.Detail}");
            Assert.Equal(LongExit, BehaviorCharacter.Frames(events, request).Take(2));
            Assert.Equal(["Long", expected], BehaviorCharacter.Segments(events, request));
            var after = agent.Play("Still");
            Assert.Equal(Still, BehaviorCharacter.Frames(RunUntil(agent, clock, () => after.IsTerminal), after));
        }
    }

    [Fact] // Native: "interrupting during the exit path does not discard it"; the interrupted request adds no exit path of its own
    public void StoppingTheRequestThatPlaysExitFramesKeepsThePathForTheNextOne()
    {
        var clock = new ManualClock(); using var agent = Agent(clock, null, BehaviorCharacter.WithStates());
        BehaviorCharacter.StopLong(agent, clock);                       // t = 250
        var other = agent.Play("Other"); Run(agent, clock, 50);        // Long frame 1 (exit −2) plays 250–350
        Assert.Equal(("Long", 1), BehaviorCharacter.Shown(agent));
        Assert.True(other.Cancel());
        Assert.Equal((RequestStatus.Cancelled, 300.0), (other.Status, other.EndedAtMs!.Value));
        Assert.Equal(("Long", 1), BehaviorCharacter.Shown(agent));
        var next = agent.Play("Still");
        var events = RunUntil(agent, clock, () => next.IsTerminal);
        Assert.Equal([("Long", 2), .. Still], BehaviorCharacter.Frames(events, next));
        Assert.DoesNotContain(events.OfType<FrameChangedEvent>(), e => agent.Animations[e.AnimationIndex] == "Other");
    }

    // ---------------------------------------------------------------- lifecycle

    [Fact] // Native: "FIFO burst Play, Play, Play, Hide, Show, Play: strict order; RequestComplete(n) before RequestStart(n+1)"
    public void RequestsRunInStrictFifoOrder()
    {
        var clock = new ManualClock(); using var agent = Agent(clock, null, BehaviorCharacter.WithStates());
        AgentRequest[] burst = [agent.Play("Still"), agent.Play("Other"), agent.Play("Still"), agent.Hide(), agent.Show(), agent.Play("Other")];
        var events = RunUntil(agent, clock, () => burst[^1].IsTerminal);
        Assert.All(burst, r => Assert.Equal(RequestStatus.Completed, r.Status));
        var order = events.Select(e => e switch { RequestStartedEvent s => $"start {s.RequestId}", RequestCompletedEvent c => $"complete {c.RequestId}", _ => null }).OfType<string>();
        Assert.Equal(burst.SelectMany(r => new[] { $"start {r.Id}", $"complete {r.Id}" }), order);
        for (int i = 1; i < burst.Length; i++) Assert.Equal(burst[i - 1].EndedAtMs, burst[i].StartedAtMs);
        Assert.Equal(6 * 200, burst[^1].EndedAtMs);
    }

    [Fact] // Native: "Stop of a queued request: completes at once (REMOVED); the running one continues"
    public async Task A16_CancellingAQueuedRequestRemovesItAndTheRunningOneContinues()
    {
        var clock = new ManualClock(); using var agent = Agent(clock, null, BehaviorCharacter.WithStates());
        var running = agent.Play("Long"); var queued = agent.Play("Other"); var last = agent.Play("Still");
        Run(agent, clock, 100);
        Assert.True(queued.Cancel());
        Assert.Equal((RequestStatus.Cancelled, 100.0), (queued.Status, queued.EndedAtMs!.Value));
        Assert.False(await queued.Started);
        Assert.Equal(RequestStatus.Running, running.Status);
        var events = RunUntil(agent, clock, () => last.IsTerminal);
        Assert.Equal((RequestStatus.Completed, 1300.0), (running.Status, running.EndedAtMs!.Value)); // natural end: no exit path
        Assert.Equal(1300, last.StartedAtMs);
        Assert.Equal(Still, BehaviorCharacter.Frames(events, last));
        Assert.DoesNotContain(events.OfType<FrameChangedEvent>(), e => agent.Animations[e.AnimationIndex] == "Other");
    }

    [Fact] // Native: "Stop of the running request with a queue: interrupted at once; next request starts"
    public void StoppingTheRunningRequestStartsTheQueuedOneAtOnce()
    {
        var clock = new ManualClock(); using var agent = Agent(clock, null, BehaviorCharacter.WithStates());
        var running = agent.Play("Long"); var queued = agent.Play("Still");
        Run(agent, clock, 250);
        Assert.True(running.Cancel());
        Assert.Equal((RequestStatus.Cancelled, RequestStatus.Running, 250.0), (running.Status, queued.Status, queued.StartedAtMs!.Value));
        var events = RunUntil(agent, clock, () => queued.IsTerminal);
        Assert.Equal([.. LongExit, .. Still], BehaviorCharacter.Frames(events, queued));
        Assert.Equal(650, queued.EndedAtMs);
    }

    [Fact] // The default StopAll excludes Show/Hide; an explicit all-mask includes them (native: "StopAll 0xFFFFFFFF: everything, including Hide")
    public void StopAllExcludesVisibilityRequestsUnlessAllIsNamed()
    {
        var clock = new ManualClock(); using var agent = Agent(clock, null, BehaviorCharacter.WithStates());
        var running = agent.Play("Long"); var hide = agent.Hide(); var queued = agent.Play("Still");
        Run(agent, clock, 100);
        Assert.Equal(2, agent.StopAll());
        Assert.Equal((RequestEndReason.Stopped, RequestEndReason.Stopped), (running.Reason, queued.Reason));
        Assert.False(hide.IsTerminal);
        RunUntil(agent, clock, () => hide.IsTerminal);
        Assert.Equal((RequestStatus.Completed, AgentVisibility.Hidden), (hide.Status, agent.Visibility));

        var clock2 = new ManualClock(); using var all = Agent(clock2, null, BehaviorCharacter.WithStates());
        var running2 = all.Play("Long"); var hide2 = all.Hide(); var show2 = all.Show(); var queued2 = all.Play("Still");
        Run(all, clock2, 100);
        Assert.Equal(4, all.StopAll(RequestKind.All));
        Assert.All(new[] { running2, hide2, show2, queued2 }, r => Assert.Equal((RequestStatus.Cancelled, RequestEndReason.Stopped, 100.0), (r.Status, r.Reason, r.EndedAtMs!.Value)));
        Run(all, clock2, 2000);
        Assert.Equal(AgentVisibility.Visible, all.Visibility); // the Hide never ran

        // A running Hide is stopped by the all-mask as well (native: "StopAll 0x20: only Hide ends").
        var clock3 = new ManualClock(); using var hiding = Agent(clock3, null, BehaviorCharacter.WithStates());
        var hide3 = hiding.Hide(); Run(hiding, clock3, 50);
        Assert.Equal(0, hiding.StopAll());
        Assert.Equal(1, hiding.StopAll(RequestKind.All));
        Assert.Equal((RequestStatus.Cancelled, RequestEndReason.Stopped), (hide3.Status, hide3.Reason));
    }

    [Fact] // Native: "Wait on another character's request: Y's Wait starts at once and completes after X's request; Y's next request then starts"
    public void WaitHoldsAQueueUntilAnotherCharactersRequestEnds()
    {
        var clock = new ManualClock();
        using var x = Agent(clock, null, BehaviorCharacter.WithStates()); using var y = Agent(clock, null, BehaviorCharacter.WithStates());
        var target = x.Play("Long");                 // 1,300 ms
        var wait = y.Wait(target); var after = y.Play("Still");
        Assert.Equal((RequestStatus.Running, 0.0), (wait.Status, wait.StartedAtMs!.Value));
        Assert.Equal(RequestStatus.Queued, after.Status);
        while (clock.NowMs < 1200) { clock.Advance(10); x.Advance(); y.Advance(); }
        Assert.Equal((RequestStatus.Running, RequestStatus.Running, RequestStatus.Queued), (target.Status, wait.Status, after.Status));
        while (!after.IsTerminal && clock.NowMs < 10_000) { clock.Advance(10); x.Advance(); y.Advance(); }
        Assert.Equal((RequestStatus.Completed, 1300.0), (target.Status, target.EndedAtMs!.Value));
        Assert.Equal(RequestStatus.Completed, wait.Status);
        Assert.InRange(wait.EndedAtMs!.Value, 1300, 1310);
        Assert.Equal(wait.EndedAtMs, after.StartedAtMs);
        Assert.Equal(RequestStatus.Completed, after.Status);
    }

    [Fact] // Native: "Concurrent animations on two characters: run in parallel, independent timing"
    public void TwoCharactersPlayInParallel()
    {
        var clock = new ManualClock();
        using var x = Agent(clock, null, BehaviorCharacter.WithStates()); using var y = Agent(clock, null, BehaviorCharacter.WithStates());
        var a = x.Play("Long"); var b = y.Play("Still");
        while (!(a.IsTerminal && b.IsTerminal) && clock.NowMs < 10_000) { clock.Advance(10); x.Advance(); y.Advance(); }
        Assert.Equal((0.0, 1300.0, 0.0, 200.0), (a.StartedAtMs!.Value, a.EndedAtMs!.Value, b.StartedAtMs!.Value, b.EndedAtMs!.Value));
    }
}
