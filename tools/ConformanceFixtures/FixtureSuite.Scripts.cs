using Map = System.Collections.Generic.SortedDictionary<string, object?>;

namespace CharacterRuntime.Conformance.Fixtures;

// Runtime fixtures C9–C14: command scripts on a manual clock. Rule references: RT = conformance/specifications/Runtime.md,
// ACS = conformance/specifications/ACS.md, ACS15 = conformance/specifications/ACS15.md.
public static partial class FixtureSuite
{
    static void S(string id, string title, string label, string[] rules, Map script) => Add(id, "script", title, label, rules, script);

    // ---------------------------------------------------------------- C9
    static void Branching()
    {
        foreach (long seed in new long[] { 0, 42, -1 })
        {
            string name = seed < 0 ? "minus-1" : seed.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Add($"C09-random-words-seed-{name}", "random", $"Random generator seed {seed}: state after seeding and four 32-bit words", Cr, ["RT §3"], O(("seed", seed), ("draws", L(0, 0, 0, 0))));
            Add($"C09-random-percent-seed-{name}", "random", $"Random generator seed {seed}: eight percent samples", Cr, ["RT §3"], O(("seed", seed), ("draws", L(100, 100, 100, 100, 100, 100, 100, 100))));
            Add($"C09-random-bounds-seed-{name}", "random", $"Random generator seed {seed}: bounded integers 1, 2, 3, 7, 10, 100, 1000, 2^31-1 in sequence", Cr, ["RT §3"],
                O(("seed", seed), ("draws", L(1, 2, 3, 7, 10, 100, 1000, 2147483647))));
        }
        void Sampled(string id, string title, string animation, int[] samples, string label = Native)
            => S(id, title, label, ["RT §5"], Script(Agent("behavior", samples: samples), Play(animation), RunUntilIdle(100)));
        void Seeded(string id, string title, string character, string animation, long seed, string label = Mixed)
            => S(id, title, label, ["RT §5", "RT §3"], Script(Agent(character, seed: seed), Play(animation), RunUntilIdle(100, 5000), StopAll()));
        Sampled("C09-first-weight-zero-sample-00", "Records 3:0, 2:60 — sample 0 takes the second record (no first-weight gate)", "BranchFirstZero", [0]);
        Sampled("C09-first-weight-zero-sample-59", "Records 3:0, 2:60 — sample 59 takes the second record", "BranchFirstZero", [59]);
        Sampled("C09-first-weight-zero-sample-60", "Records 3:0, 2:60 — sample 60 continues with the next frame", "BranchFirstZero", [60]);
        Sampled("C09-zero-only-consumes-a-draw", "A frame whose only record is 0 % still draws once: the second sample decides the next frame", "BranchZeroOnly", [10, 80]);
        Sampled("C09-zero-only-then-branch", "The same animation with samples 80, 10: the second frame branches", "BranchZeroOnly", [80, 10]);
        Sampled("C09-sum-over-100-sample-69", "Records 2:70, 3:70 — sample 69 takes the first", "BranchSum", [69]);
        Sampled("C09-sum-over-100-sample-70", "Records 2:70, 3:70 — sample 70 takes the second (sums above 100 % are not normalized)", "BranchSum", [70]);
        Sampled("C09-sum-over-100-sample-99", "Records 2:70, 3:70 — sample 99 takes the second", "BranchSum", [99]);
        Sampled("C09-invalid-target-sample-39", "Records 2:40, 9:40, 3:40 — sample 39 takes frame 2", "BranchInvalid", [39]);
        Sampled("C09-invalid-target-sample-40", "Records 2:40, 9:40, 3:40 — sample 40 falls into the invalid record's interval: next frame", "BranchInvalid", [40]);
        Sampled("C09-invalid-target-sample-79", "Records 2:40, 9:40, 3:40 — sample 79 is still the invalid record's interval", "BranchInvalid", [79]);
        Sampled("C09-invalid-target-sample-80", "Records 2:40, 9:40, 3:40 — sample 80 takes frame 3 (later records keep their intervals)", "BranchInvalid", [80]);
        Sampled("C09-duplicate-target-sample-59", "Records 2:30, 2:30, 3:20 — duplicate targets add up", "BranchDup", [59]);
        Sampled("C09-duplicate-target-sample-60", "Records 2:30, 2:30, 3:20 — sample 60 takes frame 3", "BranchDup", [60]);
        Sampled("C09-duplicate-target-sample-80", "Records 2:30, 2:30, 3:20 — sample 80 continues with the next frame", "BranchDup", [80]);
        Sampled("C09-backward-branch", "A backward branch (samples 10, 90: once back, then on)", "BranchBack", [10, 90]);
        Sampled("C09-branch-from-last-frame", "A branch from the final frame (samples 49, 50: once back, then the animation ends)", "BranchLast", [49, 50]);
        Sampled("C09-zero-duration-frame-branches", "A zero-duration image-less frame is processed: its branch is taken (sample 10)", "BranchZeroDur", [10]);
        Sampled("C09-zero-duration-frame-sequential", "The same frame with sample 90 continues with the next frame", "BranchZeroDur", [90]);
        Seeded("C09-seeded-backward-seed-0", "Seed 0: draws 5, 61 on a 50 % backward branch", "behavior", "BranchBack", 0);
        Seeded("C09-seeded-backward-seed-42", "Seed 42: draws 14, 88 on a 50 % backward branch", "behavior", "BranchBack", 42);
        Seeded("C09-seeded-baseline-branchy-seed-7", "The baseline character's Branchy animation with seed 7", "baseline", "Branchy", 7);
        Seeded("C09-seeded-baseline-looping-seed-3", "A 70 % loop with seed 3", "baseline", "Looping", 3);
        Seeded("C09-seeded-acs15-branches", "ACS 1.5 branches (Idle: 2:40, 0:30) with seed 5 through the same rule", "acs15-fixture131", "Idle", 5, Cr);
    }

