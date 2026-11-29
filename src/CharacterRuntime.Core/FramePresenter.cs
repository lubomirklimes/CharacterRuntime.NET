using System.Diagnostics;
using CharacterRuntime.Acs;

namespace CharacterRuntime.Core;

/// <summary>Budget of one <see cref="FramePresenter{TFrame}"/>.</summary>
/// <param name="FrameBytes">Presented (platform) frames kept, accounted as canvas width × height × 4 each (a frozen WPF Bgra32 bitmap,
/// a canvas ImageData or a texture of that size).</param>
/// <param name="Lookahead">Frames (with image layers) prepared ahead in record order on a worker after a frame is presented; 0 disables
/// background preparation (fully deterministic, single-threaded hosts).</param>
public sealed record PresentationBudget(long FrameBytes = 32L * 1024 * 1024, int Lookahead = 4);

/// <summary>Presentation counters (snapshot).</summary>
public readonly record struct PresentationStatistics(CacheStatistics Frames, long Conversions, long SynchronousMisses, double MaxMissMs,
    double TotalMissMs, long Prefetched, long PrefetchDiscarded, long PrefetchFailures);

/// <summary>
/// Converts composed frames into the host's presentable type (<typeparamref name="TFrame"/>) on demand and keeps a byte-bounded LRU of the
/// results, separate from the portable caches of <see cref="CharacterResources"/>; optionally prepares the next frames on a worker.
/// </summary>
/// <remarks>
/// <para>Presentation strategy: <see cref="Frame"/> is synchronous — on a miss it composes and converts that one frame on the calling
/// thread, so a frame is always presented at its own event and the logical (scheduler) timing never depends on preparation. Bounded
/// lookahead (<see cref="Prefetch"/>) makes such misses rare: after a frame is presented, the next <see cref="PresentationBudget.Lookahead"/>
/// frames of the same animation in record order are prepared in the background. Branch and exit targets are not speculated; a jump is a
/// miss of at most one frame's composition. A newer prefetch request replaces an older one; <see cref="CancelPrefetch"/> and a new content
/// generation discard in-flight work (it is never published).</para>
/// <para>Keys are content keys (<see cref="FrameKey"/>), so identical layer sets are converted once and shared across animations.</para>
/// </remarks>
public sealed class FramePresenter<TFrame> : IDisposable where TFrame : class
{
    readonly object gate = new();
    readonly Func<RgbaBitmap, TFrame> present;
    readonly ByteBudgetCache<FrameKey, TFrame> cache;
    long generation = long.MinValue, epoch, conversions, misses, prefetched, discarded, failures;
    double maxMissMs, totalMissMs;
    (int Animation, int Frame, long Epoch)? pending;
    bool working, disposed;

    public FramePresenter(CharacterResources resources, Func<RgbaBitmap, TFrame> present, PresentationBudget? budget = null)
    {
        Resources = resources ?? throw new ArgumentNullException(nameof(resources));
        this.present = present ?? throw new ArgumentNullException(nameof(present));
        Budget = budget ?? new();
        if (Budget.Lookahead < 0) throw new ArgumentOutOfRangeException(nameof(budget));
        cache = new(Budget.FrameBytes);
    }
    public CharacterResources Resources { get; }
    public PresentationBudget Budget { get; }
    /// <summary>True while background preparation is running (diagnostics and tests).</summary>
    public bool IsPrefetching { get { lock (gate) return working; } }

    /// <summary>The presented form of a frame's own layers (synchronous; composes and converts on a miss).</summary>
    public TFrame Frame(int animation, int frame, CancellationToken cancellation = default) => Get(() => Resources.FrameKey(animation, frame), cancellation);
    /// <summary>The presented mouth frame (the source's mouth refusals apply).</summary>
    public TFrame Mouth(int animation, int frame, MouthShape shape, CancellationToken cancellation = default) => Get(() => Resources.MouthKey(animation, frame, shape), cancellation);
    /// <summary>The presented frame when it is ready, without composing anything.</summary>
    public bool TryGetFrame(int animation, int frame, out TFrame? value)
    {
        var key = Resources.FrameKey(animation, frame);
        lock (gate) { Sync(key.Generation); if (cache.TryGet(key, out var v)) { value = v; return true; } }
        value = null; return false;
    }

