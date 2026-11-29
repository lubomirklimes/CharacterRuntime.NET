using CharacterRuntime.Acs;

namespace CharacterRuntime.Core;

/// <summary>
/// A typed runtime event. Every event carries its logical time and the id of the agent that raised it.
/// Events derived from scheduler records keep that record in <see cref="Trace"/>, so the established diagnostic format
/// (<see cref="AnimationEvent"/>, pinned by the regression baselines) stays available unchanged. Catalogue: conformance/specifications/Runtime.md §18.
/// </summary>
public abstract record AgentEvent(double TimeMs)
{
    /// <summary>The raising agent's <see cref="CharacterAgent.Id"/>.</summary>
    public int AgentId { get; init; }
    /// <summary>The scheduler record this event was derived from (null for events of runtime services).</summary>
    public AnimationEvent? Trace { get; init; }
    /// <summary>Formats an event description with the invariant culture, so that logs and traces do not depend on the host's regional
    /// settings.</summary>
    protected static string Invariant(FormattableString text) => FormattableString.Invariant(text);
    /// <summary>One line for event logs (invariant culture; the wording is not a stable contract — use the typed members).</summary>
    public virtual string Describe() => Invariant($"{TimeMs:0.###} {GetType().Name.Replace("Event", "")}");
}

// Request lifecycle
public sealed record RequestQueuedEvent(double TimeMs, long RequestId, RequestKind Kind, string Name) : AgentEvent(TimeMs)
{ public override string Describe() => Invariant($"{TimeMs:0.###} #{RequestId} queued {Kind} {Name}"); }
public sealed record RequestStartedEvent(double TimeMs, long RequestId, RequestKind Kind, string Name, int AnimationIndex) : AgentEvent(TimeMs)
{ public override string Describe() => Invariant($"{TimeMs:0.###} #{RequestId} started {Kind} {Name}"); }
public sealed record RequestCompletedEvent(double TimeMs, long RequestId, RequestKind Kind, string Name) : AgentEvent(TimeMs)
{ public override string Describe() => Invariant($"{TimeMs:0.###} #{RequestId} completed {Kind} {Name}"); }
public sealed record RequestCancelledEvent(double TimeMs, long RequestId, RequestKind Kind, string Name, RequestEndReason Reason) : AgentEvent(TimeMs)
{ public override string Describe() => Invariant($"{TimeMs:0.###} #{RequestId} cancelled ({Reason}) {Kind} {Name}"); }
public sealed record RequestFailedEvent(double TimeMs, long RequestId, RequestKind Kind, string Name, string Reason) : AgentEvent(TimeMs)
{
    /// <summary>The portable failure code (<see cref="RequestFailureCodes"/>); <see cref="Reason"/> is diagnostic text.</summary>
    public string Code { get; init; } = "";
    public override string Describe() => Invariant($"{TimeMs:0.###} #{RequestId} failed {Kind} {Name}: {Reason}"); }

// Animation playback
/// <summary>An animation segment begins: the request's own animation (<c>animation</c>), a return of the previous animation
/// (<c>named-return</c>, <c>interrupt-exit</c>) or the exit of a held animation (<c>release-exit</c>).</summary>
public sealed record AnimationStartedEvent(double TimeMs, long RequestId, int AnimationIndex, string AnimationName, int FrameIndex, string Cause) : AgentEvent(TimeMs)
{ public override string Describe() => Invariant($"{TimeMs:0.###} #{RequestId} animation {AnimationName} from frame {FrameIndex + 1} ({Cause})"); }
/// <summary>A timed frame (positive duration) becomes the shown frame, or (trace record <c>rest</c>) a zero-duration frame with images
/// that ends the reached path becomes the resting image.</summary>
public sealed record FrameChangedEvent(double TimeMs, long RequestId, int AnimationIndex, int FrameIndex, bool IsReturn) : AgentEvent(TimeMs)
{
    /// <summary>True for the resting image (a zero-duration frame with images that ends the reached path, trace record <c>rest</c>): it
    /// has no duration and no sound cue. False for a timed frame.</summary>
    public bool IsResting { get; init; }
    public override string Describe() => Invariant($"{TimeMs:0.###} #{RequestId} frame {AnimationIndex}/{FrameIndex + 1}{(IsReturn ? " (return)" : "")}"); }
/// <summary>A frame with a sound cue was shown (the cue is selected by <see cref="AudioEventPlayer"/>; whether audio played is reported by its status).</summary>
public sealed record SoundCueEvent(double TimeMs, long RequestId, int AnimationIndex, int FrameIndex, int SoundIndex) : AgentEvent(TimeMs)
{ public override string Describe() => Invariant($"{TimeMs:0.###} #{RequestId} sound {SoundIndex}"); }
public sealed record StateRequestedEvent(double TimeMs, long RequestId, string StateName) : AgentEvent(TimeMs)
{ public override string Describe() => Invariant($"{TimeMs:0.###} #{RequestId} state {StateName}"); }
public sealed record PlaybackPausedEvent(double TimeMs) : AgentEvent(TimeMs);
public sealed record PlaybackResumedEvent(double TimeMs) : AgentEvent(TimeMs);