    // ---------------------------------------------------------------- C10
    static void Requests()
    {
        string[] rl = ["RT §4.1", "RT §4.2"];
        Map Rt(bool visible = true, long seed = 0, bool? balloon = null, string id = "a", bool soundEffects = true, int x = 0, int y = 0, object? idle = null)
            => Agent("runtime", id, seed, visible, idle, balloon: balloon, soundEffects: soundEffects, x: x, y: y);

        S("C10-queue-fifo", "Three Play requests run in submission order, each from its own frame 0", Mixed, rl, Script(Rt(), Play("Greet"), Play("Wave"), Play("Chime"), RunUntilIdle(50)));
        S("C10-all-kinds-one-queue", "Show, Play, MoveTo, GestureAt, Think and Hide share one FIFO queue", Mixed, rl,
            Script(Rt(visible: false, balloon: true), Show(), Play("Greet"), MoveTo(100, 0, 200), GestureAt(-50, 10), Think("Hi there"), Hide(), RunUntilIdle(100)));
        S("C10-unknown-animation-fails-at-submission", "An unknown animation fails its request at once; the queue continues", Cr, ["RT §4.2"],
            Script(Rt(), Play("Greet"), Play("Nope"), Play("Wave"), RunUntilIdle(100)));
        S("C10-animation-name-case", "Animation names match without regard to case", Fact, ["RT §4.2"], Script(Rt(), Play("GREET"), Play("wave"), RunUntilIdle(100)));
        S("C10-effect-duration-extends-completion", "A request completes only when its sound effect's nominal duration has passed (250 ms clip on a 200 ms animation)", Cr, ["RT §9"],
            Script(Rt(), Play("Chime"), Play("Wave"), RunUntilIdle(50)));
        S("C10-effects-off-no-extension", "With sound effects off the animation's own duration decides", Cr, ["RT §9"], Script(Rt(soundEffects: false), Play("Chime"), Play("Wave"), RunUntilIdle(50)));
        S("C10-cancel-queued", "Cancelling a queued request removes it; a second cancel returns false", Mixed, ["RT §4.2"],
            Script(Rt(), Play("Greet"), Play("Wave"), Play("Chime"), Cancel(2), Cancel(2), RunUntilIdle(50)));
        S("C10-cancel-running-keeps-frame", "A stopped request completes at once, its frame stays, and its exit path plays inside the next animation request", Native, ["RT §4.2", "RT §6"],
            Script(Rt(), Play("Forever"), Advance(250), Cancel(1), Run(300, 100), Play("Greet"), RunUntilIdle(50)));
        S("C10-interrupt-cancels-queue", "An interrupting request cancels the running request and the whole queue (Interrupted)", Mixed, ["RT §4.2"],
            Script(Rt(), Play("Greet"), Play("Wave"), Play("Chime"), Advance(150), Play("Forever", interrupt: true), Run(300, 50), StopAll(), Advance(0)));
        S("C10-wait-own-queue", "Wait on an earlier request of the same agent completes when that request ends", Cr, ["RT §4.4"],
            Script(Rt(), Play("Greet"), Wait(1), Play("Wave"), RunUntilIdle(50)));
        S("C10-wait-already-terminal", "Wait on a terminal request completes at once", Cr, ["RT §4.4"], Script(Rt(), Play("Greet"), RunUntilIdle(50), Wait(1), Play("Wave"), RunUntilIdle(50)));
        S("C10-wait-cross-agent", "Agent b waits for a request of agent a (a is advanced first: the wait ends in the same tick)", Mixed, ["RT §4.4", "RT §17.2"],
            Script(L(Rt(id: "a"), Rt(id: "b", x: 100)), Play("Greet", agent: "a"), Wait(1, "a", agent: "b"), Play("Wave", agent: "b"), RunUntilIdle(100)));
        S("C10-wait-cross-agent-reverse-order", "Agent a waits for a request of agent b, which is advanced after it: the end is seen one tick later, at its logical time", Cr, ["RT §4.4", "RT §17.2"],
            Script(L(Rt(id: "a"), Rt(id: "b", x: 100)), Play("Greet", agent: "b"), Wait(1, "b", agent: "a"), Play("Wave", agent: "a"), RunUntilIdle(100)));
        S("C10-wait-released-by-unload", "Unloading an agent cancels its requests (Disposed) and releases another agent's wait", Mixed, ["RT §4.4", "RT §17.2"],
            Script(L(Rt(id: "a"), Rt(id: "b", x: 100)), Play("Forever", agent: "b"), Wait(1, "b", agent: "a"), Play("Wave", agent: "a"), Run(500, 100), Simple("unload", "b"), RunUntilIdle(100)));
        S("C10-two-agents-independent", "Two agents with different seeds run independently on one clock, advanced in the order they were added", Cr, ["RT §17.1", "RT §17.2"],
            Script(L(Rt(id: "a", seed: 1), Rt(id: "b", seed: 2, x: 100)), PlayState("Greetings", "a"), PlayState("Greetings", "b"), Play("Chime", agent: "b"), RunUntilIdle(100)));
        S("C10-request-without-animation-keeps-frame", "Think has no animation: the shown frame stays", Native, ["RT §4.1", "RT §7"],
            Script(Rt(), Play("Greet"), Think("Hm"), RunUntilIdle(100)));
        S("C10-state-request-superseded", "A state request that would start while later requests are queued is skipped", Cr, ["RT §4.3"],
            Script(Rt(), Play("Greet"), PlayState("Greetings"), Play("Wave"), RunUntilIdle(100)));
        S("C10-state-request-preempted", "A running state request is preempted by any later request, through its exit path", Cr, ["RT §4.3"],
            Script(Rt(), PlayState("Speaking"), Advance(250), Play("Greet"), RunUntilIdle(50)));
        S("C10-stopall-default-keeps-show", "StopAll() stops everything except Show and Hide", Cr, ["RT §4.2"],
            Script(Rt(visible: false), Show(), Play("Greet"), Think("x"), Advance(50), StopAll(), RunUntilIdle(50)));
        S("C10-stopall-all-stops-show", "StopAll(All) also stops a running Show: the character stays visible", Mixed, ["RT §4.2", "RT §10"],
            Script(Rt(visible: false), Show(), Play("Greet"), Advance(50), StopAll("all"), RunUntilIdle(50)));
        S("C10-stopall-kind-mask", "StopAll with a kind mask stops only those kinds", Cr, ["RT §4.2"],
            Script(Rt(), Play("Greet"), Think("x"), Play("Wave"), MoveTo(10, 0), Advance(50), StopAll(L("play", "move")), RunUntilIdle(50)));
        S("C10-reset-immediate", "Reset cancels everything at once: no exit path, the pending return and the presented frame are forgotten", Cr, ["RT §4.2"],
            Script(Rt(), Play("Forever"), Play("Wave"), Advance(150), Simple("reset"), Advance(100), Play("Greet"), RunUntilIdle(100)));
        S("C10-show-when-visible-completes-at-submission", "Work due at submission time completes inside the call (Show on a visible agent)", Cr, ["RT §4.2", "RT §10"],
            Script(Rt(), Show(), Advance(0), Play("Greet"), RunUntilIdle(100)));
        S("C10-play-while-hidden", "A hidden agent processes requests normally; nothing is presented", Cr, ["RT §10"], Script(Rt(visible: false), Play("Chime"), RunUntilIdle(100)));

        // Presentation state machine (RT §4): the frame presented after natural completion.
        foreach (var (name, what) in new[] { ("RG", "the last timed frame"), ("REmpty", "nothing (a timed image-less frame presents nothing)"), ("RG0", "the zero-duration frame with images"),
            ("REmpty0", "unchanged by a zero-duration image-less frame"), ("REmptyEmpty0", "nothing: no backward search for an earlier image"), ("REmptyC0", "the zero-duration frame with images after an empty frame"),
            ("RSkipGBEmpty0", "the last REACHED image (a branch skipped the later frames)"), ("RSkipGBEmpty", "nothing after a reached timed image-less frame"), ("RSkipGEmptyY0", "the reached zero-duration frame with images"),
            ("AllZero", "the last zero-duration frame with images of an animation without timed frames"), ("FirstEmpty", "the timed frame after an image-less first frame") })
            S("C10-present-" + name.ToLowerInvariant(), $"Presentation after {name}: {what}", name is "AllZero" or "FirstEmpty" ? Cr : Native, ["RT §7"],
                Script(Agent("behavior"), Play(name), RunUntilIdle(50), Advance(200)));

        // Movement and gestures (RT §13.2, §13.3).
        string[] mh = ["RT §13.2"];
        S("C10-move-right", "MoveTo: duration = distance ÷ speed; moving toward the screen's right plays MovingLeft, held until arrival, then leaves through its exit branch", Cr, mh,
            Script(Rt(), MoveTo(200, 0, 400), RunUntilIdle(100)));
        S("C10-move-directions", "Left, down and up moves choose MovingRight, MovingDown, MovingUp; a diagonal tie is horizontal", Cr, mh,
            Script(Rt(x: 100, y: 100), MoveTo(0, 100, 1000), MoveTo(0, 200, 1000), MoveTo(0, 100, 1000), MoveTo(100, 200, 1000), RunUntilIdle(50)));
        S("C10-move-instant", "Speed 0, zero distance and a hidden agent move instantly without an animation", Cr, mh,
            Script(L(Rt(id: "a"), Rt(id: "b", visible: false, x: 50)), MoveTo(30, 40, 0, "a"), MoveTo(30, 40, 400, "a"), MoveTo(90, 10, 400, "b"), RunUntilIdle(50)));
        S("C10-move-default-speed", "The default speed is 400 units per second", Cr, mh, Script(Rt(), MoveTo(0, 80), RunUntilIdle(50)));
        S("C10-move-cancelled-midway", "A cancelled move leaves the position where it was", Cr, mh, Script(Rt(), MoveTo(200, 0, 400), Advance(200), Cancel(1), Advance(100)));
        S("C10-move-set-position", "SetPosition during a move: the move continues from there for the remaining time", Cr, mh,
            Script(Rt(), MoveTo(200, 0, 400), Advance(200), Op("setPosition", null, ("x", 0), ("y", 100)), RunUntilIdle(100)));
        S("C10-move-without-state", "Without a Moving state the move happens without an animation", Cr, mh, Script(Agent("runtime-nostates"), Play("Greet"), MoveTo(100, 0, 500), RunUntilIdle(100)));
        S("C10-gesture-directions", "GestureAt: direction from the character's centre, mirrored (a point on the screen's left is the character's right); the centre itself has no direction", Cr, ["RT §13.3"],
            Script(Rt(), GestureAt(-100, 10), GestureAt(100, 10), GestureAt(12, -100), GestureAt(12, 100), GestureAt(12, 10), GestureAt(50, 48), RunUntilIdle(100)));
        S("C10-gesture-spelling-fallback", "A character that spells its states Gesture<Direction> is found through the fallback", Cr, ["RT §13.3"],
            Script(Agent("runtime-gesture"), GestureAt(-100, 10), RunUntilIdle(100)));
        S("C10-gesture-hidden-or-missing", "A hidden agent or a character without the state completes GestureAt without an animation", Cr, ["RT §13.3"],
            Script(L(Rt(id: "a", visible: false), Agent("runtime-nostates", "b")), GestureAt(-100, 10, "a"), GestureAt(-100, 10, "b"), RunUntilIdle(100)));

        // Sound effects.
        S("C10-sound-cue", "A frame with a sound raises a sound cue and starts the clip at offset 0", Cr, ["RT §9"], Script(Rt(), Play("Chime"), RunUntilIdle(50)));
        S("C10-sound-three-codecs", "PCM, Microsoft ADPCM and IMA ADPCM effects: one voice, a new cue replaces the sounding clip", Cr, ["RT §9", "ACS §9"],
            Script(Agent("baseline"), Play("Sounds"), RunUntilIdle(50)));
        S("C10-sound-cancel-stops-clip", "Cancelling the request that started an effect stops the clip", Cr, ["RT §9"], Script(Rt(), Play("Chime"), Advance(100), Cancel(1), Advance(100)));

        // ACS 1.5 through the same runtime.
        S("C10-acs15-play", "An ACS 1.5 character plays through the same queue; its explicit return name is a named return", Cr, ["ACS15 §6", "RT §6"],
            Script(Agent("acs15-fixture131", seed: 2), Play("Show"), Play("Idle"), Play("Hide"), RunUntilIdle(50, 10000), StopAll()));
        S("C10-acs15-unavailable-animation", "A damaged ACS 1.5 animation fails its request with unavailable-animation; intact ones play", Cr, ["ACS15 §7", "RT §4.2"],
            Script(Agent("acs15-damaged131"), Play("Show"), Play("Fine"), Play("Move"), Play("Fine"), RunUntilIdle(50)));
    }

