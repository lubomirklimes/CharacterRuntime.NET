using CharacterRuntime.Acs;
namespace CharacterRuntime.Core;

public sealed record WeightedBranch(int Target, int Percent);

/// <summary>
/// The branch-selection rule of CharacterRuntime, shared by request playback (<see cref="AnimationScheduler"/>) and the branch/exit
/// diagnostic (<see cref="BranchTimeline"/>). Verified against Microsoft Agent 6.1 (conformance/specifications/Runtime.md).
/// </summary>
/// <remarks>
/// Every frame with at least one branch record draws one sample in [0, 100) (no first-weight gate; a frame whose records are all 0 %
/// still consumes the draw). The records are walked cumulatively in record order: the first record whose cumulative sum exceeds the
/// sample wins; a sample at or above the sum continues sequentially. 0 % records are never chosen, duplicate targets add up, sums above
/// 100 % are not normalized (later records get only what remains of 100). A chosen record whose target lies outside the animation keeps
/// its interval and continues sequentially (<see cref="Next"/>). Exit paths use the same rule, in any direction.
/// </remarks>
public static class BranchSelection
{
    /// <summary>True when playback draws a random sample for these branches: whenever there is at least one record.</summary>
    public static bool Samples(IReadOnlyList<WeightedBranch> branches) => branches.Count > 0;
    /// <summary>The branch target chosen by <paramref name="sample"/> (0..99), or null when the frame continues sequentially. The target
    /// may lie outside the animation (see <see cref="Next"/>).</summary>
    public static int? Target(IReadOnlyList<WeightedBranch> branches, int sample)
    {
        if (sample is < 0 or >= 100) throw new ArgumentOutOfRangeException(nameof(sample), "A branch sample is in [0, 100).");
        foreach (var branch in branches) { if (sample < branch.Percent) return branch.Target; sample -= branch.Percent; }
        return null;
    }
    /// <summary>The frame that follows <paramref name="frame"/> for <paramref name="sample"/>: the chosen branch target when it lies inside
    /// the animation of <paramref name="frameCount"/> frames, otherwise <paramref name="frame"/> + 1 (sequential; may equal the frame count = end).</summary>
    public static int Next(IReadOnlyList<WeightedBranch> branches, int sample, int frame, int frameCount)
        => Target(branches, sample) is int t && t >= 0 && t < frameCount ? t : frame + 1;
}
/// <param name="HasImages">The frame has image layers (presentation rule for zero-duration frames, Runtime.md §7).</param>
public sealed record BranchFrame(int DurationMs, int ExitFrame, IReadOnlyList<WeightedBranch> Branches, bool HasImages = true);
public sealed record FrameEntry(int FrameIndex, double DeadlineMs, string Cause);
public static class ExitFrameValues
{
    public const int Continue = -2;
    public const int EndPath = -1;
}
public enum BranchTermination { None, Completed, Cancelled, TransitionLimit, TotalLimit, UnsupportedExit }

/// <summary>
/// Bounded single-animation branch/exit diagnostic. Not a Microsoft Agent request queue.
/// Time is caller-supplied finite monotonic milliseconds; zero durations remain zero.
/// </summary>
public sealed class BranchTimeline
{
    readonly BranchFrame[] frames;
    readonly Func<IRandomSource> randomFactory;
    readonly int maxPerUpdate, maxTotal;
    IRandomSource random;
    double anchor, accumulated, end;
    int total;
    bool exiting, exitPath;
    public PlaybackState State { get; private set; } = PlaybackState.Stopped;
    public BranchTermination Termination { get; private set; }
    public int FrameIndex { get; private set; }
    public double ElapsedMs { get; private set; }
    public double FrameStartMs { get; private set; }
    public bool IsExiting => exiting;

