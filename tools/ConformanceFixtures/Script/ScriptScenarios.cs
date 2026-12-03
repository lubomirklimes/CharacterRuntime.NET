using System.Globalization;
using CharacterRuntime.Conformance.Fixtures.Pack;
using static CharacterRuntime.Conformance.Canonical;
using Map = System.Collections.Generic.SortedDictionary<string, object?>;

namespace CharacterRuntime.Conformance.Fixtures.Script;

/// <summary>
/// <b>Designs</b> of the <c>script-run</c> groups S10–S13 and S16 (Conformance.md §13.5, catalogue §15). They are <b>not</b> part of
/// <see cref="ScriptSuite.Build"/>: a run result has too many members (the runtime's events, frames and audio, CF §6.2) to write by hand
/// in full, so each scenario carries its input and a few <b>key assertions</b> derived by hand from CharacterScript.md (CS) and
/// Runtime.md. When a runner exists, its trace is checked against the key assertions (<see cref="Check"/>); a trace that satisfies
/// them becomes the full expectation after review.
/// <para>Agents use the runtime-services character (<c>runtime</c>, all frames 100 ms: <c>Greet</c> 300 ms, <c>Wave</c> 200 ms,
/// <c>Forever</c> looping) with idle off and visible, so no Show or idle request takes a request id.</para>
/// </summary>
public static partial class ScriptScenarios
{
    /// <summary>A run scenario: the <c>script-run</c> input and its key assertions.</summary>
    public sealed record Scenario(string Id, string Title, string[] Rules, Map Input, Key[] Keys)
    {
        public string Group => Id[..3];
    }

    /// <summary>
    /// One key assertion over a run result. Selectors: <c>exec:N.member…</c> (execution number N, 1-based),
    /// <c>script:TYPE#K.member…</c> (the K-th script event of that type, 0-based), <c>calls:K.member…</c>; <c>count:script:TYPE</c>
    /// is the number of script events of a type. <see cref="Before"/> requires the first event to precede the second in trace order.
    /// </summary>
    public sealed record Key(string Selector, object? Value, string? Before = null);

    static Key Eq(string selector, object? value) => new(selector, value);
    static Key Count(string type, long n) => new("count:script:" + type, n);
    static Key Order(string first, string second) => new(first, null, second);

    static List<object?> L(long n) => List("Long", n);
    static List<object?> S(string s) => List("String", s);
    static List<object?> T(bool b) => List("Boolean", b);

    static readonly string RuntimeSha = Sha256(FixtureCharacters.All()["runtime"]);
    static Map Agent(string id) => Obj(("id", id), ("character", "runtime"), ("characterSha256", RuntimeSha));
    static readonly string BehaviorSha = Sha256(FixtureCharacters.All()["behavior"]);
    /// <summary>An agent of the runtime suite's behaviour character (named returns, RT §6), an input of the script suite too.</summary>
    static Map BehaviorAgent(string id) => Obj(("id", id), ("character", "behavior"), ("characterSha256", BehaviorSha));
    static Map Step(string op, params (string, object?)[] members) { var m = Obj(members); m["op"] = op; return m; }
    static Map Create() => Step("scriptCreate", ("seed", 0L));
    static Map Run(string entry = "Main") => Step("scriptRun", ("entry", entry));
    static Map Advance(long ms) => Step("advance", ("target", ms));

    static Map Input(string source, string[] agents, Map[] steps, Map? hostObjects = null, List<object?>? resources = null)
    {
        var characters = Obj(); foreach (string a in agents) characters[a] = a;
        var bindings = Obj(("characters", characters));
        if (hostObjects != null) bindings["hostObjects"] = List(hostObjects);
        var input = Obj(("source", source), ("agents", ListOf(agents.Select(Agent))), ("bindings", bindings), ("steps", ListOf(steps)));
        if (resources != null) input["resources"] = resources;
        return input;
    }

    static string Src(string text) => text + "\n";
    static long Id(string source, int line, int ordinal = 1) => StatementIds.Resolve(source, line, ordinal);
    static Map Err(long number, long statement) => Obj(("number", number), ("statement", statement));

