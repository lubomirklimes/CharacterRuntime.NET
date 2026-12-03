using CharacterRuntime.Core;
using Xunit;
using static CharacterRuntime.Tests.SchedulerTestKit;

namespace CharacterRuntime.Tests;

/// <summary>Shared helpers of the native behavior tests (scheduler level: explicit times, scripted random samples).</summary>
static class SchedulerTestKit
{
    /// <summary>A scripted random source. With no values every draw throws: a test that passes proves that nothing was drawn.</summary>
    public sealed class Script(params int[] values) : IRandomSource
    {
        int next;
        public int Drawn => next;
        public int NextPercent() => values.Length == 0 ? throw new InvalidOperationException("Unexpected random draw.") : values[next++ % values.Length];
    }
    public static WeightedBranch[] B(params (int Target, int Percent)[] branches) => branches.Select(b => new WeightedBranch(b.Target, b.Percent)).ToArray();
    /// <summary>A frame: 100 ms, exit −1, with images, no branches unless stated.</summary>
    public static BranchFrame F(int ms = 100, int exit = -1, bool images = true, params (int Target, int Percent)[] branches) => new(ms, exit, B(branches), images);
    public static PlaybackAnimation Anim(string name, params BranchFrame[] frames) => new(name, 2, "", frames);
    public static PlaybackAnimation Anim(string name, byte returnType, string returnName, params BranchFrame[] frames) => new(name, returnType, returnName, frames);
    /// <summary>Every frame a request reached (timed "frame" records and zero-duration "control" records), in order.</summary>
    public static (int Animation, int Frame, double Time)[] Reached(IEnumerable<AnimationEvent> events, long request)
        => events.Where(e => e.RequestId == request && e.Kind is "frame" or "control").Select(e => (e.AnimationIndex, e.FrameIndex, e.TimeMs)).ToArray();
    public static (int Animation, int Frame)[] Path(IEnumerable<AnimationEvent> events, long request)
        => Reached(events, request).Select(r => (r.Animation, r.Frame)).ToArray();
    /// <summary>What the scheduler presents: (animation, frame) of the presented image, or (−1, −1) when nothing is visible. "Nothing" is
    /// either no presented frame at all (index −1) or a presented frame without images (transparent): both are the same native observation.</summary>
    public static (int Animation, int Frame) Presented(AnimationScheduler s)
        => s.PresentedAnimationIndex >= 0 && s.PresentedFrameIndex >= 0 && s.Animations[s.PresentedAnimationIndex].Frames[s.PresentedFrameIndex].HasImages
            ? (s.PresentedAnimationIndex, s.PresentedFrameIndex) : (-1, -1);
    /// <summary>Advances in steps (the per-update transition bound is never the reason a test ends) until the request is terminal.</summary>
    public static List<AnimationEvent> RunUntilTerminal(AnimationScheduler s, long request, double from, double step = 1000, double max = 3_000_000)
    {
        var events = new List<AnimationEvent>(s.DrainEvents());
        for (double t = from; t <= from + max && !s.Find(request)!.IsTerminal; t += step) { s.Update(t); events.AddRange(s.DrainEvents()); }
        return events;
    }
}

/// <summary>
/// Verified native Microsoft Agent 6.1 behavior, encoded from observations of the native runtime rather than from the
/// implementation. Scheduler level: <see cref="BranchSelection"/> and <see cref="AnimationScheduler"/> with explicit logical times.
/// </summary>
public sealed class NativeBranchAndExitTests
{
    // ---------------------------------------------------------------- branch selection, no first-weight gate

    [Fact] // Native: "no first-weight gate"
    public void EveryFrameWithABranchRecordSamples()
    {
        Assert.False(BranchSelection.Samples([]));
        Assert.True(BranchSelection.Samples(B((3, 0), (2, 100)))); // first weight zero
        Assert.True(BranchSelection.Samples(B((1, 0), (2, 0), (3, 0)))); // all zero: still one draw
        Assert.True(BranchSelection.Samples(B((1, 1))));
        Assert.True(BranchSelection.Samples(B((1, 40), (2, 0))));
    }

    /// <summary>Asserts the target of every sample 0..99: buckets are (exclusive upper bound, target; −1 = continue sequentially).</summary>
    static void AssertBuckets(WeightedBranch[] branches, params (int UpTo, int Target)[] buckets)
    {
        int sample = 0;
        foreach (var (upTo, target) in buckets)
            for (; sample < upTo; sample++)
                Assert.True((target < 0 ? null : (int?)target) == BranchSelection.Target(branches, sample), $"sample {sample}: expected {target}, got {BranchSelection.Target(branches, sample)}");
        Assert.Equal(100, sample);
    }

    [Fact] // Native row "3:0, 2:60" (0 of 120 to the 0 % target, 66 % to frame 2)
    public void ZeroFirstRecord_3at0_2at60() => AssertBuckets(B((3, 0), (2, 60)), (60, 2), (100, -1));

    [Fact] // Native row "4:0, 3:0, 2:50"
    public void TwoZeroRecordsThenFifty() => AssertBuckets(B((4, 0), (3, 0), (2, 50)), (50, 2), (100, -1));

    [Fact] // Native row "2:30, 3:30, 4:30" (10 / 30 / 30 / 30)
    public void ThreeRecordsCumulativeWalk() => AssertBuckets(B((2, 30), (3, 30), (4, 30)), (30, 2), (60, 3), (90, 4), (100, -1));

    [Fact] // Native row "2:70, 3:70" (0 / 70 / 30: sums above 100 are not normalised)
    public void SumAbove100IsWalkedAsIs() => AssertBuckets(B((2, 70), (3, 70)), (70, 2), (100, 3));

    [Fact] // Native row "2:40, 3:20" (40 / 40 / 20)
    public void SumBelow100LeavesTheRemainderSequential() => AssertBuckets(B((2, 40), (3, 20)), (40, 2), (60, 3), (100, -1));

    [Fact] // Native row "2:30, 2:30" (duplicate targets add up)
    public void DuplicateTargetsAddUp() => AssertBuckets(B((2, 30), (2, 30)), (60, 2), (100, -1));