    public BranchTimeline(IEnumerable<BranchFrame> source, Func<IRandomSource>? randomFactory = null,
        int maxTransitionsPerUpdate = 1024, int maxTotalTransitions = 100_000)
    {
        if (maxTransitionsPerUpdate < 1 || maxTotalTransitions < 1) throw new ArgumentOutOfRangeException(nameof(maxTransitionsPerUpdate));
        frames = source.Select(f => f with { Branches = Array.AsReadOnly(f.Branches.ToArray()) }).ToArray();
        // Exit values below -2, out-of-range exit or branch targets and branch sums above 100 % are accepted (as by Microsoft Agent 6.1):
        // they end the exit path, continue sequentially, or are walked cumulatively. Only impossible values are refused.
        foreach (var f in frames)
            if (f.DurationMs < 0 || f.Branches.Any(b => b.Percent < 0))
                throw new ArgumentException("Unsupported duration or branch probability.", nameof(source));
        this.randomFactory = randomFactory ?? (() => new AgentRandom(0));
        random = this.randomFactory(); maxPerUpdate = maxTransitionsPerUpdate; maxTotal = maxTotalTransitions;
    }
    static void CheckTime(double now) { if (!double.IsFinite(now) || now < 0) throw new ArgumentOutOfRangeException(nameof(now)); }
    public IReadOnlyList<FrameEntry> Play(double now)
    {
        CheckTime(now);
        if (State == PlaybackState.Playing) return [];
        if (State == PlaybackState.Paused) { anchor = now; State = PlaybackState.Playing; return []; }
        random = randomFactory(); total = 0; exiting = exitPath = false; Termination = BranchTermination.None;
        accumulated = ElapsedMs = FrameStartMs = 0; FrameIndex = 0; anchor = now;
        State = frames.Length == 0 ? PlaybackState.Ended : PlaybackState.Playing;
        if (frames.Length == 0) { Termination = BranchTermination.Completed; return []; }
        end = frames[0].DurationMs;
        return new[] { new FrameEntry(0, 0, "start") }.Concat(Update(now)).ToArray();
    }
    public IReadOnlyList<FrameEntry> Pause(double now)
    {
        var entries = Update(now);
        if (State == PlaybackState.Playing) { accumulated = ElapsedMs; State = PlaybackState.Paused; }
        return entries;
    }
    public void Cancel()
    {
        State = PlaybackState.Stopped; Termination = BranchTermination.Cancelled;
        FrameIndex = 0; accumulated = ElapsedMs = FrameStartMs = 0; exiting = exitPath = false;
    }
    /// <summary>Wait for an exit edge at a subsequent deadline, then traverse an exit path.
    /// Pending requests use normal branching. This is not native interruption scheduling.</summary>
    public void RequestExit() { if (State is PlaybackState.Playing or PlaybackState.Paused) exiting = true; }
    public IReadOnlyList<FrameEntry> Update(double now)
    {
        CheckTime(now);
        if (State != PlaybackState.Playing) return [];
        ElapsedMs = Math.Max(ElapsedMs, accumulated + Math.Max(0, now - anchor));
        var entries = new List<FrameEntry>(); int count = 0;
        while (State == PlaybackState.Playing && ElapsedMs >= end)
        {
            if (++count > maxPerUpdate) { Finish(BranchTermination.TransitionLimit); break; }
            if (++total > maxTotal) { Finish(BranchTermination.TotalLimit); break; }
            var frame = frames[FrameIndex]; int next = FrameIndex + 1; string cause = "sequential";
            // On an exit path -1, values below -2 and out-of-range targets end the path; N jumps; -2 continues with the ordinary
            // branch rule (any direction). The same rules as the request scheduler (Runtime.md §6).
            // A requested exit leaves from the frame shown at the next deadline, like a stopped request.
            if (exiting) exitPath = true;
            bool exitJump = exitPath && frame.ExitFrame >= 0 && frame.ExitFrame < frames.Length;
            if (exitPath && !exitJump && frame.ExitFrame != ExitFrameValues.Continue)
            { ElapsedMs = end; Finish(BranchTermination.Completed); break; }
            if (exitJump) { next = frame.ExitFrame; cause = "exit"; }
            else if (BranchSelection.Samples(frame.Branches))
            {
                int sample = random.NextPercent();
                if (sample is < 0 or >= 100) throw new InvalidOperationException("RNG must produce [0,100).");
                next = BranchSelection.Next(frame.Branches, sample, FrameIndex, frames.Length);
                cause = next != FrameIndex + 1 ? (exitPath ? "exit-branch" : "branch") : exitPath ? "exit-sequential" : "sequential";
            }
            else if (exitPath) cause = "exit-sequential";
            if (next == frames.Length) { ElapsedMs = end; Finish(BranchTermination.Completed); break; }
            FrameIndex = next; FrameStartMs = end; end += frames[next].DurationMs;
            entries.Add(new(next, FrameStartMs, cause));
        }
        return entries;
    }
    void Finish(BranchTermination reason) { Termination = reason; State = PlaybackState.Ended; }
}
