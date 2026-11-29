using System.Diagnostics;

namespace CharacterRuntime.Core;

/// <summary>
/// The runtime clock: monotonic milliseconds as a finite, non-negative <see cref="double"/>. The runtime never starts its own timers;
/// a host reads time from a clock and passes it to <c>Advance</c>. See conformance/specifications/Runtime.md §2.
/// </summary>
public interface IAgentClock
{
    /// <summary>The current time. Two reads never decrease.</summary>
    double NowMs { get; }
}

/// <summary>A clock that only moves when told to (tests, conformance fixtures, offline rendering).</summary>
public sealed class ManualClock(double start = 0) : IAgentClock
{
    double now = Check(start);
    readonly object gate = new();
    public double NowMs { get { lock (gate) return now; } }
    /// <summary>Moves the clock forward by <paramref name="milliseconds"/> (≥ 0).</summary>
    public double Advance(double milliseconds)
    {
        if (!double.IsFinite(milliseconds) || milliseconds < 0) throw new ArgumentOutOfRangeException(nameof(milliseconds));
        lock (gate) return now = Check(now + milliseconds);
    }
    /// <summary>Sets the clock to <paramref name="time"/>, which must not be earlier than the current time.</summary>
    public void Set(double time)
    {
        lock (gate) { if (Check(time) < now) throw new ArgumentOutOfRangeException(nameof(time), "The clock is monotonic."); now = time; }
    }
    static double Check(double t) => double.IsFinite(t) && t >= 0 ? t : throw new ArgumentOutOfRangeException(nameof(t));
}

/// <summary>The platform's monotonic high-resolution counter (<see cref="Stopwatch"/>), starting at 0 when created. Each read converts
/// the integer tick difference since creation, so no rounding error accumulates over time. Available on every .NET platform,
/// including browser WebAssembly.</summary>
public sealed class SystemClock : IAgentClock
{
    readonly long start = Stopwatch.GetTimestamp();
    public double NowMs => (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
}

/// <summary>A clock read through a host function (for example an application's playback clock). The function must be monotonic.</summary>
public sealed class DelegateClock(Func<double> now) : IAgentClock
{
    readonly Func<double> now = now ?? throw new ArgumentNullException(nameof(now));
    public double NowMs => now();
}