    /// <summary>Plays one animation alone to its end and returns the frames reached and the samples drawn.</summary>
    static (int[] Frames, int Draws, AnimationRequest Request) PlayAlone(BranchFrame[] frames, params int[] samples)
    {
        var random = new Script(samples); var s = new AnimationScheduler([Anim("A", frames)], random);
        long id = s.Request("A", 0); s.Update(60_000);
        return (Path(s.DrainEvents(), id).Select(p => p.Frame).ToArray(), random.Drawn, s.Find(id)!);
    }

    [Fact] // Native: "a 0 %-only frame never branches but consumes one sample"
    public void AllZeroFrameNeverBranchesButConsumesOneDraw()
    {
        foreach (int sample in new[] { 0, 50, 99 })
        {
            var (frames, draws, request) = PlayAlone([F(branches: [(3, 0), (2, 0)]), F(), F(), F()], sample);
            Assert.Equal([0, 1, 2, 3], frames); Assert.Equal(1, draws); Assert.Equal(RequestStatus.Completed, request.Status);
        }
    }

    [Fact] // Native: "sample consumption shifts later draws"
    public void ZeroFirstRecordConsumesTheSampleALaterFrameWouldHaveUsed()
    {
        // Frame 0 (3:0, 2:0) takes sample 10; frame 1 (3:50) therefore gets 80 and continues in order. A gate would give 10 to frame 1 (→ 3).
        var (frames, draws, _) = PlayAlone([F(branches: [(3, 0), (2, 0)]), F(branches: [(3, 50)]), F(), F()], 10, 80);
        Assert.Equal([0, 1, 2, 3], frames); Assert.Equal(2, draws);
    }

    [Fact] // Native row "3:0, 2:100" (20 of 20 → frame 2)
    public void ZeroFirstRecordThenCertainBranchIsTaken()
    {
        foreach (int sample in new[] { 0, 99 })
        {
            var (frames, draws, _) = PlayAlone([F(branches: [(3, 0), (2, 100)]), F(), F(), F()], sample);
            Assert.Equal([0, 2, 3], frames); Assert.Equal(1, draws);
        }
    }

    [Fact] // Native: "final frame → 0 at 50 %" and "backward": branches work backwards and from the final frame
    public void BranchesWorkBackwardsAndFromTheFinalFrame()
    {
        var (frames, draws, request) = PlayAlone([F(), F(branches: [(0, 50)])], 10, 90); // loop once, then end
        Assert.Equal([0, 1, 0, 1], frames); Assert.Equal(2, draws); Assert.Equal(400, request.EndedAtMs);
    }

    [Fact] // Native: "image-less frame with branch 100 %" and "zero-duration frame with branch 100 %"; "zero-duration frame with 3:50"
    public void BranchesOfImagelessAndZeroDurationFramesAreSampled()
    {
        Assert.Equal([0, 3], PlayAlone([F(images: false, branches: [(3, 100)]), F(), F(), F()], 0).Frames);
        Assert.Equal([0, 1, 3], PlayAlone([F(), F(0, branches: [(3, 100)]), F(), F()], 0).Frames);
        Assert.Equal([0, 1, 3], PlayAlone([F(), F(0, branches: [(3, 50)]), F(), F()], 49).Frames);
        var (frames, draws, request) = PlayAlone([F(), F(0, branches: [(3, 50)]), F(), F()], 50);
        Assert.Equal([0, 1, 2, 3], frames); Assert.Equal(1, draws);
        Assert.Equal(300, request.EndedAtMs); // the zero-duration frame adds no time
    }

    // ---------------------------------------------------------------- out-of-range targets keep their interval

    /// <summary>Eight native observations: records of frame 0 (target, percent; 9 and 5 are outside the 5-frame animation) and the sample buckets
    /// (exclusive upper bound, chosen record target; −1 = no record).</summary>
    public static TheoryData<int, int[][], int[][]> OutOfRangeTargetRows => new()
    {
        { 1, [[9, 30], [2, 30]], [[30, 9], [60, 2], [100, -1]] },            // 28 % → 2
        { 2, [[9, 70], [2, 70]], [[70, 9], [100, 2]] },                      // 32 % → 2 ("removed" would give 70 %)
        { 3, [[5, 70], [2, 70]], [[70, 5], [100, 2]] },                      // target = frame count is out of range too
        { 4, [[2, 40], [9, 40], [3, 40]], [[40, 2], [80, 9], [100, 3]] },    // 39 % → 2, 15.5 % → 3
        { 5, [[9, 0], [2, 60]], [[60, 2], [100, -1]] },                      // 58 % → 2
        { 6, [[9, 100], [2, 100]], [[100, 9]] },                             // 0 % → 2
        { 7, [[2, 100], [9, 100]], [[100, 2]] },                             // 100 % → 2
        { 8, [[9, 60], [2, 60], [3, 60]], [[60, 9], [100, 2]] },             // 37.5 % → 2, never → 3
    };

    [Theory] [MemberData(nameof(OutOfRangeTargetRows))] // the cumulative walk, exact chosen record for every sample
    public void TargetKeepsTheIntervalOfAnInvalidRecord(int row, int[][] records, int[][] buckets)
    {
        _ = row;
        AssertBuckets(records.Select(r => new WeightedBranch(r[0], r[1])).ToArray(), buckets.Select(b => (b[0], b[1])).ToArray());
    }

    [Theory] [MemberData(nameof(OutOfRangeTargetRows))] // playback (an invalid chosen target continues sequentially; nothing is refused)
    public void PlaybackContinuesSequentiallyWhenTheChosenTargetIsOutOfRange(int row, int[][] records, int[][] buckets)
    {
        var frame0 = new BranchFrame(100, -1, records.Select(r => new WeightedBranch(r[0], r[1])).ToArray());
        int sample = 0;
        foreach (int[] bucket in buckets)
            for (; sample < bucket[0]; sample++)
            {
                var (frames, draws, request) = PlayAlone([frame0, F(), F(), F(), F()], sample);
                int next = bucket[1] is >= 0 and < 5 ? bucket[1] : 1;
                Assert.True(RequestStatus.Completed == request.Status, $"row {row}, sample {sample}: {request.Status} {request.Detail}");
                Assert.True(frames.Length >= 2 && frames[1] == next, $"row {row}, sample {sample}: expected frame {next}, path {string.Join(",", frames)}");
                Assert.Equal(Enumerable.Range(next, 5 - next).Prepend(0), frames);
                Assert.Equal(1, draws);
            }
    }

