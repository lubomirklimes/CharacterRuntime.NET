using static CharacterRuntime.Conformance.Canonical;
using Map = System.Collections.Generic.SortedDictionary<string, object?>;

namespace CharacterRuntime.Conformance.Fixtures.Script;

/// <summary>
/// Run scenarios added by the integration stage: the V-1 twins of CS §9.1 (cases 1, 3, 5, 8, 9, 10; a twin pair is a fixture that
/// queues the requests with runtime steps and one in which a script submits them at each end time), the specified cases 6 (V-10), 7 and
/// 11, the debugger freezing T, cancellation by the host and by <c>Stop</c>, a paused agent, script-owned characters, several
/// instances and host-call completion orders. Every key assertion was derived by hand from CS and RT before the scenario was first
/// run (frames 100 ms; <c>Greet</c> 3 frames, <c>Wave</c> 2, <c>Appear</c> 2, <c>Chime</c> 2 with a 250 ms sound on frame 0,
/// <c>Forever</c> loops on frame 0 and exits through frame 1).
/// </summary>
public static partial class ScriptScenarios
{
    /// <summary>The V-1 twin pairs (queued fixture id, script fixture id): their per-agent runtime events must be identical except the
    /// time and position of <c>request-queued</c> records (CF §15 "V-1 twins").</summary>
    public static IReadOnlyList<(string Queued, string Script)> Twins { get; } =
    [
        ("S10-v1-case1-queued", "S10-v1-case1-script"),
        ("S10-v1-case3-queued", "S10-v1-case3-script"),
        ("S10-v1-case4-queued", "S10-v1-case4-script"),
        ("S10-v1-case5-queued", "S10-v1-case5-script"),
        ("S10-v1-case8-queued", "S10-v1-case8-script"),
        ("S10-v1-case9-queued", "S10-v1-case9-script"),
        ("S10-v1-case10-queued", "S10-v1-case10-script"),
    ];

    static readonly string Empty = Src("""
        Version 1.0
        Public Sub Main()
        End Sub
        """);

    static Map Play(string animation, string agent = "a") => Step("play", ("agent", agent), ("animation", animation));
    static Map IdleAgent(string id) { var a = Agent(id); a["idle"] = true; return a; }

    static void Added(List<Scenario> list)
    {
        Twins1(list); Specified(list); Control(list); Owned(list); Instances(list); CallOrders(list); Review(list);
    }

