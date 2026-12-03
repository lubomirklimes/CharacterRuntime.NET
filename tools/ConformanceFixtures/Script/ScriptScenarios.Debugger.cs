using static CharacterRuntime.Conformance.Canonical;
using Map = System.Collections.Generic.SortedDictionary<string, object?>;

namespace CharacterRuntime.Conformance.Fixtures.Script;

/// <summary>
/// S17 <c>script-run</c> designs (Conformance.md §13.5 <i>Inspection</i>, CS §16.6): execution contexts and their states, the suspended
/// context of <c>script-paused</c>, frames of a selected context, the reasons <c>breakpoint</c>, <c>step</c> and <c>pause</c> and their
/// precedence, pending pauses, no branch starting while the instance is suspended, variable categories, array metadata and element pages.
/// The key assertions are derived by hand from CS §9.3, §9.4 and §16.6.
/// </summary>
public static partial class ScriptScenarios
{
    static Map Inspect(params (string, object?)[] members) => Step("debugInspect", members);
    static Map Ctx(long execution, params long[] branch) => Obj(("execution", execution), ("branch", ListOf(branch.Select(b => (object?)b))));
    static List<object?> Path(params long[] ids) => ListOf(ids.Select(b => (object?)b));
    static Map Frame(string procedure, long statement) => Obj(("procedure", procedure), ("statement", statement));