    // ---------------------------------------------------------------- C11
    static void ExitsAndReturns()
    {
        string[] rt = ["RT §6"];
        Map Bh(int[]? samples = null, long seed = 0) => Agent("behavior", samples: samples, seed: seed);
        // Stop at 250 ms (inside the 500 ms first frame), wait, then play RG: the exit path plays inside that request.
        void Stopped(string id, string title, string animation, string label = Native, int[]? samples = null, string then = "RG")
            => S(id, title, label, rt, Script(Bh(samples), Play(animation), Advance(250), Cancel(1), Advance(250), Play(then), RunUntilIdle(50)));
        Stopped("C11-exit-jump", "Exit target N jumps: frame 0 → 2 → 3, then the path ends at −1", "ExitJump");
        Stopped("C11-exit-minus2-sequential-then-branch", "Exit −2 continues with the next frame; a −2 frame with a 100 % record follows it (one draw)", "ExitMinus2", samples: [0]);
        Stopped("C11-exit-minus2-branch-taken", "Exit −2 with a 50 % record: sample 10 takes the branch", "ExitMinus2Branch", samples: [10]);
        Stopped("C11-exit-minus2-branch-not-taken", "Exit −2 with a 50 % record: sample 90 continues with the next frame", "ExitMinus2Branch", samples: [90]);
        Stopped("C11-exit-below-minus2", "Exit −3 ends the path like −1", "ExitBelow");
        Stopped("C11-exit-out-of-range", "An exit target outside the animation ends the path", "ExitOut");
        Stopped("C11-exit-cycle-self", "An exit cycle 1 → 1 ends at the first repeated frame with an exit-cycle record", "ExitCycle1", Cr);
        Stopped("C11-exit-cycle-two-frames", "An exit cycle 1 → 2 → 1 ends at the first repeated frame", "ExitCycle2", Cr);
        S("C11-interrupt-exit", "Interrupt: the new request starts through the interrupted frame's exit path", Native, rt,
            Script(Bh(), Play("ExitJump"), Play("REmpty"), Advance(250), Play("RG", interrupt: true), RunUntilIdle(50)));
        S("C11-exit-kept-by-request-without-animation", "A request without an animation (Think) leaves the exit path pending for the next animation request", Native, rt,
            Script(Bh(), Play("ExitJump"), Advance(250), Cancel(1), Think("wait"), Play("RG"), RunUntilIdle(50)));
        S("C11-exit-consumed-by-hide", "Hide with a Hiding animation consumes the exit path: exit frames first, then the Hiding animation", Native, rt,
            Script(Bh(), Play("ExitJump"), Advance(250), Cancel(1), Hide(), RunUntilIdle(50)));
        S("C11-exit-kept-by-fast-hide", "A fast Hide has no animation: the exit path stays pending and plays inside the next Play (while hidden)", Native, rt,
            Script(Bh(), Play("ExitJump"), Advance(250), Cancel(1), Hide(fast: true), Advance(100), Play("RG"), RunUntilIdle(50)));
        S("C11-stop-during-exit-path", "Stopping the request that is playing exit frames keeps the path pending, continued from the interrupted frame's own exit value", Native, rt,
            Script(Bh(), Play("ExitChain"), Advance(250), Cancel(1), Play("RG"), Advance(100), Cancel(2), Advance(100), Play("REmpty"), RunUntilIdle(50)));
        S("C11-stop-drops-named-return", "Stop drops the pending named return: only the exit path plays", Native, rt,
            Script(Bh(), Play("Ret0"), Advance(100), Cancel(1), Play("RG"), RunUntilIdle(50)));
        S("C11-named-return", "After natural completion ReturnType 0 plays its named return from frame 0 inside the next animation request; returns do not chain", Native, rt,
            Script(Bh(), Play("Ret0"), RunUntilIdle(50), Advance(200), Play("RG"), RunUntilIdle(50), Play("REmpty"), RunUntilIdle(50)));
        S("C11-named-return-missing", "A named return that does not exist is skipped with a return-skipped record; the request is not failed", Mixed, rt,
            Script(Bh(), Play("RetMissing"), Play("RG"), RunUntilIdle(50)));
        S("C11-named-return-self", "A return that names its own animation plays once", Native, rt, Script(Bh(), Play("RetSelf"), Play("RG"), Play("REmpty"), RunUntilIdle(50)));
        S("C11-return-type-1-plays-nothing", "ReturnType 1 leaves nothing pending after natural completion", Native, rt, Script(Bh(), Play("Ret1"), Play("RG"), RunUntilIdle(50)));
        S("C11-return-type-1-stopped-uses-exit", "A stopped ReturnType 1 animation leaves through its exit path like any other", Native, rt,
            Script(Bh(), Play("Ret1"), Advance(50), Cancel(1), Play("RG"), RunUntilIdle(50)));
        S("C11-return-kept-by-think", "Think does not consume a pending named return", Native, rt, Script(Bh(), Play("Ret0"), Think("hm"), Play("RG"), RunUntilIdle(50)));
        S("C11-return-consumed-by-state-request", "A state request plays the pending named return first", Cr, rt, Script(Bh(), Play("Ret0"), RunUntilIdle(50), PlayState("Hiding"), RunUntilIdle(50)));
        S("C11-failed-request-keeps-return", "A request that fails leaves the pending named return for the next animation request", Cr, rt,
            Script(Bh(), Play("Ret0"), RunUntilIdle(50), Play("Nope"), Play("RG"), RunUntilIdle(50)));
        S("C11-release-exit", "A held Speaking animation leaves through its explicit exit target when the speech ends (release-exit)", Cr, ["RT §4.1", "RT §6"],
            Script(Agent("runtime"), Play("Greet"), Speak("Hi"), RunUntilIdle(50)));
    }