    // ------------------------------------------------------------------ V-1 twins (CS §9.1)
    static void Twins1(List<Scenario> list)
    {
        // Case 4: named returns, on the runtime suite's behaviour character. Ret0 (return type 0, frames 300 + 100 ms) completes at 400
        // and stores its named return RetTarget (2 frames of 100 ms); the next animation request plays it first (cause named-return,
        // 400–600), then RG (2 frames, 600–800). Returns do not chain (RetTarget's own return is not played).
        string named = Src("""
            Version 1.0
            Dim A As Character
            Public Sub Main()
                Set A = HostCharacter("a")
                A.Play "Ret0"
                A.Play "RG"
            End Sub
            """);
        Map Behavior(Map input) { input["agents"] = List(BehaviorAgent("a")); return input; }
        list.Add(new("S10-v1-case4-queued", "V-1 case 4, queued twin: Ret0 and RG queued together on the behaviour character", ["CS §9.1", "RT §6"],
            Behavior(Input(Empty, ["a"], [Create(), Play("Ret0"), Play("RG"), Advance(1500)])),
            [Count("script-started", 0)]));
        list.Add(new("S10-v1-case4-script", "V-1 case 4, script twin: the named return stored at Ret0's end plays inside the RG the script submits then", ["CS §9.1", "RT §6"],
            Behavior(Input(named, ["a"], [Create(), Run(), Advance(1500)])),
            [
                Eq("script:script-submitted#1.t", 400000L), Eq("script:script-request-ended#0.t", 400000L),
                Eq("event:animation-started#1.cause", "named-return"), Eq("event:animation-started#1.t", 400000L),
                Eq("event:animation-started#2.t", 600000L), Eq("script:script-request-ended#1.t", 800000L),
                Eq("script:script-ended#0.t", 800000L), Eq("exec:1.status", "completed"),
            ]));

        // Case 1: the next request starts at the previous one's end (Greet 0–300, Wave 300–500).
        string seq = Src("""
            Version 1.0
            Dim A As Character
            Public Sub Main()
                Set A = HostCharacter("a")
                A.Play "Greet"
                A.Play "Wave"
            End Sub
            """);
        list.Add(new("S10-v1-case1-queued", "V-1 case 1, queued twin: Greet and Wave queued together", ["CS §9.1", "RT §4.2"],
            Input(Empty, ["a"], [Create(), Play("Greet"), Play("Wave"), Advance(1000)]), [Count("script-started", 0)]));
        list.Add(new("S10-v1-case1-script", "V-1 case 1, script twin: Wave submitted at Greet's end starts then", ["CS §9.1", "CS §9.3"],
            Input(seq, ["a"], [Create(), Run(), Advance(1000)]),
            [Eq("script:script-submitted#1.t", 300000L), Eq("script:script-request-ended#1.t", 500000L), Eq("exec:1.status", "completed")]));

        // Case 3: the losing branch's Forever is cancelled gracefully at 250 (inside frame 0); its exit path plays inside Wave.
        string exit = Src("""
            Version 1.0
            Dim A As Character
            Public Sub Main()
                Set A = HostCharacter("a")
                Parallel Any
                Branch
                    A.Play "Forever"
                Branch
                    Sleep 250
                End Parallel
                A.Play "Wave"
            End Sub
            """);
        list.Add(new("S10-v1-case3-queued", "V-1 case 3, queued twin: Forever cancelled at 250, then Wave", ["CS §9.1", "RT §6"],
            Input(Empty, ["a"], [Create(), Play("Forever"), Advance(250), Step("cancel", ("agent", "a"), ("request", 1L)), Play("Wave"), Advance(2000)]),
            [Eq("calls:0.result", true)]));
        list.Add(new("S10-v1-case3-script", "V-1 case 3, script twin: the cancelled loop's exit path plays inside the next Play", ["CS §9.1", "CS §9.4"],
            Input(exit, ["a"], [Create(), Run(), Advance(2000)]),
            [
                Eq("script:script-request-ended#0.status", "cancelled"), Eq("script:script-request-ended#0.t", 250000L),
                Eq("script:script-submitted#1.t", 250000L), Eq("script:script-submitted#1.request", 2L), Count("script-error", 0),
            ]));

        // Case 5: idle (first delay 4,000 ms after Wave's end at 200) is due at 4,200, exactly when the script submits Greet.
        string idle = Src("""
            Version 1.0
            Dim A As Character
            Public Sub Main()
                Set A = HostCharacter("a")
                A.Play "Wave"
                Sleep 4000
                A.Play "Greet"
            End Sub
            """);
        Map IdleInput(string source, Map[] steps) { var input = Input(source, ["a"], steps); input["agents"] = List(IdleAgent("a")); return input; }
        list.Add(new("S10-v1-case5-queued", "V-1 case 5, queued twin: Wave, then Greet submitted at 4,200 when idle becomes due", ["CS §9.1", "RT §12"],
            IdleInput(Empty, [Create(), Play("Wave"), Advance(4200), Play("Greet"), Advance(5000)]), [Count("script-started", 0)]));
        list.Add(new("S10-v1-case5-script", "V-1 case 5, script twin: Sleep 4000 after Wave, then Greet at 4,200", ["CS §9.1", "CS §9.2"],
            IdleInput(idle, [Create(), Run(), Advance(5000)]),
            [Eq("script:script-submitted#1.t", 4200000L), Eq("exec:1.status", "completed")]));

        // Case 8: two characters; B's Wave ends at 200 and its Greet is submitted then, while A still plays Greet (0–300).
        string two = Src("""
            Version 1.0
            Dim A As Character
            Dim B As Character
            Public Sub Main()
                Set A = HostCharacter("a")
                Set B = HostCharacter("b")
                Parallel
                Branch
                    A.Play "Greet"
                    A.Play "Wave"
                Branch
                    B.Play "Wave"
                    B.Play "Greet"
                End Parallel
            End Sub
            """);
        list.Add(new("S10-v1-case8-queued", "V-1 case 8, queued twin: two agents, two requests each", ["CS §9.1", "RT §17.2"],
            Input(Empty, ["a", "b"], [Create(), Play("Greet"), Play("Wave"), Play("Wave", "b"), Play("Greet", "b"), Advance(1000)]), [Count("script-started", 0)]));
        list.Add(new("S10-v1-case8-script", "V-1 case 8, script twin: completion and submission at one time on two agents", ["CS §9.1", "CS §9.3"],
            Input(two, ["a", "b"], [Create(), Run(), Advance(1000)]),
            [
                Eq("script:script-submitted#2.agent", "b"), Eq("script:script-submitted#2.t", 200000L),
                Eq("script:script-submitted#3.agent", "a"), Eq("script:script-submitted#3.t", 300000L),
                Eq("script:script-ended#0.t", 500000L),
            ]));

        // Case 9: Show on a visible character and Wait 0 complete inside their submission; the statement does not block.
        string zero = Src("""
            Version 1.0
            Dim A As Character
            Public Sub Main()
                Set A = HostCharacter("a")
                A.Show
                A.Wait 0
                A.Play "Wave"
            End Sub
            """);
        list.Add(new("S10-v1-case9-queued", "V-1 case 9, queued twin: Show (visible), Wait 0, Wave", ["CS §9.1", "RT §4.6"],
            Input(Empty, ["a"], [Create(), Step("show", ("agent", "a")), Step("timedWait", ("agent", "a"), ("ms", 0L)), Play("Wave"), Advance(1000)]), [Count("script-started", 0)]));
        list.Add(new("S10-v1-case9-script", "V-1 case 9, script twin: zero-duration requests complete inside the submission", ["CS §9.1", "CS §9.3"],
            Input(zero, ["a"], [Create(), Run(), Advance(1000)]),
            [
                Eq("script:script-request-ended#0.t", 0L), Eq("script:script-request-ended#1.t", 0L), Eq("script:script-submitted#2.t", 0L),
                Eq("script:script-request-ended#2.t", 200000L), Order("script:script-request-ended#0", "script:script-submitted#1"),
            ]));

        // Case 10: Chime's completion waits for its 250 ms sound (frames end at 200).
        string chime = Src("""
            Version 1.0
            Dim A As Character
            Public Sub Main()
                Set A = HostCharacter("a")
                A.Play "Chime"
                A.Play "Wave"
            End Sub
            """);
        // The queued twin has a sound cue no script awaits: a (harmless) click makes it a host-input fixture, run as written only (CF §13.6).
        list.Add(new("S10-v1-case10-queued", "V-1 case 10, queued twin: Chime (sound) and Wave queued together", ["CS §9.1", "RT §9"],
            Input(Empty, ["a"], [Create(), Play("Chime"), Play("Wave"), Step("reportClick", ("agent", "a")), Advance(1000)]), [Count("script-started", 0)]));
        list.Add(new("S10-v1-case10-script", "V-1 case 10, script twin: completion waits for the sound effect", ["CS §9.1", "RT §9"],
            Input(chime, ["a"], [Create(), Run(), Advance(1000)]),
            [Eq("script:script-request-ended#0.t", 250000L), Eq("script:script-submitted#1.t", 250000L), Eq("script:script-ended#0.t", 450000L)]));
    }

