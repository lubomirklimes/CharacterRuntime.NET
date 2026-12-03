using static CharacterRuntime.Conformance.Canonical;
using Map = System.Collections.Generic.SortedDictionary<string, object?>;

namespace CharacterRuntime.Conformance.Fixtures.Script;

/// <summary>
/// Run scenarios for normative behaviour the specification review found without run fixtures: nested <c>Parallel</c> blocks and lease
/// passing, the shared random generator, <c>Parallel Any</c> cancelling only its own requests, error 1032 through an array element, a
/// record field and a <c>Static</c> local (CS §9.4); <c>DoEvents</c>, <c>DoubleClick</c>, failing handlers, events during a host call
/// and <c>Unload</c> with queued events (CS §9.5, §8.2); debugger steps into and out of a procedure across suspended requests (CS §16.2).
/// Every key was derived by hand from CS and RT before the scenario was first run (runtime character: 100 ms frames; Greet 3 frames,
/// Wave 2, Forever loops on frame 0 and exits through frame 1).
/// </summary>
public static partial class ScriptScenarios
{
    static void Review(List<Scenario> list)
    {
        ReviewParallel(list); ReviewEvents(list); ReviewDebugger(list);
    }

    // ------------------------------------------------------------------ S11 (CS §9.4)
    static void ReviewParallel(List<Scenario> list)
    {
        // Branch 1 leases A (Wave 0–200); the lease passes into the inner block's first branch (Greet 200–500, the inner block ends when
        // Greet does, after the Sleep 100 branch) and back to branch 1 at the inner End Parallel (Wave 500–700). Branch 2: B Greet 0–300.
        string nested = Src("""
            Version 1.0
            Dim A As Character
            Dim B As Character
            Public Sub Main()
                Set A = HostCharacter("a")
                Set B = HostCharacter("b")
                Parallel
                Branch
                    A.Play "Wave"
                    Parallel
                    Branch
                        A.Play "Greet"
                    Branch
                        Sleep 100
                    End Parallel
                    A.Play "Wave"
                Branch
                    B.Play "Greet"
                End Parallel
            End Sub
            """);
        list.Add(new("S11-nested-lease", "A lease passes into a nested block's branch and back to the enclosing branch at the inner End Parallel", ["CS §9.4"],
            Input(nested, ["a", "b"], [Create(), Run(), Advance(1000)]),
            [
                Eq("script:script-submitted#0.agent", "a"), Eq("script:script-submitted#0.t", 0L),
                Eq("script:script-submitted#1.agent", "b"), Eq("script:script-submitted#1.t", 0L),
                Eq("script:script-submitted#2.agent", "a"), Eq("script:script-submitted#2.t", 200000L), Eq("script:script-submitted#2.statement", Id(nested, 12)),
                Eq("script:script-submitted#3.agent", "a"), Eq("script:script-submitted#3.t", 500000L), Eq("script:script-submitted#3.statement", Id(nested, 16)),
                Eq("script:script-ended#0.t", 700000L), Count("script-error", 0), Eq("exec:1.status", "completed"),
            ]));

        // One generator per instance; draws in the deterministic interleaving: P1 (0, branch 1), Q1 (0, branch 2), Q2 (5), P2 (10).
        // Reseeding with the same seed restarts the same sequence (CS §11), so the four sequential draws equal them in that order.
        string rnd = Src("""
            Version 1.0
            Event R(ByVal Same As Boolean)
            Public Sub Main()
                Dim P1 As Single
                Dim P2 As Single
                Dim Q1 As Single
                Dim Q2 As Single
                Randomize 7
                Parallel
                Branch
                    P1 = Rnd
                    Sleep 10
                    P2 = Rnd
                Branch
                    Q1 = Rnd
                    Sleep 5
                    Q2 = Rnd
                End Parallel
                Randomize 7
                RaiseEvent R(P1 = Rnd And Q1 = Rnd And Q2 = Rnd And P2 = Rnd)
            End Sub
            """);
        list.Add(new("S11-shared-rnd", "Branches share the instance's generator; draws follow the deterministic interleaving", ["CS §9.4", "CS §11"],
            Input(rnd, [], [Create(), Run(), Advance(100)]),
            [Eq("script:script-raised#0.arguments", List(T(true))), Eq("script:script-raised#0.t", 10000L), Eq("exec:1.status", "completed")]));

        // The host queues Wave (#2) behind the script's Forever (#1); Parallel Any cancels #1 at 250 and leaves #2, which completes.
        string any = Src("""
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
            End Sub
            """);
        list.Add(new("S11-any-cancels-owned-only", "Parallel Any cancels the losing branch's own request, not the host's queued request on the same character", ["CS §9.4", "CS §9.6"],
            Input(any, ["a"], [Create(), Run(), Advance(0), Play("Wave"), Advance(2000)]),
            [
                Count("script-submitted", 1), Eq("script:script-request-ended#0.status", "cancelled"), Eq("script:script-request-ended#0.t", 250000L),
                Eq("event:request-cancelled#0.request", 1L), Eq("event:request-cancelled#0.t", 250000L), Eq("event:request-completed#0.request", 2L),
                Eq("exec:1.status", "completed"),
            ]));

        string element = Src("""
            Version 1.0
            Public Sub Main()
                Dim V(2) As Long
                P V(1), V(2)
            End Sub
            Private Sub P(U As Long, W As Long)
                Parallel
                Branch
                    U = 1
                Branch
                    W = 2
                End Parallel
            End Sub
            """);
        list.Add(new("S11-alias-element-1032", "ByRef elements of one array resolve to the same storage unit: error 1032 at the Parallel statement", ["CS §9.4"],
            Input(element, [], [Create(), Run(), Advance(10)]),
            [Eq("exec:1.error", Err(1032, Id(element, 7))), Count("script-error", 1), Eq("script:script-error#0.branch", List())]));

        string field = Src("""
            Version 1.0
            Private Type Pt
                X As Long
                Y As Long
            End Type
            Public Sub Main()
                Dim R As Pt
                P R.X, R.Y
            End Sub
            Private Sub P(U As Long, W As Long)
                Parallel
                Branch
                    U = 1
                Branch
                    W = 2
                End Parallel
            End Sub
            """);
        list.Add(new("S11-alias-field-1032", "ByRef fields of one record resolve to the whole record: error 1032 at the Parallel statement", ["CS §9.4"],
            Input(field, [], [Create(), Run(), Advance(10)]),
            [Eq("exec:1.error", Err(1032, Id(field, 11))), Count("script-error", 1)]));

        string stat = Src("""
            Version 1.0
            Public Sub Main()
                Keep
            End Sub
            Private Sub Keep()
                Static S As Long
                P S, S
            End Sub
            Private Sub P(U As Long, W As Long)
                Parallel
                Branch
                    U = 1
                Branch
                    W = 2
                End Parallel
            End Sub
            """);
        list.Add(new("S11-alias-static-1032", "A Static local passed ByRef twice: error 1032 at the Parallel statement, with the call stack", ["CS §9.4"],
            Input(stat, [], [Create(), Run(), Advance(10)]),
            [
                Eq("exec:1.error", Err(1032, Id(stat, 10))), Count("script-error", 1),
                Eq("script:script-error#0.callStack", List(Obj(("procedure", "P"), ("statement", Id(stat, 10))),
                    Obj(("procedure", "Keep"), ("statement", Id(stat, 7))), Obj(("procedure", "Main"), ("statement", Id(stat, 3))))),
            ]));
    }