    // ---------------------------------------------------------------- C12
    static void States()
    {
        string[] si = ["RT §10"];
        Map Rt(bool visible = true, long seed = 0, object? idle = null, string id = "a") => Agent("runtime", id, seed, visible, idle);
        S("C12-state-single", "PlayState plays the state's only animation; state names match without regard to case", Cr, ["RT §11"], Script(Rt(), PlayState("hiding"), RunUntilIdle(100)));
        for (int seed = 0; seed < 4; seed++)
            S($"C12-state-random-seed-{seed}", $"A state with two usable animations (and one missing): each start draws NextInt(2) (seed {seed}); state requests preempt each other", Cr, ["RT §11", "RT §3"],
                Script(Rt(seed: seed), PlayState("Greetings"), PlayState("Greetings"), PlayState("Greetings"), RunUntilIdle(100)));
        S("C12-state-three-seeded", "A state with three usable animations: draws of NextInt(3) with seed 9, each chosen when its request starts", Cr, ["RT §11"],
            Script(Agent("behavior", seed: 9), PlayState("Multi"), RunUntilIdle(100), PlayState("Multi"), RunUntilIdle(100), PlayState("Multi"), RunUntilIdle(100)));
        S("C12-state-unknown", "An unknown state fails at submission (unknown-state)", Cr, ["RT §11", "RT §4.2"], Script(Rt(), PlayState("Dancing"), Play("Greet"), RunUntilIdle(100)));
        S("C12-state-name-lookup-first-match", "A state name is looked up without regard to case: the first matching state in file order is used", Cr, ["RT §11", "ACS §3"],
            Script(Agent("state-case"), PlayState("greeting"), RunUntilIdle(100)));
        S("C10-layer-error-fails-request", "An animation with a layer image that is refused (not merely undecodable) fails its request with the code resource", Cr, ["RT §4.2", "RT §8"],
            Script(O(("id", "a"), ("character", "baseline"), ("seed", 0), ("visible", true), ("mutations", L(U16(Parsed("baseline").Images[1].Block.Offset + 1, 2049)))), Play("Layers"), Play("NamedReturn"), RunUntilIdle(100)));
        S("C12-state-unusable", "A state without a usable animation fails at submission (state-unusable)", Cr, ["RT §11", "RT §4.2"],
            Script(Agent("behavior"), PlayState("BadState"), PlayState("EmptyState"), Play("RG"), RunUntilIdle(100)));

        S("C12-show-hide-animated", "Show plays the Showing animation (Showing → Visible); Hide plays the Hiding animation (Hiding → Hidden)", Mixed, si,
            Script(Rt(visible: false), Show(), Hide(), RunUntilIdle(50)));
        S("C12-show-visible-hide-hidden", "Show on a visible and Hide on a hidden agent complete at once without an animation", Cr, si,
            Script(L(Rt(id: "a"), Rt(id: "b", visible: false)), Play("Greet", agent: "a"), Show(agent: "a"), Hide(agent: "b"), RunUntilIdle(50)));
        S("C12-show-fast-resting-zero-duration", "Fast Show presents the Showing animation's resting image (here its zero-duration last frame) without playing it", Native, ["RT §10", "RT §7"],
            Script(Agent("behavior", visible: false), Show(fast: true), Advance(100)));
        S("C12-show-fast-resting-timed", "Fast Show presents the last timed frame of the Showing animation; no timed frame events, no random draw", Native, ["RT §10", "RT §7"],
            Script(Rt(visible: false), Show(fast: true), Advance(100)));
        S("C12-show-fast-keeps-nothing-queued", "A fast Hide hides at once", Cr, si, Script(Rt(), Play("Greet"), Hide(fast: true), RunUntilIdle(50)));
        S("C12-show-without-state", "Show without a Showing state: visible at once, nothing presented until an animation draws", Native, si,
            Script(Agent("runtime-nostates", visible: false), Play("Greet"), Show(), RunUntilIdle(50), Advance(100), Play("Wave"), RunUntilIdle(50)));
        S("C12-show-state-missing-animation", "A Showing state that names a missing animation never blocks Show: visible, nothing presented", Native, si,
            Script(Agent("show-missing", visible: false), Show(), Advance(100), Play("Greet"), RunUntilIdle(50), Hide(), RunUntilIdle(50)));
        S("C12-show-state-empty-animation", "A Showing animation with zero frames never blocks Show", Native, si,
            Script(Agent("show-empty", visible: false), Show(), Advance(100), Play("Greet"), RunUntilIdle(50), Hide(), RunUntilIdle(50)));
        S("C12-show-cancelled-after-it-began", "A Show cancelled after it began leaves the character visible; a cancelled Hide did not happen", Cr, si,
            Script(L(Rt(id: "a", visible: false), Rt(id: "b")), Show(agent: "a"), Hide(agent: "b"), Advance(50), Cancel(1, "a"), Cancel(1, "b"), Advance(100)));
        S("C12-show-repeated-fifo", "Repeated Show and Hide are FIFO; each observes the visibility when it starts", Cr, si,
            Script(Rt(visible: false), Show(), Show(), Hide(), Hide(), Show(fast: true), RunUntilIdle(50)));

        string[] idle = ["RT §12"];
        S("C12-idle-default-timing", "First idle 4,000 ms after the last request, the next 4,000 ms after the previous idle animation ends", Native, idle,
            Script(Rt(seed: 1, idle: true), Play("Greet"), Run(13_000, 500)));
        S("C12-idle-levels", "Level 2 after two completed idle animations, level 3 after two more, level 3 persists (options 1,000 / 500 / 2)", Mixed, idle,
            Script(Rt(seed: 4, idle: O(("firstDelayMs", 1000), ("intervalMs", 500), ("plays", 2))), Run(5000, 250)));
        S("C12-idle-reset-by-request", "Any non-idle request resets the progression to level 1 and restarts the delay", Native, idle,
            Script(Rt(seed: 4, idle: O(("firstDelayMs", 1000), ("intervalMs", 500), ("plays", 1))), Run(2000, 250), Play("Greet"), Run(2000, 250)));
        S("C12-idle-not-while-hidden", "No idle while hidden; after Show completes the delay starts", Mixed, idle,
            Script(Rt(visible: false, idle: O(("firstDelayMs", 1000), ("intervalMs", 500), ("plays", 5))), Run(1500, 500), Show(), Run(2000, 250)));
        S("C12-idle-preempted-by-request", "A running idle animation is preempted by a request", Cr, ["RT §12", "RT §4.3"],
            Script(Rt(idle: O(("firstDelayMs", 1000), ("intervalMs", 500), ("plays", 5))), Advance(1050), Play("Greet"), RunUntilIdle(50), Advance(100)));
        S("C12-idle-enabled-later", "Enabling idle later starts the delay then", Cr, idle,
            Script(Agent("runtime", idle: null), Run(1000, 500), Op("set", null, ("idle", true)), Run(5000, 500)));
        S("C12-idle-without-states", "A character without idle states never idles", Cr, idle, Script(Agent("runtime-nostates", idle: true), Run(9000, 1000)));
    }