    // ------------------------------------------------------------------ specified cases 6 (V-10), 7, 11
    static void Specified(List<Scenario> list)
    {
        string state = Src("""
            Version 1.0
            Dim A As Character
            Public Sub Main()
                Set A = HostCharacter("a")
                A.PlayState "Greetings"
                A.Play "Wave"
            End Sub
            """);
        list.Add(new("S10-playstate-preempted", "V-10: PlayState starts at once and resumes the script; the next request preempts it at the same time", ["CS §8.3", "CS §9.1", "D-17"],
            Input(state, ["a"], [Create(), Run(), Advance(1000)]),
            [
                Eq("script:script-submitted#0.request", 1L), Eq("script:script-submitted#1.request", 2L), Eq("script:script-submitted#1.t", 0L),
                Eq("script:script-request-ended#0.request", 1L), Eq("script:script-request-ended#0.status", "cancelled"), Eq("script:script-request-ended#0.t", 0L),
                Eq("script:script-request-ended#1.t", 200000L), Count("script-error", 0), Eq("exec:1.status", "completed"),
            ]));

        string unknown = Src("""
            Version 1.0
            Dim A As Character
            Public Sub Main()
                Set A = HostCharacter("a")
                A.Play "Nowhere"
                A.Play "Wave"
            End Sub
            """);
        list.Add(new("S10-request-failed-1001", "Case 7: a submission failure raises its error (1001, Err.Source = the character's Name); later statements do not run", ["CS §8.3", "CS §12.3"],
            Input(unknown, ["a"], [Create(), Run(), Advance(100)]),
            [
                Eq("script:script-request-ended#0.status", "failed"), Eq("script:script-request-ended#0.code", "unknown-animation"), Eq("script:script-request-ended#0.t", 0L),
                Eq("script:script-error#0.source", "a"), Eq("exec:1.error", Err(1001, Id(unknown, 5))), Count("script-submitted", 1),
            ]));

        list.Add(new("S10-host-request-fifo", "Case 11: a host request submitted while the script's request runs starts before the script's next request", ["CS §9.1", "RT §4.1"],
            Input(Src("""
                Version 1.0
                Dim A As Character
                Public Sub Main()
                    Set A = HostCharacter("a")
                    A.Play "Wave"
                    A.Play "Wave"
                End Sub
                """), ["a"], [Create(), Run(), Advance(100), Play("Greet"), Advance(1000)]),
            [
                Eq("script:script-submitted#1.t", 200000L), Eq("script:script-submitted#1.request", 3L),
                Eq("script:script-request-ended#1.t", 700000L), Eq("script:script-ended#0.t", 700000L),
            ]));
    }