    /// <summary>All scenario designs, ordered by id.</summary>
    public static IReadOnlyList<Scenario> All()
    {
        var list = new List<Scenario>();
        Clock(list); Parallel(list); Events(list); HostObjects(list); Resources(list); Added(list); Debugger(list);
        list.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        return list;
    }

    // ------------------------------------------------------------------ S10 sequential execution and the exact clock (CS §9.3)
    static void Clock(List<Scenario> list)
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
        list.Add(new("S10-play-sequence", "Play blocks until its request is terminal; the next request is submitted at that time", ["CS §8.2", "CS §9.3"],
            Input(seq, ["a"], [Create(), Run(), Advance(1000)]),
            [
                Eq("script:script-submitted#0.request", 1L), Eq("script:script-submitted#0.t", 0L),
                Eq("script:script-submitted#1.request", 2L), Eq("script:script-submitted#1.t", 300000L),
                Eq("script:script-request-ended#0.status", "completed"), Eq("script:script-request-ended#0.t", 300000L),
                Eq("script:script-ended#0.t", 500000L), Eq("exec:1.status", "completed"), Eq("exec:1.error", null),
            ]));

        string sleep = Src("""
            Version 1.0
            Event Tick(ByVal N As Long)
            Public Sub Main()
                Sleep 250
                RaiseEvent Tick(1)
                Sleep 0
                RaiseEvent Tick(2)
            End Sub
            """);
        list.Add(new("S10-sleep-and-yield", "Sleep resumes at its deadline; Sleep 0 yields within the same advance", ["CS §9.3"],
            Input(sleep, [], [Create(), Run(), Advance(1000)]),
            [
                Eq("script:script-raised#0.t", 250000L), Eq("script:script-raised#0.arguments", List(L(1))),
                Eq("script:script-raised#1.t", 250000L), Eq("script:script-raised#1.arguments", List(L(2))),
                Eq("script:script-ended#0.t", 250000L), Eq("exec:1.status", "completed"),
            ]));

        string sleepRange = Src("""
            Version 1.0
            Public Sub Main()
                Sleep 600001
            End Sub
            """);
        list.Add(new("S10-sleep-out-of-range", "Sleep outside 0 … 600,000 is error 5", ["CS §9.3"],
            Input(sleepRange, [], [Create(), Run(), Advance(10)]),
            [Eq("exec:1.status", "failed"), Eq("exec:1.error", Err(5, Id(sleepRange, 3))), Eq("script:script-error#0.handled", false)]));

        string spin = Src("""
            Version 1.0
            Public Sub Main()
                Do
                    Sleep 0
                Loop
            End Sub
            """);
        list.Add(new("S10-same-time-loop", "An infinite loop of Sleep 0 fails with 1050 instead of freezing the host", ["CS §9.3", "CS §17"],
            Input(spin, [], [Create(), Run(), Advance(10)]),
            [Eq("exec:1.status", "failed"), Eq("exec:1.error.number", 1050L), Eq("script:script-ended#0.t", 0L)]));

        list.Add(new("S10-advance-repeated", "advance in parts and to the same time; an earlier target is misuse", ["CS §9.3", "CF §13.5"],
            Input(seq, ["a"], [Create(), Run(), Advance(100), Advance(100), Advance(50), Advance(1000)]),
            [
                Eq("calls:0.step", 4L), Eq("calls:0.throws", "invalid-argument"),
                Eq("script:script-request-ended#0.t", 300000L), Eq("script:script-ended#0.t", 500000L), Eq("exec:1.status", "completed"),
            ]));