    // ---------------------------------------------------------------- C10 (speech and balloons)
    static void Speech()
    {
        string[] sp = ["RT §16.1", "RT §15.1", "RT §14.1"];
        Map Rt(bool provider = false, bool? enabled = null, bool setEnabled = false, bool? balloon = true, bool visible = true, string id = "a", int x = 0)
            => Agent("runtime", id, visible: visible, speechProvider: provider, speechEnabled: enabled, setSpeechEnabled: setEnabled, balloon: balloon, x: x);
        var words2 = L(L(0, 0, 5), L(300, 6, 5));
        var visemes = L(L(0, 2), L(100, 5), L(200, null), L(300, 6), L(400, 1), L(500, null));

        S("C10-speak-no-provider", "Speak without a provider: reading-time pacing, approximate lip-sync, a speech-audio error record, no audio", Cr, sp,
            Script(Rt(), Play("RestPose"), Speak("Hello world"), RunUntilIdle(50), Advance(1600)));
        S("C10-speak-provider-visemes", "Provider speech with word marks, mouth cues and audio on a frame with mouth overlays: no Speaking animation", Cr, sp,
            Script(Rt(provider: true, enabled: true), Play("RestPose"), Speak("Hello world", Speech(600, words2, visemes, audio: true)), RunUntilIdle(50), Advance(1600)));
        S("C10-speak-speaking-state", "The shown frame has no mouth overlays: the Speaking state animation is held until the speech ends", Mixed, sp,
            Script(Rt(provider: true, enabled: true), Play("Greet"), Speak("Hello world", Speech(600, words2, visemes, audio: true)), RunUntilIdle(50), Advance(1600)));
        S("C10-speak-style-default-silent", "SpeechEnabled unset follows the character's Style: no TTS bit → the provider is not used and a speech-audio error is recorded", Cr, ["RT §16.2", "RT §16.1"],
            Script(Rt(provider: true), Play("RestPose"), Speak("Hello world"), RunUntilIdle(50)));
        S("C10-speak-disabled-explicitly", "SpeechEnabled = false: paced without audio and without an error record", Cr, ["RT §16.2"],
            Script(Rt(provider: true, enabled: false), Play("RestPose"), Speak("Hello world"), RunUntilIdle(50)));
        S("C10-speak-provider-failure", "A provider failure is not a request failure: the speech is paced without audio and a speech error is recorded", Cr, ["RT §16.1"],
            Script(Rt(provider: true, enabled: true), Play("RestPose"), Speak("Hello world", Speech(600, fail: true)), RunUntilIdle(50)));
        S("C10-speak-synthesis-ready-while-queued", "Synthesis starts at submission and may finish while the request waits in the queue", Cr, ["RT §16.1"],
            Script(Rt(provider: true, enabled: true), Play("Greet"), Speak("Hello world", Speech(400, words2, deferred: true)), Advance(100), Simple("speechReady"), RunUntilIdle(50)));
        S("C10-speak-synthesis-late", "Synthesis that finishes after the request's turn: the speech starts when it is ready, no earlier than processed time", Cr, ["RT §16.1"],
            Script(Rt(provider: true, enabled: true), Play("RestPose"), Speak("Hello world", Speech(400, words2, deferred: true)), Advance(300), Simple("speechReady"), RunUntilIdle(100)));
        S("C10-speak-recorded-cues", "Recorded speech with audio, word marks and mouth cues (lip-sync source: recorded cues)", Cr, sp,
            Script(Rt(), Play("RestPose"), Speak("Hello world", Speech(600, words2, visemes, audio: true), recorded: true), RunUntilIdle(50)));
        S("C10-speak-recorded-without-timing", "Recorded audio without cues: the words are not revealed by marks and the mouth is approximated from the spelling", Cr, sp,
            Script(Rt(), Play("RestPose"), Speak("Mama papa", Speech(1600, audio: true), recorded: true), RunUntilIdle(50)));
        S("C10-speak-phonemes", "Provider phonemes are mapped through the SAPI 5 viseme classes", Cr, ["RT §15.2"],
            Script(Rt(provider: true, enabled: true), Play("RestPose"),
                Speak("Hello", Speech(600, L(L(0, 0, 5)), phonemes: L(L(0, 100, "h"), L(100, 100, "ɛ"), L(200, 100, "l"), L(300, 200, "oʊ"), L(500, 50, "m"), L(550, 50, "_")))), RunUntilIdle(50)));
        S("C10-speak-hidden", "A hidden agent speaks: audio and events, no balloon, no animation", Cr, ["RT §14.1"],
            Script(Rt(provider: true, enabled: true, visible: false), Speak("Hello world", Speech(600, words2, visemes, audio: true)), RunUntilIdle(50)));
        S("C10-speak-cancelled", "Cancel during speech: the audio stops, the mouth is restored and the balloon closes at once", Cr, ["RT §14.1", "RT §14.4"],
            Script(Rt(provider: true, enabled: true), Play("RestPose"), Speak("Hello world", Speech(600, words2, visemes, audio: true)), Advance(250), Cancel(2), Advance(100)));
        S("C10-speak-interrupt", "Speak with the interrupt option cancels the running animation and the queue", Cr, ["RT §4.2"],
            Script(Rt(), Play("Forever"), Play("Wave"), Advance(150), Speak("Stop", interrupt: true), RunUntilIdle(50)));
        S("C10-speak-two-agents-overlap", "Two agents speak at the same time (independent speech streams)", Cr, ["RT §16.1", "RT §17.1"],
            Script(L(Rt(provider: true, enabled: true, id: "a"), Rt(provider: true, enabled: true, id: "b", x: 100)), Play("RestPose", agent: "a"), Play("RestPose", agent: "b"),
                Speak("Hello world", Speech(600, words2, visemes, audio: true), agent: "a"), Speak("Hello world", Speech(400, words2, audio: true), agent: "b"), RunUntilIdle(50)));
        S("C10-speak-balloon-off-for-call", "SpeakOptions.Balloon = false: speech without a balloon", Cr, ["RT §14.1"],
            Script(Rt(provider: true, enabled: true), Play("RestPose"), Speak("Hello world", Speech(600, words2), balloon: false), RunUntilIdle(50)));
        S("C10-speak-approximate-diacritics", "Approximate lip-sync and pacing count text elements; Czech letters map to their base vowels", Cr, ["RT §15.2", "RT §14.1"],
            Script(Rt(), Play("RestPose"), Speak("Žluťoučký kůň úpěl"), RunUntilIdle(50)));

        S("C10-think-pacing-autohide", "Think: thought balloon, words revealed by reading-time pacing, at least 1,200 ms, hidden 1,500 ms after completion", Mixed, ["RT §14.1", "RT §14.4"],
            Script(Rt(), Play("Greet"), Think("One two three four five"), RunUntilIdle(50), Run(1600, 100)));
        S("C10-think-short-minimum", "A short Think lasts the minimum 1,200 ms", Cr, ["RT §14.1"], Script(Rt(), Think("Hm"), RunUntilIdle(100), Run(1600, 400)));
        S("C10-think-balloon-disabled", "With balloons off Think is paced and shows nothing", Cr, ["RT §14.1"], Script(Rt(balloon: false), Think("One two"), RunUntilIdle(100)));
        S("C10-think-cancelled-closes-balloon", "A cancelled Think closes its balloon at once", Cr, ["RT §14.4"], Script(Rt(), Think("One two three"), Advance(300), Cancel(1), Advance(100)));
        S("C10-balloon-replaced-by-next", "A new Speak or Think replaces the balloon of the previous one before its hide delay", Cr, ["RT §14.3"],
            Script(Rt(), Think("One two"), Think("Three four"), RunUntilIdle(100), Run(1600, 400)));
        S("C10-balloon-hidden-with-agent", "Hiding the agent closes the balloon", Cr, ["RT §14.4"], Script(Rt(), Think("One two"), Hide(fast: true), RunUntilIdle(100)));

        Map Meta(string character = "meta", string? voice = null, bool provider = true) => Agent(character, speechProvider: provider, voice: voice);
        S("C10-voice-by-language-and-gender", "The voice is chosen by the character's legacy TTS language and gender (Czech, male); the Style TTS bit enables speech", Cr, ["RT §16.2"],
            Script(Meta(), Play("RestPose"), Speak("Dobrý den", Speech(500, L(L(0, 0, 5), L(250, 6, 3)))), RunUntilIdle(50)));
        S("C10-voice-explicit", "An explicit voice id overrides the legacy metadata", Cr, ["RT §16.2"],
            Script(Meta(voice: "conformance-en-US-female"), Play("RestPose"), Speak("Hello", Speech(300, L(L(0, 0, 5)))), RunUntilIdle(50)));
        S("C10-voice-explicit-not-installed", "An explicit voice that is not installed falls back to the provider's first voice", Cr, ["RT §16.2"],
            Script(Meta(voice: "no-such-voice"), Play("RestPose"), Speak("Hello", Speech(300, L(L(0, 0, 5)))), RunUntilIdle(50)));
        S("C10-balloon-wrap-and-scroll", "A balloon of 2 lines × 12 characters: wrapping at whitespace, long words broken, the window scrolls with the revealed text", Cr, ["RT §14.2", "RT §14.3"],
            Script(Meta(provider: false), Play("RestPose"), Speak("Wrap these words extraordinarily well\nnew line"), RunUntilIdle(100), Run(1600, 400)));
        S("C10-balloon-no-autopace-no-autohide", "NoAutoPace: the whole text at once; NoAutoHide: the balloon stays until dismissed", Cr, ["RT §14.3", "RT §14.4"],
            Script(Meta("meta-nopace", provider: false), Play("RestPose"), Speak("All the words now"), RunUntilIdle(100), Run(2000, 500), Simple("dismissBalloon"), Advance(100)));
        S("C10-text-too-long-throws", "Text longer than 4,096 UTF-16 units is misuse: the call throws and submits nothing", Cr, ["RT §4.2", "RT §14.3"],
            Script(Rt(), Think(new string('a', 4097)), Think(new string('a', 4096)), Advance(0), StopAll(), Advance(0)));
    }