    // ------------------------------------------------------------------ debugger, cancellation, pause
    static void Control(List<Scenario> list)
    {
        string seq = Src("""
            Version 1.0
            Dim A As Character
            Public Sub Main()
                Set A = HostCharacter("a")
                A.Play "Greet"
                A.Play "Wave"
            End Sub
            """);
        list.Add(new("S10-debugger-freezes-time", "A breakpoint suspends the instance; advance does not move T until resume", ["CS §9.3", "CS §16.2", "E.2"],
            Input(seq, ["a"], [Create(), Step("debugBreakpoints", ("statements", List(Id(seq, 6)))), Run(), Advance(1000), Advance(1500),
                Step("debugResume"), Advance(2000)]),
            [
                Eq("script:script-paused#0.t", 300000L), Eq("script:script-paused#0.reason", "breakpoint"), Eq("script:script-paused#0.statement", Id(seq, 6)),
                Eq("script:script-paused#0.callStack", List(Obj(("procedure", "Main"), ("statement", Id(seq, 6))))),
                Eq("script:script-submitted#1.t", 300000L), Eq("script:script-ended#0.t", 500000L), Eq("exec:1.status", "completed"),
            ]));

        list.Add(new("S10-debugger-step-over", "Stepping over a request pauses at the next statement when the request is done", ["CS §16.2", "E.2"],
            Input(seq, ["a"], [Create(), Step("debugBreakpoints", ("statements", List(Id(seq, 5)))), Run(), Advance(1000),
                Step("debugStep", ("mode", "over")), Advance(1000), Step("debugResume"), Advance(2000)]),
            [
                Eq("script:script-paused#0.t", 0L), Eq("script:script-paused#0.statement", Id(seq, 5)),
                Eq("script:script-paused#1.t", 300000L), Eq("script:script-paused#1.reason", "step"), Eq("script:script-paused#1.statement", Id(seq, 6)),
                Eq("script:script-ended#0.t", 500000L),
            ]));

        string forever = Src("""
            Version 1.0
            Dim A As Character
            Public Sub Main()
                Set A = HostCharacter("a")
                A.Play "Forever"
            End Sub
            """);
        list.Add(new("S10-host-stop-1020", "A request ended by the host (StopAll) raises 1020 in the waiting execution", ["CS §9.6", "CS §12.3"],
            Input(forever, ["a"], [Create(), Run(), Advance(100), Step("stopAll", ("agent", "a")), Advance(500)]),
            [
                Eq("script:script-request-ended#0.status", "cancelled"), Eq("script:script-request-ended#0.t", 100000L),
                Eq("script:script-error#0.number", 1020L), Eq("script:script-error#0.source", "a"), Eq("exec:1.error", Err(1020, Id(forever, 5))),
            ]));

        string stop = Src("""
            Version 1.0
            Dim A As Character
            Public Sub Main()
                Set A = HostCharacter("a")
                Parallel
                Branch
                    A.Play "Forever"
                Branch
                    Sleep 100
                    A.Stop
                End Parallel
            End Sub
            """);
        list.Add(new("S11-stop-from-branch", "Stop from another branch of the same execution ends the looping Play without error", ["CS §8.3", "CS §9.4"],
            Input(stop, ["a"], [Create(), Run(), Advance(500)]),
            [
                Eq("script:script-request-ended#0.status", "cancelled"), Eq("script:script-request-ended#0.t", 100000L),
                Count("script-error", 0), Eq("script:script-ended#0.t", 100000L), Eq("exec:1.status", "completed"),
            ]));

        list.Add(new("S10-paused-agent", "A script waiting for a paused agent's request waits until the agent resumes", ["CS §9.3", "RT §2"],
            Input(seq, ["a"], [Create(), Run(), Advance(100), Step("pause", ("agent", "a")), Advance(1000), Step("resume", ("agent", "a")), Advance(2000)]),
            [Eq("script:script-request-ended#0.t", 1200000L), Eq("script:script-submitted#1.t", 1200000L), Eq("script:script-ended#0.t", 1400000L)]));

        list.Add(new("S10-cancel-awaited", "Cancelling an execution waiting for a looping Play cancels the request at that time; not an error", ["CS §9.6"],
            Input(forever, ["a"], [Create(), Run(), Advance(300), Step("scriptCancel", ("execution", 1L)), Step("scriptCancel", ("execution", 1L)), Advance(500)]),
            [
                Eq("calls:0.result", true), Eq("calls:1.result", false), Eq("script:script-request-ended#0.t", 300000L),
                Eq("script:script-request-ended#0.status", "cancelled"), Count("script-error", 0), Eq("exec:1.status", "cancelled"),
            ]));
    }

