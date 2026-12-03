using Map = System.Collections.Generic.SortedDictionary<string, object?>;

namespace CharacterRuntime.Conformance.Fixtures;

// Runtime extension fixtures C15–C17 (Conformance.md §10): the timed Wait request (R1, RT §4.6), the scheduling query (R2, RT §4.7) and
// recorded speech from encoded audio with a declared duration (R3, RT §16.5). The groups C1–C14 are the baseline runtime-1.0 and are
// never changed by these additions (manifest member "baselines", Conformance.md §4.1).
public static partial class FixtureSuite
{
    /// <summary>The frozen baseline of the first published suite: groups C1–C14, 371 fixtures (Conformance.md §4.1). Before the 14F.1 mouth-cue
    /// correction (C10-balloon-wrap-and-scroll, Runtime.md §15.3) its digest was a4a3d5af393b5b75080afd2358dee28be5d812adb16122c7ada3376acd0e7510;
    /// before the exit-cycle timestamp correction (C14-exit-path-limit, Runtime.md §2, §6) it was
    /// 05487d93fbadd80dbce423ee9569382a6daead572cd44b1813e1acf072231ccf.</summary>
    public static readonly SuiteBaseline Runtime10 = new("runtime-1.0", Enumerable.Range(1, 14).Select(g => "C" + g.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray(),
        371, "9c0f5d4dda9b8fb821fe5c079517816471fc1d15201810abf4230e733b6cb320");

    static Map TimedWait(int ms, bool interrupt = false, string? agent = null) => Op("timedWait", agent, ("ms", ms), ("interrupt", interrupt ? true : null));
    static Map NextDue(string? agent = null) => Op("nextDue", agent);
    static Map RunDue(int ms) => Op("runDue", null, ("ms", ms));
    /// <summary>Two MPEG-2 Layer III frames (16 kHz, 8 kbit/s, mono; 36 bytes each, silent): a valid stream of 72 ms. The runtime never
    /// decodes it (its declared duration times the speech); a platform output would.</summary>
    static readonly byte[] Mp3 = [.. Mp3Frame(), .. Mp3Frame()];
    static byte[] Mp3Frame() { var f = new byte[36]; f[0] = 0xFF; f[1] = 0xF3; f[2] = 0x18; f[3] = 0xC4; return f; }
    static Map SpeakEncoded(string text, int durationMs, string? sink = null, int? decodedMs = null, string type = "audio/mpeg", bool interrupt = false, string? agent = null)
        => Op("speak", agent, ("text", text), ("interrupt", interrupt ? true : null),
            ("encoded", O(("type", type), ("durationMs", durationMs), ("data", B64(Mp3)), ("sink", sink), ("decodedMs", decodedMs))));

    static void Extensions() { TimedWaits(); Scheduling(); EncodedSpeech(); }

    // ---------------------------------------------------------------- C15
    static void TimedWaits()
    {
        string[] r1 = ["RT §4.6"];
        Map Rt(object? idle = null, bool visible = true) => Agent("runtime", idle: idle, visible: visible, balloon: true);
        S("C15-timed-wait-alone", "A timed wait occupies the queue for its duration (no animation: started with animation −1), then the next request starts", Cr, r1,
            Script(Rt(), TimedWait(500), Play("Wave"), RunUntilIdle(50)));
        S("C15-timed-wait-after-request", "A queued timed wait starts when the request before it ends and lasts its duration from there", Cr, r1,
            Script(Rt(), Play("Greet"), TimedWait(250), Play("Wave"), RunUntilIdle(70)));
        S("C15-timed-wait-zero-inside-call", "Wait(0) on an empty queue completes inside the call; behind a running request it completes when it starts", Cr, r1,
            Script(Rt(), Advance(40), TimedWait(0), Play("Wave"), TimedWait(0), TimedWait(0), Play("Greet"), RunUntilIdle(50)));
        S("C15-timed-wait-range", "A duration outside 0…600,000 ms is misuse (invalid-argument, nothing submitted); 600,000 is accepted", Cr, ["RT §4.6", "RT §19"],
            Script(Rt(), TimedWait(-1), TimedWait(600_001), TimedWait(600_000), Advance(100), StopAll(), Advance(0)));
        S("C15-timed-wait-cancel", "Cancelling a running timed wait ends it at once (cancelled-by-caller); the next request starts then", Cr, ["RT §4.6", "RT §4.2"],
            Script(Rt(), TimedWait(1000), Play("Wave"), Advance(200), Cancel(1), Cancel(1), RunUntilIdle(50)));
        S("C15-timed-wait-interrupt", "An interrupting timed wait cancels the queue; the interrupted frame's exit path plays inside the next animation request", Cr, ["RT §4.6", "RT §6"],
            Script(Rt(), Play("Forever"), Play("Wave"), Advance(150), TimedWait(200, interrupt: true), Play("Greet"), RunUntilIdle(50)));
        S("C15-timed-wait-interrupted", "A running and a queued timed wait are interrupted by an interrupting request", Cr, ["RT §4.6", "RT §4.2"],
            Script(Rt(), TimedWait(800), TimedWait(300), Advance(250), Play("Greet", interrupt: true), RunUntilIdle(50)));
        S("C15-timed-wait-stop-all-default", "StopAll with the default mask stops running and queued timed waits (stopped); Hide is kept", Cr, ["RT §4.6", "RT §4.2"],
            Script(Rt(), TimedWait(1000), TimedWait(1000), Hide(), Advance(100), StopAll(), RunUntilIdle(50)));
        S("C15-timed-wait-stop-all-mask", "StopAll limited to Play leaves a timed wait running", Cr, ["RT §4.6", "RT §4.2"],
            Script(Rt(), TimedWait(300), Play("Wave"), Advance(100), StopAll(L("play")), RunUntilIdle(50)));
        S("C15-timed-wait-reset", "Reset cancels a timed wait immediately", Cr, ["RT §4.6", "RT §4.2"],
            Script(Rt(), TimedWait(1000), Play("Wave"), Advance(100), Simple("reset"), Advance(0), Play("Greet"), RunUntilIdle(50)));
        S("C15-timed-wait-pause", "Pause freezes a timed wait; resume shifts its end by the paused duration", Cr, ["RT §4.6", "RT §2"],
            Script(Rt(), TimedWait(500), Play("Wave"), Advance(200), Simple("pause"), Advance(1000), Simple("resume"), RunUntilIdle(50)));
        S("C15-timed-wait-submitted-while-paused", "A timed wait submitted while paused starts at resume", Cr, ["RT §4.6", "RT §2"],
            Script(Rt(), Simple("pause"), TimedWait(100), Advance(300), Simple("resume"), RunUntilIdle(50)));
        S("C15-timed-wait-suppresses-idle", "No idle request starts while a timed wait runs; the idle delay counts from its end", Cr, ["RT §4.6", "RT §12"],
            Script(Rt(idle: O(("firstDelayMs", 1000), ("intervalMs", 500), ("plays", 5))), TimedWait(3000), Run(5000, 100)));
        S("C15-timed-wait-hidden", "A hidden agent waits like a visible one", Cr, r1,
            Script(Rt(visible: false), TimedWait(300), Show(), RunUntilIdle(50)));
        var waits = Enumerable.Range(0, 33).Select(_ => TimedWait(10)).ToList();
        waits.Insert(0, Play("Forever")); waits.Add(StopAll("all")); waits.Add(Advance(0));
        S("C15-timed-wait-queue-limit", "Timed waits count against the queue limit: the 33rd queued one fails with queue-limit", Cr, ["RT §4.6", "RT §19"],
            Script(Rt(), waits.ToArray()));
        foreach (int step in new[] { 10, 333 })
            S($"C15-timed-wait-tick-{step:D4}", $"Host tick {step} ms: a timed wait ends at its logical time", Cr, ["RT §4.6", "RT §2"],
                Script(Rt(), Play("Greet"), TimedWait(250), Play("Chime"), TimedWait(0), Think("Done"), Run(4000, step)));
    }

    // ---------------------------------------------------------------- C16
    static void Scheduling()
    {
        string[] r2 = ["RT §4.7"];
        Map Rt(string id = "a", object? idle = null, bool provider = false, long seed = 0, int x = 0, bool visible = true, int at = 0)
            => Agent("runtime", id: id, idle: idle, seed: seed, x: x, visible: visible, balloon: true, speechProvider: provider, speechEnabled: provider ? true : null, at: at);
        S("C16-next-due-undelivered-events", "Events and sound cues a call recorded are due at once (only an advance delivers and starts them)", Cr, ["RT §4.7", "RT §9"],
            Script(Rt(), Advance(30), Play("Chime"), NextDue(), Advance(0), NextDue(), Simple("pause"), NextDue(), Advance(0), NextDue(), Simple("resume"), NextDue(), RunDue(1000)));
        S("C16-next-due-frames-and-clip", "The next due time names frame ends and the end of a sound clip a finished animation waits for; null when idle-free and empty", Cr, r2,
            Script(Rt(), NextDue(), Play("Chime"), Advance(0), NextDue(), Advance(100), NextDue(), Advance(100), NextDue(), Advance(50), NextDue()));
        S("C16-next-due-timed-wait", "A timed wait is due at its end", Cr, ["RT §4.7", "RT §4.6"],
            Script(Rt(), TimedWait(400), Advance(0), NextDue(), Advance(150), NextDue(), Advance(250), NextDue()));
        S("C16-next-due-move", "A movement is due at its end; a move of no distance completes inside the call", Cr, ["RT §4.7", "RT §11"],
            Script(Rt(), MoveTo(0, 0), Advance(0), NextDue(), MoveTo(200, 0, 400), Advance(0), NextDue(), RunDue(2000)));
        S("C16-next-due-think-and-hide-timer", "Thinking is due at each word, at its end and at the balloon's hide time", Cr, ["RT §4.7", "RT §14.4"],
            Script(Rt(), Think("One two"), Advance(0), NextDue(), RunDue(4000), NextDue()));
        S("C16-next-due-idle", "The next idle request is due after the idle delay; a running request postpones it", Cr, ["RT §4.7", "RT §12"],
            Script(Rt(idle: O(("firstDelayMs", 1000), ("intervalMs", 500), ("plays", 2))), NextDue(), Advance(400), Play("Wave"), Advance(0), NextDue(), RunDue(3000), NextDue()));
        // Hand-derived (RT §12, §4.7, §3): idle animations of 100 ms; seed 0 draws NextInt(2) = 1, 1, 0 (Idle1b, Idle1b, Idle1a). a (created at 0)
        // idles at 4,000 and 8,100; b (created at 2,500) at 6,500, not at 4,000; c (created hidden at 3,000) never while hidden, and 4,000 ms
        // after its fast Show at 5,000: at 9,000. At 3,000: a → 4,000, b → 6,500, c → null, host → 4,000; at 10,000: b → 10,600, c → 13,100.
        S("C16-idle-from-creation", "Idle counts from an agent's creation (not from time 0) and, for a hidden agent, from its Show", Cr, ["RT §12", "RT §4.7"],
            Script(L(Rt("a", idle: true), Rt("b", idle: true, x: 100, at: 2500), Rt("c", idle: true, x: 200, visible: false, at: 3000)),
                Run(3000, 100), NextDue("a"), NextDue("b"), NextDue("c"), NextDue(), Run(2000, 100), Show(true, "c"), Run(5000, 100), NextDue("b"), NextDue("c")));
        S("C16-next-due-hidden-no-idle", "A hidden agent has no idle due", Cr, ["RT §4.7", "RT §12"],
            Script(Rt(visible: false, idle: true), NextDue(), Advance(10_000), NextDue()));
        S("C16-next-due-paused", "A paused agent has nothing due; on resume the shifted deadline is due", Cr, ["RT §4.7", "RT §2"],
            Script(Rt(), Play("Forever"), Advance(50), Simple("pause"), Advance(0), NextDue(), Advance(500), NextDue(), Simple("resume"), Advance(0), NextDue(), StopAll(), Advance(0), NextDue(),
                RunDue(500)));
        S("C16-next-due-per-agent", "Each agent's due time and the host's (their minimum); a paused agent does not count", Cr, r2,
            Script(L(Rt("a"), Rt("b", x: 100)), Play("Greet", agent: "a"), TimedWait(50, agent: "b"), Advance(0), NextDue("a"), NextDue("b"), NextDue(), Simple("pause", "b"), Advance(0),
                NextDue("b"), NextDue(), Simple("resume", "b"), RunDue(1000)));
        S("C16-next-due-asynchronous-synthesis", "Synthesis that finishes after its turn makes work due at the processed time; advancing there starts the speech", Cr, ["RT §4.7", "RT §16.1"],
            Script(Rt(provider: true), Play("RestPose"), Speak("Hello world", Speech(400, L(L(0, 0, 5), L(200, 6, 5)), deferred: true)), RunDue(300), NextDue(), Simple("speechReady"),
                NextDue(), RunDue(2500)));
        S("C16-next-due-cancel-starts-next", "A cancellation records its events and starts the next request inside the call: due at once", Cr, ["RT §4.7", "RT §4.2"],
            Script(Rt(), Play("Forever"), Play("Wave"), RunDue(250), Cancel(1), NextDue(), RunDue(1000)));
        S("C16-next-due-cross-agent-wait", "A wait on another agent's request advanced later becomes due at the processed time when that request ends", Cr, ["RT §4.7", "RT §4.4"],
            Script(L(Rt("a"), Rt("b", x: 100)), Play("Greet", agent: "b"), Wait(1, "b", agent: "a"), Play("Wave", agent: "a"), RunDue(1500)));
        S("C16-run-due-mixed", "Advancing only at due times gives the events of C13-tick-0010 (same script)", Cr, ["RT §4.7", "RT §2"],
            Script(Rt(), Play("Greet"), Play("Chime"), MoveTo(100, 0, 200), Think("Tick tock"), PlayState("Hiding"), GestureAt(-100, 10), RunDue(4000)));
        S("C16-run-due-idle", "Advancing only at due times gives the idle requests of C13-large-gap-idle", Mixed, ["RT §4.7", "RT §12"],
            Script(Rt(idle: true, seed: 3), RunDue(20_000)));
        S("C16-run-due-speech", "Speech words, mouth changes and the balloon at due times only (provider visemes, audio)", Cr, ["RT §4.7", "RT §16.1"],
            Script(Rt(provider: true), Play("RestPose"),
                Speak("Hello world", Speech(600, L(L(0, 0, 5), L(300, 6, 5)), L(L(0, 2), L(200, null), L(300, 6), L(500, null)), audio: true)), RunDue(250), Simple("pause"), Advance(500),
                Simple("resume"), RunDue(3000)));
        S("C16-run-due-exit-and-return", "Exit paths, named returns and a release exit at due times only", Cr, ["RT §4.7", "RT §6"],
            Script(Rt(), Play("Forever"), Advance(150), Play("Wave", interrupt: true), MoveTo(120, 0, 300), Speak("Hi"), RunDue(4000)));
        // The exit path of C14-exit-path-limit (RT §6, §19): its exit-cycle error is the refused transition out of the last exit frame, at that
        // frame's end (2,820 ms), whether the frame was entered in the same update (one tick to 2,820) or in an earlier one (a tick to 2,810 and
        // one to 2,820), at due times only or in 1 ms steps.
        foreach (var (suffix, text, steps) in new (string, string, Map[])[]
        {
            ("coarse-tick", "one tick that ends at the end of the last exit frame", [Advance(2570), Advance(1000)]),
            ("split-tick", "the last exit frame entered in an earlier tick", [Advance(2560), Advance(10), Advance(1000)]),
            ("run-due", "stepped at due times only", [RunDue(3000)]),
            ("step-1ms", "stepped every millisecond", [Run(3000, 1)]),
        })
            S($"C16-exit-path-limit-{suffix}", "The exit-cycle error that ends a random exit loop is at the end of the last exit frame: " + text, Cr, ["RT §6", "RT §19", "RT §2"],
                Script(Agent("behavior"), [Play("ExitRandomLoop"), Advance(250), Cancel(1), Play("RG"), .. steps]));
        // Recorded whole-millisecond cues after a fractional start (RT §15.3): a move of 1 unit at 300 units/s lasts 3.333… ms and its 100 ms Moving
        // frame ends at 103.333…, where the speech starts; its cues (ACS shapes) 0 → 2, 30 → 6, 62 → 1, 200 → none take effect at 103.333 + offset
        // (for 30 and 62, (start + offset) − start rounds below the offset in binary64). The same events at due times and in 1 ms steps.
        foreach (var (suffix, step) in new[] { ("run-due", RunDue(800)), ("step-1ms", Run(800, 1)) })
            S($"C16-recorded-cues-fractional-start-{suffix}", "Recorded whole-millisecond mouth cues after a fractional start" + (suffix == "run-due" ? ", stepped at due times only" : ", stepped every millisecond"),
                Cr, ["RT §15.3", "RT §4.7"], Script(Rt(), MoveTo(1, 0, 300), Speak("Hello world", Speech(300, null, L(L(0, 2), L(30, 6), L(62, 1), L(200, null))), recorded: true), step));
        S("C16-run-due-two-agents", "Two agents with a cross-agent wait, a timed wait and speech at due times only", Cr, ["RT §4.7", "RT §17.2"],
            Script(L(Rt("a", seed: 3), Rt("b", x: 100, seed: 5)), Play("Greet", agent: "a"), Wait(1, "a", agent: "b"), Speak("Mama papa", agent: "b"), TimedWait(100, agent: "a"),
                Think("Hm", agent: "a"), RunDue(6000)));
    }

    // ---------------------------------------------------------------- C17
    static void EncodedSpeech()
    {
        string[] r3 = ["RT §16.5"];
        Map Rt(bool visible = true) => Agent("runtime", visible: visible, balloon: true);
        S("C17-encoded-speech", "Encoded MPEG audio with a declared duration: recorded speech timed by the declaration, approximate mouth, the balloon complete at the end", Cr, ["RT §16.5", "RT §15.1"],
            Script(Rt(), Play("RestPose"), SpeakEncoded("Mama papa world", 1300), TimedWait(200), RunUntilIdle(50), Advance(1600)));
        S("C17-encoded-speaking-state", "Encoded speech on a frame without mouths: the Speaking state animation is held and leaves through its release exit", Cr, r3,
            Script(Rt(), Play("Greet"), SpeakEncoded("Mama papa", 900), RunUntilIdle(50)));
        S("C17-encoded-decoded-longer", "Decoded audio longer than the declaration is stopped at the speech end; timing follows the declaration", Cr, r3,
            Script(Rt(), Play("RestPose"), SpeakEncoded("Mama papa", 1000, decodedMs: 1500), RunUntilIdle(50)));
        S("C17-encoded-decoded-shorter", "Decoded audio shorter than the declaration ends early in silence; timing follows the declaration", Cr, r3,
            Script(Rt(), Play("RestPose"), SpeakEncoded("Mama papa", 1000, decodedMs: 400), RunUntilIdle(50)));
        S("C17-encoded-unsupported", "An output that cannot play the type: one speech-audio runtime error, logical events unchanged", Cr, r3,
            Script(Rt(), Play("RestPose"), SpeakEncoded("Mama papa", 1000, "unsupported"), RunUntilIdle(50)));
        S("C17-encoded-decoder-error-once", "A decoder error on every start: one speech-audio runtime error per speech, also across pause and resume", Cr, ["RT §16.5", "RT §2"],
            Script(Rt(), Play("RestPose"), SpeakEncoded("Mama papa", 1000, "decoder-error"), Run(400, 50), Simple("pause"), Advance(300), Simple("resume"), RunUntilIdle(50)));
        S("C17-encoded-playback-error", "A playback failure: one speech-audio runtime error; the next speech reports its own", Cr, r3,
            Script(Rt(), Play("RestPose"), SpeakEncoded("Mama", 500, "playback-error"), SpeakEncoded("Papa", 500, "playback-error"), RunUntilIdle(50)));
        S("C17-encoded-pause-resume", "Pause stops the audio; resume restarts it at the logical offset; the end shifts by the paused duration", Cr, ["RT §16.5", "RT §2"],
            Script(Rt(), Play("RestPose"), SpeakEncoded("Mama papa world", 1300), Run(500, 50), Simple("pause"), Advance(400), Simple("resume"), RunUntilIdle(50)));
        S("C17-encoded-cancel", "Cancelling encoded speech stops its audio", Cr, ["RT §16.5", "RT §4.2"],
            Script(Rt(), Play("RestPose"), SpeakEncoded("Mama papa world", 1300), Run(800, 50), Cancel(2), RunUntilIdle(50)));
        S("C17-encoded-interrupt", "An interrupting request ends encoded speech and stops its audio", Cr, ["RT §16.5", "RT §4.2"],
            Script(Rt(), Play("RestPose"), SpeakEncoded("Mama papa world", 1300), Run(600, 50), Play("Wave", interrupt: true), RunUntilIdle(50)));
        S("C17-encoded-late-start", "A start seen 400 ms late plays from offset 400", Cr, ["RT §16.5", "RT §2"],
            Script(Rt(), Play("RestPose"), SpeakEncoded("Mama papa", 1000), Advance(500), RunUntilIdle(50)));
        S("C17-encoded-late-start-skipped", "A start seen after the speech's end is skipped with one speech-audio runtime error; logical events unchanged", Cr, ["RT §16.5", "RT §2"],
            Script(Rt(), Play("RestPose"), SpeakEncoded("Mama papa", 1000), Advance(3000)));
        S("C17-encoded-hidden", "A hidden agent speaks encoded audio: audio and events, no balloon, no animation", Cr, ["RT §16.5", "RT §14.1"],
            Script(Rt(visible: false), SpeakEncoded("Mama papa", 800), RunUntilIdle(50)));
        S("C17-encoded-zero-duration", "A declared duration of 0: the speech starts and ends at once; nothing is sent to the output and nothing is reported", Cr, r3,
            Script(Rt(), Play("RestPose"), SpeakEncoded("Mama", 0), Play("Wave"), RunUntilIdle(50)));
        S("C17-encoded-misuse", "Another media type, a declared duration outside 0…600,000 ms or text over 4,096 units is misuse (invalid-argument)", Cr, ["RT §16.5", "RT §19"],
            Script(Rt(), SpeakEncoded("Mama", 500, type: "audio/wav"), SpeakEncoded("Mama", -1), SpeakEncoded("Mama", 600_001), SpeakEncoded(new string('a', 4097), 500),
                SpeakEncoded("Mama", 600_000, type: "AUDIO/MPEG"), Advance(100), StopAll(), Advance(0)));
        S("C17-encoded-run-due", "Encoded speech at due times only (mouth changes and the end)", Cr, ["RT §16.5", "RT §4.7"],
            Script(Rt(), Play("Greet"), SpeakEncoded("Mama papa world", 1300), TimedWait(100), RunDue(5000)));
        // Mouth cues at fractional offsets (RT §15.3): each cue takes effect at start + offset compared as logical times. Hand-derived (RT §15.2):
        // "Mama papa world", 1,300 ms, started at 100 → cues 0 Closed, 92.083 Wide4, 184.167 Closed, 276.25 Wide4, 368.333 none, 433.333 Closed,
        // 525.417 Wide4, 617.5 Closed, 709.583 Wide4, 801.667 none, 866.667 Medium, 1,014 Wide1, 1,235 none (+100 ms each); the same events at
        // due times and in 1 ms steps.
        foreach (var (suffix, step) in new[] { ("run-due", RunDue(1500)), ("step-1ms", Run(1500, 1)) })
            S($"C17-encoded-mouth-cues-{suffix}", "Estimated mouth cues at fractional offsets: an event at every change, at start + offset" + (suffix == "run-due" ? ", stepped at due times only" : ", stepped every millisecond"),
                Cr, ["RT §15.3", "RT §4.7", "RT §16.5"], Script(Rt(), Play("RestPose"), SpeakEncoded("Mama papa world", 1300), step));
    }
}