    // ---------------------------------------------------------------- C13
    static void Timing()
    {
        string[] cr = ["RT §2"];
        Map Rt(object? idle = null, bool provider = false, long seed = 0) => Agent("runtime", seed: seed, idle: idle, balloon: true, speechProvider: provider, speechEnabled: provider ? true : null);
        // The same script sampled with different host ticks: the typed events are identical (ConformanceSuiteTests compares them).
        foreach (int step in new[] { 10, 70, 250, 1000 })
            S($"C13-tick-{step:D4}", $"Host tick {step} ms: logical event times do not depend on the tick", Cr, cr,
                Script(Rt(), Play("Greet"), Play("Chime"), MoveTo(100, 0, 200), Think("Tick tock"), PlayState("Hiding"), GestureAt(-100, 10), Run(4000, step)));
        S("C13-pause-resume-animation", "Pause freezes logical time; resume shifts every pending deadline by the paused duration", Cr, cr,
            Script(Rt(), Play("Greet"), Play("Wave"), Advance(150), Simple("pause"), Advance(1000), Simple("resume"), RunUntilIdle(50)));
        S("C13-pause-resume-move", "A paused move resumes from where it was", Cr, cr,
            Script(Rt(), MoveTo(200, 0, 400), Advance(200), Simple("pause"), Advance(700), Simple("resume"), RunUntilIdle(100)));
        S("C13-pause-resume-speech", "Speech audio stops on pause and restarts at its offset on resume; words and mouth cues shift", Cr, ["RT §2", "RT §16.1"],
            Script(Rt(provider: true), Play("RestPose"),
                Speak("Hello world", Speech(600, L(L(0, 0, 5), L(300, 6, 5)), L(L(0, 2), L(200, null), L(300, 6), L(500, null)), audio: true)), Advance(250), Simple("pause"), Advance(500), Simple("resume"), RunUntilIdle(50)));
        S("C13-pause-balloon-hide-timer", "The balloon's hide timer pauses with the agent", Cr, ["RT §2", "RT §14.4"],
            Script(Rt(), Think("Hm"), Run(1300, 100), Simple("pause"), Advance(5000), Simple("resume"), Run(1600, 100)));
        S("C13-pause-idle-reference", "The idle reference shifts by the paused duration", Cr, ["RT §2", "RT §12"],
            Script(Rt(idle: O(("firstDelayMs", 1000), ("intervalMs", 500), ("plays", 5))), Advance(600), Simple("pause"), Advance(2000), Simple("resume"), Run(1500, 100)));
        S("C13-submit-while-paused", "A request submitted while paused starts at resume", Cr, cr,
            Script(Rt(), Simple("pause"), Play("Greet"), Advance(500), Simple("resume"), RunUntilIdle(50)));
        S("C13-late-sound-cue-within-catch-up", "A sound cue seen 200 ms late starts the clip at offset 200", Cr, cr, Script(Rt(), Play("Chime"), Advance(200), Advance(100)));
        S("C13-late-sound-cue-at-clip-end", "A cue seen exactly one clip length late (250 ms of a 250 ms clip) is skipped; completion is unchanged", Cr, ["RT §9"], Script(Rt(), Play("Chime"), Advance(250), Advance(0)));
        S("C13-late-sound-cue-skipped", "A sound cue seen more than 250 ms late is skipped; logical events are unchanged", Cr, cr, Script(Rt(), Play("Chime"), Advance(1000)));
        S("C13-large-gap-catch-up", "One 5-second tick over a looping animation: every frame at its logical time", Cr, cr, Script(Rt(), Play("Forever"), Advance(5000), StopAll(), Advance(0)));
        S("C13-large-gap-idle", "One 20-second tick: idle requests start at their exact logical due times", Mixed, ["RT §2", "RT §12"], Script(Rt(idle: true, seed: 3), Advance(20_000)));
        S("C13-speech-late-tick", "A speech ticked once after its end: every word and mouth event at its logical time; late audio is skipped", Cr, ["RT §2", "RT §16.1"],
            Script(Rt(provider: true), Play("RestPose"), Speak("Hello world", Speech(600, L(L(0, 0, 5), L(300, 6, 5)), L(L(0, 2), L(200, null), L(300, 6), L(500, null)), audio: true)), Advance(3000)));
    }