    [Fact] // Native row "invalid target 9 at 100 % / 50 %": plays 0,1,2,3 sequentially every time; no error
    public void InvalidTargetPlaysSequentiallyWithoutError()
    {
        foreach (int percent in new[] { 100, 50 })
            foreach (int sample in new[] { 0, 49, 50, 99 })
            {
                var (frames, _, request) = PlayAlone([F(branches: [(9, percent)]), F(), F(), F()], sample);
                Assert.Equal([0, 1, 2, 3], frames); Assert.Equal((RequestStatus.Completed, ""), (request.Status, request.Detail));
            }
    }

    [Fact] // §7 unresolved: more than 3 branch records per frame were not tested natively and stay refused
    public void MoreThanThreeBranchRecordsStayRefused()
    {
        var (frames, _, request) = PlayAlone([F(branches: [(1, 10), (1, 10), (1, 10), (1, 10)]), F()], 0);
        Assert.Equal(RequestStatus.Failed, request.Status); Assert.Empty(frames);
    }

    // ---------------------------------------------------------------- exit paths after Stop

    /// <summary>Plays A (frame 0 lasts 1,000 ms unless <paramref name="stopAt"/> is later), stops it at <paramref name="stopAt"/>, then
    /// plays B (one 100 ms frame). Returns the frames of A that B's request played before its own frame, with their start times.</summary>
    static (int Frame, double Time)[] ExitPath(BranchFrame[] frames, int[] samples, out int draws, byte returnType = 2, double stopAt = 50)
    {
        var random = new Script(samples);
        var s = new AnimationScheduler([new PlaybackAnimation("A", returnType, returnType == 0 ? "R" : "", frames), Anim("B", F()), Anim("R", F(), F())], random);
        long a = s.Request("A", 0); s.Update(stopAt);
        Assert.Equal(RequestStatus.Running, s.Find(a)!.Status);
        int drawnBefore = random.Drawn;
        Assert.True(s.Cancel(a, stopAt));
        Assert.Equal((RequestStatus.Cancelled, stopAt), (s.Find(a)!.Status, s.Find(a)!.EndedAtMs!.Value)); // at once
        s.DrainEvents();
        long b = s.Request("B", stopAt); s.Update(stopAt + 60_000);
        var reached = Reached(s.DrainEvents(), b);
        Assert.True(RequestStatus.Completed == s.Find(b)!.Status, s.Find(b)!.Detail);
        Assert.NotEmpty(reached);
        Assert.Equal((1, 0), (reached[^1].Animation, reached[^1].Frame)); // B's own frame comes last
        Assert.All(reached[..^1], r => Assert.Equal(0, r.Animation));     // only A's frames before it (never the named return R)
        draws = random.Drawn - drawnBefore;
        return reached[..^1].Select(r => (r.Frame, r.Time)).ToArray();
    }
    static int[] ExitFrames(BranchFrame[] frames, params int[] samples) => ExitPath(frames, samples, out _).Select(r => r.Frame).ToArray();

    [Theory] // Native: "−1: none", "−3, −100, −32768: same as −1; no error", "target out of range (9): none"
    [InlineData(-1)] [InlineData(-3)] [InlineData(-100)] [InlineData(-32768)] [InlineData(9)] [InlineData(4)]
    public void StoppedFrameWithEndingExitValuePlaysNoExitFrames(int exit)
    {
        // 4 = the frame count: out of range like 9.
        var path = ExitPath([F(1000, exit), F(), F(), F()], [], out int draws);
        Assert.Empty(path); Assert.Equal(0, draws);
    }

    [Fact] // Native: "−2: continues sequentially until a frame with −1, or the physical end"
    public void ExitMinus2ContinuesSequentiallyUntilMinus1OrThePhysicalEnd()
    {
        Assert.Equal([1, 2], ExitFrames([F(1000, -2), F(exit: -2), F(exit: -1), F(exit: -2)]));
        Assert.Equal([1, 2, 3], ExitFrames([F(1000, -2), F(exit: -2), F(exit: -2), F(exit: -2)]));
    }

    [Fact] // Native: "−2 on the last frame: none"
    public void ExitMinus2OnTheLastFrameIsNoPath()
        => Assert.Empty(ExitPath([F(), F(1000, -2)], [], out _, stopAt: 150));

    [Fact] // Native: "N ≥ 0: jump to N, follow that frame's exit (chains: R→2, B→4, C −1: B, C)"
    public void ExitTargetsChain()
        => Assert.Equal([2, 4], ExitFrames([F(1000, 2), F(), F(exit: 4), F(), F(exit: -1)]));

    [Fact] // On the path itself: a reached frame with an exit below −2 or an out-of-range exit target ends the path after it
    public void PathEndsAtAReachedFrameWhoseExitIsBelowMinus2OrOutOfRange()
    {
        Assert.Equal([1], ExitFrames([F(1000, 1), F(exit: -3), F(), F()]));
        Assert.Equal([1], ExitFrames([F(1000, 1), F(exit: -32768), F(), F()]));
        Assert.Equal([1], ExitFrames([F(1000, 1), F(exit: 9), F(), F()]));
        Assert.Equal([1, 2], ExitFrames([F(1000, -2), F(exit: -2), F(exit: 4), F()])); // 4 = frame count
    }

    [Fact] // Native: "with full durations"; "zero-duration frame on the path: presented once, its exit followed"
    public void ExitFramesKeepTheirFullDurationsAndZeroDurationFramesAddNoTime()
    {
        Assert.Equal([(1, 50.0), (2, 250.0)], ExitPath([F(1000, 1), F(200, -2), F(300, -1), F()], [], out _));
        Assert.Equal([(1, 50.0), (2, 50.0), (3, 150.0)], ExitPath([F(1000, 1), F(0, -2), F(100, -2), F(100, -1)], [], out _));
    }