    // ------------------------------------------------------------------ script-owned characters (CS §8.1, §8.2)
    static void Owned(List<Scenario> list)
    {
        string load = Src("""
            Version 1.0
            Dim O As Character
            Event R(ByVal V As Boolean)
            Public Sub Main()
                Set O = LoadCharacter("owl")
                RaiseEvent R(O.Visible)
                O.Show
                RaiseEvent R(O.Visible)
                Unload O
                Set O = LoadCharacter("owl")
                O.Wait 100
            End Sub
            """);
        Map Loadable(Map input, params string[] ids)
        {
            var loadable = Obj(); foreach (string id in ids) loadable[id] = Obj(("character", "runtime"), ("characterSha256", RuntimeSha));
            ((Map)input["bindings"]!)["loadable"] = loadable;
            return input;
        }
        list.Add(new("S10-load-unload", "LoadCharacter starts hidden; Show takes the Showing animation; Unload then a new load is a new agent (owl#2)", ["CS §8.1", "CS §8.2", "CF §13.5"],
            Loadable(Input(load, [], [Create(), Run(), Advance(1000)]), "owl"),
            [
                Eq("script:script-raised#0.arguments", List(T(false))), Eq("script:script-raised#1.arguments", List(T(true))), Eq("script:script-raised#1.t", 200000L),
                Eq("script:script-submitted#0.agent", "owl"), Eq("script:script-submitted#1.agent", "owl#2"), Eq("script:script-submitted#1.request", 1L),
                Eq("script:script-submitted#1.t", 200000L), Eq("script:script-ended#0.t", 300000L),
            ]));

        string missing = Src("""
            Version 1.0
            Dim O As Character
            Public Sub Main()
                Set O = LoadCharacter("nobody")
            End Sub
            """);
        list.Add(new("S10-load-unresolved-1031", "An id the resolver does not have is error 1031", ["CS §8.1"],
            Loadable(Input(missing, [], [Create(), Run(), Advance(0)]), "owl"), [Eq("exec:1.error", Err(1031, Id(missing, 4)))]));

        string two = Src("""
            Version 1.0
            Dim O As Character
            Dim F As Character
            Public Sub Main()
                Set O = LoadCharacter("owl")
                Set F = LoadCharacter("fox")
            End Sub
            """);
        var limited = Loadable(Input(two, [], [Step("scriptCreate", ("seed", 0L), ("limits", Obj(("characters", 1L)))), Run(), Advance(0)]), "owl", "fox");
        list.Add(new("S15-characters-limit", "Loading more script-owned characters than the limit is error 1050", ["CS §8.1", "CS §17"],
            limited, [Eq("exec:1.error", Err(1050, Id(two, 6)))]));

        string host = Src("""
            Version 1.0
            Dim A As Character
            Public Sub Main()
                Set A = HostCharacter("a")
                Unload A
            End Sub
            """);
        list.Add(new("S14-unload-host-character-5", "Unload of a host-bound character is error 5", ["CS §8.2"],
            Input(host, ["a"], [Create(), Run(), Advance(0)]), [Eq("exec:1.error", Err(5, Id(host, 5))), Eq("script:script-error#0.source", "a")]));
    }

