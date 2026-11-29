using CharacterRuntime.Core;
using Xunit;

namespace CharacterRuntime.Tests;

/// <summary>The one branch-selection rule of CharacterRuntime (<see cref="BranchSelection"/>) and its use by both request playback
/// (<see cref="AnimationScheduler"/>) and the branch/exit diagnostic (<see cref="BranchTimeline"/>): the verified Microsoft Agent
/// 6.1 rule, with no first-weight gate.</summary>
public sealed class BranchSelectionTests
{
    sealed class Samples(params int[] values) : IRandomSource
    {
        int next;
        public int Drawn => next;
        public int NextPercent() => values[next++ % values.Length];
    }
    static WeightedBranch[] B(params (int Target, int Percent)[] branches) => branches.Select(b => new WeightedBranch(b.Target, b.Percent)).ToArray();

    [Fact] public void EveryFrameWithRecordsSamples()
    {
        Assert.False(BranchSelection.Samples([]));
        Assert.True(BranchSelection.Samples(B((3, 0), (2, 100)))); // first weight zero: no gate
        Assert.True(BranchSelection.Samples(B((1, 0), (2, 0), (3, 0)))); // all zero: one draw, never chosen
        Assert.True(BranchSelection.Samples(B((1, 1))));
        Assert.True(BranchSelection.Samples(B((1, 40), (2, 0)))); // a later zero does not matter
    }

    [Theory]
    [InlineData(0, 1)] [InlineData(39, 1)] [InlineData(40, 2)] [InlineData(64, 2)] [InlineData(65, null)] [InlineData(99, null)]
    public void SamplesWalkTheCumulativeWeightsInRecordOrder(int sample, int? expected)
        => Assert.Equal(expected, BranchSelection.Target(B((1, 40), (2, 25)), sample)); // partial sum 65 %: 35 % continue in order

    [Theory]
    [InlineData(0, 5)] [InlineData(99, 5)] // certain branch
    public void CertainBranchAlwaysJumps(int sample, int expected) => Assert.Equal(expected, BranchSelection.Target(B((5, 100)), sample));