    // ---------------------------------------------------------------- C14
    static void Limits()
    {
        var plays = Enumerable.Range(0, 34).Select(_ => Play("Greet")).ToList();
        plays.Add(Play("Wave", interrupt: true)); plays.Add(RunUntilIdle(100));
        S("C14-queue-limit", "One running and 32 queued requests are accepted; the next fails with queue-limit; an interrupting request is not limited", Cr, ["RT §19", "RT §4.1"],
            Script(Agent("runtime"), plays.ToArray()));
        S("C14-update-limit", "An endless loop of zero-duration frames ends at the per-update limit of 2,048 steps: the request fails (update-limit) and the queue is cancelled", Cr, ["RT §19"],
            Script(Agent("behavior"), Play("RG"), Play("ZeroLoop"), Play("RG"), Advance(300), Play("REmpty"), RunUntilIdle(50)));
        S("C14-exit-path-limit", "A random exit loop ends after 256 exit transitions with an exit-cycle record", Cr, ["RT §6", "RT §19"],
            Script(Agent("behavior"), Play("ExitRandomLoop"), Advance(250), Cancel(1), Play("RG"), RunUntilIdle(1000)));
        S("C14-branch-count-above-3", "More than three branch records on a frame: the animation is refused (invalid-animation)", Cr, ["RT §5", "RT §19"],
            Script(Agent("behavior"), Play("Branch4"), Play("RG"), RunUntilIdle(100)));
        S("C14-return-type-above-2", "A return type above 2: the animation is refused (invalid-animation)", Cr, ["RT §6", "RT §19"],
            Script(Agent("behavior"), Play("Return3"), Play("RG"), RunUntilIdle(100)));
        S("C14-move-duration-cap", "A move is capped at 60,000 ms", Cr, ["RT §13.2", "RT §19"], Script(Agent("runtime-nostates"), MoveTo(1000, 0, 1), Advance(30_000), Advance(30_000), Advance(0)));
        S("C14-duplicate-animation-names-no-agent", "A character with two animations of the same name (ignoring case) cannot get an agent: the script result is an error", Cr, ["ACS §3"],
            Script(Agent("duplicate-animation"), Play("Wave"), RunUntilIdle(100)));
        var c = Parsed("baseline"); long header = c.Sections[0].Offset;
        Add("C14-character-size-over-policy", "parse", "A character frame wider than 2,048 pixels is refused when the character is opened (image-limit)", Cr, ["ACS §10"],
            O(("character", "baseline"), ("mutations", L(U16(header + 28, 2049)))));
        Add("C14-character-size-zero", "parse", "A character frame of width 0 is refused", Cr, ["ACS §10"], O(("character", "baseline"), ("mutations", L(U16(header + 28, 0)))));
        Add("C14-frame-count-over-block", "parse", "A frame count larger than the animation block", Cr, ["ACS §10"],
            O(("character", "baseline"), ("mutations", L(U16(c.Animations[0].SourceBlock!.Offset + 18 + 1 + 4, 60000)))));
    }
}
