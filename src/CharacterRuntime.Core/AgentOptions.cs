using CharacterRuntime.Acs;

namespace CharacterRuntime.Core;

/// <summary>Runtime-managed visibility (conformance/specifications/Runtime.md §10).</summary>
public enum AgentVisibility { Hidden, Showing, Visible, Hiding }

/// <summary>A point in the host's logical surface units (WPF: device-independent pixels; browser: CSS pixels). The runtime never
/// converts to physical pixels or screen coordinates (conformance/specifications/Runtime.md §13).</summary>
public readonly record struct AgentPoint(double X, double Y)
{
    /// <summary>Invariant-culture text (logs and traces do not depend on regional settings).</summary>
    public override string ToString() => FormattableString.Invariant($"({X:0.##}, {Y:0.##})");
}

/// <summary>What a host presents for one agent at the current time.</summary>
/// <param name="Animation">Source animation index of the shown frame, or -1 when nothing was played yet (or after a reset).</param>
/// <param name="Frame">Source frame index of the shown frame (the last timed frame), or -1.</param>
/// <param name="Mouth">The mouth overlay to apply (speech lip-sync), or null.</param>
/// <param name="Blank">The shown frame is a positive-duration frame without image layers: request playback presents nothing.</param>
/// <param name="Visible">False while <see cref="AgentVisibility.Hidden"/>: the host shows nothing.</param>
/// <param name="Position">Top-left corner of the character in logical surface units.</param>
/// <param name="Scale">Presentation scale (1 = one character pixel per logical unit).</param>
public readonly record struct AgentFrame(int Animation, int Frame, MouthShape? Mouth, bool Blank, bool Visible, AgentPoint Position, double Scale,
    int Width, int Height)
{
    /// <summary>True when there is a frame to draw.</summary>
    public bool HasImage => Visible && !Blank && Animation >= 0 && Frame >= 0;
}

/// <summary>Idle scheduling settings. The defaults are the timings measured on Microsoft Agent 6.1: the first idle
/// animation 4 s after the last request, the next one 4 s after the previous idle animation ends, 10 animations per level.</summary>
/// <param name="Enabled">Idle requests are generated while the agent is visible and has nothing to do.</param>
/// <param name="FirstDelayMs">Quiet time after the last request before the first idle animation.</param>
/// <param name="IntervalMs">Quiet time between the end of one idle animation and the next.</param>
/// <param name="PlaysBeforeNextLevel">Idle animations at levels 1 and 2 before progressing to the next level (level 2 from the 11th
/// pick with the default); level 3 persists.</param>
public sealed record IdleOptions(bool Enabled = true, double FirstDelayMs = 4000, double IntervalMs = 4000, int PlaysBeforeNextLevel = 10)
{
    internal void Validate()
    {
        if (!double.IsFinite(FirstDelayMs) || FirstDelayMs < 0 || !double.IsFinite(IntervalMs) || IntervalMs < 0 || PlaysBeforeNextLevel < 1)
            throw new ArgumentOutOfRangeException(nameof(IdleOptions));
    }
}

/// <summary>Movement settings. <paramref name="Speed"/> is in logical units per second; 0 or less moves instantly.</summary>
public sealed record MovementOptions(double Speed = 400, double MaxDurationMs = 60_000);

/// <summary>Balloon pacing and dismissal settings (CharacterRuntime's own documented behavior; conformance/specifications/Runtime.md §14).</summary>
/// <param name="CharacterMs">Reading time per text element when no speech timing exists (Think, speech without audio).</param>
/// <param name="WordMs">Additional reading time per word.</param>
/// <param name="MinimumMs">Shortest paced duration of one Speak/Think without audio.</param>
/// <param name="HideDelayMs">How long an auto-hiding balloon stays after its request completed.</param>
/// <param name="MaxTextLength">Longest accepted text, in UTF-16 code units.</param>
public sealed record BalloonOptions(double CharacterMs = 45, double WordMs = 120, double MinimumMs = 1200, double HideDelayMs = 1500,
    int MaxTextLength = 4096);

/// <summary>Session settings of a <see cref="CharacterAgent"/>. Nothing here is written into the character's ACS metadata.</summary>
public sealed record AgentOptions
{
    /// <summary>The time source of <see cref="CharacterAgent.Advance()"/> and of every submission (default: a new <see cref="SystemClock"/>).</summary>
    public IAgentClock? Clock { get; init; }
    /// <summary>Seed of the agent's <see cref="AgentRandom"/> (ignored when <see cref="Random"/> is set).</summary>
    public long Seed { get; init; }
    public IRandomSource? Random { get; init; }
    /// <summary>Creates the sound-effect output (one voice). Null: effects are timed but not heard.</summary>
    public Func<IAudioSink>? Audio { get; init; }
    /// <summary>Creates the speech output (a second voice, so speech and effects can overlap). Null: uses <see cref="Audio"/>.</summary>
    public Func<IAudioSink>? SpeechAudio { get; init; }
    /// <summary>Frame sound effects are selected and their nominal durations extend requests (also without an audio device, so logical
    /// timing does not depend on the platform).</summary>
    public bool SoundEffects { get; init; } = true;
    public ISpeechProvider? Speech { get; init; }
    public SpeechOptions SpeechOptions { get; init; } = new();
    public IdleOptions Idle { get; init; } = new();
    public BalloonOptions Balloon { get; init; } = new();
    public MovementOptions Movement { get; init; } = new();
    public AgentVisibility InitialVisibility { get; init; } = AgentVisibility.Hidden;
    public AgentPoint InitialPosition { get; init; }
    public double Scale { get; init; } = 1;
    public ResourceBudget? Resources { get; init; }
    public AgentLimits? Limits { get; init; }
    /// <summary>Display name for logs (default: the character's name).</summary>
    public string? Name { get; init; }
}

/// <summary>Loading diagnostics of a character.</summary>
public sealed record AgentLoadDiagnostics(CharacterFormat Format, string Version, IReadOnlyList<string> Warnings,
    IReadOnlyDictionary<string, string> UnavailableAnimations, string? TtsProblem, string? BalloonProblem);

/// <summary>Descriptive metadata of the loaded character (read-only).</summary>
public sealed record AgentCharacterInfo(string Name, string Description, int Width, int Height, uint Style, TtsMetadata? Tts, BalloonMetadata? Balloon)
{
    public bool HasTts => CharacterStyle.HasTts(Style);
    public bool HasBalloon => CharacterStyle.HasBalloon(Style);
}
