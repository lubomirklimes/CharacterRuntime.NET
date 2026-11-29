using CharacterRuntime.Acs;
namespace CharacterRuntime.Core;

public enum PlaybackState { Stopped, Playing, Paused, Ended }

/// <summary>Pure elapsed-time timeline. Caller supplies a monotonic clock in milliseconds.</summary>
public sealed class SequentialTimeline
{
    readonly double[] ends;
    double anchor, accumulated;
    public int FrameCount => ends.Length;
    public double TotalMs => ends.Length == 0 ? 0 : ends[^1];
    public PlaybackState State { get; private set; } = PlaybackState.Stopped;
    public bool Loop { get; set; }
    public double ElapsedMs { get; private set; }
    public int FrameIndex { get; private set; }
    public double FrameStartMs => FrameIndex == 0 ? 0 : ends[FrameIndex-1];
    public int ZeroDurationCount { get; }
    public SequentialTimeline(IEnumerable<int> durationsMs)
    {
        double total = 0; int zeros = 0;
        ends = durationsMs.Select(ms => { if (ms < 0) throw new ArgumentOutOfRangeException(nameof(durationsMs)); if (ms == 0) zeros++; return total += Math.Max(1, ms); }).ToArray();
        ZeroDurationCount = zeros;
    }
    public void Play(double now)
    {
        if (State == PlaybackState.Playing) return;
        if (State != PlaybackState.Paused) { accumulated = 0; ElapsedMs = 0; FrameIndex = 0; }
        anchor = now; State = FrameCount == 0 ? PlaybackState.Ended : PlaybackState.Playing;
    }
    public void Pause(double now) { Update(now); if (State == PlaybackState.Playing) { accumulated = ElapsedMs; State = PlaybackState.Paused; } }
    public void Stop() { accumulated = ElapsedMs = 0; FrameIndex = 0; State = PlaybackState.Stopped; }
    public void Restart(double now) { Stop(); Play(now); }
    public int Update(double now)
    {
        if (State != PlaybackState.Playing) return FrameIndex;
        double elapsed = accumulated + Math.Max(0, now - anchor);
        if (Loop && TotalMs > 0) elapsed %= TotalMs;
        else if (elapsed >= TotalMs) { elapsed = TotalMs; State = PlaybackState.Ended; }
        ElapsedMs = elapsed;
        // Upper bound: exact boundaries belong to the next frame. O(log n), no catch-up loop.
        int low = 0, high = ends.Length;
        while (low < high) { int middle = low + (high-low)/2; if (ends[middle] <= elapsed) low = middle+1; else high = middle; }
        return FrameIndex = Math.Clamp(low, 0, Math.Max(0, ends.Length-1));
    }
}