    [Theory] // Native: "frame 1 exit −2 with branch 3:50" (37 × → 3, 43 × → 2): sampled on the exit path
    [InlineData(0, 3)] [InlineData(49, 3)] [InlineData(50, 2)] [InlineData(99, 2)]
    public void ExitPathSamplesBranches(int sample, int second)
    {
        var path = ExitPath([F(1000, 1), F(exit: -2, branches: [(3, 50)]), F(exit: -1), F(exit: -1), F()], [sample], out int draws);
        Assert.Equal([1, second], path.Select(p => p.Frame)); Assert.Equal(1, draws);
    }

    [Fact] // Native: "frame 1 exit −2 with branch 3:100" (16 of 16)
    public void ExitPathFollowsACertainForwardBranch()
        => Assert.Equal([1, 3], ExitFrames([F(1000, 1), F(exit: -2, branches: [(3, 100)]), F(exit: -1), F(exit: -1), F()], 99));

    [Fact] // Native: "frame 2 exit −2 with backward branch 1:100: 16 × → 1 (then 1's exit −1 ends)"
    public void ExitPathFollowsABackwardBranch()
        => Assert.Equal([2, 1], ExitFrames([F(1000, 2), F(exit: -1), F(exit: -2, branches: [(1, 100)]), F(), F()], 0));

    [Fact] // Native: "frame 0 exit −2 with branch 3:100 (the stopped frame): 15 × → 3"
    public void TheStoppedFrameSamplesItsOwnBranchWhenItsExitIsMinus2()
        => Assert.Equal([3], ExitFrames([F(1000, -2, branches: [(3, 100)]), F(exit: -1), F(exit: -1), F(exit: -1), F()], 0));

    [Fact] // The exit path uses the branch rule: a 0 % first record does not gate the draw
    public void ExitPathHasNoFirstWeightGate()
    {
        var path = ExitPath([F(1000, 1), F(exit: -2, branches: [(4, 0), (3, 100)]), F(exit: -1), F(exit: -1), F()], [0], out int draws);
        Assert.Equal([1, 3], path.Select(p => p.Frame)); Assert.Equal(1, draws);
    }

    [Fact] // The exit path uses the branch rule: an out-of-range chosen target continues sequentially
    public void ExitPathBranchToAnInvalidTargetContinuesSequentially()
        => Assert.Equal([1, 2], ExitFrames([F(1000, 1), F(exit: -2, branches: [(9, 100)]), F(exit: -1), F(exit: -1)], 0));

    /// <summary>Stops A in its first frame and plays B; the exit path of A never ends by itself.</summary>
    static (AnimationScheduler S, long B, List<AnimationEvent> Events) StopIntoEndlessExitPath(params BranchFrame[] frames)
    {
        var s = new AnimationScheduler([Anim("A", frames), Anim("B", F())], new Script(0), maxTransitions: 50);
        long a = s.Request("A", 0); s.Update(50); Assert.True(s.Cancel(a, 50));
        long b = s.Request("B", 50);
        return (s, b, RunUntilTerminal(s, b, 50));
    }

    [Theory] // Native: "exit cycle (1 → 1, or 1 → 2 → 1): never ends" — a native defect that must not be reproduced
    [InlineData(false)] [InlineData(true)]
    public void ExitCyclesTerminateAndTheNextRequestCompletes(bool twoFrames)
    {
        var (s, b, events) = twoFrames
            ? StopIntoEndlessExitPath(F(1000, 1), F(10, 2), F(10, 1))   // 1 → 2 → 1
            : StopIntoEndlessExitPath(F(1000, 1), F(10, 1), F(10, -1)); // 1 → 1
        var request = s.Find(b)!;
        Assert.True(RequestStatus.Completed == request.Status, $"{request.Status} {request.Detail}");
        Assert.Contains(events, e => e.Kind == "exit-cycle");
        var path = Path(events, b);
        Assert.Equal((1, 0), path[^1]);                              // B played its own frame, after the bounded path
        Assert.Equal(1, path.Count(p => p.Animation == 1));
        Assert.Equal(request.EndedAtMs, events.Last(e => e.Kind == "frame" && e.AnimationIndex == 1).TimeMs + 100);
        // The path is over: the following request plays only its own frame.
        double t = s.ClockMs;
        long c = s.Request("B", t); s.Update(t + 1000);
        Assert.Equal([(1, 0)], Path(s.DrainEvents(), c)); Assert.Equal(RequestStatus.Completed, s.Find(c)!.Status);
    }

    /// <summary>Updates from <paramref name="from"/> to <paramref name="to"/> in steps of <paramref name="step"/> ms, or (step 0) only at the
    /// next due times.</summary>
    static List<AnimationEvent> Drive(AnimationScheduler s, double from, double to, double step)
    {
        var events = new List<AnimationEvent>(s.DrainEvents());
        double t = from;
        for (int i = 0; i < 100_000 && t < to; i++)
        {
            t = Math.Min(to, step > 0 ? t + step : Math.Max(t, s.NextDue() ?? to));
            s.Update(t); events.AddRange(s.DrainEvents());
        }
        return events;
    }

    [Theory] // CR (RT §2, §6): the exit-cycle error is the refused transition, at the end of the frame being left, however the host ticks fall
    [InlineData(false, 0)] [InlineData(false, 1)] [InlineData(false, 5)] [InlineData(false, 10)] [InlineData(false, 20)] [InlineData(false, 3000)]
    [InlineData(true, 0)] [InlineData(true, 1)] [InlineData(true, 10)] [InlineData(true, 2560)] [InlineData(true, 2570)] [InlineData(true, 3000)]
    public void TheExitCycleErrorIsAtTheEndOfTheFrameBeingLeftForEveryHostTick(bool limit, double step)
    {
        // limit: a branch loop on frame 1 (a draw every time) ends after 256 exit transitions; otherwise the cycle 1 → 2 → 1 ends at once.
        var frames = limit ? new[] { F(1000, 1), F(10, -2, branches: [(1, 100)]), F(10, -1) } : [F(1000, 1), F(10, 2), F(10, 1)];
        var s = new AnimationScheduler([Anim("A", frames), Anim("B", F())], new Script(0));
        long a = s.Request("A", 0); s.Update(50); Assert.True(s.Cancel(a, 50));
        long b = s.Request("B", 50);
        var events = Drive(s, 50, 3000, step);
        double end = limit ? 50 + 257 * 10 : 70;
        Assert.Equal(end, Assert.Single(events, e => e.Kind == "exit-cycle").TimeMs);
        Assert.Equal(end, events.Single(e => e.Kind == "frame" && e.AnimationIndex == 1).TimeMs);
        Assert.Equal((RequestStatus.Completed, (double?)(end + 100)), (s.Find(b)!.Status, s.Find(b)!.EndedAtMs));
    }

