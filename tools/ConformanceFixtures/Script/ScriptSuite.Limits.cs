using static CharacterRuntime.Conformance.Canonical;

namespace CharacterRuntime.Conformance.Fixtures.Script;

// Expectations written by hand from CharacterScript.md; floating-point values (bit patterns) computed with an independent exact
// reference (rational arithmetic; fdlibm 5.3 compiled from the netlib sources without contraction), never with a CharacterScript
// implementation. Statement positions are (line, ordinal) pairs resolved by ScriptSuite.StatementId.
public static partial class ScriptSuite
{
    /// <summary>S15: run-time limits of CS §17 that script-eval can observe (call depth, storage cells, string data).</summary>
    static void Limits()
    {
        Eval("S15-call-depth", "The call depth (Main included) is limited to 64: the 65th frame is error 28", ["CS §17", "CS §7.3"],
            Src("""
            Version 1.0
            Dim Depth As Long
            Public Sub Main()
                On Error Resume Next
                Deep
                RaiseEvent Lng(Err.Number)
                RaiseEvent Lng(Depth)
            End Sub

            Private Sub Deep()
                Depth = Depth + 1
                Deep '@deep
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(28)), R("Lng", L(63))],
            errors: [Er(28, 12, true)]);

        Eval("S15-storage-cells", "Exactly 1,000,000 storage cells fit; one more cell (an element, a frame) is error 7 and changes nothing", ["CS §17", "decision B.6"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim x As Long
                Dim a() As Byte
                On Error Resume Next
                ReDim a(1 To 1000000): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                ReDim a(1 To 999999): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                RaiseEvent Lng(UBound(a))
                P 1: RaiseEvent Lng(Err.Number): Err.Clear '@e3
                ReDim Preserve a(1 To 1000000): RaiseEvent Lng(Err.Number): Err.Clear '@e4
                RaiseEvent Lng(UBound(a))
                Erase a
                P 1: RaiseEvent Lng(Err.Number): Err.Clear '@e5
            End Sub

            Private Sub P(ByVal Y As Long)
                RaiseEvent Lng(Y)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(7)), R("Lng", L(0)), R("Lng", L(999999)), R("Lng", L(7)), R("Lng", L(7)), R("Lng", L(999999)), R("Lng", L(1)), R("Lng", L(0))],
            errors: [Er(7, 6, true), Er(7, 9, true), Er(7, 10, true)]);

        Eval("S15-string-data", "Strings held in storage cells total at most 16,777,216 scalar values; a write beyond is error 7 and changes nothing", ["CS §17", "decision B.6"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim s(1 To 256) As String
                Dim t As String
                Dim i As Long
                For i = 1 To 256
                    s(i) = String$(65536, "a")
                Next
                On Error Resume Next
                t = "b": RaiseEvent Lng(Err.Number): Err.Clear '@e1
                RaiseEvent Lng(Len(t))
                s(1) = s(1) & "": RaiseEvent Lng(Err.Number): Err.Clear '@e2
                s(2) = "c" & Left$(s(2), 65535): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                s(256) = ""
                t = "b": RaiseEvent Lng(Err.Number): Err.Clear '@e4
                RaiseEvent Txt(t)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(7)), R("Lng", L(0)), R("Lng", L(0)), R("Lng", L(0)), R("Lng", L(0)), R("Txt", S("b"))],
            errors: [Er(7, 10, true)]);

        Eval("S15-call-depth-host-limit", "With callDepth 10, Main and nine nested frames run; the eleventh frame is error 28", ["CS §17", "CF §13.1", "decision F.5"],
            Src("""
            Version 1.0
            Dim Depth As Long
            Public Sub Main()
                On Error Resume Next
                Deep
                RaiseEvent Lng(Err.Number)
                RaiseEvent Lng(Depth)
            End Sub

            Private Sub Deep()
                Depth = Depth + 1
                Deep '@deep
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(28)), R("Lng", L(9))],
            errors: [Er(28, 12, true)],
            limits: Obj(("callDepth", 10L)));