    static void Debugger(List<Scenario> list)
    {
        // ------------------------------------------------------------------ contexts of a Parallel, stepping out of a branch
        string par = Src("""
            Version 1.0
            Dim A As Character
            Dim B As Character
            Event Out(ByVal S As String)
            Public Sub Main()
                Dim Total As Long
                Set A = HostCharacter("a")
                Set B = HostCharacter("b")
                Total = 5
                Parallel
                Branch
                    A.Play "Greet"
                Branch
                    Sleep 100
                    RaiseEvent Out("two")
                Branch
                    B.Play "Wave"
                End Parallel
                RaiseEvent Out("done")
            End Sub
            """);
        long b1 = Id(par, 11), b2 = Id(par, 13), b3 = Id(par, 16);
        list.Add(new("S17-contexts-parallel", "The contexts of a Parallel: identity, kind, parent, position, state and blocking point; the suspended branch", ["CS §16.6", "CS §16.4", "CF §13.5"],
            Input(par, ["a", "b"], [Create(), Step("debugBreakpoints", ("statements", List(Id(par, 15)))), Run(), Advance(1000),
                Inspect(("frames", List(Ctx(1, b1), Ctx(1, b2))), ("module", true)),
                Step("debugStep", ("mode", "over")), Advance(1000), Inspect(), Step("debugResume"), Advance(1000), Inspect()]),
            [
                Eq("script:script-paused#0.t", 100000L), Eq("script:script-paused#0.reason", "breakpoint"), Eq("script:script-paused#0.branch", Path(b2)),
                Eq("script:script-paused#0.statement", Id(par, 15)),
                Eq("inspect:0.suspended", true), Eq("inspect:0.suspendPending", false),
                Eq("inspect:0.contexts.0.kind", "execution"), Eq("inspect:0.contexts.0.branch", Path()), Eq("inspect:0.contexts.0.state", "waiting"),
                Eq("inspect:0.contexts.0.wait", "branches"), Eq("inspect:0.contexts.0.statement", Id(par, 10)), Eq("inspect:0.contexts.0.parent", null),
                Eq("inspect:0.contexts.1.branch", Path(b1)), Eq("inspect:0.contexts.1.kind", "branch"), Eq("inspect:0.contexts.1.state", "waiting"),
                Eq("inspect:0.contexts.1.wait", "request"), Eq("inspect:0.contexts.1.parent", Path()),
                Eq("inspect:0.contexts.1.parallel", Obj(("statement", Id(par, 10)), ("any", false), ("index", 1L))),
                Eq("inspect:0.contexts.2.branch", Path(b2)), Eq("inspect:0.contexts.2.state", "suspended"), Eq("inspect:0.contexts.2.suspension", true),
                Eq("inspect:0.contexts.2.wait", null), Eq("inspect:0.contexts.2.statement", Id(par, 15)),
                Eq("inspect:0.contexts.2.callStack", List(Frame("Main", Id(par, 15)))),
                Eq("inspect:0.contexts.3.branch", Path(b3)), Eq("inspect:0.contexts.3.state", "waiting"), Eq("inspect:0.contexts.3.wait", "request"),
                Eq("inspect:0.contexts.3.parallel.index", 3L), Eq("inspect:0.contexts.3.suspension", false),
                Eq("inspect:0.frames.0.frames.0.statement", Id(par, 12)), Eq("inspect:0.frames.1.frames.0.statement", Id(par, 15)),
                Eq("inspect:0.frames.0.frames.0.variables.0.name", "Total"), Eq("inspect:0.frames.0.frames.0.variables.0.category", "local"),
                Eq("inspect:0.frames.0.frames.0.variables.0.value", L(5)),
                Eq("inspect:0.module.0.name", "A"), Eq("inspect:0.module.0.value", Obj(("character", "a"))), Eq("inspect:0.module.0.category", "module"),
                // stepping over the last statement of a branch continues as a step over the Parallel: it pauses after the block
                Eq("script:script-paused#1.t", 300000L), Eq("script:script-paused#1.reason", "step"), Eq("script:script-paused#1.branch", Path()),
                Eq("script:script-paused#1.statement", Id(par, 19)), Eq("inspect:1.contexts.0.state", "suspended"),
                Count("script-paused", 2), Eq("inspect:2.contexts", List()), Eq("inspect:2.suspended", false), Eq("exec:1.status", "completed"),
            ]));

        // ------------------------------------------------------------------ nested Parallel inside Parallel Any
        string nested = Src("""
            Version 1.0
            Dim A As Character
            Event Out(ByVal S As String)
            Public Sub Main()
                Set A = HostCharacter("a")
                Parallel Any
                Branch
                    A.Play "Forever"
                Branch
                    Parallel
                    Branch
                        Sleep 50
                        RaiseEvent Out("inner")
                    Branch
                        Sleep 80
                    End Parallel
                End Parallel
                RaiseEvent Out("after")
            End Sub
            """);
        long o1 = Id(nested, 7), o2 = Id(nested, 9), i1 = Id(nested, 11), i2 = Id(nested, 14);
        list.Add(new("S17-contexts-nested", "Nested branch paths in pre-order; a finished branch stays while its Parallel runs; Parallel Any cancels the loser", ["CS §16.6", "CS §9.4"],
            Input(nested, ["a"], [Create(), Step("debugBreakpoints", ("statements", List(Id(nested, 13)))), Run(), Advance(1000),
                Inspect(("frames", List(Ctx(1, o2, i1)))), Step("debugBreakpoints", ("statements", List())), Step("debugResume"), Advance(60), Inspect(), Advance(1000), Inspect()]),
            [
                Eq("script:script-paused#0.t", 50000L), Eq("script:script-paused#0.branch", Path(o2, i1)),
                Eq("inspect:0.contexts.0.branch", Path()), Eq("inspect:0.contexts.1.branch", Path(o1)), Eq("inspect:0.contexts.2.branch", Path(o2)),
                Eq("inspect:0.contexts.3.branch", Path(o2, i1)), Eq("inspect:0.contexts.4.branch", Path(o2, i2)),
                Eq("inspect:0.contexts.1.parallel", Obj(("statement", Id(nested, 6)), ("any", true), ("index", 1L))),
                Eq("inspect:0.contexts.2.wait", "branches"), Eq("inspect:0.contexts.3.parent", Path(o2)),
                Eq("inspect:0.contexts.3.parallel", Obj(("statement", Id(nested, 10)), ("any", false), ("index", 1L))),
                Eq("inspect:0.contexts.3.state", "suspended"), Eq("inspect:0.contexts.4.wait", "sleep"), Eq("inspect:0.contexts.4.until", 80000L),
                Eq("inspect:0.frames.0.frames.0.procedure", "Main"), Eq("inspect:0.frames.0.frames.0.statement", Id(nested, 13)),
                Eq("inspect:1.contexts.3.state", "completed"), Eq("inspect:1.contexts.3.procedure", null), Eq("inspect:1.contexts.3.statement", null),
                Eq("inspect:1.contexts.3.callStack", List()), Eq("inspect:1.contexts.4.state", "waiting"),
                Eq("script:script-request-ended#0.status", "cancelled"), Eq("script:script-request-ended#0.t", 80000L),
                Eq("script:script-raised#1.arguments", List(S("after"))), Eq("script:script-raised#1.t", 80000L),
                Eq("inspect:2.contexts", List()), Eq("exec:1.status", "completed"),
            ]));

        // ------------------------------------------------------------------ reasons and their precedence
        string reasons = Src("""
            Version 1.0
            Event Out(ByVal S As String)
            Public Sub Main()
                Sleep 100
                RaiseEvent Out("a")
                Helper
                RaiseEvent Out("b")
            End Sub
            Sub Helper()
                RaiseEvent Out("h")
            End Sub
            """);
        list.Add(new("S17-pause-reasons", "An explicit pause has reason pause; steps have reason step; a breakpoint wins over a pending pause at the same statement", ["CS §16.6"],
            Input(reasons, [], [Create(), Run(), Advance(50), Step("debugSuspend"), Inspect(), Advance(1000), Inspect(),
                Step("debugStep", ("mode", "into")), Advance(1000), Step("debugStep", ("mode", "into")), Advance(1000),
                Step("debugSuspend"), Inspect(), Step("debugBreakpoints", ("statements", List(Id(reasons, 7)))), Step("debugResume"), Step("debugSuspend"),
                Inspect(), Advance(1000), Inspect(), Step("debugResume"), Advance(1000)]),
            [
                Eq("inspect:0.suspendPending", true), Eq("inspect:0.suspended", false), Eq("inspect:0.contexts.0.wait", "sleep"),
                Eq("inspect:0.contexts.0.until", 100000L), Eq("inspect:0.contexts.0.state", "waiting"),
                Eq("script:script-paused#0.t", 100000L), Eq("script:script-paused#0.reason", "pause"), Eq("script:script-paused#0.statement", Id(reasons, 5)),
                Eq("script:script-paused#0.branch", Path()), Eq("inspect:1.suspendPending", false), Eq("inspect:1.suspended", true),
                Eq("script:script-paused#1.reason", "step"), Eq("script:script-paused#1.statement", Id(reasons, 6)),
                Eq("script:script-paused#2.reason", "step"), Eq("script:script-paused#2.statement", Id(reasons, 10)),
                Eq("script:script-paused#2.callStack", List(Frame("Helper", Id(reasons, 10)), Frame("Main", Id(reasons, 6)))),
                Eq("inspect:2.suspendPending", false),                                 // suspend while suspended does nothing
                Eq("inspect:3.suspendPending", true), Eq("inspect:3.suspended", false),
                Eq("script:script-paused#3.reason", "breakpoint"), Eq("script:script-paused#3.statement", Id(reasons, 7)),
                Eq("inspect:4.suspendPending", false), Count("script-paused", 4), Eq("exec:1.status", "completed"),
            ]));

        // ------------------------------------------------------------------ withdrawing a pending pause
        string withdraw = Src("""
            Version 1.0
            Event Out(ByVal S As String)
            Public Sub Main()
                Sleep 100
                RaiseEvent Out("a")
            End Sub
            """);
        list.Add(new("S17-pause-withdraw", "cancelSuspend withdraws a pending pause (true), then has nothing to withdraw (false); no pause happens", ["CS §16.6", "CF §13.5"],
            Input(withdraw, [], [Create(), Run(), Advance(50), Step("debugSuspend"), Step("debugCancelSuspend"), Step("debugCancelSuspend"), Inspect(), Advance(1000)]),
            [
                Eq("calls:0.op", "debugCancelSuspend"), Eq("calls:0.result", true), Eq("calls:1.result", false),
                Eq("inspect:0.suspendPending", false), Count("script-paused", 0), Eq("script:script-raised#0.t", 100000L), Eq("exec:1.status", "completed"),
            ]));

        // ------------------------------------------------------------------ a pending pause outlives the execution
        string next = Src("""
            Version 1.0
            Dim A As Character
            Public Sub Main()
                Set A = HostCharacter("a")
                A.Play "Greet"
            End Sub
            Public Sub Second()
                A.Play "Wave"
            End Sub
            """);
        list.Add(new("S17-pause-next-execution", "A pause requested while the last request runs stays pending after the execution ends and takes effect in the next one", ["CS §16.6"],
            Input(next, ["a"], [Create(), Run(), Advance(100), Step("debugSuspend"), Advance(1000), Inspect(), Run("Second"), Advance(1000), Inspect(),
                Step("debugResume"), Advance(2000)]),
            [
                Eq("exec:1.status", "completed"), Eq("inspect:0.suspendPending", true), Eq("inspect:0.contexts", List()),
                Eq("script:script-paused#0.execution", 2L), Eq("script:script-paused#0.reason", "pause"), Eq("script:script-paused#0.statement", Id(next, 8)),
                Eq("script:script-paused#0.t", 1000000L), Eq("inspect:1.contexts.0.execution", 2L), Eq("inspect:1.contexts.0.state", "suspended"),
                Eq("exec:2.status", "completed"),
            ]));

        // ------------------------------------------------------------------ nothing starts while suspended
        string hold = Src("""
            Version 1.0
            Event Out(ByVal S As String)
            Public Sub Main()
                Parallel
                Branch
                    RaiseEvent Out("one")
                    Sleep 10
                    RaiseEvent Out("one later")
                Branch
                    RaiseEvent Out("two")
                End Parallel
            End Sub
            """);
        list.Add(new("S17-suspension-holds-branches", "A suspension in the first branch stops the Parallel from starting the next branch until the first one blocks after resuming", ["CS §16.6", "CS §9.4"],
            Input(hold, [], [Create(), Step("debugBreakpoints", ("statements", List(Id(hold, 6)))), Run(), Advance(0), Inspect(), Step("debugResume"), Advance(100)]),
            [
                Eq("script:script-paused#0.branch", Path(Id(hold, 5))), Eq("inspect:0.contexts.2.state", "not-started"), Eq("inspect:0.contexts.2.statement", null),
                Eq("inspect:0.contexts.1.state", "suspended"), Eq("inspect:0.contexts.0.wait", "branches"),
                Order("script:script-paused#0", "script:script-raised#0"),
                Eq("script:script-raised#0.arguments", List(S("one"))), Eq("script:script-raised#1.arguments", List(S("two"))),
                Eq("script:script-raised#1.t", 0L), Eq("script:script-raised#2.arguments", List(S("one later"))), Eq("script:script-raised#2.t", 10000L),
            ]));

        // ------------------------------------------------------------------ variables: categories, recursion, arrays
        string vars = Src("""
            Version 1.0
            Private Type Point
                X As Long
                Y As Long
            End Type
            Dim Path(1 To 3) As Point
            Dim Big() As Long
            Dim Grid(-1 To 1, 2 To 3) As Integer
            Dim Pending() As String
            Dim WithEvents Owl As Character
            Event Out(ByVal S As String)
            Public Sub Main()
                Dim Total As Long
                ReDim Big(1 To 500000)
                Big(500000) = 7
                Grid(1, 3) = 4
                Path(2).X = 9
                Total = Depth(3, Total, Big)
            End Sub
            Function Depth(ByVal N As Long, Acc As Long, Values() As Long) As Long
                Static Calls As Long
                Dim Here As Long
                Calls = Calls + 1
                Here = N * 10
                If N > 1 Then
                    Depth = Depth(N - 1, Acc, Values) + Here
                Else
                    RaiseEvent Out("bottom")
                    Depth = Here
                End If
            End Function
            """);
        list.Add(new("S17-variables-and-arrays", "Variable categories and passing, recursion frames, Static locals, array metadata and element pages", ["CS §16.6", "CF §13.5"],
            Input(vars, [], [Create(), Step("debugBreakpoints", ("statements", List(Id(vars, 28)))), Run(), Advance(0),
                Inspect(("frames", List(Ctx(1))), ("module", true), ("elements", List(
                    Obj(("variable", "Big"), ("start", 499998L), ("count", 5L)),
                    Obj(("variable", "Grid"), ("start", 0L), ("count", 10L)),
                    Obj(("variable", "Path"), ("start", 1L), ("count", 1L)),
                    Obj(("variable", "Pending"), ("start", 0L), ("count", 3L)),
                    Obj(("execution", 1L), ("branch", List()), ("frame", 0L), ("variable", "Values"), ("start", 0L), ("count", 1L))))),
                Step("debugResume"), Advance(10)]),
            [
                Eq("inspect:0.frames.0.frames.0.procedure", "Depth"), Eq("inspect:0.frames.0.frames.3.procedure", "Main"),
                Eq("inspect:0.frames.0.frames.0.variables.0.name", "N"), Eq("inspect:0.frames.0.frames.0.variables.0.category", "parameter"),
                Eq("inspect:0.frames.0.frames.0.variables.0.passing", "ByVal"), Eq("inspect:0.frames.0.frames.0.variables.0.value", L(1)),
                Eq("inspect:0.frames.0.frames.1.variables.0.value", L(2)), Eq("inspect:0.frames.0.frames.2.variables.0.value", L(3)),
                Eq("inspect:0.frames.0.frames.0.variables.1.name", "Acc"), Eq("inspect:0.frames.0.frames.0.variables.1.passing", "ByRef"),
                Eq("inspect:0.frames.0.frames.0.variables.2.name", "Values"), Eq("inspect:0.frames.0.frames.0.variables.2.passing", "array"),
                Eq("inspect:0.frames.0.frames.0.variables.2.value", Obj(("array", Obj(("elementType", "Long"), ("allocated", true), ("fixed", false),
                    ("rank", 1L), ("bounds", List(List(1L, 500000L))), ("count", 500000L))))),
                Eq("inspect:0.frames.0.frames.0.variables.3.name", "Depth"), Eq("inspect:0.frames.0.frames.0.variables.3.category", "result"),
                Eq("inspect:0.frames.0.frames.0.variables.4.name", "Here"), Eq("inspect:0.frames.0.frames.0.variables.4.category", "local"),
                Eq("inspect:0.frames.0.frames.0.variables.4.value", L(10)), Eq("inspect:0.frames.0.frames.2.variables.4.value", L(30)),
                Eq("inspect:0.frames.0.frames.0.variables.5.name", "Calls"), Eq("inspect:0.frames.0.frames.0.variables.5.category", "static"),
                Eq("inspect:0.frames.0.frames.0.variables.5.value", L(3)), Eq("inspect:0.frames.0.frames.2.variables.5.value", L(3)),
                Eq("inspect:0.frames.0.frames.0.variables.4.line", 22L), Eq("inspect:0.frames.0.frames.0.variables.4.column", 9L),
                Eq("inspect:0.module.0.name", "Path"), Eq("inspect:0.module.0.value.array.count", 3L), Eq("inspect:0.module.0.value.array.fixed", true),
                Eq("inspect:0.module.2.value.array.bounds", List(List(-1L, 1L), List(2L, 3L))), Eq("inspect:0.module.2.value.array.count", 6L),
                Eq("inspect:0.module.3.value", Obj(("array", Obj(("elementType", "String"), ("allocated", false), ("fixed", false), ("rank", 0L), ("bounds", null), ("count", 0L))))),
                Eq("inspect:0.module.4.withEvents", true), Eq("inspect:0.module.4.value", null), Eq("inspect:0.module.4.category", "module"),
                Eq("inspect:0.elements.0.0.name", "(499999)"), Eq("inspect:0.elements.0.1.name", "(500000)"), Eq("inspect:0.elements.0.1.value", L(7)),
                Eq("inspect:0.elements.0.1.category", "element"), Eq("inspect:0.elements.0.1.line", null),
                Eq("inspect:0.elements.1.0.name", "(-1, 2)"), Eq("inspect:0.elements.1.1.name", "(-1, 3)"), Eq("inspect:0.elements.1.5.name", "(1, 3)"),
                Eq("inspect:0.elements.1.5.value", List("Integer", 4L)),
                Eq("inspect:0.elements.2.0.name", "(2)"), Eq("inspect:0.elements.2.0.value.fields.0.value", L(9)),
                Eq("inspect:0.elements.2.0.value.fields.0.category", "field"), Eq("inspect:0.elements.3", List()),
                Eq("inspect:0.elements.4.0.name", "(1)"), Eq("exec:1.status", "completed"),
            ]));

        // ------------------------------------------------------------------ handler kind, host calls and event waits
        string waits = Src("""
            Version 1.0
            Dim WithEvents A As Character
            Dim WithEvents Ed As Editor
            Public Sub Main()
                Set A = HostCharacter("a")
                Set Ed = HostObject("ed")
                Parallel
                Branch
                    Ed.Ask
                Branch
                    Wait For Ed.Done
                End Parallel
            End Sub
            Private Sub A_Click()
                Sleep 20
            End Sub
            """);
        var editor = Obj(("name", "ed"), ("behavior", Obj(("Ask", Obj(("defer", true))))), ("properties", Obj()),
            ("interface", Obj(("interface", "Editor"), ("members", List(Obj(("name", "Ask"), ("kind", "sub"), ("parameters", List())))),
                ("events", List(Obj(("name", "Done"), ("parameters", List())))))));
        list.Add(new("S17-contexts-waits-and-handler", "Blocking points host-call and event; a handler execution has kind handler", ["CS §16.6", "CS §9.5"],
            Input(waits, ["a"], [Create(), Run(), Advance(10), Inspect(), Step("hostCallComplete", ("call", 1L), ("result", null)),
                Step("hostEvent", ("object", "ed"), ("event", "Done"), ("arguments", List())), Advance(20), Inspect(),
                Step("reportClick", ("agent", "a")), Advance(25), Inspect(), Advance(100)], editor),
            [
                Eq("inspect:0.contexts.0.wait", "branches"), Eq("inspect:0.contexts.1.wait", "host-call"), Eq("inspect:0.contexts.2.wait", "event"),
                Eq("inspect:1.contexts", List()), Eq("exec:1.status", "completed"),
                Eq("inspect:2.contexts.0.execution", 2L), Eq("inspect:2.contexts.0.kind", "handler"), Eq("inspect:2.contexts.0.wait", "sleep"),
                Eq("inspect:2.contexts.0.until", 40000L), Eq("inspect:2.contexts.0.procedure", "A_Click"), Eq("exec:2.status", "completed"),
            ]));
    }
}