    [Theory] // CR (RT §2, §4.2): an invalid random sample fails the request at the end of the frame whose branch draw it is
    [InlineData(0)] [InlineData(1)] [InlineData(5)] [InlineData(10)] [InlineData(20)] [InlineData(100)]
    public void AnInvalidRandomSampleFailsTheRequestAtTheEndOfTheFrameBeingLeft(double step)
    {
        var s = new AnimationScheduler([Anim("A", F(10), F(10, branches: [(0, 50)]))], new Script(100));
        long a = s.Request("A", 0);
        Drive(s, 0, 100, step);
        var r = s.Find(a)!;
        Assert.Equal((RequestStatus.Failed, RequestFailureCodes.RandomSample, (double?)20), (r.Status, r.FailureCode, r.EndedAtMs));
    }

    [Fact] // Native: "the cap terminates a branch loop" (exit −2 frame whose 100 % branch targets itself)
    public void TheTransitionCapTerminatesABranchLoopOnAnExitPath()
    {
        var (s, b, events) = StopIntoEndlessExitPath(F(1000, 1), F(10, -2, branches: [(1, 100)]), F(10, -1));
        // The evidence only requires that the loop is bounded (the CharacterRuntime transition cap): the request must reach a
        // terminal state and the queue must go on. Whether it completes (as for an exit cycle) or fails is not decided by the evidence.
        Assert.True(s.Find(b)!.IsTerminal);
        Assert.False(s.IsRunning);
        double t = s.ClockMs;
        long c = s.Request("B", t); s.Update(t + 1000);
        Assert.Equal(RequestStatus.Completed, s.Find(c)!.Status);
        Assert.Equal((1, 0), Path(s.DrainEvents(), c)[^1]);
    }

    // ---------------------------------------------------------------- ReturnType 1

    [Fact] // Native: "ReturnType 1, natural completion: nothing played (last frame exit values ignored)"
    public void ReturnType1PlaysNothingAtNaturalCompletion()
    {
        var s = new AnimationScheduler([Anim("A", 1, "", F(exit: 1), F(exit: 0)), Anim("B", F())], new Script());
        long a = s.Request("A", 0); s.Update(5000);
        Assert.Equal((RequestStatus.Completed, 200.0), (s.Find(a)!.Status, s.Find(a)!.EndedAtMs!.Value));
        Assert.Equal([(0, 0), (0, 1)], Path(s.DrainEvents(), a)); // nothing after the natural end either
        long b = s.Request("B", 5000); s.Update(9000);
        Assert.Equal([(1, 0, 5000.0)], Reached(s.DrainEvents(), b)); // B starts at its own frame 0, at once
        Assert.Equal(5100, s.Find(b)!.EndedAtMs);
    }

    [Theory] // Native: "Stop/interrupt exit path is identical for types 0/1/2"; "ReturnType 1, Stop: exit path from the stopped frame";
    [InlineData((byte)0)] [InlineData((byte)1)] [InlineData((byte)2)] // Native: "animation stopped before the end: return not played; the exit path is used instead"
    public void StopUsesTheExitPathWhateverTheReturnType(byte returnType)
    {
        var path = ExitPath([F(1000, 1), F(exit: -2), F(exit: -1), F()], [], out _, returnType);
        Assert.Equal([(1, 50.0), (2, 150.0)], path);
    }

    // ---------------------------------------------------------------- named returns (ReturnType 0)

    static AnimationScheduler ReturnScheduler(params PlaybackAnimation[] more)
        => new(new[] { Anim("A", 0, "R", F(), F()), Anim("R", F(), F()), Anim("B", F()) }.Concat(more), new Script());
    const int A = 0, R = 1, Bx = 2;

    [Fact] // Native: "natural completion, then nothing: the last frame stays; no return played" and "next request Play: return played
    // first (full durations), inside the next request (after its RequestStart), then the animation"
    public void NamedReturnIsDeferredToTheNextAnimationRequest()
    {
        var s = ReturnScheduler();
        long a = s.Request("A", 0); s.Update(10_000);
        Assert.Equal((RequestStatus.Completed, 200.0), (s.Find(a)!.Status, s.Find(a)!.EndedAtMs!.Value));
        var idle = s.DrainEvents();
        Assert.DoesNotContain(idle, e => e.AnimationIndex == R);
        Assert.Equal((A, 1), Presented(s));
        long b = s.Request("B", 10_000); s.Update(20_000);
        var events = s.DrainEvents();
        Assert.Equal([(R, 0, 10_000.0), (R, 1, 10_100.0), (Bx, 0, 10_200.0)], Reached(events, b));
        int started = Array.FindIndex(events.ToArray(), e => e.Kind == "started" && e.RequestId == b);
        int firstReturnFrame = Array.FindIndex(events.ToArray(), e => e.Kind == "frame" && e.AnimationIndex == R);
        Assert.True(started >= 0 && started < firstReturnFrame);
        Assert.Equal((RequestStatus.Completed, 10_000.0, 10_300.0), (s.Find(b)!.Status, s.Find(b)!.StartedAtMs!.Value, s.Find(b)!.EndedAtMs!.Value));
    }

    [Fact] // Native: "next request Think (no animation): not consumed; still played before the following Play"
    public void NamedReturnIsNotConsumedByARequestWithoutAnimation()
    {
        var s = ReturnScheduler();
        s.Request("A", 0); s.Update(1000); s.DrainEvents();
        long think = s.Submit(new RequestPlan { Kind = RequestKind.Think, Name = "no animation" }, 1000); s.Update(2000);
        Assert.Equal(RequestStatus.Completed, s.Find(think)!.Status);
        Assert.Empty(Reached(s.DrainEvents(), think));
        Assert.Equal((A, 1), Presented(s));
        long b = s.Request("B", 2000); s.Update(3000);
        Assert.Equal([(R, 0), (R, 1), (Bx, 0)], Path(s.DrainEvents(), b));
    }