        Eval("S15-call-depth-arguments", "A function called in the arguments of a call is a frame of its own: at the depth limit it fails with 28 at the statement of the deepest frame", ["CS §17.1", "CS §7.3"],
            Src("""
            Version 1.0
            Public Sub Main()
                P 1
            End Sub

            Private Sub P(ByVal N As Long)
                RaiseEvent Lng(N)
                P Side(N + 1) '@call
            End Sub

            Private Function Side(ByVal N As Long) As Long
                RaiseEvent Lng(100 + N)
                Side = N
            End Function

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(1)), R("Lng", L(102)), R("Lng", L(2))],
            errors: [Er(28, 8, false)],
            error: Fail(28, 8),
            limits: Obj(("callDepth", 3L)));

        Eval("S15-call-depth-innermost-handler", "Error 28 is raised at the call statement in the deepest frame, whose own handler catches it; the frames then return normally", ["CS §17", "CS §12.2"],
            Src("""
            Version 1.0
            Dim Depth As Long
            Public Sub Main()
                Deep
                RaiseEvent Lng(Depth)
            End Sub

            Private Sub Deep()
                On Error GoTo H
                Depth = Depth + 1
                Deep '@deep
                Exit Sub
            H:
                RaiseEvent Lng(Depth)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(5)), R("Lng", L(5))],
            errors: [Er(28, 11, true)],
            limits: Obj(("callDepth", 6L)));

        Eval("S15-storage-cells-host-limit", "With storageCells 20: a dynamic array, ByVal parameters and Function results each need cells; error 7 at the call statement; a frame without cells always fits", ["CS §17", "CS §17.1", "CF §13.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim x As Long
                Dim a() As Long
                On Error Resume Next
                ReDim a(1 To 20): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                ReDim a(1 To 19): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                P 1: RaiseEvent Lng(Err.Number): Err.Clear '@e3
                Call Q: RaiseEvent Lng(Err.Number): Err.Clear '@e4
                x = F(): RaiseEvent Lng(Err.Number): Err.Clear '@e5
                ReDim a(1 To 18): RaiseEvent Lng(Err.Number): Err.Clear '@e6
                P 1: RaiseEvent Lng(Err.Number): Err.Clear '@e7
                x = F(): RaiseEvent Lng(Err.Number): Err.Clear '@e8
                RaiseEvent Lng(x)
            End Sub

            Private Sub P(ByVal Y As Long)
                RaiseEvent Lng(Y)
            End Sub

            Private Sub Q()
                RaiseEvent Txt("q")
            End Sub

            Private Function F() As Long
                F = 3
            End Function

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(7)), R("Lng", L(0)), R("Lng", L(7)), R("Txt", S("q")), R("Lng", L(0)), R("Lng", L(7)), R("Lng", L(0)), R("Lng", L(1)), R("Lng", L(0)), R("Lng", L(0)), R("Lng", L(3))],
            errors: [Er(7, 6, true), Er(7, 8, true), Er(7, 10, true)],
            limits: Obj(("storageCells", 20L)));

        Eval("S15-storage-temporaries", "With storageCells 6: an argument temporary is allocated when its argument is evaluated, before later arguments; a refused or failed call releases its temporaries", ["CS §17.1", "CS §7.4", "CF §13.1"],
            Src("""
            Version 1.0
            Private Type Pair
                A As Long
                B As Long
            End Type
            Dim M As Pair

            Public Sub Main()
                Dim n As Long
                On Error Resume Next
                n = K((M), (M), Mark(1)): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                n = K2((M), Mark(2), (M)): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                J (M): RaiseEvent Lng(Err.Number): Err.Clear
                J (M): RaiseEvent Lng(Err.Number)
            End Sub

            Private Function K(P As Pair, Q As Pair, R As Long) As Long
                K = 1
            End Function

            Private Function K2(P As Pair, R As Long, Q As Pair) As Long
                K2 = 1
            End Function

            Private Function Mark(ByVal V As Long) As Long
                RaiseEvent Lng(100 + V)
                Mark = V
            End Function

            Private Sub J(P As Pair)
                RaiseEvent Txt("j")
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            // module 2 cells + Main's local 1 = 3. @e1: the second (M) needs 2 more (7 > 6) before Mark(1) is evaluated. @e2: (M) holds
            // 2 (5) while Mark's frame needs 2 more (7 > 6). Nothing leaks: J's temporary fits, twice.
            [R("Lng", L(7)), R("Lng", L(7)), R("Txt", S("j")), R("Lng", L(0)), R("Txt", S("j")), R("Lng", L(0))],
            errors: [Er(7, 11, true), Er(7, 12, true)],
            limits: Obj(("storageCells", 6L)));

        Eval("S15-string-data-host-limit", "With stringData 10: strings held in cells (variables, ByVal parameters) count; expression temporaries do not", ["CS §17", "CS §17.1", "CF §13.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim s As String
                Dim t As String
                On Error Resume Next
                s = "abcdefghij"
                t = "k": RaiseEvent Lng(Err.Number): Err.Clear '@e1
                RaiseEvent Lng(Len(t))
                RaiseEvent Lng(Len(s & s & s))
                s = "abc"
                t = "defghij": RaiseEvent Lng(Err.Number): Err.Clear '@e2
                Show "x": RaiseEvent Lng(Err.Number): Err.Clear '@e3
                t = ""
                Show "x": RaiseEvent Lng(Err.Number): Err.Clear '@e4
            End Sub

            Private Sub Show(ByVal V As String)
                RaiseEvent Txt(V)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(7)), R("Lng", L(0)), R("Lng", L(30)), R("Lng", L(0)), R("Lng", L(7)), R("Txt", S("x")), R("Lng", L(0))],
            errors: [Er(7, 7, true), Er(7, 12, true)],
            limits: Obj(("stringData", 10L)));

        Eval("S15-array-elements-host-limit", "With arrayElements 10, ReDim of 10 elements fits and 11 is error 7 (array unchanged)", ["CS §17", "CS §17.1", "CF §13.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim a() As Byte
                On Error Resume Next
                ReDim a(9): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                ReDim a(10): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                ReDim a(1 To 2, 1 To 6): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                ReDim a(1 To 2, 1 To 5): RaiseEvent Lng(Err.Number): Err.Clear '@e4
                RaiseEvent Lng(UBound(a, 2))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(0)), R("Lng", L(7)), R("Lng", L(7)), R("Lng", L(0)), R("Lng", L(5))],
            errors: [Er(7, 6, true), Er(7, 7, true)],
            limits: Obj(("arrayElements", 10L)));

        Eval("S15-sleep-limits", "Sleep accepts 0 \u2026 600,000 ms (converted to Long); outside is error 5, beyond Long error 6", ["CS §9.3", "CS §17"],
            Src("""
            Version 1.0
            Public Sub Main()
                On Error Resume Next
                Sleep 600000: RaiseEvent Lng(Err.Number): Err.Clear '@e1
                Sleep 600001: RaiseEvent Lng(Err.Number): Err.Clear '@e2
                Sleep -1: RaiseEvent Lng(Err.Number): Err.Clear '@e3
                Sleep 2.5: RaiseEvent Lng(Err.Number): Err.Clear '@e4
                Sleep -0.5: RaiseEvent Lng(Err.Number): Err.Clear '@e5
                Sleep 3E+09: RaiseEvent Lng(Err.Number): Err.Clear '@e6
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(0)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(0)), R("Lng", L(0)), R("Lng", L(6))],
            errors: [Er(5, 5, true), Er(5, 6, true), Er(6, 9, true)]);

        Refuse("S15-refused-module-storage", "Module variables above the host's storageCells refuse createInstance (limit-exceeded)", ["CS §17", "CS §17.1", "CF §13.1"],
            Src("""
            Version 1.0
            Dim A(99) As Long
            Dim X As Long

            Public Sub Main()
            End Sub
            """),
            ["limit-exceeded"],
            limits: Obj(("storageCells", 100L)));

        Refuse("S15-refused-static-storage", "Static locals of every procedure, called or not, are allocated by createInstance", ["CS §17", "CS §17.1", "CF §13.1"],
            Src("""
            Version 1.0
            Dim A(49) As Long

            Public Sub Main()
            End Sub

            Private Sub NeverCalled()
                Static B(50) As Long
                B(0) = 1
            End Sub
            """),
            ["limit-exceeded"],
            limits: Obj(("storageCells", 100L)));

        Eval("S15-storage-exact-fit", "Module variables and Static locals exactly at the host's storageCells limit are accepted", ["CS §17", "CS §17.1", "CF §13.1"],
            Src("""
            Version 1.0
            Dim A(49) As Long
            Public Sub Main()
                RaiseEvent Lng(UBound(A))
            End Sub

            Private Sub NeverCalled()
                Static B(50) As Long
                B(0) = 1
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(49))],
            limits: Obj(("storageCells", 101L)));
    }
}
