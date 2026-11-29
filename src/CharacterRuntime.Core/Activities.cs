using CharacterRuntime.Acs;

namespace CharacterRuntime.Core;

// The non-animation parts of runtime requests (IRequestActivity), driven by AnimationScheduler at logical times. They are called under
// the agent's lock from inside scheduler operations. Rules: conformance/specifications/Runtime.md.

/// <summary>Show/Hide: Showing/Hiding while the state animation plays, then Visible/Hidden.</summary>
sealed class VisibilityActivity(CharacterAgent agent, bool show) : IRequestActivity
{
    bool began, animated;
    double beganAt;
    string? fastRest;
    /// <summary>Why the request had no state animation when that is a problem of the character (missing or unusable Showing/Hiding
    /// animation); the request still completes successfully.</summary>
    public string? Note { get; private set; }
    /// <summary>The state animation, or null (already in the target visibility, fast, or the state is missing, empty or unusable).</summary>
    public string? Choose(bool fast)
    {
        var current = agent.VisibilityState;
        if (show ? current == AgentVisibility.Visible : current == AgentVisibility.Hidden) return null;
        string stateName = show ? "Showing" : "Hiding";
        if (agent.StateKey(stateName) is not { } state) { if (!fast) Note = $"No {stateName} state; {(show ? "shown" : "hidden")} without an animation."; return null; }
        var listed = agent.Character.States[state];
        // The candidates and the random draw depend only on the character file (deterministic on every host); resource checks apply to
        // the chosen animation afterwards.
        var usable = agent.UsableAnimations(state).Where(n => FrameCount(n) > 0).ToArray();
        string verb = show ? "shown" : "hidden";
        if (usable.Length == 0)
        {
            string why = listed.Length == 0 ? "lists no animation" : string.Join("; ", listed.Select(n =>
                agent.Scheduler.IndexOf(n) >= 0 ? $"{n} has no frames"
                : agent.Source.UnavailableAnimations.TryGetValue(n, out var reason) ? $"{n} is unavailable ({reason})" : $"{n} not found"));
            Note = $"{stateName} state {why}; {verb} without an animation.";
            return null;
        }
        // Fast Show presents the resting image of the Showing animation without playing it (no random draw: the first usable one).
        if (fast) { if (show) fastRest = usable[0]; return null; }
        string chosen = usable.Length == 1 ? usable[0] : usable[agent.Scheduler.Random.NextInt(usable.Length)];
        if (agent.Check(chosen) is { } refusal) { Note = $"{stateName} animation {chosen} cannot play ({refusal}); {verb} without an animation."; return null; }
        animated = true; return chosen;
    }
    int FrameCount(string name) => agent.Scheduler.IndexOf(name) is int i and >= 0 ? agent.Character.Animations[i].Frames.Length : 0;
    public void Begin(double time)
    {
        began = true; beganAt = time;
        var current = agent.VisibilityState;
        if (show ? current == AgentVisibility.Visible : current == AgentVisibility.Hidden) return;
        // Showing without playing a Showing animation: nothing is presented until an animation draws, or the fast-Show resting image.
        if (show && !animated) { if (fastRest != null) agent.Scheduler.PresentResting(agent.Scheduler.IndexOf(fastRest), time); else agent.Scheduler.ClearPresentation(time); }
        agent.SetVisibility(time, animated ? (show ? AgentVisibility.Showing : AgentVisibility.Hiding) : (show ? AgentVisibility.Visible : AgentVisibility.Hidden));
    }
    /// <summary>Nothing to wait for: the request finishes with its animation, or at once when it has none.</summary>
    public double? Poll(double now, double floor) => began ? beganAt : null;
    public void End(double time, RequestStatus status, RequestEndReason reason)
    {
        if (!began) return;
        // Completed: the target visibility. Cancelled or failed after it began: a Show leaves the character visible (it was appearing),
        // a Hide did not happen, so the character stays visible as well.
        agent.SetVisibility(time, status == RequestStatus.Completed && !show ? AgentVisibility.Hidden : AgentVisibility.Visible);
    }
}