    [Fact] // Native: "pending named return: dropped"
    public void StopDropsTheNamedReturnForGood()
    {
        var s = new AnimationScheduler([Anim("A", 0, "R", F(1000, 1), F(exit: -1)), Anim("R", F(), F()), Anim("B", F())], new Script());
        long a = s.Request("A", 0); s.Update(50); s.Cancel(a, 50);
        long b = s.Request("B", 50); s.Update(1000);
        Assert.Equal([(A, 1), (Bx, 0)], Path(s.DrainEvents(), b)); // the exit path, not the return
        long c = s.Request("B", 1000); s.Update(2000);
        Assert.Equal([(Bx, 0)], Path(s.DrainEvents(), c));          // and not later either
    }

    [Fact] // Native: "return animation with its own named return (RetChainA → B → C): B played; C never played"
    public void ReturnsDoNotChain()
    {
        var s = new AnimationScheduler([Anim("ChainA", 0, "ChainB", F()), Anim("ChainB", 0, "ChainC", F()), Anim("ChainC", F()), Anim("X", F())], new Script());
        s.Request("ChainA", 0); s.Update(1000); s.DrainEvents();
        long x = s.Request("X", 1000); s.Update(2000);
        Assert.Equal([(1, 0), (3, 0)], Path(s.DrainEvents(), x));
        long y = s.Request("X", 2000); s.Update(3000);
        var events = s.DrainEvents();
        Assert.Equal([(3, 0)], Path(events, y));
        Assert.DoesNotContain(events, e => e.AnimationIndex == 2);
        Assert.Equal(RequestStatus.Completed, s.Find(y)!.Status);
    }

    [Fact] // Native: "return names a missing animation: nothing played, no error"
    public void MissingReturnNameIsNoReturnAndNoFailure()
    {
        var s = new AnimationScheduler([Anim("A", 0, "Nowhere", F(), F()), Anim("B", F())], new Script());
        long a = s.Request("A", 0); s.Update(1000);
        Assert.Equal((RequestStatus.Completed, RequestEndReason.Completed, 200.0), (s.Find(a)!.Status, s.Find(a)!.Reason, s.Find(a)!.EndedAtMs!.Value));
        Assert.Equal([(0, 0), (0, 1)], Path(s.DrainEvents(), a));
        long b = s.Request("B", 1000); s.Update(2000);
        var events = s.DrainEvents();
        Assert.Equal([(1, 0, 1000.0)], Reached(events, b));
        Assert.Equal(RequestStatus.Completed, s.Find(b)!.Status);
        Assert.DoesNotContain(events, e => e.Kind == "failed");
    }

    [Fact] // Native: "return names the animation itself: played once (no loop)"
    public void SelfReturnPlaysOnce()
    {
        var s = new AnimationScheduler([Anim("Self", 0, "Self", F(), F()), Anim("B", F())], new Script());
        long a = s.Request("Self", 0); s.Update(1000);
        Assert.Equal(RequestStatus.Completed, s.Find(a)!.Status); s.DrainEvents();
        long b = s.Request("B", 1000); s.Update(2000);
        Assert.Equal([(0, 0, 1000.0), (0, 1, 1100.0), (1, 0, 1200.0)], Reached(s.DrainEvents(), b));
        long c = s.Request("B", 2000); s.Update(3000);
        Assert.Equal([(1, 0)], Path(s.DrainEvents(), c)); // the return's own return is not scheduled
    }

    [Fact] // Native: "the same animation again: return of the first, then the second; the second's return before the next Play"
    public void TheSameAnimationAgainPlaysTheReturnBeforeEachFollowingRequest()
    {
        var s = ReturnScheduler();
        s.Request("A", 0); long second = s.Request("A", 0); long b = s.Request("B", 0);
        s.Update(5000);
        var events = s.DrainEvents();
        Assert.Equal([(R, 0, 200.0), (R, 1, 300.0), (A, 0, 400.0), (A, 1, 500.0)], Reached(events, second));
        Assert.Equal([(R, 0, 600.0), (R, 1, 700.0), (Bx, 0, 800.0)], Reached(events, b));
        Assert.Equal(900, s.Find(b)!.EndedAtMs);
    }
}

/// <summary>Scheduler level: the presentation state machine and the deferred exit path.</summary>
public sealed class NativePresentationAndDeferredExitTests
{
    static readonly BranchFrame Red = F(), Green = F(), Blue = F(), Empty = F(images: false), RedTo3 = F(branches: [(3, 100)]);
    static BranchFrame Zero(bool images) => F(0, images: images);

    /// <summary>Nine native resting-presentation cases: frames, the resting frame (−1 = nothing presented) and the completion time.</summary>
    public static TheoryData<string, BranchFrame[], int, double> RestingCases => new()
    {
        { "case 1: R, G → G", [Red, Green], 1, 200 },
        { "case 2: R, empty → empty", [Red, Empty], -1, 200 },
        { "case 3: R, G(0 ms) → G", [Red, Zero(true)], 1, 100 },
        { "case 4: R, empty(0 ms) → R", [Red, Zero(false)], 0, 100 },
        { "case 5: R, empty, empty(0 ms) → empty (no backward search)", [Red, Empty, Zero(false)], -1, 200 },
        { "case 6: R, empty, C(0 ms) → C", [Red, Empty, Zero(true)], 2, 200 },
        { "case 7: R →3, G, B, empty(0 ms) → R (last reached, not last physical)", [RedTo3, Green, Blue, Zero(false)], 0, 100 },
        { "case 8: R →3, G, B, empty → empty", [RedTo3, Green, Blue, Empty], -1, 200 },
        { "case 9: R →3, G, empty, Y(0 ms) → Y", [RedTo3, Green, Empty, Zero(true)], 3, 100 },
    };

