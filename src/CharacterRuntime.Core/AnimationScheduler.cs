using CharacterRuntime.Acs;
namespace CharacterRuntime.Core;

public sealed record PlaybackAnimation(string Name, byte ReturnType, string ReturnName, IReadOnlyList<BranchFrame> Frames);
public enum RequestStatus { Queued, Running, Completed, Cancelled, Failed }
/// <summary>Why a request reached its terminal state (CharacterRuntime behavior; see conformance/specifications/Runtime.md §4).</summary>
public enum RequestEndReason
{
    /// <summary>Not terminal yet.</summary>
    None,
    Completed,
    /// <summary>Cancelled by its handle (<see cref="AnimationScheduler.Cancel"/>) or by an immediate cancel-all (<see cref="AnimationScheduler.CancelAll(double)"/>).</summary>
    CancelledByCaller,
    /// <summary>Cancelled by an interrupting request, or superseded while interruptible (states, idle).</summary>
    Interrupted,
    /// <summary>Cancelled by <see cref="AnimationScheduler.StopAll"/>.</summary>
    Stopped,
    /// <summary>Cancelled because its agent was disposed or reset.</summary>
    Disposed,
    Failed,
}
/// <summary>The kinds of runtime requests (flags, for <see cref="AnimationScheduler.StopAll"/> masks).</summary>
[Flags]
public enum RequestKind
{
    None = 0, Play = 1, State = 2, Show = 4, Hide = 8, Move = 16, Gesture = 32, Speak = 64, Think = 128, Wait = 256, Idle = 512,
    All = Play | State | Show | Hide | Move | Gesture | Speak | Think | Wait | Idle,
    /// <summary>What <c>StopAll()</c> stops by default: everything except visibility transitions (a Show or Hide always finishes).</summary>
    StopAllDefault = All & ~(Show | Hide),
}
public sealed record AnimationRequest(long Id, string Name, RequestStatus Status, string Detail, string? StateName = null)
{
    public RequestKind Kind { get; init; } = RequestKind.Play;
    public RequestEndReason Reason { get; init; }
    public double QueuedAtMs { get; init; }
    public double? StartedAtMs { get; init; }
    public double? EndedAtMs { get; init; }
    /// <summary>For a failed request: the portable failure code (<see cref="RequestFailureCodes"/>); otherwise empty. The wording of
    /// <see cref="Detail"/> is not normative, the code is (conformance/specifications/Runtime.md §4.2).</summary>
    public string FailureCode { get; init; } = "";
    public bool IsTerminal => Status is RequestStatus.Completed or RequestStatus.Cancelled or RequestStatus.Failed;
}
/// <summary>The portable codes of failed requests (normative; the reason text is not). A request fails only for these causes.</summary>
public static class RequestFailureCodes
{
    /// <summary>The character has no animation of that name.</summary>
    public const string UnknownAnimation = "unknown-animation";
    /// <summary>The character names the animation but cannot provide it (a damaged ACS 1.5 stream).</summary>
    public const string UnavailableAnimation = "unavailable-animation";
    /// <summary>The animation's records cannot be played: a return type above 2, more than three branch records on a frame, or a
    /// negative branch percentage.</summary>
    public const string InvalidAnimation = "invalid-animation";
    /// <summary>PlayState named a state the character does not define.</summary>
    public const string UnknownState = "unknown-state";
    /// <summary>PlayState named a state without a usable animation.</summary>
    public const string StateUnusable = "state-unusable";
    /// <summary>The animation's images or sounds exceed a resource policy or cannot be prepared.</summary>
    public const string Resource = "resource";
    /// <summary>The queue already holds its limit of requests (32).</summary>
    public const string QueueLimit = "queue-limit";
    /// <summary>One update needed more than 2,048 scheduler steps.</summary>
    public const string UpdateLimit = "update-limit";
    /// <summary>One request needed more than 100,000 frame transitions.</summary>
    public const string TransitionLimit = "transition-limit";
    /// <summary>A sound effect reported an invalid duration.</summary>
    public const string EffectDuration = "effect-duration";
    /// <summary>The random source returned a sample outside [0, 100).</summary>
    public const string RandomSample = "random-sample";
    /// <summary>A host-defined refusal without a code of its own (<see cref="RequestPlan.Refusal"/>).</summary>
    public const string Refused = "refused";
}
/// <summary>A scheduler trace record. The string kinds and details are the diagnostic format pinned by the regression baselines; typed
/// events for applications are <see cref="AgentEvent"/> (an adapter over these records, conformance/specifications/Runtime.md §18).</summary>
public sealed record AnimationEvent(double TimeMs, long RequestId, string Kind, int AnimationIndex = -1, int FrameIndex = -1, string Detail = "");

/// <summary>What the scheduler knows when a request starts (for animation choices made at start time).</summary>
public readonly record struct RequestStartContext(double TimeMs, int ShownAnimation, int ShownFrame);