/// <summary>MoveTo: linear movement of the position over a duration from distance and speed, independent of host frame rate.</summary>
sealed class MoveActivity(CharacterAgent agent, AgentPoint target, double speed, double maxDurationMs) : IRequestActivity
{
    AgentPoint from;
    double start, duration;
    bool began, ended;
    long Request => agent.Scheduler.ActiveRequestId;
    /// <summary>The directional Moving state for the movement from the position at <paramref name="time"/> (character-relative: moving
    /// toward the screen's right is the character's left), or null when hidden, instant or the state is missing.</summary>
    public string? Choose(double time)
    {
        var p = agent.PositionAt(time); double dx = target.X - p.X, dy = target.Y - p.Y;
        if (agent.VisibilityState == AgentVisibility.Hidden || speed <= 0 || (dx == 0 && dy == 0)) return null;
        string direction = Math.Abs(dx) >= Math.Abs(dy) ? (dx > 0 ? "Left" : "Right") : (dy > 0 ? "Down" : "Up");
        return agent.StateKey("Moving" + direction) is { } state ? agent.ChooseState(state) : null;
    }
    public void Begin(double time)
    {
        began = true; start = time; from = agent.PositionAt(time);
        double distance = Math.Sqrt((target.X - from.X) * (target.X - from.X) + (target.Y - from.Y) * (target.Y - from.Y));
        duration = agent.VisibilityState == AgentVisibility.Hidden || speed <= 0 ? 0 : Math.Min(maxDurationMs, distance / speed * 1000);
        agent.Move = this;
        agent.Raise(new MoveStartedEvent(time, Request, from, target, duration));
    }
    /// <summary>A host moved the character during the movement: continue from there for the remaining time.</summary>
    public void Restart(double time, AgentPoint at)
    {
        if (!began || ended) return;
        double remaining = Math.Max(0, start + duration - time); from = at; start = time; duration = remaining;
    }
    public AgentPoint PositionAt(double time)
    {
        if (!began || duration <= 0) return began ? target : from;
        double k = Math.Clamp((time - start) / duration, 0, 1);
        return new(from.X + (target.X - from.X) * k, from.Y + (target.Y - from.Y) * k);
    }
    public double? Poll(double now, double floor) => began && start + duration <= now ? start + duration : null;
    public void Shift(double delta) => start += delta;
    public void End(double time, RequestStatus status, RequestEndReason reason)
    {
        if (!began || ended) return;
        ended = true;
        // A move cancelled while the agent is paused ends where it was paused (its start is shifted only on resume).
        var at = status == RequestStatus.Completed ? target : PositionAt(agent.Frozen(time));
        long id = Request;
        agent.EndMove(this, at);
        agent.Raise(new MoveEndedEvent(time, id, at, status == RequestStatus.Completed));
    }
}

/// <summary>Wait: holds the queue until another request (of any agent) is terminal.</summary>
sealed class WaitActivity(AgentRequest target) : IRequestActivity
{
    double begin;
    public void Begin(double time) => begin = time;
    /// <summary>Completes at the later of its own start and the target's end, never earlier than time already processed (a target of
    /// an agent advanced after this one is seen one host tick later; conformance/specifications/Runtime.md §17).</summary>
    public double? Poll(double now, double floor)
    {
        if (target.EndedAtMs is not double end) return null;
        double at = Math.Max(Math.Max(begin, end), Math.Min(floor, now));
        return at <= now ? at : null;
    }
    public void End(double time, RequestStatus status, RequestEndReason reason) { }
    public void Shift(double delta) => begin += delta;
}

/// <summary>Speak and Think: speech audio (synthesized or recorded), word timing, lip-sync and the balloon, under the runtime clock.</summary>
sealed class SpeakActivity : IRequestActivity
{
    readonly CharacterAgent agent;
    readonly AgentRequest handle;
    readonly string text;
    readonly BalloonKind kind;
    readonly bool showBalloon;
    readonly BalloonOptions pacing;
    readonly CancellationTokenSource cancellation = new();
    Task<SpeechAudio>? synthesis;
    SpeechAudio? ready;
    LipSyncSource lipSource;
    string note = "";
    readonly VisemeTimeline mouth = new();
    bool began, started, ended, recorded, speechDone;
    double begin, start, duration, ticked = -1;
    int wordIndex, nextCue;
    double[] cueTimes = [];
    MouthShape? lastMouth;

    public SpeakActivity(CharacterAgent agent, AgentRequest handle, string text, BalloonKind kind, SpeechContent? content, bool showBalloon, BalloonOptions pacing)
    {
        this.agent = agent; this.handle = handle; this.text = text; this.kind = kind; this.showBalloon = showBalloon; this.pacing = pacing;
        if (content != null)
        {
            recorded = true;
            double d = content.DurationMs ?? content.Audio?.DurationMs ?? Paced(text, pacing).Duration;
            ready = new(content.Audio, d, content.Words ?? (content.Audio == null ? Paced(text, pacing).Words : []), content.Mouth ?? [], [], null, "Recorded speech.");
        }
        else if (kind == BalloonKind.Thought) ready = Silent("Thought balloon (no speech).");
        if (ready != null) Progress(SpeechProgress.Ready);
    }
    void Progress(SpeechProgress p) => handle.SetSpeech(p, ready != null ? ready.Audio != null : null, ready?.DurationMs, ready?.Note);