    // ------------------------------------------------------------------ S12 (CS §9.5, §8.2)
    static void ReviewEvents(List<Scenario> list)
    {
        Map Click(string agent = "a") => Step("reportClick", ("agent", agent));

        // Two clicks queued at 50 while Main sleeps; at 100 DoEvents runs both handlers as executions 2 and 3, then Main continues at 100.
        string doEvents = Src("""
            Version 1.0
            Dim WithEvents A As Character
            Event Got(ByVal S As String)
            Public Sub Main()
                Set A = HostCharacter("a")
                Sleep 100
                RaiseEvent Got("before")
                DoEvents
                RaiseEvent Got("after")
            End Sub
            Private Sub A_Click()
                RaiseEvent Got("click")
            End Sub
            """);
        list.Add(new("S12-doevents", "DoEvents runs the queued handlers as executions of their own, in queue order, then continues", ["CS §9.5"],
            Input(doEvents, ["a"], [Create(), Run(), Advance(50), Click(), Click(), Advance(500)]),
            [
                Count("script-event-queued", 2), Eq("script:script-event-queued#0.t", 50000L), Eq("script:script-event-taken#0.t", 100000L),
                Eq("exec:2.entry", "A_Click"), Eq("exec:3.entry", "A_Click"), Count("script-started", 3),
                Eq("script:script-raised#0.arguments", List(S("before"))), Eq("script:script-raised#0.execution", 1L),
                Eq("script:script-raised#1.execution", 2L), Eq("script:script-raised#2.execution", 3L),
                Eq("script:script-raised#3.arguments", List(S("after"))), Eq("script:script-raised#3.execution", 1L), Eq("script:script-raised#3.t", 100000L),
                Order("script:script-ended#1", "script:script-raised#3"), Eq("exec:1.status", "completed"),
            ]));

        // Click is not observed (no handler, no Wait For): ignored. DoubleClick runs its handler at idle.
        string dbl = Src("""
            Version 1.0
            Dim WithEvents A As Character
            Event Got()
            Public Sub Main()
                Set A = HostCharacter("a")
            End Sub
            Private Sub A_DoubleClick()
                RaiseEvent Got()
            End Sub
            """);
        list.Add(new("S12-double-click", "DoubleClick reaches its handler; an unobserved Click is ignored", ["CS §8.3", "CS §9.5"],
            Input(dbl, ["a"], [Create(), Run(), Advance(0), Click(), Step("reportDoubleClick", ("agent", "a")), Advance(10)]),
            [
                Count("script-event-queued", 1), Eq("script:script-event-queued#0.event", "DoubleClick"), Eq("exec:2.entry", "A_DoubleClick"),
                Eq("script:script-raised#0.execution", 2L), Eq("script:script-raised#0.t", 0L),
            ]));

        // Both events queued at 0 while Main sleeps; DoEvents at 10: the Click handler fails (11, division by zero), which ends that
        // handler only; the DoubleClick handler runs next; Main continues and completes.
        string failing = Src("""
            Version 1.0
            Dim WithEvents A As Character
            Event Got(ByVal N As Long)
            Public Sub Main()
                Set A = HostCharacter("a")
                Sleep 10
                DoEvents
                RaiseEvent Got(1)
            End Sub
            Private Sub A_Click()
                Dim N As Long
                N = 1 \ 0
            End Sub
            Private Sub A_DoubleClick()
                RaiseEvent Got(2)
            End Sub
            """);
        list.Add(new("S12-failing-handler", "A failing handler run by DoEvents fails only itself; DoEvents continues and the caller completes", ["CS §9.5"],
            Input(failing, ["a"], [Create(), Run(), Advance(0), Click(), Step("reportDoubleClick", ("agent", "a")), Advance(100)]),
            [
                Eq("exec:2.entry", "A_Click"), Eq("exec:2.status", "failed"), Eq("exec:2.error", Err(11, Id(failing, 12))),
                Eq("exec:3.entry", "A_DoubleClick"), Eq("exec:3.status", "completed"),
                Eq("script:script-raised#0.arguments", List(L(2))), Eq("script:script-raised#0.execution", 3L),
                Eq("script:script-raised#1.arguments", List(L(1))), Eq("script:script-raised#1.execution", 1L), Eq("script:script-raised#1.t", 10000L),
                Eq("exec:1.status", "completed"),
            ]));

        // A click arrives (taken at 10) while Main waits for a deferred host call; the handler waits until the instance is idle: the call
        // completes at 20, Main finishes, then the handler runs at 20.
        string during = Src("""
            Version 1.0
            Dim WithEvents A As Character
            Dim C As Calc
            Event Got(ByVal S As String)
            Public Sub Main()
                Set A = HostCharacter("a")
                Set C = HostObject("calc")
                RaiseEvent Got(CStr(C.Add(1, 2)))
            End Sub
            Private Sub A_Click()
                RaiseEvent Got("click")
            End Sub
            """);
        list.Add(new("S12-event-during-host-call", "An event during a pending host call is queued; its handler runs after the execution ends", ["CS §9.5", "CS §10.2"],
            Input(during, ["a"], [Create(), Run(), Advance(10), Click(), Advance(20), Step("hostCallComplete", ("call", 1L), ("result", L(3))), Advance(30)],
                Calc(Obj(("Add", Obj(("defer", true)))))),
            [
                Eq("script:script-event-queued#0.t", 10000L), Eq("script:script-event-taken#0.t", 20000L), Eq("script:script-event-taken#0.execution", 2L),
                Eq("script:script-raised#0.arguments", List(S("3"))), Eq("script:script-raised#0.execution", 1L), Eq("script:script-raised#0.t", 20000L),
                Eq("script:script-raised#1.arguments", List(S("click"))), Eq("script:script-raised#1.execution", 2L),
                Order("script:script-raised#0", "script:script-event-taken#0"),
            ]));

        // CS §8.2/§9.5: Unload ends the subscription but leaves the variable's queued events; the handler runs when Main ends at 100.
        string unload = Src("""
            Version 1.0
            Dim WithEvents O As Character
            Event Got()
            Public Sub Main()
                Set O = LoadCharacter("owl")
                Sleep 100
                Unload O
            End Sub
            Private Sub O_Click()
                RaiseEvent Got()
            End Sub
            """);
        var input = Input(unload, [], [Create(), Run(), Advance(50), Click("owl"), Advance(500)]);
        ((Map)input["bindings"]!)["loadable"] = Obj(("owl", Obj(("character", "runtime"), ("characterSha256", RuntimeSha))));
        list.Add(new("S12-unload-keeps-queued", "Unload keeps the variable's queued events: their handler still runs", ["CS §8.2", "CS §9.5"],
            input,
            [
                Eq("script:script-event-queued#0.t", 50000L), Count("script-event-removed", 0), Eq("script:script-event-taken#0.t", 100000L),
                Eq("exec:2.entry", "O_Click"), Eq("exec:2.status", "completed"), Eq("script:script-raised#0.execution", 2L),
            ]));
    }