    [Fact] public void ThreeBranchesAndLaterZeroWeights()
    {
        var three = B((1, 30), (2, 30), (3, 40));
        Assert.Equal(1, BranchSelection.Target(three, 29)); Assert.Equal(2, BranchSelection.Target(three, 30)); Assert.Equal(2, BranchSelection.Target(three, 59));
        Assert.Equal(3, BranchSelection.Target(three, 60)); Assert.Equal(3, BranchSelection.Target(three, 99));
        var laterZero = B((1, 50), (2, 0), (3, 50)); // a 0 % branch in the middle can never be chosen
        Assert.Equal(1, BranchSelection.Target(laterZero, 49)); Assert.Equal(3, BranchSelection.Target(laterZero, 50));
        Assert.Throws<ArgumentOutOfRangeException>(() => BranchSelection.Target(three, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => BranchSelection.Target(three, 100));
    }

    [Fact] public void OutOfRangeTargetsKeepTheirIntervalAndContinueSequentially()
    {
        // "9:70, 2:70" (5 frames): samples 0–69 fall into the invalid record → sequential; 70–99 → frame 2.
        var mixed = B((9, 70), (2, 70));
        Assert.Equal(1, BranchSelection.Next(mixed, 0, 0, 5)); Assert.Equal(1, BranchSelection.Next(mixed, 69, 0, 5));
        Assert.Equal(2, BranchSelection.Next(mixed, 70, 0, 5)); Assert.Equal(2, BranchSelection.Next(mixed, 99, 0, 5));
        Assert.Equal(3, BranchSelection.Next(B((3, 100)), 0, 4, 5)); // from the final frame, backward
        Assert.Equal(5, BranchSelection.Next(B((5, 100)), 0, 4, 5)); // target = frame count is out of range → sequential = end
        Assert.Equal(1, BranchSelection.Next(B((2, 0)), 0, 0, 5));  // 0 % never chosen
    }

    /// <summary>Frames visited and random samples drawn by the diagnostic and by request playback for the same animation and samples.</summary>
    static (int[] Diagnostic, int DiagnosticDraws, int[] Requests, int RequestDraws) Run(BranchFrame[] frames, int[] samples)
    {
        var diagnosticRandom = new Samples(samples); var timeline = new BranchTimeline(frames, () => diagnosticRandom, maxTotalTransitions: 40);
        var diagnostic = timeline.Play(0).Concat(Enumerable.Range(1, 2000).SelectMany(t => timeline.Update(t))).Select(e => e.FrameIndex).ToArray();
        var requestRandom = new Samples(samples); var scheduler = new AnimationScheduler([new PlaybackAnimation("A", 2, "", frames)], requestRandom, maxTransitions: 40);
        scheduler.Request("A", 0); scheduler.Update(2000);
        var requests = scheduler.DrainEvents().Where(e => e.Kind is "frame").Select(e => e.FrameIndex).ToArray();
        return (diagnostic, diagnosticRandom.Drawn, requests, requestRandom.Drawn);
    }

    public static TheoryData<string, BranchFrame[], int[]> Cases => new()
    {
        { "first weight zero", [new(10, -1, B((3, 0), (2, 100))), new(10, -1, []), new(10, -1, []), new(10, -1, [])], [0] },
        { "later weight zero", [new(10, -1, B((2, 60), (3, 0))), new(10, -1, []), new(10, -1, []), new(10, -1, [])], [59, 60] },
        { "all weights zero", [new(10, -1, B((2, 0), (3, 0))), new(10, -1, []), new(10, -1, []), new(10, -1, [])], [0] },
        { "partial sum", [new(10, -1, B((2, 40), (3, 25))), new(10, -1, []), new(10, -1, []), new(10, -1, [])], [64] },
        { "partial sum remainder", [new(10, -1, B((2, 40), (3, 25))), new(10, -1, []), new(10, -1, []), new(10, -1, [])], [65] },
        { "certain", [new(10, -1, B((3, 100))), new(10, -1, []), new(10, -1, []), new(10, -1, [])], [99] },
        { "multiple frames", [new(10, -1, B((2, 50), (3, 50))), new(10, -1, B((0, 10))), new(10, -1, B((1, 100))), new(10, -1, [])], [50, 0, 9, 10, 99] },
        { "boundary samples", [new(10, -1, B((1, 1), (3, 98))), new(10, -1, B((0, 99))), new(10, -1, []), new(10, -1, [])], [0, 98, 99, 1] },
    };

    [Theory] [MemberData(nameof(Cases))]
    public void DiagnosticAndRequestPlaybackChooseTheSameFramesAndDrawTheSameSamples(string name, BranchFrame[] frames, int[] samples)
    {
        var (diagnostic, diagnosticDraws, requests, requestDraws) = Run(frames, samples);
        // The diagnostic reports transitions until its bounded total; request playback reports every timed frame. Compare the common prefix.
        int n = Math.Min(diagnostic.Length, requests.Length);
        Assert.True(n >= 2, name);
        Assert.Equal(requests[..n], diagnostic[..n]);
        if (diagnostic.Length < 40 && requests.Length < 40) { Assert.Equal(requests, diagnostic); Assert.Equal(requestDraws, diagnosticDraws); }
    }

    [Fact] public void FirstWeightZeroSamplesAndTheLaterRecordIsChosen()
    {
        // "3:0, 2:100": no gate — the draw passes the 0 % record and lands in the 100 % record (frame 2); frame 1 is skipped.
        BranchFrame[] frames = [new(10, -1, B((3, 0), (2, 100))), new(10, -1, B((3, 50))), new(10, -1, []), new(10, -1, [])];
        var (diagnostic, draws, requests, requestDraws) = Run(frames, [10]);
        Assert.Equal([0, 2, 3], diagnostic); Assert.Equal([0, 2, 3], requests);
        Assert.Equal(1, draws); Assert.Equal(1, requestDraws);
    }
}
