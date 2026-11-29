namespace CharacterRuntime.Core;

/// <summary>The terminal outcome of a request. <see cref="Status"/> is Completed, Cancelled or Failed; <see cref="Reason"/> says why.</summary>
public sealed record RequestResult(long RequestId, RequestKind Kind, string Name, RequestStatus Status, RequestEndReason Reason, string Detail,
    double? StartedAtMs, double EndedAtMs)
{
    /// <summary>For a failed request: the portable failure code (<see cref="RequestFailureCodes"/>); otherwise empty.</summary>
    public string FailureCode { get; init; } = "";
    public bool IsCompleted => Status == RequestStatus.Completed;
    /// <summary>Throws <see cref="AgentRequestException"/> unless the request completed.</summary>
    public RequestResult EnsureCompleted() => IsCompleted ? this : throw new AgentRequestException(this);
}

/// <summary>Thrown only by <see cref="RequestResult.EnsureCompleted"/> (requests never throw by themselves).</summary>
public sealed class AgentRequestException(RequestResult result)
    : Exception($"Request #{result.RequestId} ({result.Kind} {result.Name}) {result.Status.ToString().ToLowerInvariant()} ({result.Reason}){(result.Detail.Length > 0 ? ": " + result.Detail : "")}")
{
    public RequestResult Result { get; } = result;
}

/// <summary>Progress of the speech of a Speak or Think request.</summary>
public enum SpeechProgress
{
    /// <summary>Not a speech request.</summary>
    None,
    /// <summary>The speech provider is synthesizing the text (starts at submission, overlapping the wait in the queue).</summary>
    Synthesizing,
    /// <summary>Audio (or silent pacing) is ready; the request waits for its turn in the queue.</summary>
    Ready,
    /// <summary>The speech is being presented (audio sent to the speech output when <see cref="AgentRequest.SpeechHasAudio"/>).</summary>
    Speaking,
    /// <summary>The speech is over (completed or stopped).</summary>
    Ended,
}

/// <summary>
/// The handle of one submitted request. Thread-safe. <see cref="Started"/> and <see cref="Completion"/> never fault or cancel: they
/// complete with data (conformance/specifications/Runtime.md §4). Continuations run asynchronously, never inside <see cref="CharacterAgent.Advance()"/>.
/// </summary>
public sealed class AgentRequest
{
    readonly TaskCompletionSource<bool> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly TaskCompletionSource<RequestResult> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly object gate = new();
    RequestStatus status = RequestStatus.Queued;
    RequestEndReason reason;
    string detail = "", failureCode = "";
    double? startedAt, endedAt;
    SpeechProgress speech;
    bool speechAudio;
    double? speechMs;
    string speechNote = "";

    internal AgentRequest(CharacterAgent agent, RequestKind kind, string name, AgentRequest? waitTarget = null)
    { Agent = agent; Kind = kind; Name = name; WaitTarget = waitTarget; }

    /// <summary>Stable id within its agent (the scheduler request id; 0 until submitted).</summary>
    public long Id { get; internal set; }
    public CharacterAgent Agent { get; }
    public RequestKind Kind { get; }
    public string Name { get; }
    /// <summary>For a Wait request: the request it waits for.</summary>
    public AgentRequest? WaitTarget { get; }
    public RequestStatus Status { get { lock (gate) return status; } }
    public RequestEndReason Reason { get { lock (gate) return reason; } }
    public string Detail { get { lock (gate) return detail; } }
    /// <summary>For a failed request: the portable failure code (<see cref="RequestFailureCodes"/>); otherwise empty.</summary>
    public string FailureCode { get { lock (gate) return failureCode; } }
    public double? StartedAtMs { get { lock (gate) return startedAt; } }
    /// <summary>Logical time of the terminal state (null while queued or running).</summary>
    public double? EndedAtMs { get { lock (gate) return endedAt; } }
    public bool IsTerminal { get { lock (gate) return endedAt != null; } }
    /// <summary>True when the request started; false when it reached a terminal state without starting (cancelled while queued, or
    /// failed at submission).</summary>
    public Task<bool> Started => started.Task;
    /// <summary>The outcome, once terminal. Never faults.</summary>
    public Task<RequestResult> Completion => completion.Task;
    /// <summary>Speak/Think only: where the speech is (synthesizing, ready, speaking, ended).</summary>
    public SpeechProgress SpeechProgress { get { lock (gate) return speech; } }
    /// <summary>Speak/Think only: the speech has audio (synthesized or recorded). False when it is presented without sound.</summary>
    public bool SpeechHasAudio { get { lock (gate) return speechAudio; } }
    /// <summary>Speak/Think only: the speech duration once known (audio length, or the reading-time pacing without audio).</summary>
    public double? SpeechDurationMs { get { lock (gate) return speechMs; } }
    /// <summary>Speak/Think only: how the speech is produced and why it has no audio, when it has none.</summary>
    public string SpeechNote { get { lock (gate) return speechNote; } }
    internal void SetSpeech(SpeechProgress progress, bool? audio = null, double? durationMs = null, string? note = null)
    { lock (gate) { speech = progress; if (audio is bool a) speechAudio = a; if (durationMs != null) speechMs = durationMs; if (note != null) speechNote = note; } }
    /// <summary>Cancels this request (queued: removed; running: stops gracefully). False when it is already terminal.</summary>
    public bool Cancel() => Agent.Cancel(this);

    internal void Update(AnimationRequest record)
    {
        RequestResult? result = null; bool? start = null;
        lock (gate)
        {
            if (endedAt != null) return;
            Id = record.Id; status = record.Status; reason = record.Reason; detail = record.Detail; failureCode = record.FailureCode; startedAt = record.StartedAtMs;
            if (record.Status == RequestStatus.Running) start = true;
            if (record.IsTerminal)
            {
                endedAt = record.EndedAtMs ?? record.QueuedAtMs;
                start ??= startedAt != null;
                result = new(Id, Kind, Name, status, reason, detail, startedAt, endedAt.Value) { FailureCode = failureCode };
            }
        }
        if (start is bool s) started.TrySetResult(s);
        if (result != null) completion.TrySetResult(result);
    }

    public override string ToString() => $"#{Id} {Kind} {Name} {Status}";
}