/// <summary>
/// Non-animation work of a request (movement, speech, balloon pacing, visibility, waiting for another request), driven by the scheduler at
/// logical times. <see cref="Begin"/> is called when the request's own part begins (after any return of the previous animation),
/// <see cref="Poll"/> on every scheduler step until it reports a completion time, <see cref="End"/> exactly once when the request is
/// terminal (also for a request that never began).
/// </summary>
public interface IRequestActivity
{
    void Begin(double time);
    /// <summary>The logical time at which the activity finished (≤ <paramref name="now"/>), or null while it is still running.
    /// <paramref name="floor"/> is the latest time the scheduler had already processed before this update: an activity that only now
    /// learns that it finished (for example asynchronous synthesis) reports no earlier time than that.</summary>
    double? Poll(double now, double floor);
    void End(double time, RequestStatus status, RequestEndReason reason);
    /// <summary>Moves the activity's times by <paramref name="delta"/> (resume after a pause).</summary>
    void Shift(double delta) { }
    /// <summary>A note for the completed request's detail (for example why a Show had no Showing animation); null = none.</summary>
    string? Note => null;
    /// <summary>The logical time of the activity's next scheduled work once it began (an event it emits, or the time it finishes), or
    /// null when that time is not known yet (it waits for something outside this agent: another agent's request, a speech provider).
    /// A time not later than the time already processed means the work became due asynchronously and is processed by the next update.
    /// Read-only: it changes nothing (<see cref="CharacterAgent.NextDueTime"/>, Runtime.md §4.7).</summary>
    double? NextDue() => null;
}

/// <summary>A request as submitted to <see cref="AnimationScheduler.Submit"/>.</summary>
public sealed class RequestPlan
{
    public RequestKind Kind { get; init; } = RequestKind.Play;
    /// <summary>Display name (the animation name for Play).</summary>
    public required string Name { get; init; }
    /// <summary>A fixed animation, validated at submission.</summary>
    public string? Animation { get; init; }
    /// <summary>An animation chosen when the request starts (state choice, direction); null result = no animation.</summary>
    public Func<RequestStartContext, string?>? ChooseAnimation { get; init; }
    public string? StateName { get; init; }
    public IRequestActivity? Activity { get; init; }
    /// <summary>The animation plays until the activity finishes and then leaves through the current frame's exit branch (looping
    /// Moving/Speaking animations). Otherwise the request completes when both the animation and the activity have finished.</summary>
    public bool HoldUntilActivityDone { get; init; }
    /// <summary>States and idle: a later request preempts this one (through the exit path), and it is skipped when it would start while
    /// later requests are already queued.</summary>
    public bool Interruptible { get; init; }
    /// <summary>When set, the request fails at submission with this reason (for example a resource check refusal).</summary>
    public string? Refusal { get; init; }
    /// <summary>The failure code of <see cref="Refusal"/> (<see cref="RequestFailureCodes"/>; default <see cref="RequestFailureCodes.Refused"/>).</summary>
    public string? RefusalCode { get; init; }
    /// <summary>Host data carried with the request (the SDK stores its <see cref="AgentRequest"/> handle here).</summary>
    public object? Tag { get; init; }
    internal bool Legacy { get; init; }
}

/// <summary>Supplies idle requests while the scheduler has nothing to do (see <see cref="AnimationScheduler.Idle"/>).</summary>
public interface IIdleSource
{
    /// <summary>The next idle request and its logical start time (≥ <paramref name="idleSince"/>, ≤ <paramref name="now"/>), or null.</summary>
    (double Due, RequestPlan Plan)? Next(double idleSince, double now);
    /// <summary>A request that is not idle was submitted at <paramref name="time"/> (user activity resets idle progression).</summary>
    void Activity(double time);
    /// <summary>The time at which <see cref="Next"/> would return an idle request (the same rule, without creating one), or null when
    /// idle is not eligible now. Read-only (<see cref="AnimationScheduler.NextDue"/>).</summary>
    double? Due(double idleSince) => null;
}