        string two = Src("""
            Version 1.0
            Dim A As Character
            Dim B As Character
            Public Sub Main()
                Set A = HostCharacter("a")
                Set B = HostCharacter("b")
                A.Play "Greet"
                B.Play "Wave"
            End Sub
            """);
        list.Add(new("S10-two-characters", "Request ids are per agent; sequential calls on two characters do not overlap", ["CS §9.3", "RT §4"],
            Input(two, ["a", "b"], [Create(), Run(), Advance(1000)]),
            [
                Eq("script:script-submitted#0.agent", "a"), Eq("script:script-submitted#0.request", 1L),
                Eq("script:script-submitted#1.agent", "b"), Eq("script:script-submitted#1.request", 1L), Eq("script:script-submitted#1.t", 300000L),
                Eq("script:script-ended#0.t", 500000L),
            ]));
    }

    // ------------------------------------------------------------------ S11 Parallel (CS §9.4)
    static void Parallel(List<Scenario> list)
    {
        string all = Src("""
            Version 1.0
            Dim A As Character
            Dim B As Character
            Public Sub Main()
                Set A = HostCharacter("a")
                Set B = HostCharacter("b")
                Parallel
                Branch
                    A.Play "Greet"
                Branch
                    B.Play "Wave"
                End Parallel
            End Sub
            """);
        list.Add(new("S11-parallel-all", "Branches start in source order at the Parallel time; the block ends with the last branch", ["CS §9.4"],
            Input(all, ["a", "b"], [Create(), Run(), Advance(1000)]),
            [
                Eq("script:script-submitted#0.agent", "a"), Eq("script:script-submitted#0.t", 0L),
                Eq("script:script-submitted#1.agent", "b"), Eq("script:script-submitted#1.t", 0L),
                Eq("script:script-request-ended#0.agent", "b"), Eq("script:script-request-ended#0.t", 200000L),
                Eq("script:script-request-ended#1.agent", "a"), Eq("script:script-request-ended#1.t", 300000L),
                Eq("script:script-ended#0.t", 300000L), Eq("exec:1.status", "completed"),
            ]));

        string any = Src("""
            Version 1.0
            Dim A As Character
            Event Done()
            Public Sub Main()
                Set A = HostCharacter("a")
                Parallel Any
                Branch
                    A.Play "Forever"
                Branch
                    Sleep 250
                End Parallel
                RaiseEvent Done()
            End Sub
            """);
        list.Add(new("S11-parallel-any", "Parallel Any: the Sleep branch wins; the looping Play is cancelled; cancelling losers is not an error", ["CS §9.4", "CS §9.6"],
            Input(any, ["a"], [Create(), Run(), Advance(1000)]),
            [
                Eq("script:script-request-ended#0.status", "cancelled"), Eq("script:script-request-ended#0.t", 250000L),
                Eq("script:script-raised#0.t", 250000L), Count("script-error", 0), Eq("exec:1.status", "completed"),
                Order("script:script-request-ended#0", "script:script-raised#0"),
            ]));

        string busy = Src("""
            Version 1.0
            Dim X As Character
            Dim Y As Character
            Public Sub Main()
                Set X = HostCharacter("a")
                Set Y = X
                Parallel
                Branch
                    X.Play "Greet"
                Branch
                    Y.Play "Wave"
                End Parallel
            End Sub
            """);
        list.Add(new("S11-lease-1030", "The same agent through two variables: error 1030 in the second branch at its first ordinary operation", ["CS §9.4"],
            Input(busy, ["a"], [Create(), Run(), Advance(1000)]),
            [
                Eq("script:script-submitted#0.request", 1L), Count("script-submitted", 1),
                Eq("script:script-error#0.number", 1030L), Eq("script:script-error#0.statement", Id(busy, 11)),
                Eq("script:script-error#0.branch", List(Id(busy, 10))), Eq("exec:1.error", Err(1030, Id(busy, 11))),
            ]));

        string alias = Src("""
            Version 1.0
            Public Sub Main()
                Dim N As Long
                P N, N
            End Sub
            Private Sub P(U As Long, V As Long)
                Parallel
                Branch
                    U = 1
                Branch
                    V = 2
                End Parallel
            End Sub
            """);
        list.Add(new("S11-aliased-writes-1032", "ByRef parameters aliasing one variable: error 1032 at the Parallel statement, before any branch", ["CS §9.4"],
            Input(alias, [], [Create(), Run(), Advance(10)]),
            [
                Eq("exec:1.error", Err(1032, Id(alias, 7))), Eq("script:script-error#0.branch", List()), Count("script-error", 1),
                Eq("script:script-error#0.callStack", List(Obj(("procedure", "P"), ("statement", Id(alias, 7))), Obj(("procedure", "Main"), ("statement", Id(alias, 4))))),
            ]));

        string errs = Src("""
            Version 1.0
            Public Sub Main()
                Dim P As Long
                Dim Q As Long
                Parallel
                Branch
                    On Error Resume Next
                    P = 1 \ 0
                    P = Err.Number
                Branch
                    Sleep 10
                    Q = 1 \ 0
                End Parallel
            End Sub
            """);
        list.Add(new("S11-branch-errors", "Each branch has its own Err: a handled error in one branch, an unhandled one in another fails the execution", ["CS §9.4", "CS §12"],
            Input(errs, [], [Create(), Run(), Advance(100)]),
            [
                Eq("script:script-error#0.number", 11L), Eq("script:script-error#0.handled", true), Eq("script:script-error#0.t", 0L),
                Eq("script:script-error#1.number", 11L), Eq("script:script-error#1.handled", false), Eq("script:script-error#1.t", 10000L),
                Eq("script:script-error#1.branch", List(Id(errs, 10))), Eq("exec:1.error", Err(11, Id(errs, 12))),
            ]));
    }

    // ------------------------------------------------------------------ S12 events (CS §9.5)
    static void Events(List<Scenario> list)
    {
        string click = Src("""
            Version 1.0
            Dim WithEvents A As Character
            Event Clicked()
            Public Sub Main()
                Set A = HostCharacter("a")
            End Sub
            Private Sub A_Click()
                RaiseEvent Clicked()
            End Sub
            """);
        list.Add(new("S12-click-handler", "A click queued after Set runs its handler as execution 2 when the instance is idle", ["CS §8.3", "CS §9.5"],
            Input(click, ["a"], [Create(), Run(), Advance(0), Step("reportClick", ("agent", "a")), Advance(100)]),
            [
                Eq("script:script-event-queued#0.event", "Click"), Eq("script:script-event-queued#0.source", "a"),
                Eq("script:script-event-taken#0.by", "handler"), Eq("script:script-event-taken#0.execution", 2L),
                Eq("exec:2.entry", "A_Click"), Eq("exec:2.status", "completed"), Eq("script:script-raised#0.execution", 2L),
                Order("script:script-event-queued#0", "script:script-event-taken#0"),
            ]));

        string wait = Src("""
            Version 1.0
            Dim WithEvents A As Character
            Event Got()
            Public Sub Main()
                Set A = HostCharacter("a")
                Wait For A.Click
                RaiseEvent Got()
            End Sub
            """);
        list.Add(new("S12-wait-for", "Wait For takes the event (never runs a handler) and continues at the delivery time", ["CS §9.5"],
            Input(wait, ["a"], [Create(), Run(), Advance(100), Step("reportClick", ("agent", "a")), Advance(200)]),
            [
                Eq("script:script-event-taken#0.by", "wait-for"), Eq("script:script-event-taken#0.statement", Id(wait, 6)),
                Eq("script:script-event-taken#0.execution", 1L), Eq("script:script-raised#0.t", 100000L), Count("script-started", 1),
            ]));

        string stale = Src("""
            Version 1.0
            Dim WithEvents A As Character
            Event Result(ByVal Clicked As Boolean)
            Public Sub Main()
                Dim Clicked As Boolean
                Set A = HostCharacter("a")
                Sleep 100
                Set A = A
                Parallel Any
                Branch
                    Wait For A.Click
                    Clicked = True
                Branch
                    Sleep 200
                End Parallel
                RaiseEvent Result(Clicked)
            End Sub
            """);
        list.Add(new("S12-rebinding-discards", "Re-setting a WithEvents variable removes its stale events; the timeout branch wins", ["CS §9.5", "CS §9.4"],
            Input(stale, ["a"], [Create(), Run(), Advance(50), Step("reportClick", ("agent", "a")), Advance(1000)]),
            [
                Eq("script:script-event-removed#0.by", "rebinding"), Eq("script:script-event-removed#0.t", 100000L), Count("script-event-taken", 0),
                Eq("script:script-raised#0.arguments", List(T(false))), Eq("script:script-raised#0.t", 300000L),
            ]));

        string full = Src("""
            Version 1.0
            Dim WithEvents A As Character
            Public Sub Main()
                Set A = HostCharacter("a")
                Sleep 1000
            End Sub
            Private Sub A_Click()
            End Sub
            """);
        var clicks = Enumerable.Repeat(Step("reportClick", ("agent", "a")), 65);
        list.Add(new("S12-queue-capacity", "The 65th queued event is dropped with script-event-dropped; the 64 queued run their handlers in FIFO order", ["CS §9.5", "CS §17"],
            Input(full, ["a"], [Create(), Run(), Advance(10), .. clicks, Advance(2000)]),
            [
                Count("script-event-queued", 64), Count("script-event-dropped", 1), Count("script-event-taken", 64),
                Eq("script:script-event-dropped#0.t", 10000L), Eq("exec:65.entry", "A_Click"), Eq("exec:65.status", "completed"),
                Order("script:script-ended#0", "script:script-event-taken#0"),
            ]));

        string raise = Src("""
            Version 1.0
            Event Done(ByVal N As Long, ByVal Text As String)
            Public Sub Main()
                RaiseEvent Done(7, "x")
            End Sub
            """);
        list.Add(new("S12-raise-event", "RaiseEvent reports scalar arguments converted to the declared types", ["CS §9.5"],
            Input(raise, [], [Create(), Run(), Advance(0)]),
            [Eq("script:script-raised#0.event", "Done"), Eq("script:script-raised#0.arguments", List(L(7), S("x"))), Eq("exec:1.status", "completed")]));
    }

    // ------------------------------------------------------------------ S13 host objects (CS §10.2)
    static Map Calc(Map behavior, Map? properties = null) => Obj(("name", "calc"), ("behavior", behavior), ("properties", properties ?? Obj(("Count", L(0)))),
        ("interface", Obj(("interface", "Calc"), ("events", List()), ("members", List(
            Obj(("name", "Add"), ("kind", "function"), ("returns", "Long"),
                ("parameters", List(Obj(("name", "A"), ("type", "Long")), Obj(("name", "B"), ("type", "Long"))))),
            Obj(("name", "Hint"), ("kind", "sub"), ("optional", true), ("parameters", List())),
            Obj(("name", "Count"), ("kind", "property"), ("type", "Long"), ("access", "readwrite")))))));

    static void HostObjects(List<Scenario> list)
    {
        string add = Src("""
            Version 1.0
            Dim C As Calc
            Event R(ByVal N As Long)
            Public Sub Main()
                Set C = HostObject("calc")
                RaiseEvent R(C.Add(2, 3))
            End Sub
            """);
        list.Add(new("S13-sync-call", "A host function that completes at once", ["CS §10.2"],
            Input(add, [], [Create(), Run(), Advance(0)], Calc(Obj(("Add", Obj(("result", L(5))))))),
            [
                Eq("script:script-host-call#0.call", 1L), Eq("script:script-host-call#0.object", "calc"), Eq("script:script-host-call#0.member", "Add"),
                Eq("script:script-host-call#0.arguments", List(L(2), L(3))), Eq("script:script-host-result#0.result", L(5)),
                Eq("script:script-raised#0.arguments", List(L(5))), Order("script:script-host-result#0", "script:script-raised#0"),
            ]));

        list.Add(new("S13-deferred-call", "A deferred host call blocks the execution until hostCallComplete", ["CS §10.2", "CF §13.5"],
            Input(add, [], [Create(), Run(), Advance(100), Step("hostCallComplete", ("call", 1L), ("result", L(9))), Advance(200)],
                Calc(Obj(("Add", Obj(("defer", true)))))),
            [
                Eq("script:script-host-call#0.t", 0L), Eq("script:script-host-result#0.result", L(9)),
                Eq("script:script-raised#0.arguments", List(L(9))), Eq("exec:1.status", "completed"),
            ]));

        list.Add(new("S13-host-error", "A host error 20,000–29,999 is a run-time error with Err.Source = the binding name", ["CS §10.2", "CS §12"],
            Input(add, [], [Create(), Run(), Advance(0)], Calc(Obj(("Add", Obj(("error", Obj(("number", 20001L)))))))),
            [
                Eq("script:script-host-result#0.error", Obj(("number", 20001L))), Eq("script:script-error#0.source", "calc"),
                Eq("exec:1.error", Err(20001, Id(add, 6))), Count("script-raised", 0),
            ]));

        list.Add(new("S13-host-error-1060", "A host failure without a number is error 1060", ["CS §10.2"],
            Input(add, [], [Create(), Run(), Advance(0)], Calc(Obj(("Add", Obj(("error", Obj())))))),
            [Eq("script:script-host-result#0.error", Obj(("number", 1060L))), Eq("exec:1.error", Err(1060, Id(add, 6)))]));

        string optional = Src("""
            Version 1.0
            Dim C As Calc
            Event R(ByVal N As Long)
            Public Sub Main()
                Set C = HostObject("calc")
                On Error Resume Next
                C.Hint
                RaiseEvent R(Err.Number)
            End Sub
            """);
        list.Add(new("S13-optional-absent", "An optional member absent from the host is error 438, handled by On Error Resume Next", ["CS §10.2"],
            Input(optional, [], [Create(), Run(), Advance(0)], Calc(Obj(("Add", Obj(("result", L(0))))))),
            [
                Eq("script:script-error#0.number", 438L), Eq("script:script-error#0.handled", true),
                Eq("script:script-raised#0.arguments", List(L(438))), Eq("exec:1.status", "completed"),
            ]));

        string prop = Src("""
            Version 1.0
            Dim C As Calc
            Event R(ByVal N As Long)
            Public Sub Main()
                Set C = HostObject("calc")
                RaiseEvent R(C.Count)
                C.Count = 4
                RaiseEvent R(C.Count)
            End Sub
            """);
        list.Add(new("S13-properties", "Property reads and writes are synchronous and produce no script event", ["CS §10.2", "CF §13.5"],
            Input(prop, [], [Create(), Run(), Advance(0)], Calc(Obj(("Add", Obj(("result", L(0))))), Obj(("Count", L(3))))),
            [Eq("script:script-raised#0.arguments", List(L(3))), Eq("script:script-raised#1.arguments", List(L(4))), Count("script-host-call", 0)]));

        list.Add(new("S13-cancel-pending", "Cancelling an execution abandons its pending host call; a late completion is ignored; cancellation is not an error", ["CS §10.2", "CS §9.6"],
            Input(add, [], [Create(), Run(), Advance(100), Step("scriptCancel", ("execution", 1L)), Advance(200),
                Step("hostCallComplete", ("call", 1L), ("result", L(9))), Advance(300)], Calc(Obj(("Add", Obj(("defer", true)))))),
            [
                Eq("calls:0.result", true), Eq("exec:1.status", "cancelled"), Eq("exec:1.error", null),
                Count("script-raised", 0), Count("script-error", 0),
            ]));
    }

    // ------------------------------------------------------------------ S16 resources and recorded speech (CS §10.3, CP §8, RT §16.5)
    static Map Resource(string id, string type, byte[] bytes, long? durationMs = null)
    {
        var r = Obj(("id", id), ("type", type), ("base64", Convert.ToBase64String(bytes)), ("inputSha256", Sha256(bytes)));
        if (durationMs != null) r["durationMs"] = durationMs.Value;
        return r;
    }

    static void Resources(List<Scenario> list)
    {
        string text = Src("""
            Version 1.0
            Event R(ByVal Text As String)
            Public Sub Main()
                RaiseEvent R(LoadResString("hello"))
            End Sub
            """);
        var hello = List(Resource("hello", "text/plain", PackMedia.Utf8("Hello, owl")), Resource("chime", "audio/wav", PackMedia.Wave(800)));
        list.Add(new("S16-load-res-string", "LoadResString decodes a text/plain resource", ["CS §10.3"],
            Input(text, [], [Create(), Run(), Advance(0)], resources: hello),
            [Eq("script:script-raised#0.arguments", List(S("Hello, owl"))), Eq("exec:1.status", "completed")]));

        string missing = text.Replace("\"hello\"", "\"nothing\"", StringComparison.Ordinal);
        list.Add(new("S16-resource-missing-1040", "An id the provider does not have is error 1040", ["CS §10.3"],
            Input(missing, [], [Create(), Run(), Advance(0)], resources: hello),
            [Eq("exec:1.error", Err(1040, Id(missing, 4)))]));

        string wrong = text.Replace("\"hello\"", "\"chime\"", StringComparison.Ordinal);
        list.Add(new("S16-resource-type-1041", "LoadResString of an audio resource is error 1041", ["CS §10.3"],
            Input(wrong, [], [Create(), Run(), Advance(0)], resources: hello),
            [Eq("exec:1.error", Err(1041, Id(wrong, 4)))]));

        list.Add(new("S16-resource-invalid-1042", "A text resource that is not UTF-8 fails its content check at first use: error 1042", ["CS §10.3", "CP §8", "CP §10.2"],
            Input(text, [], [Create(), Run(), Advance(0)], resources: List(Resource("hello", "text/plain", [0x48, 0xC3, 0x28]))),
            [Eq("exec:1.error", Err(1042, Id(text, 4)))]));

        string speak = Src("""
            Version 1.0
            Dim A As Character
            Public Sub Main()
                Set A = HostCharacter("a")
                A.Speak "Hi", Audio:=LoadResource("hi")
                A.Play "Wave"
            End Sub
            """);
        // 32 kHz MPEG-1 Layer III: 1,152 samples = 36 ms per frame; 50 frames = 1,800 ms, declared exactly.
        var mp3 = List(Resource("hi", "audio/mpeg", PackMedia.Mp3Frames(50, 1, 1, 2), 1800));
        list.Add(new("S16-mp3-speech", "MP3 speech (R3) lasts exactly durationMs; the next request starts then", ["CS §10.3", "RT §16.5", "CP §8.1"],
            Input(speak, ["a"], [Create(), Run(), Advance(3000)], resources: mp3),
            // CS §8: Speak completes when its request is terminal; RT §4.1: that is after the held Speaking animation has left through its
            // release exit, one 100 ms frame after speech-ended (1,800 ms).
            [
                Eq("script:script-request-ended#0.status", "completed"), Eq("script:script-request-ended#0.t", 1900000L),
                Eq("script:script-submitted#1.t", 1900000L), Eq("script:script-ended#0.t", 2100000L),
            ]));

        // 8 kHz 16-bit mono, 4,000 samples = 500 ms.
        var wav = List(Resource("hi", "audio/wav", PackMedia.Wave(4000)));
        list.Add(new("S16-wav-speech", "WAV recorded speech lasts the length of its audio", ["CS §10.3", "RT §16.1"],
            Input(speak, ["a"], [Create(), Run(), Advance(3000)], resources: wav),
            // CS §8 / RT §4.1: the request ends with the release frame after the 500 ms of speech.
            [Eq("script:script-request-ended#0.t", 600000L), Eq("script:script-ended#0.t", 800000L)]));

        list.Add(new("S16-mp3-speech-cancelled", "Cancelling the execution cancels MP3 speech gracefully at the cancel time", ["CS §9.6", "RT §16.5"],
            Input(speak, ["a"], [Create(), Run(), Advance(1000), Step("scriptCancel", ("execution", 1L)), Advance(3000)], resources: mp3),
            [
                Eq("script:script-request-ended#0.status", "cancelled"), Eq("script:script-request-ended#0.t", 1000000L),
                Count("script-submitted", 1), Eq("exec:1.status", "cancelled"),
            ]));
    }

    // ------------------------------------------------------------------ checking a runner's trace
    /// <summary>Checks a <c>script-run</c> result (CF §13.5) against the scenario's key assertions; returns the failures.</summary>
    public static IReadOnlyList<string> Check(Scenario scenario, IReadOnlyDictionary<string, object?> result)
    {
        var failures = new List<string>();
        foreach (var key in scenario.Keys)
        {
            if (key.Before != null)
            {
                int a = EventIndex(result, key.Selector), b = EventIndex(result, key.Before);
                if (a < 0 || b < 0 || a >= b) failures.Add($"{key.Selector} is not before {key.Before}");
                continue;
            }
            var (found, actual) = Select(result, key.Selector);
            if (!found) failures.Add(key.Selector + " is missing");
            else if (Hash(Normalize(actual)) != Hash(Normalize(key.Value))) failures.Add($"{key.Selector}: expected {Compact(key.Value)}, got {Compact(actual)}");
        }
        return failures;
    }

    static string Compact(object? value) => Pretty(Normalize(value)).Replace("\n", "", StringComparison.Ordinal);

    static object? Normalize(object? value) => value switch
    {
        int i => (long)i,
        IReadOnlyDictionary<string, object?> m => new Map(m.ToDictionary(p => p.Key, p => Normalize(p.Value)), StringComparer.Ordinal),
        IEnumerable<object?> l when value is not string => l.Select(Normalize).ToList(),
        _ => value,
    };

    static IReadOnlyList<object?> Items(IReadOnlyDictionary<string, object?> result, string member)
        => result.TryGetValue(member, out var v) && v is IEnumerable<object?> l ? l.ToList() : [];

    static int EventIndex(IReadOnlyDictionary<string, object?> result, string selector)
    {
        string[] head = selector["script:".Length..].Split('.')[0].Split('#');
        int k = int.Parse(head[1], CultureInfo.InvariantCulture), seen = 0;
        var events = Items(result, "script");
        for (int i = 0; i < events.Count; i++)
            if (events[i] is IReadOnlyDictionary<string, object?> e && Equals(e.GetValueOrDefault("type"), head[0]) && seen++ == k) return i;
        return -1;
    }

    static (bool, object?) Select(IReadOnlyDictionary<string, object?> result, string selector)
    {
        if (selector.StartsWith("count:r.", StringComparison.Ordinal))
        {
            var (found, list) = Select(result, selector[6..]);
            return found && list is IReadOnlyList<object?> l ? (true, (long)l.Count) : (false, null);
        }
        if (selector.StartsWith("count:script:", StringComparison.Ordinal))
        {
            string type = selector["count:script:".Length..];
            return (true, (long)Items(result, "script").Count(e => e is IReadOnlyDictionary<string, object?> m && Equals(m.GetValueOrDefault("type"), type)));
        }
        string[] parts = selector.Split('.');
        object? current;
        if (parts[0].StartsWith("script:", StringComparison.Ordinal))
        {
            int i = EventIndex(result, parts[0]);
            if (i < 0) return (false, null);
            current = Items(result, "script")[i];
        }
        else if (parts[0].StartsWith("event:", StringComparison.Ordinal))
        {
            // "event:<type>#k": the k-th runtime event (CF §6.2) of that type, over all agents.
            string[] head = parts[0]["event:".Length..].Split('#');
            int k = int.Parse(head[1], CultureInfo.InvariantCulture);
            current = Items(result, "events").Where(e => e is IReadOnlyDictionary<string, object?> m && Equals(m.GetValueOrDefault("type"), head[0])).Skip(k).FirstOrDefault();
            if (current == null) return (false, null);
        }
        else if (parts[0].StartsWith("exec:", StringComparison.Ordinal))
        {
            long n = long.Parse(parts[0][5..], CultureInfo.InvariantCulture);
            current = Items(result, "executions").FirstOrDefault(e => e is IReadOnlyDictionary<string, object?> m && Equals(Normalize(m.GetValueOrDefault("execution")), n));
            if (current == null) return (false, null);
        }
        else if (parts[0] == "r") current = result;
        else if (parts[0].StartsWith("inspect:", StringComparison.Ordinal))
        {
            // "inspect:k": the k-th record of the result's inspections (CF §13.5 Inspection); later parts may index lists
            int k = int.Parse(parts[0][8..], CultureInfo.InvariantCulture);
            var records = Items(result, "inspections");
            if (k >= records.Count) return (false, null);
            current = records[k];
        }
        else if (parts[0].StartsWith("calls:", StringComparison.Ordinal))
        {
            int k = int.Parse(parts[0][6..], CultureInfo.InvariantCulture);
            var calls = Items(result, "calls");
            if (k >= calls.Count) return (false, null);
            current = calls[k];
        }
        else return (false, null);
        foreach (string member in parts.Skip(1))
        {
            if (current is IReadOnlyList<object?> l && int.TryParse(member, NumberStyles.None, CultureInfo.InvariantCulture, out int index))
            {
                if (index >= l.Count) return (false, null);
                current = l[index];
                continue;
            }
            if (current is not IReadOnlyDictionary<string, object?> m || !m.TryGetValue(member, out current)) return (false, null);
        }
        return (true, current);
    }
}