    [Theory] [MemberData(nameof(RestingCases))] // whatever is presented when the reached path ends stays
    public void RestingPresentationFollowsTheReachedPath(string name, BranchFrame[] frames, int restingFrame, double endsAt)
    {
        var s = new AnimationScheduler([Anim("A", frames)], new Script(0));
        long id = s.Request("A", 0); s.Update(endsAt + 5000);
        Assert.True(RequestStatus.Completed == s.Find(id)!.Status, name);
        Assert.True(endsAt == s.Find(id)!.EndedAtMs, $"{name}: ended at {s.Find(id)!.EndedAtMs}");
        var expected = restingFrame >= 0 ? (0, restingFrame) : (-1, -1);
        Assert.True(expected == Presented(s), $"{name}: presented {Presented(s)} (raw frame {s.PresentedFrameIndex})");
        s.Update(endsAt + 600_000); // and it stays
        Assert.True(expected == Presented(s), $"{name}: presented later {Presented(s)}");
    }

    [Fact] // Native: "image-less last frame: the window stays transparent after the request completes until the next request draws"
    public void ImagelessLastPositiveFrameStaysTransparentUntilTheNextRequestDraws()
    {
        var s = new AnimationScheduler([Anim("A", Red, Empty), Anim("B", F())], new Script());
        long a = s.Request("A", 0);
        s.Update(50); Assert.Equal((0, 0), Presented(s));
        s.Update(150); Assert.Equal((-1, -1), Presented(s)); // transparent for the frame's duration
        s.Update(200); Assert.Equal(RequestStatus.Completed, s.Find(a)!.Status); Assert.Equal((-1, -1), Presented(s));
        s.Update(60_000); Assert.Equal((-1, -1), Presented(s));
        s.Request("B", 60_000); s.Update(60_050);
        Assert.Equal((1, 0), Presented(s));
    }

    [Fact] // Native: "image-less first / middle frame", "zero-duration image-less frame (middle): nothing visible"
    public void PresentationDuringPlayback()
    {
        // empty, R, empty(0 ms), B, empty, empty(0 ms), G: observed in the middle of each positive-duration frame.
        var s = new AnimationScheduler([Anim("A", Empty, Red, Zero(false), Blue, Empty, Zero(false), Green)], new Script());
        s.Request("A", 0);
        s.Update(50); Assert.Equal((-1, -1), Presented(s));                                   // image-less first frame
        s.Update(150); Assert.Equal((0, 1), Presented(s)); // R
        s.Update(250); Assert.Equal((0, 3), Presented(s)); // frame 2 (0 ms, no images) changed nothing; B
        s.Update(350); Assert.Equal((-1, -1), Presented(s));                                   // image-less middle frame
        s.Update(450); Assert.Equal((0, 6), Presented(s)); // frame 5 (0 ms, no images) kept "nothing"; then G
    }

    [Fact] // Native: "all frames image-less: transparent for the animation; completes normally"
    public void AllFramesImagelessCompletesNormallyPresentingNothing()
    {
        var s = new AnimationScheduler([Anim("B", F()), Anim("A", Empty, Empty)], new Script());
        s.Request("B", 0); s.Update(1000); Assert.Equal((0, 0), Presented(s));
        long a = s.Request("A", 1000); s.Update(1050); Assert.Equal((-1, -1), Presented(s));
        s.Update(5000);
        Assert.Equal((RequestStatus.Completed, 1200.0), (s.Find(a)!.Status, s.Find(a)!.EndedAtMs!.Value)); Assert.Equal((-1, -1), Presented(s));
    }

    [Fact] // Native: "zero-duration last frame (image): becomes the resting image after completion"; contract: a "rest" record at completion
    public void ZeroDurationRestingImageIsReportedAtTheCompletionTime()
    {
        var s = new AnimationScheduler([Anim("A", Red, Zero(true))], new Script());
        long id = s.Request("A", 0); s.Update(1000);
        var events = s.DrainEvents();
        Assert.Equal(100, s.Find(id)!.EndedAtMs);
        Assert.Contains(events, e => e is { Kind: "rest", AnimationIndex: 0, FrameIndex: 1, TimeMs: 100 });
        Assert.DoesNotContain(events, e => e is { Kind: "frame", FrameIndex: 1 }); // never a timed frame
    }

    [Fact] // Native: "image-less exit frame (on Stop): exit path: transparent 500 ms, then green"; "also for exit paths and returns"
    public void ExitPathFramesUpdateThePresentationWithTheSameRule()
    {
        var s = new AnimationScheduler([Anim("A", F(1000, 1), F(500, -2, images: false), F(100, -1)), Anim("B", F())], new Script());
        long a = s.Request("A", 0); s.Update(50); s.Cancel(a, 50);
        Assert.Equal((0, 0), Presented(s)); // the stopped frame stays
        long b = s.Request("B", 50);
        s.Update(300); Assert.Equal((-1, -1), Presented(s));
        s.Update(549); Assert.Equal((-1, -1), Presented(s));
        s.Update(600); Assert.Equal((0, 2), Presented(s));
        s.Update(700); Assert.Equal((1, 0), Presented(s));
        s.Update(5000); Assert.Equal((RequestStatus.Completed, 750.0), (s.Find(b)!.Status, s.Find(b)!.EndedAtMs!.Value));
        Assert.Equal((1, 0), Presented(s));
    }

    // ---------------------------------------------------------------- deferred exit path and request ownership

    /// <summary>Long: frame 0 (1,000 ms) exits to 1; frame 1 exits −2; frame 2 exits −1; frame 3 is never on the exit path. B, C: one frame.</summary>
    static AnimationScheduler Deferred() => new([Anim("Long", F(1000, 1), F(exit: -2), F(exit: -1), F()), Anim("B", F()), Anim("C", F())], new Script());

