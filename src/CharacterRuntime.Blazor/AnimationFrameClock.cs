using CharacterRuntime.Core;

namespace CharacterRuntime.Blazor;

/// <summary>
/// The runtime clock of a browser host driven by <c>requestAnimationFrame</c>: <see cref="NowMs"/> is the latest frame timestamp the page
/// forwarded (<see cref="OnFrame"/>), measured from the first frame, so every agent and every submission between two frames sees the time of
/// the frame being presented. JavaScript only forwards the timestamp; the host advances the C# scheduler with it.
/// </summary>
/// <remarks>Rules: the first forwarded frame is time 0; time never decreases (an earlier or
/// non-finite timestamp is ignored and counted in <see cref="IgnoredFrames"/>); a large step (the tab was hidden and the browser stopped
/// sending frames) is passed on unchanged — the runtime's own catch-up rules apply, exactly as for a stalled desktop render loop.</remarks>
public sealed class AnimationFrameClock : IAgentClock
{
    readonly object gate = new();
    double? origin;
    double now, lastStep;
    long frames, ignored;

    public double NowMs { get { lock (gate) return now; } }
    /// <summary>Frames forwarded and accepted.</summary>
    public long Frames { get { lock (gate) return frames; } }
    /// <summary>Timestamps that were refused (non-finite or earlier than the current time).</summary>
    public long IgnoredFrames { get { lock (gate) return ignored; } }
    /// <summary>The step of the latest accepted frame (milliseconds; 0 for the first frame).</summary>
    public double LastStepMs { get { lock (gate) return lastStep; } }

    /// <summary>Accepts one <c>requestAnimationFrame</c> timestamp (<c>DOMHighResTimeStamp</c>, milliseconds) and returns the clock time.</summary>
    public double OnFrame(double timestampMs)
    {
        lock (gate)
        {
            if (!double.IsFinite(timestampMs)) { ignored++; return now; }
            origin ??= timestampMs;
            double t = timestampMs - origin.Value;
            if (t < now) { ignored++; return now; }
            lastStep = frames == 0 ? 0 : t - now;
            now = t; frames++;
            return now;
        }
    }
}
