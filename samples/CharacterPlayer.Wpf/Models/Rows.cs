using System.Globalization;
using CharacterPlayer.Wpf.ViewModels;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterPlayer.Wpf.Models;

/// <summary>Event-log categories. Frames, sounds and speech details are frequent and hidden by default.</summary>
public enum EventCategory { Player, Request, Animation, Frame, Sound, Visibility, Idle, Movement, Speech, SpeechDetail, Balloon, Error }

/// <summary>One line of the event log: a typed runtime event (<see cref="Event"/>) or a player message.</summary>
public sealed record EventRow(double TimeMs, string Character, EventCategory Category, string Text, AgentEvent? Event, int AgentId)
{
    public string Time => TimeMs.ToString("0", CultureInfo.InvariantCulture);
    public override string ToString() => $"{TimeMs,9:0} ms  {Character,-12} {Category,-12} {Text}";

    public static EventRow From(AgentEvent e, string character) => new(e.TimeMs, character, CategoryOf(e), WithoutTime(e), e, e.AgentId);
    public static EventCategory CategoryOf(AgentEvent e) => e switch
    {
        RequestQueuedEvent or RequestStartedEvent or RequestCompletedEvent or RequestCancelledEvent or RequestFailedEvent => EventCategory.Request,
        AnimationStartedEvent or StateRequestedEvent or PlaybackPausedEvent or PlaybackResumedEvent => EventCategory.Animation,
        FrameChangedEvent => EventCategory.Frame,
        SoundCueEvent => EventCategory.Sound,
        VisibilityChangedEvent => EventCategory.Visibility,
        IdleLevelChangedEvent => EventCategory.Idle,
        MoveStartedEvent or MoveEndedEvent or PositionChangedEvent or ScaleChangedEvent => EventCategory.Movement,
        SpeechStartedEvent or SpeechEndedEvent => EventCategory.Speech,
        SpeechWordEvent or MouthChangedEvent => EventCategory.SpeechDetail,
        BalloonChangedEvent => EventCategory.Balloon,
        RuntimeErrorEvent => EventCategory.Error,
        _ => EventCategory.Animation,
    };
    /// <summary><see cref="AgentEvent.Describe"/> without its leading time (the log has its own time column).</summary>
    static string WithoutTime(AgentEvent e)
    {
        string text = e.Describe(); int space = text.IndexOf(' ');
        return space > 0 && double.TryParse(text.AsSpan(0, space), NumberStyles.Float, CultureInfo.CurrentCulture, out _) ? text[(space + 1)..] : text;
    }
}

/// <summary>One request in the request list: created when the player submits it (with its handle) or when an event names a request the
/// runtime submitted itself (idle); updated from the handle (authoritative) and from request events.</summary>
public sealed class RequestRow(CharacterAgent agent, string character, long id, RequestKind kind, string name, AgentRequest? handle) : ObservableObject
{
    RequestStatus status = RequestStatus.Queued;
    string reason = "", detail = "";
    double? queuedAt, startedAt, endedAt;

    public CharacterAgent Agent { get; } = agent;
    public string Character { get; } = character;
    public long Id { get; } = id;
    public RequestKind Kind { get; } = kind;
    public string Name { get; } = name;
    /// <summary>The handle (null only when the request ended before the player saw it).</summary>
    public AgentRequest? Handle { get; private set; } = handle;
    public RequestStatus Status { get => status; private set { if (Set(ref status, value)) Raise(nameof(IsTerminal)); } }
    /// <summary>The terminal result (<see cref="RequestEndReason"/>), empty while not terminal.</summary>
    public string Reason { get => reason; private set => Set(ref reason, value); }
    public string Detail { get => detail; private set => Set(ref detail, value); }
    public double? QueuedAtMs { get => queuedAt; private set => Set(ref queuedAt, value); }
    public double? StartedAtMs { get => startedAt; private set => Set(ref startedAt, value); }
    public double? EndedAtMs { get => endedAt; private set => Set(ref endedAt, value); }
    public bool IsTerminal => Status is RequestStatus.Completed or RequestStatus.Cancelled or RequestStatus.Failed;

    public void Attach(AgentRequest handle) => Handle ??= handle;
    public void Refresh()
    {
        if (Handle == null) return;
        Status = Handle.Status; StartedAtMs = Handle.StartedAtMs; EndedAtMs = Handle.EndedAtMs;
        // Speak/Think: the speech progress (synthesizing, ready, speaking with or without audio) unless the request has its own detail.
        Detail = Handle.Detail.Length == 0 && Handle.SpeechProgress != SpeechProgress.None ? CharacterViewModel.SpeechText(Handle) : Handle.Detail;
        Reason = Handle.Reason == RequestEndReason.None ? "" : Handle.Reason.ToString();
    }
    public void Apply(AgentEvent e)
    {
        switch (e)
        {
            case RequestQueuedEvent q: QueuedAtMs ??= q.TimeMs; break;
            case RequestStartedEvent s: StartedAtMs ??= s.TimeMs; if (Handle == null) Status = RequestStatus.Running; break;
            case RequestCompletedEvent c: EndedAtMs ??= c.TimeMs; if (Handle == null) { Status = RequestStatus.Completed; Reason = nameof(RequestEndReason.Completed); } break;
            case RequestCancelledEvent x: EndedAtMs ??= x.TimeMs; if (Handle == null) { Status = RequestStatus.Cancelled; Reason = x.Reason.ToString(); } break;
            case RequestFailedEvent f: EndedAtMs ??= f.TimeMs; if (Handle == null) { Status = RequestStatus.Failed; Reason = nameof(RequestEndReason.Failed); Detail = f.Reason; } break;
        }
        Refresh();
    }
    public void MarkQueued(double time) => QueuedAtMs ??= time;
}

/// <summary>An animation of a loaded character.</summary>
public sealed record AnimationItem(string Name, int Frames, double DurationMs, string Return, string? Problem)
{
    public bool Available => Problem == null;
    public string Summary => $"{Frames} frames, {DurationMs / 1000:0.##} s{(Return.Length > 0 ? ", " + Return : "")}{(Problem != null ? " — unavailable: " + Problem : "")}";

    public static AnimationItem From(Animation a, IReadOnlyDictionary<string, string> unavailable)
    {
        string ret = a.ReturnType switch { 0 => $"returns via {a.ReturnName}", 1 => "exit branches", _ => "" };
        return new(a.Name, a.Frames.Length, a.Frames.Sum(f => f.DurationTicks * 10.0), ret,
            unavailable.FirstOrDefault(u => u.Key.Equals(a.Name, StringComparison.OrdinalIgnoreCase)).Value);
    }
}

/// <summary>A state of a loaded character and its animations (as stored; names that are not playable are counted).</summary>
public sealed record StateItem(string Name, IReadOnlyList<string> Animations, int Usable)
{
    public string Summary => string.Join(", ", Animations) + (Usable < Animations.Count ? $" ({Animations.Count - Usable} not playable)" : "");
}

/// <summary>A voice choice: automatic (null id) or one installed voice.</summary>
public sealed record VoiceItem(string? Id, string Label, string Language, string Gender)
{
    public override string ToString() => Label;
}