    [Fact] // Native: "Stop completes the request at once. The stopped frame stays."; "exit path starts: when the next request starts"
    public void StopCompletesAtOnceAndThePathWaitsForTheNextAnimationRequest()
    {
        var s = Deferred();
        long a = s.Request("Long", 0); s.Update(250); s.DrainEvents();
        Assert.True(s.Cancel(a, 250));
        Assert.Equal((RequestStatus.Cancelled, 250.0), (s.Find(a)!.Status, s.Find(a)!.EndedAtMs!.Value));
        Assert.False(s.IsRunning);
        s.Update(100_000);
        var quiet = s.DrainEvents();
        Assert.DoesNotContain(quiet, e => e.Kind is "frame" or "control");                 // nothing plays while nothing is requested
        Assert.Equal((0, 0), Presented(s));          // the stopped frame stays
        long b = s.Request("B", 100_000); s.Update(200_000);
        var events = s.DrainEvents().ToArray();
        Assert.Equal([(0, 1, 100_000.0), (0, 2, 100_100.0), (1, 0, 100_200.0)], Reached(events, b)); // attributed to B, full durations
        int started = Array.FindIndex(events, e => e.Kind == "started" && e.RequestId == b);
        int firstFrame = Array.FindIndex(events, e => e.Kind is "frame" or "control");
        Assert.True(started >= 0 && started < firstFrame);                                 // after its RequestStart
        Assert.All(events.Where(e => e.Kind is "frame" or "control"), e => Assert.Equal(b, e.RequestId));
        Assert.Equal((RequestStatus.Completed, 100_300.0), (s.Find(b)!.Status, s.Find(b)!.EndedAtMs!.Value));
    }

    [Fact] // Native: "requests without an animation do not consume it"
    public void ARequestWithoutAnimationLeavesTheExitPathPending()
    {
        var s = Deferred();
        long a = s.Request("Long", 0); s.Update(250); s.Cancel(a, 250); s.DrainEvents();
        long none = s.Submit(new RequestPlan { Kind = RequestKind.Think, Name = "no animation" }, 300); s.Update(1000);
        Assert.Equal(RequestStatus.Completed, s.Find(none)!.Status);
        Assert.Empty(Reached(s.DrainEvents(), none));
        Assert.Equal((0, 0), Presented(s)); // completes with the stopped frame
        long b = s.Request("B", 1000); s.Update(2000);
        Assert.Equal([(0, 1), (0, 2), (1, 0)], Path(s.DrainEvents(), b));
    }

    [Fact] // Native: "interrupting during the exit path does not discard it … the next animation request continues the path from the
    // interrupted exit frame's own exit value (stopped during G (exit −2) → next request plays B, then its own frames)"
    public void StoppingARequestDuringExitFramesKeepsThePathPending()
    {
        var s = Deferred();
        long a = s.Request("Long", 0); s.Update(250); s.Cancel(a, 250);
        long b = s.Request("B", 250); s.Update(300); // B is playing Long's exit frame 1 (exit −2)
        Assert.True(s.Cancel(b, 300));
        Assert.Equal((RequestStatus.Cancelled, 300.0), (s.Find(b)!.Status, s.Find(b)!.EndedAtMs!.Value));
        Assert.Equal((0, 1), Presented(s));
        var first = s.DrainEvents();
        Assert.Equal([(0, 1)], Path(first, b)); // none of B's own frames played
        long c = s.Request("C", 300); s.Update(2000);
        // Frame 1's exit −2 → frame 2 (exit −1 ends), then C. B adds no exit path of its own.
        Assert.Equal([(0, 2, 300.0), (2, 0, 400.0)], Reached(s.DrainEvents(), c));
        Assert.Equal(RequestStatus.Completed, s.Find(c)!.Status);
    }

    [Fact] // Same rule when the interrupted exit frame's own exit value ends the path
    public void StoppingDuringTheLastExitFrameLeavesNothingPending()
    {
        var s = Deferred();
        long a = s.Request("Long", 0); s.Update(250); s.Cancel(a, 250);
        long b = s.Request("B", 250); s.Update(400); // B is playing Long's exit frame 2 (exit −1)
        Assert.Equal((0, 2), Presented(s));
        s.Cancel(b, 400); s.DrainEvents();
        long c = s.Request("C", 400); s.Update(2000);
        Assert.Equal([(2, 0, 400.0)], Reached(s.DrainEvents(), c));
    }

    [Fact] // Native: "Stop with a request queued: next request's RequestStart at once, then the exit frames, then its own"
    public void StopWithARequestQueuedStartsItAtOnceThroughTheExitPath()
    {
        var s = Deferred();
        long a = s.Request("Long", 0); long b = s.Request("B", 0); s.Update(250); s.DrainEvents();
        s.Cancel(a, 250); s.Update(5000);
        Assert.Equal(250, s.Find(b)!.StartedAtMs);
        Assert.Equal([(0, 1, 250.0), (0, 2, 350.0), (1, 0, 450.0)], Reached(s.DrainEvents(), b));
        Assert.Equal(550, s.Find(b)!.EndedAtMs);
    }

    [Fact] // Native: "StopAll with nothing queued behaves the same: the path waits for the next animation request"
    public void StopAllWithNothingQueuedDefersThePathToo()
    {
        var s = Deferred();
        long a = s.Request("Long", 0); s.Update(250); s.DrainEvents();
        Assert.Equal(1, s.StopAll(250));
        Assert.Equal((RequestStatus.Cancelled, RequestEndReason.Stopped, 250.0), (s.Find(a)!.Status, s.Find(a)!.Reason, s.Find(a)!.EndedAtMs!.Value));
        s.Update(10_000);
        Assert.DoesNotContain(s.DrainEvents(), e => e.Kind is "frame" or "control");
        long b = s.Request("B", 10_000); s.Update(20_000);
        Assert.Equal([(0, 1), (0, 2), (1, 0)], Path(s.DrainEvents(), b));
    }

    [Fact] // Native: "StopAll with a request queued: queued request completes at once; exit path when the next request (issued later) starts"
    public void StopAllWithARequestQueuedCancelsItAndDefersThePath()
    {
        var s = Deferred();
        long a = s.Request("Long", 0); long queued = s.Request("B", 0); s.Update(250); s.DrainEvents();
        Assert.Equal(2, s.StopAll(250));
        Assert.Equal((RequestStatus.Cancelled, 250.0), (s.Find(queued)!.Status, s.Find(queued)!.EndedAtMs!.Value));
        Assert.Null(s.Find(queued)!.StartedAtMs);
        s.Update(5000);
        Assert.Empty(Reached(s.DrainEvents(), queued));
        Assert.Equal((0, 0), Presented(s));
        long c = s.Request("C", 5000); s.Update(9000);
        Assert.Equal([(0, 1), (0, 2), (2, 0)], Path(s.DrainEvents(), c));
        Assert.Equal(RequestStatus.Cancelled, s.Find(a)!.Status);
    }
}