// Runtime services
public sealed record VisibilityChangedEvent(double TimeMs, AgentVisibility Visibility) : AgentEvent(TimeMs)
{ public override string Describe() => Invariant($"{TimeMs:0.###} visibility {Visibility}"); }
public sealed record IdleLevelChangedEvent(double TimeMs, int Level) : AgentEvent(TimeMs)
{ public override string Describe() => Invariant($"{TimeMs:0.###} idle level {Level}"); }
public sealed record MoveStartedEvent(double TimeMs, long RequestId, AgentPoint From, AgentPoint To, double DurationMs) : AgentEvent(TimeMs)
{ public override string Describe() => Invariant($"{TimeMs:0.###} #{RequestId} move {From} → {To} in {DurationMs:0} ms"); }
public sealed record MoveEndedEvent(double TimeMs, long RequestId, AgentPoint Position, bool Completed) : AgentEvent(TimeMs)
{ public override string Describe() => Invariant($"{TimeMs:0.###} #{RequestId} move {(Completed ? "ended" : "stopped")} at {Position}"); }
public sealed record PositionChangedEvent(double TimeMs, AgentPoint Position) : AgentEvent(TimeMs)
{ public override string Describe() => Invariant($"{TimeMs:0.###} position {Position}"); }
public sealed record ScaleChangedEvent(double TimeMs, double Scale) : AgentEvent(TimeMs)
{ public override string Describe() => Invariant($"{TimeMs:0.###} scale {Scale:0.###}"); }
public sealed record SpeechStartedEvent(double TimeMs, long RequestId, string Text, string? Voice, LipSyncSource LipSync, double DurationMs, string Note) : AgentEvent(TimeMs)
{ public override string Describe() => Invariant($"{TimeMs:0.###} #{RequestId} speech {DurationMs:0} ms, voice {Voice ?? "none"}, lip-sync {LipSync}{(Note.Length > 0 ? " · " + Note : "")}"); }
public sealed record SpeechWordEvent(double TimeMs, long RequestId, int WordIndex, int TextStart, int TextLength) : AgentEvent(TimeMs)
{ public override string Describe() => Invariant($"{TimeMs:0.###} #{RequestId} word {WordIndex + 1}"); }
public sealed record SpeechEndedEvent(double TimeMs, long RequestId, bool Completed) : AgentEvent(TimeMs)
{ public override string Describe() => Invariant($"{TimeMs:0.###} #{RequestId} speech {(Completed ? "ended" : "stopped")}"); }
/// <summary>The mouth shape the runtime overlays changed (null = no overlay, the frame's own mouth).</summary>
public sealed record MouthChangedEvent(double TimeMs, long RequestId, MouthShape? Shape) : AgentEvent(TimeMs)
{ public override string Describe() => Invariant($"{TimeMs:0.###} #{RequestId} mouth {(Shape?.ToString() ?? "none")}"); }
public sealed record BalloonChangedEvent(double TimeMs, BalloonState Balloon) : AgentEvent(TimeMs)
{ public override string Describe() => Invariant($"{TimeMs:0.###} balloon {(Balloon.Visible ? $"{Balloon.Kind} {Balloon.RevealedLength}/{Balloon.Text.Length}" : "hidden")}"); }
/// <summary>A runtime service reported a problem that did not fail a request (for example a speech provider failure with a fallback).</summary>
public sealed record RuntimeErrorEvent(double TimeMs, string Source, string Message) : AgentEvent(TimeMs)
{ public override string Describe() => Invariant($"{TimeMs:0.###} {Source}: {Message}"); }

/// <summary>The adapter from scheduler trace records to typed events.</summary>
public static class AgentEvents
{
    /// <summary>The typed events of one scheduler record (none for control frames and other trace-only records).</summary>
    public static IEnumerable<AgentEvent> FromTrace(AnimationEvent e, AnimationScheduler scheduler, Character character, int agentId)
    {
        var request = scheduler.Find(e.RequestId);
        RequestKind kind = request?.Kind ?? RequestKind.Play; string name = request?.Name ?? "";
        string Animation(int index) => index >= 0 && index < character.Animations.Length ? character.Animations[index].Name : "";
        AgentEvent? typed = e.Kind switch
        {
            "queued" => new RequestQueuedEvent(e.TimeMs, e.RequestId, kind, name),
            "started" => new RequestStartedEvent(e.TimeMs, e.RequestId, kind, name, e.AnimationIndex),
            "completed" => new RequestCompletedEvent(e.TimeMs, e.RequestId, kind, name),
            "cancelled" => new RequestCancelledEvent(e.TimeMs, e.RequestId, kind, name, request?.Reason ?? RequestEndReason.CancelledByCaller),
            "failed" => new RequestFailedEvent(e.TimeMs, e.RequestId, kind, name, e.Detail) { Code = request?.FailureCode ?? "" },
            "transition" => new AnimationStartedEvent(e.TimeMs, e.RequestId, e.AnimationIndex, Animation(e.AnimationIndex), e.FrameIndex, e.Detail),
            "frame" => new FrameChangedEvent(e.TimeMs, e.RequestId, e.AnimationIndex, e.FrameIndex, e.Detail == "return"),
            // A zero-duration frame with images that ends the path becomes the resting image (no sound cue, no duration).
            "rest" => new FrameChangedEvent(e.TimeMs, e.RequestId, e.AnimationIndex, e.FrameIndex, false) { IsResting = true },
            "exit-cycle" or "return-skipped" => new RuntimeErrorEvent(e.TimeMs, e.Kind, e.Detail),
            "state" => new StateRequestedEvent(e.TimeMs, e.RequestId, e.Detail),
            "paused" => new PlaybackPausedEvent(e.TimeMs),
            "resumed" => new PlaybackResumedEvent(e.TimeMs),
            _ => null,
        };
        if (typed != null) yield return typed with { AgentId = agentId, Trace = e };
        if (e.Kind == "frame" && (uint)e.AnimationIndex < (uint)character.Animations.Length
            && (uint)e.FrameIndex < (uint)character.Animations[e.AnimationIndex].Frames.Length
            && character.Animations[e.AnimationIndex].Frames[e.FrameIndex].Sound is >= 0 and var sound)
            yield return new SoundCueEvent(e.TimeMs, e.RequestId, e.AnimationIndex, e.FrameIndex, sound) { AgentId = agentId, Trace = e };
    }
}
