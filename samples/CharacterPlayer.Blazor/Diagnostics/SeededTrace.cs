using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterPlayer.Blazor.Diagnostics;

/// <summary>The outcome of <see cref="SeededTrace.Run"/>: digests of the typed events and of every presented frame.</summary>
public sealed record SeededTraceResult(string Character, long Seed, double EndMs, int Ticks, int Events, int FrameChanges, int ComposedFrames,
    string EventDigest, string FrameDigest, string Digest, IReadOnlyDictionary<string, int> EventKinds, IReadOnlyList<string> FirstEvents,
    IReadOnlyList<string> LastEvents, string Runtime, IReadOnlyList<string>? AllEvents = null);

/// <summary>
/// A seeded, manual-clock scenario of one character for cross-platform comparison: Show, an animation, speech with the deterministic fake
/// provider (word marks and mouth cues, so mouth overlays are composed), a thought balloon, movement, a gesture, idle animations drawn from
/// the agent's seeded random stream, an interrupt, StopAll and Hide, advanced in 16 ms steps. It depends only on CharacterRuntime.Acs/Core,
/// so the same file runs in the browser through <c>BlazorAgentHost</c> (frames taken from the canvas presenter) and on Windows/Linux
/// through a plain <see cref="AgentHost"/> (frames composed headlessly); equal digests mean equal behavior and equal pixels.
/// </summary>
public static class SeededTrace
{
    public const double StepMs = 16;
    public const double EndMs = 40_000;
    /// <summary>The agent options of the scenario (the host adds its clock and platform services).</summary>
    public static AgentOptions Options(long seed) => new() { Seed = seed, InitialPosition = new(40, 40) };

    /// <param name="agent">A freshly loaded agent on <paramref name="clock"/> with <see cref="AgentOptions.Seed"/> = <paramref name="seed"/>.</param>
    /// <param name="tick">Advances the host once (the browser host's <c>Tick</c>, or <see cref="AgentHost.Advance()"/>).</param>
    /// <param name="presented">The pixels presented for a frame after the tick (null when nothing is shown).</param>
    public static SeededTraceResult Run(string character, long seed, CharacterAgent agent, ManualClock clock, Func<IReadOnlyList<AgentEvent>> tick,
        Func<AgentFrame, RgbaBitmap?> presented, bool full = false)
    {
        ArgumentNullException.ThrowIfNull(agent); ArgumentNullException.ThrowIfNull(clock); ArgumentNullException.ThrowIfNull(tick); ArgumentNullException.ThrowIfNull(presented);
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture; // event descriptions format numbers
        try { return RunCore(character, seed, agent, clock, tick, presented, full); }
        finally { CultureInfo.CurrentCulture = culture; }
    }

    static SeededTraceResult RunCore(string character, long seed, CharacterAgent agent, ManualClock clock, Func<IReadOnlyList<AgentEvent>> tick,
        Func<AgentFrame, RgbaBitmap?> presented, bool full)
    {
        string? Pick(params string[] names) => names.FirstOrDefault(n => agent.Animations.Contains(n, StringComparer.OrdinalIgnoreCase));
        string first = Pick("Greet", "Greeting", "Wave", "Pleased") ?? agent.Animations[0];
        string second = Pick("Explain", "Announce", "Surprised", "Wave") ?? agent.Animations[^1];
        agent.SpeechProvider = new FakeSpeechProvider();
        agent.SpeechEnabled = true;
        agent.BalloonEnabled = true;
        agent.IdleEnabled = true;

        using var events = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var frames = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var kinds = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var head = new List<string>(); var tail = new Queue<string>(); var all = full ? new List<string>() : null;
        int ticks = 0, eventCount = 0, frameChanges = 0, composed = 0;
        AgentFrame? shown = null;

        void Take(IReadOnlyList<AgentEvent> batch)
        {
            foreach (var e in batch)
            {
                string line = e.GetType().Name + "|" + e.Describe();
                events.AppendData(Encoding.UTF8.GetBytes(line + "\n"));
                kinds[e.GetType().Name] = kinds.GetValueOrDefault(e.GetType().Name) + 1;
                eventCount++;
                all?.Add(line);
                if (head.Count < 8) head.Add(line); else { tail.Enqueue(line); if (tail.Count > 6) tail.Dequeue(); }
            }
            var frame = agent.CurrentFrame;
            if (shown != frame)
            {
                shown = frame; frameChanges++;
                var pixels = frame.HasImage ? presented(frame) : null;
                string hash = pixels == null ? "-" : Convert.ToHexString(SHA256.HashData(pixels.Pixels))[..16];
                if (pixels != null) composed++;
                frames.AppendData(Encoding.UTF8.GetBytes(FormattableString.Invariant(
                    $"{clock.NowMs}|{frame.Animation}|{frame.Frame}|{frame.Mouth}|{frame.Visible}|{frame.Blank}|{frame.Position.X:0.##}|{frame.Position.Y:0.##}|{hash}\n")));
            }
        }
        void Step() { clock.Advance(StepMs); ticks++; Take(tick()); }

        // t = 0: the script, queued in one FIFO queue.
        agent.Show();
        agent.Play(first);
        agent.Speak("Hello! The same seed gives the same trace in the browser and on the desktop.");
        agent.Think("Same seed, same frames.");
        agent.MoveTo(160, 80, 200);
        agent.GestureAt(0, 0);
        ticks++; Take(tick());
        bool interrupted = false, stopped = false, hidden = false;
        while (clock.NowMs < EndMs)
        {
            Step();
            double t = clock.NowMs;
            if (!interrupted && t >= 24_000) { interrupted = true; agent.Play(first); agent.Play(second, interrupt: true); }
            if (!stopped && t >= 30_000) { stopped = true; agent.Play(first); agent.StopAll(); }
            if (!hidden && t >= 32_000) { hidden = true; agent.Hide(); }
        }
        string eventDigest = Convert.ToHexString(events.GetHashAndReset())[..16], frameDigest = Convert.ToHexString(frames.GetHashAndReset())[..16];
        string digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(eventDigest + frameDigest)))[..16];
        return new(character, seed, clock.NowMs, ticks, eventCount, frameChanges, composed, eventDigest, frameDigest, digest, kinds,
            head.ToArray(), tail.ToArray(),
            System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription + " " + System.Runtime.InteropServices.RuntimeInformation.OSDescription, all);
    }

    /// <summary>The desktop/Linux form: a plain <see cref="AgentHost"/> on a manual clock, frames composed headlessly.</summary>
    public static SeededTraceResult RunHeadless(byte[] acs, string character, long seed, bool full = false)
    {
        var clock = new ManualClock();
        using var host = new AgentHost(clock);
        var agent = host.Load(acs, character, Options(seed));
        return Run(character, seed, agent, clock, () => host.Advance(), _ => agent.ComposeFrame(), full);
    }
}