    // ------------------------------------------------------------------ S10 debugger (CS §16.2)
    static void ReviewDebugger(List<Scenario> list)
    {
        // Breakpoint before the call (0); Into: before Greet's first statement (0); Over: Greet's Play runs (0–300), pause before the next
        // (300); Out: Wave runs (300–500) and Greet returns, pause before Main's next statement (500); Resume: Wave 500–700.
        string steps = Src("""
            Version 1.0
            Dim A As Character
            Public Sub Main()
                Set A = HostCharacter("a")
                Greet
                A.Play "Wave"
            End Sub
            Private Sub Greet()
                A.Play "Greet"
                A.Play "Wave"
            End Sub
            """);
        Map Debug(string mode) => Step("debugStep", ("mode", mode));
        list.Add(new("S10-debugger-step-into-out", "Step Into enters the procedure, Over runs a suspended request to completion, Out returns to the caller", ["CS §16.2", "E.2"],
            Input(steps, ["a"], [Create(), Step("debugBreakpoints", ("statements", List(Id(steps, 5)))), Run(), Advance(1000),
                Debug("into"), Advance(1000), Debug("over"), Advance(1000), Debug("out"), Advance(1000), Step("debugResume"), Advance(2000)]),
            [
                Eq("script:script-paused#0.t", 0L), Eq("script:script-paused#0.reason", "breakpoint"), Eq("script:script-paused#0.statement", Id(steps, 5)),
                Eq("script:script-paused#1.t", 0L), Eq("script:script-paused#1.reason", "step"), Eq("script:script-paused#1.statement", Id(steps, 9)),
                Eq("script:script-paused#1.callStack", List(Obj(("procedure", "Greet"), ("statement", Id(steps, 9))), Obj(("procedure", "Main"), ("statement", Id(steps, 5))))),
                Eq("script:script-paused#2.t", 300000L), Eq("script:script-paused#2.statement", Id(steps, 10)),
                Eq("script:script-paused#3.t", 500000L), Eq("script:script-paused#3.statement", Id(steps, 6)),
                Eq("script:script-paused#3.callStack", List(Obj(("procedure", "Main"), ("statement", Id(steps, 6))))),
                Count("script-paused", 4), Eq("script:script-ended#0.t", 700000L), Eq("exec:1.status", "completed"),
            ]));
    }
}