/// <summary>Streaming, bounded request policy informed by Double Agent ShowGesture.
/// Returns belong to the incoming request; interrupt uses the current timed source frame immediately.
/// This does not emulate legacy precomputed loop truncation or native audio completion.</summary>
/// <remarks>One queue serves every runtime request kind (<see cref="Submit"/>, <see cref="IRequestActivity"/>), with per-request
/// graceful cancellation (<see cref="Cancel"/>), masked <see cref="StopAll"/> and idle requests (<see cref="Idle"/>).
/// Rules: conformance/specifications/Runtime.md.</remarks>
public sealed class AnimationScheduler
{
    readonly PlaybackAnimation[] animations;
    readonly Dictionary<string, int> names = new(StringComparer.OrdinalIgnoreCase);
    readonly Queue<long> queue = new();
    readonly Dictionary<long, AnimationRequest> requests = new();
    readonly Dictionary<long, RequestPlan> plans = new();
    readonly IRandomSource random;
    readonly List<AnimationEvent> events = [];
    readonly int queueLimit, transitionLimit;
    long serial, active;
    int destination = -1, animation = -1, frame = -1, previousAnimation = -1, previousFrame = -1, lastTimed = -1, transitions;
    // Deadline = anchor + integer offset: frame durations are whole milliseconds, so the sum never accumulates rounding error.
    double anchor; long offset;
    double clock, pausedAt, idleSince, lastEmitted;
    double audioUntil;
    bool silentExit, pendingExit;
    (int Animation, int Frame, bool Exit) startedFrom = (-1, -1, false);
    bool presentedOwn; // the running request reached a frame (exit path, return or its own animation)
    // Exit-path bound (CharacterRuntime behavior; Microsoft Agent never ends an exit cycle): a frame revisited without a random
    // draw in between is a deterministic cycle; a random path is capped at ExitPathLimit transitions.
    int exitSteps; readonly HashSet<int> exitVisited = [];
    // Presentation state machine (Runtime.md §7): what the reached path presents; kept after completion.
    int presentedAnimation = -1, presentedFrame = -1, eventAnimation = -1, eventFrame = -1;
    RequestPlan? activePlan;
    bool activityBegun, activityDone, released, holding;
    public Func<int,int,double>? EffectDurationMs { private get; set; }
    /// <summary>Called for every status change of a request (queued, running, terminal), inside the operation that caused it.</summary>
    public Action<AnimationRequest>? RequestChanged { private get; set; }
    /// <summary>Checks an animation chosen at start time by a <see cref="RequestPlan"/> (resources, sounds); returns a refusal or null.
    /// Not used for requests submitted through <see cref="Request"/>.</summary>
    public Func<int, string?>? PrepareAnimation { private get; set; }
    /// <summary>Idle request source; null (default) = no idle requests.</summary>
    public IIdleSource? Idle { get; set; }
    bool returning, exitPath, entered, haveClock;
    double deadline { get => anchor + offset; set { anchor = value; offset = 0; } }
    public bool IsPaused { get; private set; }
    public bool IsRunning => active != 0;
    public long ActiveRequestId => active;
    public int AnimationIndex => animation;
    public int FrameIndex => lastTimed;
    /// <summary>The animation of the presented frame (-1 = no frame). The presentation follows the reached path: a timed frame presents
    /// itself, a zero-duration frame with images presents itself, a zero-duration frame without images changes nothing; it stays after the
    /// request ends (Runtime.md §7). A presented frame without image layers means "nothing visible": hosts check the
    /// frame's layers (<see cref="BranchFrame.HasImages"/>, <c>AgentFrame.Blank</c>), exactly as for a timed image-less frame.</summary>
    public int PresentedAnimationIndex => presentedAnimation;
    /// <summary>The presented frame of <see cref="PresentedAnimationIndex"/> (-1 = no frame; see there for image-less frames).</summary>
    public int PresentedFrameIndex => presentedFrame;
    /// <summary>Bound of one random exit path in transitions (deterministic exit cycles end at their first repeated frame).</summary>
    public const int ExitPathLimit = 256;
    public int QueueCount => queue.Count;
    /// <summary>The running request has no animation of its own (it holds the frame that was shown when it started).</summary>
    public bool IsHolding => active != 0 && holding;
    /// <summary>The source animation index of the running request's own animation (-1 when it has none).</summary>
    public int DestinationIndex => active != 0 ? destination : -1;
    public IReadOnlyCollection<AnimationRequest> Requests => requests.Values.ToArray();
    /// <summary>Queued request ids in start order.</summary>
    public IReadOnlyList<long> QueuedIds => queue.ToArray();
    /// <summary>The latest time the scheduler has processed.</summary>
    public double ClockMs => clock;
    public IReadOnlyList<PlaybackAnimation> Animations => animations;
    public IRandomSource Random => random;
    readonly IReadOnlyDictionary<string, string> unavailable;
    /// <param name="unavailable">Animations the character names but cannot provide (for example damaged ACS 1.5 streams), by name, with
    /// the reason: requests for them and named returns to them fail with that reason. Empty by default (no behavior change).</param>
    public AnimationScheduler(IEnumerable<PlaybackAnimation> source, IRandomSource? random = null, int maxQueue = 32, int maxTransitions = 100_000,
        IReadOnlyDictionary<string, string>? unavailable = null)
    {
        this.unavailable = unavailable ?? ICharacterSource.NoUnavailableAnimations;
        if (maxQueue < 1 || maxTransitions < 1) throw new ArgumentOutOfRangeException(nameof(maxQueue));
        animations = source.Select(a => a with { Frames = Array.AsReadOnly(a.Frames.Select(f => f with { Branches = Array.AsReadOnly(f.Branches.ToArray()) }).ToArray()) }).ToArray();
        for (int i = 0; i < animations.Length; i++)
            if (!names.TryAdd(animations[i].Name, i)) throw new ArgumentException("Ambiguous animation name: " + animations[i].Name);
        this.random = random ?? new AgentRandom(0); queueLimit = maxQueue; transitionLimit = maxTransitions;
    }
    /// <summary>The animation's index, or -1.</summary>
    public int IndexOf(string name) => names.TryGetValue(name, out int i) ? i : -1;
    /// <summary>The request record, or null when it is unknown (never submitted, or terminal and evicted from the bounded history).</summary>
    public AnimationRequest? Find(long id) => requests.GetValueOrDefault(id);
    /// <summary>The plan of a queued or running request (null once terminal).</summary>
    public RequestPlan? PlanOf(long id) => plans.GetValueOrDefault(id);
    void Observe(double now)
    {
        if (!double.IsFinite(now) || now < 0 || (haveClock && now < clock)) throw new ArgumentOutOfRangeException(nameof(now), "Supply a finite monotonic timestamp.");
        clock = now; haveClock = true;
    }
    void Emit(double time, string kind, string detail = "", int a = -1, int f = -1, long? id = null)
    {
        if (events.Count >= 8192) throw new InvalidOperationException("Event buffer full: drain events between operations.");
        events.Add(new(time, id ?? active, kind, a, f, detail)); lastEmitted = Math.Max(lastEmitted, time);
    }
    void Set(long id, AnimationRequest value) { requests[id] = value; RequestChanged?.Invoke(value); }
    /// <summary>Marks a request terminal and ends its activity (once).</summary>
    void End(long id, RequestStatus status, RequestEndReason reason, double time, string detail)
    {
        Set(id, requests[id] with { Status = status, Detail = detail, Reason = reason, EndedAtMs = time });
        if (plans.Remove(id, out var plan) && plan.Activity != null)
            plan.Activity.End(time, status, reason);
    }
    public long Request(string name, double now, bool interrupt = false, string? stateName = null)
        => Submit(new RequestPlan { Kind = stateName == null ? RequestKind.Play : RequestKind.State, Name = name, Animation = name,
            StateName = stateName, Interruptible = stateName != null, Legacy = true }, now, interrupt);
    /// <summary>Submits a request of any kind. Returns its id; problems never throw, they fail the request (event <c>failed</c>).</summary>
    public long Submit(RequestPlan plan, double now, bool interrupt = false)
    {
        ArgumentNullException.ThrowIfNull(plan);
        Update(now);
        // Any request preempts a running interruptible request (states and idle). No automatic state retries.
        if (!(plan.Legacy && plan.StateName != null) && active != 0 && activePlan is { Interruptible: true }) interrupt = true;
        long id = ++serial;
        Prune();
        requests[id] = new(id, plan.Name, RequestStatus.Queued, "", plan.StateName) { Kind = plan.Kind, QueuedAtMs = now };
        plans[id] = plan;
        RequestChanged?.Invoke(requests[id]);
        if (plan.Kind != RequestKind.Idle) Idle?.Activity(now);
        if (plan.Refusal != null) { Fail(id, now, plan.Refusal, plan.RefusalCode ?? RequestFailureCodes.Refused); return id; }
        if (plan.Animation != null)
        {
            if (!names.TryGetValue(plan.Animation, out int target))
            {
                if (unavailable.TryGetValue(plan.Animation, out var why)) Fail(id, now, why, RequestFailureCodes.UnavailableAnimation);
                else Fail(id, now, "Unknown animation: " + plan.Animation, RequestFailureCodes.UnknownAnimation);
                return id;
            }
            try { Validate(target); }
            catch (ArgumentException ex) { Fail(id, now, ex.Message, RequestFailureCodes.InvalidAnimation); return id; }
        }
        if (!interrupt && queue.Count >= queueLimit) { Fail(id, now, "Queue limit reached.", RequestFailureCodes.QueueLimit); return id; }
        int fromAnimation = previousAnimation, fromFrame = previousFrame; bool wasActive = IsRunning, fromExit = pendingExit;
        if (interrupt)
        {
            if (wasActive && !holding) { EmitRest(now); (fromAnimation, fromFrame, fromExit) = StopCursor(); }
            else if (!wasActive) fromExit = pendingExit;
            CancelRequests(now, RequestEndReason.Interrupted); IsPaused = false;
        }
        Emit(now, "queued", id: id);
        if (plan.StateName != null) Emit(now, "state", plan.StateName, id: id);
        queue.Enqueue(id);
        if (!IsRunning && !IsPaused) StartNext(now, fromAnimation, fromFrame, interrupt ? fromExit : pendingExit);
        return id;
    }
    /// <summary>Keep bounded terminal history; active/pending requests are never evicted.</summary>
    void Prune()
    {
        foreach (long old in requests.Values.Where(r => r.Status is not (RequestStatus.Queued or RequestStatus.Running)).OrderBy(r => r.Id).Take(Math.Max(0, requests.Count - 127)).Select(r => r.Id).ToArray()) requests.Remove(old);
    }
    void Validate(int index)
    {
        var a = animations[index];
        if (a.ReturnType > 2) throw new ArgumentException("Unsupported return type in " + a.Name);
        _ = new BranchTimeline(a.Frames); // shared duration/weight validation
        // Exit values below -2 and out-of-range targets are accepted (they end paths); more than three branch records per frame
        // were not verified natively and stay refused. A missing, unavailable or self-referential named return is not an error: it is
        // skipped (missing/unavailable) or played once (self) when the next animation request starts.
        if (a.Frames.Any(f => f.Branches.Count > 3)) throw new ArgumentException("Unsupported branch count in " + a.Name);
    }
    /// <summary>The first frame of the exit path that leaves <paramref name="frame"/> of <paramref name="a"/>, or -1 when there is none:
    /// an in-range exit target jumps there; -2 continues with the frame's branches (one draw when it has records) or sequentially; -1,
    /// values below -2 and out-of-range targets end at once.</summary>
    int ExitStart(PlaybackAnimation a, int frame)
    {
        var f = a.Frames[frame];
        if (f.ExitFrame >= 0) return f.ExitFrame < a.Frames.Count ? f.ExitFrame : -1;
        if (f.ExitFrame != ExitFrameValues.Continue) return -1;
        int next = frame + 1;
        if (BranchSelection.Samples(f.Branches)) { int sample = random.NextPercent(); if (sample is >= 0 and < 100) next = BranchSelection.Next(f.Branches, sample, frame, a.Frames.Count); }
        return next < a.Frames.Count ? next : -1;
    }
    void Fail(long id, double now, string reason, string code)
    {
        requests[id] = requests[id] with { FailureCode = code };
        End(id, RequestStatus.Failed, RequestEndReason.Failed, now, reason); Emit(now, "failed", reason, id: id);
    }
    void CancelRequests(double now, RequestEndReason reason)
    {
        foreach (long id in queue.Prepend(active).Where(id => id != 0).ToArray())
        { End(id, RequestStatus.Cancelled, reason, now, "Cancelled by caller."); Emit(now, "cancelled", id: id); }
        queue.Clear(); if (active != 0) idleSince = now; active = 0; entered = false; activePlan = null; holding = false;
    }
    /// <summary>Cancels every request immediately: no exit path, no return; the pending return is forgotten.</summary>
    public void CancelAll(double now) => CancelAll(now, RequestEndReason.CancelledByCaller);
    /// <inheritdoc cref="CancelAll(double)"/>
    public void CancelAll(double now, RequestEndReason reason)
    {
        Update(now); CancelRequests(now, reason); previousAnimation = previousFrame = animation = frame = lastTimed = -1; IsPaused = false; pendingExit = false; idleSince = now;
        presentedAnimation = presentedFrame = eventAnimation = eventFrame = -1;
    }
    /// <summary>Cancels one request. A queued request is removed; the running request stops gracefully: it is cancelled now, the frame it
    /// shows stays, and its exit branch plays (silently) before the next animation, exactly as for an interrupt. False when the request is
    /// unknown or already terminal (repeated cancellation is a no-op).</summary>
    public bool Cancel(long id, double now, RequestEndReason reason = RequestEndReason.CancelledByCaller)
    {
        Update(now);
        if (!requests.TryGetValue(id, out var request) || request.IsTerminal) return false;
        if (request.Status == RequestStatus.Queued)
        {
            var keep = queue.Where(q => q != id).ToArray(); queue.Clear(); foreach (long q in keep) queue.Enqueue(q);
            End(id, RequestStatus.Cancelled, reason, now, "Cancelled by caller."); Emit(now, "cancelled", id: id);
            return true;
        }
        StopActive(now, reason);
        if (!IsPaused && queue.Count > 0) StartNext(now, previousAnimation, previousFrame, pendingExit);
        return true;
    }
    /// <summary>Gracefully cancels every queued and running request whose kind is in <paramref name="kinds"/> (default: all but
    /// Show/Hide). Returns the number of requests cancelled.</summary>
    public int StopAll(double now, RequestKind kinds = RequestKind.StopAllDefault)
    {
        Update(now);
        int count = 0;
        var keep = new List<long>();
        foreach (long id in queue)
        {
            if ((requests[id].Kind & kinds) != 0) { End(id, RequestStatus.Cancelled, RequestEndReason.Stopped, now, "Cancelled by caller."); Emit(now, "cancelled", id: id); count++; }
            else keep.Add(id);
        }
        queue.Clear(); foreach (long id in keep) queue.Enqueue(id);
        if (active != 0 && (requests[active].Kind & kinds) != 0) { StopActive(now, RequestEndReason.Stopped); count++; }
        if (!IsRunning && !IsPaused && queue.Count > 0) StartNext(now, previousAnimation, previousFrame, pendingExit);
        return count;
    }
    void StopActive(double now, RequestEndReason reason)
    {
        bool hold = holding; long id = active;
        EmitRest(now);
        var cursor = hold ? default : StopCursor();
        End(id, RequestStatus.Cancelled, reason, now, "Cancelled by caller."); Emit(now, "cancelled", id: id);
        active = 0; entered = false; activePlan = null; holding = false; idleSince = now;
        // A request without an animation of its own leaves the pending exit cursor / return untouched.
        if (!hold) (previousAnimation, previousFrame, pendingExit) = cursor;
    }
    /// <summary>What a stop or interrupt of the running animation request leaves pending: the presented timed frame leaves
    /// through its exit path inside the next request that plays an animation, and a pending named return is dropped. A request that has
    /// not reached a frame of its own keeps the exit cursor it inherited; a request whose animation already ended (waiting for its sound or
    /// activity) is treated like a natural completion (its named return stays, no exit path).</summary>
    (int Animation, int Frame, bool Exit) StopCursor()
    {
        if (!presentedOwn) return startedFrom.Exit ? startedFrom : (-1, -1, false);
        if (!returning && animation >= 0 && frame >= animations[animation].Frames.Count) return (animation, lastTimed, false);
        if (lastTimed >= 0) return (animation, lastTimed, true);
        return eventFrame >= 0 ? (eventAnimation, eventFrame, true) : (-1, -1, false);
    }
    /// <summary>A zero-duration frame with images that ends the reached path is the resting image: hosts that present from the trace get a
    /// <c>rest</c> record for it (not a timed frame: no sound cue, no duration).</summary>
    void EmitRest(double time)
    {
        if (presentedFrame >= 0 && (presentedAnimation, presentedFrame) != (eventAnimation, eventFrame))
        { Emit(time, "rest", "", presentedAnimation, presentedFrame); eventAnimation = presentedAnimation; eventFrame = presentedFrame; }
    }
    /// <summary>Show without a usable Showing animation: nothing is presented until an animation draws. Hosts that present
    /// from the trace get a <c>clear</c> record.</summary>
    internal void ClearPresentation(double time)
    {
        bool had = presentedFrame >= 0 || eventFrame >= 0;
        presentedAnimation = presentedFrame = eventAnimation = eventFrame = -1;
        if (had) Emit(time, "clear");
    }
    /// <summary>Fast Show: presents the resting presentation of <paramref name="index"/> without playing it (no timed frame events, no
    /// random draw): the presentation rule applied to its frames in physical order. Trace hosts get a <c>rest</c> record.</summary>
    internal void PresentResting(int index, double time)
    {
        presentedAnimation = presentedFrame = -1;
        if ((uint)index < (uint)animations.Length)
        {
            var frames = animations[index].Frames;
            for (int i = 0; i < frames.Count; i++)
                if (frames[i].DurationMs > 0 || frames[i].HasImages) { presentedAnimation = index; presentedFrame = i; }
        }
        if (presentedFrame >= 0) EmitRest(time); else ClearPresentation(time);
    }
    /// <summary>Sets the idle reference of a scheduler that has processed nothing yet: its owner's creation time, from which the first idle
    /// delay of an agent that never had a request counts (Runtime.md §12, §4.7: before the first advance the processed time is the clock's
    /// time at creation).</summary>
    internal void StartIdleReference(double time) { if (!haveClock) idleSince = time; }
    public void Pause(double now) { Update(now); if (!IsPaused) { IsPaused = true; pausedAt = now; Emit(now, "paused"); } }
    public void Resume(double now)
    {
        Observe(now);
        if (IsPaused)
        {
            double delta = now - pausedAt;
            if (IsRunning) { anchor += delta; audioUntil += delta; activePlan?.Activity?.Shift(delta); }
            idleSince += delta;
            IsPaused = false; Emit(now, "resumed");
        }
        if (!IsRunning && queue.Count > 0) StartNext(now, previousAnimation, previousFrame, pendingExit);
    }
    void StartNext(double now, int fromAnimation, int fromFrame, bool interrupted)
    {
        if (queue.Count == 0) return;
        active = queue.Dequeue(); var plan = plans[active];
        if (!plan.Legacy && plan.Interruptible && queue.Count > 0)
        {
            // Skipped: an interruptible request never delays requests submitted after it.
            long skipped = active; active = 0;
            End(skipped, RequestStatus.Cancelled, RequestEndReason.Interrupted, now, "Superseded by a later request."); Emit(now, "cancelled", id: skipped);
            StartNext(now, fromAnimation, fromFrame, interrupted); return;
        }
        activePlan = plan; activityBegun = activityDone = released = holding = presentedOwn = false;
        // The pending exit cursor / named return belongs to this request now; kept for the next request if this one fails, holds no
        // animation, or is stopped before it reached a frame of its own.
        startedFrom = (fromAnimation, fromFrame, interrupted);
        int target = plan.Animation != null ? names[plan.Animation] : -1;
        transitions = 0; audioUntil=now; silentExit=interrupted;
        Set(active, requests[active] with { Status = RequestStatus.Running, StartedAtMs = now });
        string? refusal = null, refusalCode = null;
        if (plan.Animation == null && plan.ChooseAnimation != null)
        {
            string? chosen = plan.ChooseAnimation(new(now, presentedAnimation, presentedFrame));
            if (chosen != null)
            {
                if (!names.TryGetValue(chosen, out target))
                {
                    target = -1; bool known = unavailable.TryGetValue(chosen, out var why);
                    refusal = known ? why : "Unknown animation: " + chosen;
                    refusalCode = known ? RequestFailureCodes.UnavailableAnimation : RequestFailureCodes.UnknownAnimation;
                }
                else try { Validate(target); } catch (ArgumentException ex) { refusal = ex.Message; refusalCode = RequestFailureCodes.InvalidAnimation; }
            }
        }
        if (refusal == null && !plan.Legacy && target >= 0) { refusal = PrepareAnimation?.Invoke(target); refusalCode = RequestFailureCodes.Resource; }
        destination = target;
        Emit(now, "started", a: destination);
        if (refusal != null) { FailActive(now, refusal, refusalCode ?? RequestFailureCodes.Refused); return; }
        if (target < 0)
        {
            // No animation of its own: keep showing the current frame and keep the pending return for the next animation request.
            previousAnimation = fromAnimation; previousFrame = fromFrame; pendingExit = interrupted;
            holding = true; deadline = now; BeginActivity(now); return;
        }
        previousAnimation = previousFrame = -1; pendingExit = false;
        int returnAnimation = -1, returnFrame = -1; bool useExit = false;
        if (fromAnimation >= 0)
        {
            var prior = animations[fromAnimation];
            // Exit paths follow a stop or interrupt only, whatever the return type; ReturnType 1 and 2 play nothing after natural
            // completion; ReturnType 0 plays its named return, also after an animation of zero-duration frames only.
            if (interrupted && fromFrame >= 0)
            { returnFrame = ExitStart(prior, fromFrame); useExit = returnFrame >= 0; returnAnimation = useExit ? fromAnimation : -1; }
            else if (prior.ReturnType == 0)
            {
                if (names.TryGetValue(prior.ReturnName, out returnAnimation)) returnFrame = 0;
                else
                {
                    Emit(now, "return-skipped", unavailable.TryGetValue(prior.ReturnName, out var why)
                        ? $"Named return {prior.ReturnName} of {prior.Name} is unavailable: {why}" : $"Named return {prior.ReturnName} of {prior.Name} does not exist.", fromAnimation);
                    returnAnimation = -1;
                }
            }
        }
        string? returnProblem = null;
        try { if (returnAnimation >= 0) Validate(returnAnimation); }
        catch (ArgumentException ex) { returnProblem = ex.Message; }
        if (returnProblem == null && !plan.Legacy && returnAnimation >= 0 && PrepareAnimation?.Invoke(returnAnimation) is { } returnRefusal) returnProblem = returnRefusal;
        if (returnProblem != null)
        {
            // A return that cannot play is skipped, never a reason to fail the request that follows it.
            Emit(now, "return-skipped", returnProblem, returnAnimation); returnAnimation = -1;
        }
        returning = returnAnimation >= 0; exitPath = returning && useExit; exitSteps = 0; exitVisited.Clear();
        if (exitPath) exitVisited.Add(returnFrame);
        Begin(returning ? returnAnimation : destination, returning ? returnFrame : 0, now, returning ? (useExit ? (interrupted ? "interrupt-exit" : "exit-return") : "named-return") : "animation");
    }
    void Begin(int a, int f, double time, string cause)
    {
        animation = a; frame = f; lastTimed = -1; deadline = time; entered = false; Emit(time, "transition", cause, a, f);
        if (cause == "animation") BeginActivity(time);
    }
    void BeginActivity(double time)
    {
        if (activityBegun || activePlan == null) return;
        activityBegun = true; activePlan.Activity?.Begin(time);
        if (activePlan.Activity == null) activityDone = true;
    }
    void FailActive(double time, string reason, string code)
    {
        Fail(active, time, reason, code); active = 0; activePlan = null; holding = false; idleSince = time;
        // A request that failed before it reached a frame of its own leaves the inherited exit cursor / named return pending (like a
        // request without an animation); a failure during its own playback leaves nothing pending.
        (previousAnimation, previousFrame, pendingExit) = presentedOwn ? (-1, -1, false) : startedFrom;
        // Queue processing is performed by the bounded update pump.
    }
    void Complete(double time, int a)
    {
        EmitRest(time);
        End(active, RequestStatus.Completed, RequestEndReason.Completed, time, activePlan?.Activity?.Note ?? "");
        Emit(time, "completed", a: a); active = 0; activePlan = null; holding = false; idleSince = time;
    }
    /// <summary>Leaves a held (looping) animation when its activity finished: through the exit branch of the current frame, or at once.</summary>
    void Release(double time)
    {
        released = true; activityDone = true;
        var a = animations[animation];
        int from = lastTimed >= 0 ? lastTimed : Math.Min(frame, a.Frames.Count - 1);
        // CharacterRuntime's held (looping) animations leave through an explicit exit target only (no native evidence for -2 here); the
        // path itself then follows the exit-path rules.
        int exit = from >= 0 && from < a.Frames.Count && a.Frames[from].ExitFrame is int e && e >= 0 && e < a.Frames.Count ? e : -1;
        deadline = time; entered = false;
        if (exit >= 0) { frame = exit; exitPath = true; exitSteps = 0; exitVisited.Clear(); exitVisited.Add(exit); Emit(time, "transition", "release-exit", animation, frame); }
        else frame = a.Frames.Count;
    }
    public void Update(double now)
    {
        double floor = haveClock ? Math.Max(clock, lastEmitted) : now;
        Observe(now); if (IsPaused) return;
        int steps = 0;
        while (true)
        {
            if (Run(now, floor, ref steps) || IsPaused || IsRunning || queue.Count > 0) break;
            if (Idle?.Next(idleSince, now) is not { } idle) break;
            double due = Math.Max(idle.Due, Math.Max(idleSince, lastEmitted));
            if (due > now) break;
            long id = ++serial; Prune();
            requests[id] = new(id, idle.Plan.Name, RequestStatus.Queued, "", idle.Plan.StateName) { Kind = RequestKind.Idle, QueuedAtMs = due };
            plans[id] = idle.Plan; RequestChanged?.Invoke(requests[id]);
            Emit(due, "queued", id: id);
            if (idle.Plan.StateName != null) Emit(due, "state", idle.Plan.StateName, id: id);
            queue.Enqueue(id);
            StartNext(due, previousAnimation, previousFrame, pendingExit);
            if (++steps > 2048) break;
        }
    }
    /// <summary>Releases a held animation whose activity finished no later than the current deadline.</summary>
    bool ReleaseDue(PlaybackAnimation a, double now, double floor)
    {
        if (returning || released || !activityBegun || activePlan is not { HoldUntilActivityDone: true, Activity: { } held } || frame >= a.Frames.Count) return false;
        if (held.Poll(now, floor) is not double r || r > deadline) return false;
        Release(Math.Max(r, lastEmitted)); return true;
    }
    /// <summary>The bounded update pump. Returns true when it stopped while a request is waiting for a later time.</summary>
    bool Run(double now, double floor, ref int steps)
    {
        while (IsRunning || queue.Count > 0)
        {
            if (++steps > 2048) { if (IsRunning) FailActive(now, "Per-update transition limit.", RequestFailureCodes.UpdateLimit); CancelRequests(now, RequestEndReason.Failed); break; }
            if (!IsRunning) { StartNext(deadline, previousAnimation, previousFrame, pendingExit); if (!IsRunning) continue; }
            if (holding)
            {
                double? done = activePlan?.Activity == null ? deadline : activePlan.Activity.Poll(now, floor);
                if (done == null) return true;
                double end = Math.Max(done.Value, deadline);
                if (end > now) { deadline = end; return true; }
                activityDone = true; Complete(end, -1); deadline = end; continue;
            }
            var a = animations[animation];
            if (ReleaseDue(a, now, floor)) continue;
            if (deadline > now) return true;
            double time = deadline;
            if (!entered)
            {
                if (++transitions > transitionLimit) { FailActive(time, "Total transition limit.", RequestFailureCodes.TransitionLimit); continue; }
                if (frame >= a.Frames.Count)
                {
                    if (returning) { returning = exitPath = false; Begin(destination, 0, time, "animation"); continue; }
                    if (!activityDone && activityBegun && activePlan?.Activity is { } activity)
                    {
                        double? finished = activity.Poll(now, floor);
                        if (finished == null) return true;
                        if (finished.Value > time) { deadline = finished.Value; continue; }
                        activityDone = true;
                    }
                    if(audioUntil>time){deadline=audioUntil;continue;}
                    previousAnimation = animation; previousFrame = lastTimed;
                    Complete(time, animation); continue;
                }
                var f = a.Frames[frame]; entered = true; presentedOwn = true;
                if (f.DurationMs > 0 || f.HasImages) { presentedAnimation = animation; presentedFrame = frame; }
                if (f.DurationMs > 0)
                {
                    lastTimed = frame; eventAnimation = animation; eventFrame = frame; Emit(time, "frame", returning ? "return" : "animation", animation, frame);
                    if(!(returning&&silentExit)&&EffectDurationMs!=null)
                    {
                        double duration=EffectDurationMs(animation,frame);
                        if(!double.IsFinite(duration)||duration<0||duration>60_000){FailActive(time,"Invalid effect duration.",RequestFailureCodes.EffectDuration);continue;}
                        audioUntil=Math.Max(audioUntil,time+duration);
                    }
                }
                else Emit(time, "control", returning ? "return" : "animation", animation, frame);
                offset += f.DurationMs;
                if (deadline > now) return true;
                // A held animation may be released before this frame ends (same check as at the top, so coarse and fine host ticks agree).
                if (ReleaseDue(a, now, floor)) continue;
            }
            // Leaving the frame (branch draw, exit transition, exit-cycle) happens at its end, also when it was entered in this same pass
            // (Runtime.md §2: coarse and fine host ticks give the same logical times).
            double leave = deadline;
            var current = a.Frames[frame]; int next = frame + 1; bool drew = false;
            // Exit paths: an in-range exit target jumps; -2 continues with the ordinary branch rule; -1, values below -2 and
            // out-of-range targets end the path. Normal playback: the branch rule.
            if (exitPath && current.ExitFrame >= 0 && current.ExitFrame < a.Frames.Count) next = current.ExitFrame;
            else if (exitPath && current.ExitFrame != ExitFrameValues.Continue) next = a.Frames.Count;
            else if (BranchSelection.Samples(current.Branches))
            {
                int sample = random.NextPercent(); drew = true;
                if (sample is < 0 or >= 100) { FailActive(leave, "Invalid random sample.", RequestFailureCodes.RandomSample); continue; }
                next = BranchSelection.Next(current.Branches, sample, frame, a.Frames.Count);
            }
            if (exitPath && next < a.Frames.Count)
            {
                if (drew) exitVisited.Clear();
                if (!exitVisited.Add(next) || ++exitSteps > ExitPathLimit)
                {
                    // Never reproduce the native exit-cycle hang: end the path here and report it.
                    Emit(leave, "exit-cycle", $"Exit path of {a.Name} ended at frame {frame + 1}: " +
                        (exitSteps > ExitPathLimit ? $"more than {ExitPathLimit} exit transitions." : $"frame {next + 1} repeats without a random branch (cycle)."), animation, frame);
                    next = a.Frames.Count;
                }
            }
            frame = next; entered = false;
        }
        return false;
    }
    /// <summary>Records emitted since the last drain (lets hosts order their own events causally among them).</summary>
    internal int PendingEventCount => events.Count;
    /// <summary>Drain after every operation. Each operation has bounded event output.</summary>
    public IReadOnlyList<AnimationEvent> DrainEvents() { var result = events.ToArray(); events.Clear(); return result; }