    /// <summary>Starts synthesis at submission (it overlaps the wait in the queue). Without a provider the speech is paced from the text.</summary>
    public void StartSynthesis(ISpeechProvider? provider, SpeechVoice? voice, int rate)
    {
        if (provider == null) { ready = Silent(agent.SpeechAudioProblem ?? "Speech disabled; paced without audio."); Progress(SpeechProgress.Ready); return; }
        // A provider that throws instead of returning a faulted task fails the same way (Runtime.md §16.1): TryReady reports it when the
        // request's own part begins, with the paced fallback and a `speech` runtime error.
        try { synthesis = provider.SynthesizeAsync(new(text, voice, rate), cancellation.Token); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { synthesis = Task.FromException<SpeechAudio>(ex); }
        Progress(SpeechProgress.Synthesizing);
    }
    SpeechAudio Silent(string reason) { var p = Paced(text, pacing); return new(null, p.Duration, p.Words, [], [], null, reason); }
    /// <summary>Reading-time pacing (CharacterRuntime behavior): each word takes WordMs + CharacterMs per text element; at least MinimumMs.</summary>
    internal static (double Duration, IReadOnlyList<SpeechWordMark> Words) Paced(string text, BalloonOptions o) => SpeechText.Paced(text, o);

    bool TryReady()
    {
        if (ready != null) return true;
        if (synthesis is not { IsCompleted: true } task) return false;
        if (task.IsCompletedSuccessfully && task.Result is { } audio && double.IsFinite(audio.DurationMs) && audio.DurationMs >= 0) ready = audio;
        else
        {
            string why = task.IsFaulted ? task.Exception!.GetBaseException().Message : task.IsCanceled ? "cancelled" : "invalid result";
            ready = Silent($"Speech synthesis failed ({why}); paced without audio.");
            agent.Raise(new RuntimeErrorEvent(Math.Max(begin, agent.HostNow), "speech", ready.Note));
        }
        Progress(SpeechProgress.Ready);
        return true;
    }
    public void Begin(double time) { began = true; begin = time; agent.Speech = this; if (TryReady()) Start(time); }
    void Start(double time)
    {
        started = true; start = time; var speech = ready!;
        duration = Math.Min(Math.Max(0, speech.DurationMs), 600_000);
        var (cues, source) = kind == BalloonKind.Thought ? ([], LipSyncSource.None) : LipSync.Build(speech, text, recorded);
        mouth.Load(cues); cueTimes = cues.Select(c => c.TimeMs).Distinct().ToArray(); lipSource = source; note = speech.Note;
        agent.Raise(new SpeechStartedEvent(time, handle.Id, text, speech.Voice?.Name, source, duration, note));
        if (showBalloon && agent.VisibilityState != AgentVisibility.Hidden)
        {
            var style = agent.BalloonStyle;
            agent.BalloonController.Show(time, handle.Id, kind, text, style, agent.Anchor, revealAll: !style.AutoPace);
        }
        Progress(SpeechProgress.Speaking);
        if (speech.Audio != null) agent.PlaySpeech(speech.Audio, time);
        else if (kind == BalloonKind.Speech) agent.ReportNoSpeechAudio(time, handle.Id, speech.Note);
        ticked = time;
    }
    public double? Poll(double now, double floor)
    {
        if (!began) return null;
        if (!started) { if (!TryReady()) return null; Start(Math.Min(now, Math.Max(begin, floor))); }
        Tick(now);
        return start + duration <= now ? start + duration : null;
    }
    /// <summary>Emits word, mouth and balloon progression up to <paramref name="now"/>.</summary>
    public void Tick(double now)
    {
        if (!started || ended || speechDone) return;
        double until = Math.Min(now, start + duration);
        var words = ready!.Words;
        while (wordIndex < words.Count && start + words[wordIndex].OffsetMs <= until)
        {
            var w = words[wordIndex]; double at = start + Math.Max(0, w.OffsetMs);
            agent.Raise(new SpeechWordEvent(at, handle.Id, wordIndex, w.TextStart, w.TextLength));
            agent.BalloonController.Reveal(at, handle.Id, w.TextStart + w.TextLength);
            wordIndex++;
        }
        if (kind == BalloonKind.Speech)
            // One event per mouth change at its cue time (the timeline is bounded by LipSync.MaxCues).
            while (nextCue < cueTimes.Length && start + cueTimes[nextCue] <= until)
            {
                double at = start + cueTimes[nextCue++];
                var shape = mouth.At(at - start);
                if (shape != lastMouth) { lastMouth = shape; agent.Raise(new MouthChangedEvent(at, handle.Id, shape)); }
            }
        ticked = until;
        if (now >= start + duration) FinishSpeech(start + duration, true);
    }
    /// <summary>The speech itself is over (audio, words, mouth, balloon); a held Speaking animation may still be leaving.</summary>
    void FinishSpeech(double time, bool completed)
    {
        if (speechDone) return;
        speechDone = true;
        Progress(SpeechProgress.Ended);
        if (ready?.Audio != null && !completed) agent.StopSpeechAudio();
        if (kind == BalloonKind.Speech && lastMouth != null) { lastMouth = null; agent.Raise(new MouthChangedEvent(time, handle.Id, null)); }
        agent.Raise(new SpeechEndedEvent(time, handle.Id, completed));
        agent.BalloonController.Finish(time, handle.Id, completed, pacing.HideDelayMs);
    }
    public MouthShape? MouthAt(double now) => started && !ended && !speechDone && kind == BalloonKind.Speech && now >= start && now < start + duration ? mouth.At(now - start) : null;
    public SpeechState State(double now) => new(handle.Id, text, start, duration, ready?.Voice?.Name, lipSource, MouthAt(now),
        agent.BalloonController.State.RequestId == handle.Id ? agent.BalloonController.State.RevealedLength : 0, ready?.Audio != null);
    public void Pause() { if (started && !ended && !speechDone) agent.StopSpeechAudio(); }
    public void Resume(double time)
    {
        if (started && !ended && !speechDone && ready?.Audio is { } audio && time - start < duration) agent.PlaySpeech(audio, start);
    }
    public void Shift(double delta) { begin += delta; if (started) { start += delta; ticked += delta; } }
    public void End(double time, RequestStatus status, RequestEndReason reason)
    {
        if (ended) return;
        cancellation.Cancel(); cancellation.Dispose();
        bool completed = status == RequestStatus.Completed;
        if (started && completed) Tick(time);
        if (started) FinishSpeech(time, completed);
        ended = true;
        if (ReferenceEquals(agent.Speech, this)) agent.Speech = null;
    }
}

/// <summary>Idle scheduling (CharacterRuntime behavior; conformance/specifications/Runtime.md §12): IdlingLevel1 → 2 → 3, level 3 persists.</summary>
sealed class IdleBehavior(CharacterAgent agent, IdleOptions options) : IIdleSource
{
    static readonly string[] States = ["IdlingLevel1", "IdlingLevel2", "IdlingLevel3"];
    int levelIndex = -1, plays;
    bool lastWasIdle;
    double lastActivity;
    public IdleOptions Options { get; set; } = options;
    public bool Enabled { get; private set; } = options.Enabled;
    /// <summary>1–3, or 0 when the character has no usable idle state.</summary>
    public int Level { get { int i = First(); return levelIndex >= 0 ? levelIndex + 1 : i >= 0 ? i + 1 : 0; } }
    int First() { for (int i = 0; i < States.Length; i++) if (Usable(i)) return i; return -1; }
    bool Usable(int i) => agent.StateKey(States[i]) is { } key && agent.UsableAnimations(key).Count > 0;
    public void SetEnabled(bool value, double time) { if (Enabled == value) return; Enabled = value; Activity(time); }
    public (double Due, RequestPlan Plan)? Next(double idleSince, double now)
    {
        if (!Enabled || agent.VisibilityState != AgentVisibility.Visible) return null;
        if (levelIndex < 0) levelIndex = First();
        if (levelIndex < 0) return null;
        double due = Math.Max(idleSince, lastActivity) + (lastWasIdle ? Options.IntervalMs : Options.FirstDelayMs);
        if (due > now) return null;
        string key = agent.StateKey(States[levelIndex])!;
        var handle = new AgentRequest(agent, RequestKind.Idle, key);
        return (due, new RequestPlan
        {
            Kind = RequestKind.Idle, Name = key, StateName = key, Tag = handle, Interruptible = true,
            ChooseAnimation = _ => agent.ChooseState(key), Activity = new Counter(this),
        });
    }
    public void Activity(double time)
    {
        lastActivity = Math.Max(lastActivity, time); lastWasIdle = false; plays = 0;
        int first = First();
        if (levelIndex != first && first >= 0 && levelIndex >= 0) { levelIndex = first; agent.Raise(new IdleLevelChangedEvent(time, first + 1)); }
        else levelIndex = first;
    }
    void Played(double time)
    {
        lastWasIdle = true;
        if (++plays < Options.PlaysBeforeNextLevel) return;
        for (int next = levelIndex + 1; next < States.Length; next++)
            if (Usable(next)) { levelIndex = next; plays = 0; agent.Raise(new IdleLevelChangedEvent(time, next + 1)); return; }
        plays = 0; // the last available level persists
    }
    sealed class Counter(IdleBehavior idle) : IRequestActivity
    {
        double? began;
        public void Begin(double time) => began = time;
        public double? Poll(double now, double floor) => began;
        public void End(double time, RequestStatus status, RequestEndReason reason) { if (status == RequestStatus.Completed) idle.Played(time); }
    }
}