    TFrame Get(Func<FrameKey> makeKey, CancellationToken cancellation)
    {
        for (int attempt = 0; ; attempt++)
        {
            var key = makeKey();
            lock (gate) { Sync(key.Generation); if (cache.TryGet(key, out var hit)) return hit; }
            var sw = Stopwatch.StartNew();
            RgbaBitmap bitmap;
            try { bitmap = Resources.Compose(key, cancellation); }
            catch (InvalidOperationException) when (attempt < 3) { continue; } // the content changed between key and composition
            var value = present(bitmap);
            double ms = sw.Elapsed.TotalMilliseconds;
            lock (gate)
            {
                conversions++; misses++; totalMissMs += ms; if (ms > maxMissMs) maxMissMs = ms;
                if (key.Generation == generation && !disposed) cache.Add(key, value, (long)key.Width * key.Height * 4);
            }
            return value;
        }
    }
    void Sync(long g) { if (g > generation) { generation = g; cache.Clear(); epoch++; pending = null; } }

    /// <summary>Prepares up to <see cref="PresentationBudget.Lookahead"/> frames with image layers starting at <paramref name="frame"/>
    /// (record order, same animation) on a worker. Replaces any earlier prefetch request. No-op when the lookahead is 0.</summary>
    public void Prefetch(int animation, int frame)
    {
        if (Budget.Lookahead == 0) return;
        lock (gate)
        {
            if (disposed) return;
            pending = (animation, frame, epoch);
            if (working) return;
            working = true;
        }
        _ = Task.Run(Work);
    }
    void Work()
    {
        while (true)
        {
            (int Animation, int Frame, long Epoch) job;
            lock (gate)
            {
                if (pending is not { } next || disposed) { working = false; pending = null; return; }
                job = next; pending = null;
            }
            try
            {
                var character = Resources.Current().Content.Character;
                if ((uint)job.Animation >= (uint)character.Animations.Length) continue;
                var frames = character.Animations[job.Animation].Frames;
                int done = 0;
                for (int f = Math.Max(0, job.Frame); f < frames.Length && done < Budget.Lookahead; f++)
                {
                    if (frames[f].Layers.Length == 0) continue;
                    done++;
                    FrameKey key;
                    lock (gate) { if (job.Epoch != epoch || disposed || pending != null) break; }
                    key = Resources.FrameKey(job.Animation, f);
                    lock (gate) { Sync(key.Generation); if (cache.TryGet(key, out _)) continue; }
                    var value = present(Resources.Compose(key, CancellationToken.None));
                    lock (gate)
                    {
                        conversions++;
                        if (key.Generation == generation && job.Epoch == epoch && !disposed) { cache.Add(key, value, (long)key.Width * key.Height * 4); prefetched++; }
                        else discarded++;
                    }
                }
            }
            catch (Exception) { lock (gate) failures++; } // best effort: the synchronous path reports real errors
        }
    }
    /// <summary>Discards pending and in-flight background preparation (its results are not published).</summary>
    public void CancelPrefetch() { lock (gate) { epoch++; pending = null; } }
    /// <summary>Cancels background preparation and releases every presented frame.</summary>
    public void Clear() { lock (gate) { epoch++; pending = null; cache.Clear(); } }
    public PresentationStatistics Statistics
    {
        get { lock (gate) return new(cache.Statistics, conversions, misses, Math.Round(maxMissMs, 3), Math.Round(totalMissMs, 3), prefetched, discarded, failures); }
    }
    public void Dispose() { lock (gate) { disposed = true; epoch++; pending = null; cache.Clear(); } }
}