    /// <summary>The earliest logical time at which <see cref="Update"/> has work that it has not processed yet, or null (paused, or nothing
    /// scheduled): the end of the frame being shown (the next transition of the request's animation, also on exit paths and returns), the
    /// end of the sound-effect clips a finished animation waits for, the activity's next work while the request holds no animation, while a
    /// held animation waits for its activity, or after an animation that waits for its activity, and the due time of the next idle request.
    /// A value not later than <see cref="ClockMs"/> is work that became due asynchronously (a provider or another agent finished after this
    /// scheduler processed that time). Read-only: nothing changes (Runtime.md §4.7).</summary>
    public double? NextDue()
    {
        if (IsPaused) return null;
        double? due = null;
        void Min(double? t) { if (t is double v && (due == null || v < due)) due = v; }
        if (active != 0)
        {
            var activity = activePlan?.Activity;
            bool animationOver = !holding && !returning && animation >= 0 && frame >= animations[animation].Frames.Count;
            bool waitsForActivity = activity != null && activityBegun && !activityDone;
            // A deadline at or before the processed time is pending work (a request started by a call that did not run the pump: a
            // cancellation or stop), unless the pump stopped there because the activity has not finished yet.
            if (deadline > clock || (!holding && !(animationOver && waitsForActivity))) Min(deadline);
            if (waitsForActivity)
            {
                bool heldAndWaiting = !holding && !returning && !released && activePlan!.HoldUntilActivityDone && animation >= 0 && frame < animations[animation].Frames.Count;
                if (holding || animationOver || heldAndWaiting) Min(activity!.NextDue());
            }
        }
        else if (queue.Count > 0) Min(clock);   // a queued request starts at the processed time
        else if (Idle?.Due(idleSince) is double idle) Min(Math.Max(idle, Math.Max(idleSince, lastEmitted)));
        return due;
    }
}