    // ------------------------------------------------------------------ several instances (CS §9.5)
    static void Instances(List<Scenario> list)
    {
        string bell = Src("""
            Version 1.0
            Dim WithEvents B As Bell
            Event Got(ByVal N As Long)
            Public Sub Main()
                Set B = HostObject("bell")
            End Sub
            Private Sub B_Rang(ByVal N As Long)
                RaiseEvent Got(N)
            End Sub
            """);
        var bellObject = Obj(("name", "bell"), ("behavior", Obj(("Ring", Obj(("result", null))))), ("properties", Obj()),
            ("interface", Obj(("interface", "Bell"),
                ("events", List(Obj(("name", "Rang"), ("parameters", List(Obj(("name", "N"), ("type", "Long"))))))),
                ("members", List(Obj(("name", "Ring"), ("kind", "sub"), ("parameters", List())))))));
        Map In1(string op, params (string, object?)[] members) { var s = Step(op, members); s["instance"] = "i1"; return s; }
        Map In2(string op, params (string, object?)[] members) { var s = Step(op, members); s["instance"] = "i2"; return s; }
        list.Add(new("S12-two-instances", "A host object bound to two instances delivers each event to both; executions are numbered per script host", ["CS §9.5", "CF §13.5"],
            Input(bell, [], [In1("scriptCreate", ("seed", 0L)), In2("scriptCreate", ("seed", 0L)), In1("scriptRun"), In2("scriptRun"), Advance(0),
                Step("hostEvent", ("object", "bell"), ("event", "Rang"), ("arguments", List(L(7)))), Advance(10)], bellObject),
            [
                Eq("exec:1.instance", "i1"), Eq("exec:2.instance", "i2"), Eq("exec:3.entry", "B_Rang"), Eq("exec:3.instance", "i1"), Eq("exec:4.instance", "i2"),
                Count("script-event-queued", 2), Eq("script:script-raised#0.instance", "i1"), Eq("script:script-raised#0.arguments", List(L(7))),
                Eq("script:script-raised#1.instance", "i2"), Eq("script:script-raised#1.execution", 4L),
            ]));
    }

    // ------------------------------------------------------------------ host-call completion orders (CS §10.2, §9.3)
    static void CallOrders(List<Scenario> list)
    {
        string two = Src("""
            Version 1.0
            Dim C As Calc
            Dim D As Calc
            Event R(ByVal N As Long)
            Public Sub Main()
                Set C = HostObject("calc")
                Set D = HostObject("calc2")
                Parallel
                Branch
                    RaiseEvent R(C.Add(1, 1))
                Branch
                    RaiseEvent R(D.Add(2, 2))
                End Parallel
            End Sub
            """);
        var calc = Calc(Obj(("Add", Obj(("defer", true)))));
        var calc2 = Calc(Obj(("Add", Obj(("defer", true)))));
        calc2["name"] = "calc2";
        var input = Input(two, [], [Create(), Run(), Advance(100), Step("hostCallComplete", ("call", 2L), ("result", L(40))),
            Step("hostCallComplete", ("call", 1L), ("result", L(10))), Advance(200)]);
        ((Map)input["bindings"]!)["hostObjects"] = List(calc, calc2);
        list.Add(new("S13-completion-order", "Completions are applied in delivery order; resumed branches then run in source order", ["CS §9.3", "CS §9.4", "CS §10.2"],
            input,
            [
                Eq("script:script-host-call#0.call", 1L), Eq("script:script-host-call#1.call", 2L), Eq("script:script-host-call#1.object", "calc2"),
                Eq("script:script-host-result#0.call", 2L), Eq("script:script-host-result#0.t", 100000L), Eq("script:script-host-result#1.call", 1L),
                Eq("script:script-raised#0.arguments", List(L(10))), Eq("script:script-raised#1.arguments", List(L(40))),
                Order("script:script-host-result#1", "script:script-raised#0"), Eq("exec:1.status", "completed"),
            ]));

        string late = Src("""
            Version 1.0
            Dim C As Calc
            Event R(ByVal N As Long)
            Public Sub Main()
                Set C = HostObject("calc")
                RaiseEvent R(C.Add(2, 3))
            End Sub
            """);
        list.Add(new("S13-completion-twice", "A second completion of a host call is ignored", ["CS §10.2"],
            Input(late, [], [Create(), Run(), Advance(0), Step("hostCallComplete", ("call", 1L), ("result", L(1))),
                Step("hostCallComplete", ("call", 1L), ("error", Obj(("number", 20002L)))), Advance(10)], Calc(Obj(("Add", Obj(("defer", true)))))),
            [Count("script-host-result", 1), Eq("script:script-raised#0.arguments", List(L(1))), Eq("script:script-raised#0.t", 0L), Eq("exec:1.status", "completed")]));
    }
}
