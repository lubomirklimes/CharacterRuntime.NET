using static CharacterRuntime.Conformance.Canonical;

namespace CharacterRuntime.Conformance.Fixtures.Script;

// Expectations written by hand from CharacterScript.md; floating-point values (bit patterns) computed with an independent exact
// reference (rational arithmetic; fdlibm 5.3 compiled from the netlib sources without contraction), never with a CharacterScript
// implementation. Statement positions are (line, ordinal) pairs resolved by ScriptSuite.StatementId.
public static partial class ScriptSuite
{
    /// <summary>S14: errors, handlers, resumption and propagation (CS §12).</summary>
    static void Errors()
    {
        Eval("S14-on-error-goto", "On Error GoTo jumps to the handler; the error is reported as handled", ["CS §12.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim d As Double
                On Error GoTo Failed
                d = 1 / d '@a
                RaiseEvent Txt("not reached")
                Exit Sub
                Failed:
                RaiseEvent Lng(Err.Number)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(11))],
            errors: [Er(11, 5, true)]);

        Eval("S14-resume-next-after-call", "Resume Next after an error inside a called function continues after the call statement; the target is not written", ["CS §12.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim Ratio As Double
                Ratio = 7
                On Error GoTo Failed
                Ratio = Average(0)
                RaiseEvent Dbl(Ratio)
                Exit Sub
                Failed:
                RaiseEvent Lng(Err.Number)
                Resume Next
            End Sub

            Private Function Average(ByVal N As Long) As Double
                Average = 10 / N '@div
            End Function

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(11)), R("Dbl", D("401c000000000000"))],
            errors: [Er(11, 15, true)]);

        Eval("S14-block-headers", "An error in a block header makes the whole block the statement: Resume Next continues after its end", ["CS §12.2"],
            Src("""
            Version 1.0
            Private Type Cell
                V As Long
            End Type
            Public Sub Main()
                Dim d As Double
                Dim n As Long
                Dim cells(1) As Cell
                On Error Resume Next
                If 1 / d > 0 Then '@if
                    RaiseEvent Txt("then")
                Else
                    RaiseEvent Txt("else")
                End If
                RaiseEvent Txt("after if")
                If d = 0 Then
                    RaiseEvent Txt("first")
                ElseIf 1 / d > 0 Then
                    RaiseEvent Txt("second")
                End If
                If d = 1 Then '@elseif
                    RaiseEvent Txt("first")
                ElseIf 1 / d > 0 Then
                    RaiseEvent Txt("second")
                Else
                    RaiseEvent Txt("third")
                End If
                RaiseEvent Txt("after elseif")
                Select Case 1 \ d '@select
                Case 0
                    RaiseEvent Txt("case")
                End Select
                RaiseEvent Txt("after select")
                For n = 1 To 1 / d '@for
                    RaiseEvent Txt("body")
                Next
                RaiseEvent Txt("after for")
                n = 0
                Do '@do
                    n = n + 1
                Loop Until 1 / d > 0
                RaiseEvent Lng(n)
                While 1 / d > 0 '@while
                    RaiseEvent Txt("body")
                Wend
                With cells(5) '@with
                    .V = 1
                End With
                RaiseEvent Txt("after with")
                If Fails() Then '@iff
                    RaiseEvent Txt("then")
                End If
                RaiseEvent Txt("end")
            End Sub

            Private Function Fails() As Boolean
                Fails = CBool("maybe") '@fails
            End Function

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("after if")), R("Txt", S("first")), R("Txt", S("after elseif")), R("Txt", S("after select")), R("Txt", S("after for")), R("Lng", L(1)), R("Txt", S("after with")), R("Txt", S("end"))],
            errors: [Er(11, 10, true), Er(11, 21, true), Er(11, 29, true), Er(11, 34, true), Er(11, 39, true), Er(11, 43, true), Er(9, 46, true), Er(13, 57, true)]);

        Eval("S14-resume-label", "Resume label continues at the label", ["CS §12.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim d As Double
                On Error GoTo Handler
                d = 1 / d '@x
                RaiseEvent Txt("skipped")
                Continue:
                RaiseEvent Txt("continued")
                Exit Sub
                Handler:
                RaiseEvent Lng(Err.Number)
                Resume Continue
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(11)), R("Txt", S("continued"))],
            errors: [Er(11, 5, true)]);

        Eval("S14-on-error-goto-0", "On Error GoTo 0 disables the handler: the next error fails the execution", ["CS §12.2", "CS §12.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim d As Double
                On Error Resume Next
                d = 1 / d '@a
                RaiseEvent Txt("continued")
                On Error GoTo 0
                d = 1 / d '@b
                RaiseEvent Txt("never")
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("continued"))],
            errors: [Er(11, 5, true), Er(11, 8, false)],
            error: Fail(11, 8));

        Eval("S14-error-in-handler", "An error raised inside an active handler propagates to the caller", ["CS §12.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                On Error Resume Next
                Inner
                RaiseEvent Lng(Err.Number)
            End Sub

            Private Sub Inner()
                Dim d As Double
                On Error GoTo H
                d = 1 / d '@div
                Exit Sub
            H:
                RaiseEvent Lng(Err.Number)
                Err.Raise 1234 '@raise
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(11)), R("Lng", L(1234))],
            errors: [Er(11, 11, true), Er(1234, 15, true)]);

        Eval("S14-recursion", "Each activation has its own handler state; the innermost enabled handler catches", ["CS §12.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                R 3
            End Sub

            Private Sub R(ByVal N As Long)
                If N = 2 Then On Error GoTo H
                If N = 0 Then Err.Raise 5000 '@raise
                R N - 1
                RaiseEvent Lng(N)
                Exit Sub
            H:
                RaiseEvent Lng(100 + N + Err.Number - 5000)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(102)), R("Lng", L(3))],
            errors: [Er(5000, 8, true, 2)]);

        Eval("S14-partial-effects", "Writes made through ByRef before an error remain; a failing assignment writes nothing; evaluated operands have happened", ["CS §12.2", "CS §6.8"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim x As Long
                Dim a(2) As Long
                Dim d As Double
                On Error Resume Next
                x = 1
                W x
                RaiseEvent Lng(x)
                a(1) = 3
                a(1) = 1 / d '@arr
                RaiseEvent Lng(a(1))
                x = Side(1) + 1 / d '@expr
                RaiseEvent Lng(x)
            End Sub

            Private Sub W(A As Long)
                A = 5
                Err.Raise 1000 '@w
            End Sub

            Private Function Side(ByVal N As Long) As Long
                RaiseEvent Lng(N)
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
            [R("Lng", L(5)), R("Lng", L(3)), R("Lng", L(1)), R("Lng", L(5))],
            errors: [Er(1000, 19, true), Er(11, 11, true), Er(11, 13, true)]);

        Eval("S14-err-object", "Err.Number, Err.Source, Err.Description after Err.Raise with explicit values; Err.Clear; the range of Err.Raise", ["CS §12.2", "CS §12.3"],
            Src("""
            Version 1.0
            Public Sub Main()
                On Error Resume Next
                RaiseEvent Lng(Err.Number)
                Err.Raise 1000, "src", "desc" '@r1
                RaiseEvent Txt(Err.Number & "|" & Err.Source & "|" & Err.Description)
                Err.Clear
                RaiseEvent Txt(Err.Number & "|" & Err.Source & "|" & Err.Description)
                Err.Raise 0 '@r2
                RaiseEvent Lng(Err.Number)
                Err.Clear
                Err.Raise 65536 '@r3
                RaiseEvent Lng(Err.Number)
                Err.Clear
                Err.Raise 65535 '@r4
                RaiseEvent Lng(Err.Number)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(0)), R("Txt", S("1000|src|desc")), R("Txt", S("0||")), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(65535))],
            errors: [Er(1000, 5, true), Er(5, 9, true), Er(5, 12, true), Er(65535, 15, true)]);

        Eval("S14-exit-clears-err", "Exit Sub from an active handler clears Err", ["CS §12.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                On Error Resume Next
                Handled
                RaiseEvent Lng(Err.Number)
            End Sub

            Private Sub Handled()
                On Error GoTo H
                Err.Raise 1001 '@r
                Exit Sub
            H:
                RaiseEvent Lng(Err.Number)
                Exit Sub
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(1001)), R("Lng", L(0))],
            errors: [Er(1001, 10, true)]);

        Eval("S14-resume-without-error", "Resume outside a handler is error 20; unhandled, it fails the execution", ["CS §12.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                RaiseEvent Txt("before")
                Q
                RaiseEvent Txt("after")
            End Sub

            Private Sub Q()
                Resume Next '@r
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("before"))],
            errors: [Er(20, 9, false)],
            error: Fail(20, 9));

        Eval("S14-fail-fast", "An unhandled error ends the execution at once; the error is the failing statement's", ["CS §12.2", "CS §12.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim a(1) As Long
                RaiseEvent Txt("one")
                a(2) = 1 '@x
                RaiseEvent Txt("two")
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("one"))],
            errors: [Er(9, 5, false)],
            error: Fail(9, 5));

        Eval("S14-unhandled-in-callee", "An error not handled anywhere fails the execution with the statement where it occurred", ["CS §12.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                RaiseEvent Txt("one")
                Outer
                RaiseEvent Txt("two")
            End Sub

            Private Sub Outer()
                Inner
            End Sub

            Private Sub Inner()
                Err.Raise 20001 '@x
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("one"))],
            errors: [Er(20001, 13, false)],
            error: Fail(20001, 13));

        Eval("S14-on-error-clears-err", "Every On Error statement (Resume Next, GoTo 0, GoTo label) clears Err", ["CS §12.2", "decision F.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                On Error Resume Next
                Err.Raise 1000 '@a
                RaiseEvent Lng(Err.Number)
                On Error Resume Next
                RaiseEvent Lng(Err.Number)
                Err.Raise 1001 '@b
                On Error GoTo 0
                RaiseEvent Lng(Err.Number)
                On Error Resume Next
                Err.Raise 1002 '@c
                On Error GoTo H
                RaiseEvent Lng(Err.Number)
                Exit Sub
                H:
                RaiseEvent Lng(-1)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(1000)), R("Lng", L(0)), R("Lng", L(0)), R("Lng", L(0))],
            errors: [Er(1000, 4, true), Er(1001, 8, true), Er(1002, 12, true)]);

        Eval("S14-err-raise-forms", "Err.Raise converts the number with CLng; Source defaults to \"\" and Description is observed only when given; numbers outside 1 \u2026 65,535 are error 5; built-in errors have Source \"\"", ["CS §12.2", "CS §12.3", "decision E.3"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim d As Double
                On Error Resume Next
                Err.Raise 2.5 '@a
                RaiseEvent Txt(Err.Number & "|" & Err.Source)
                Err.Raise 1000, "only source" '@b
                RaiseEvent Txt(Err.Number & "|" & Err.Source)
                Err.Raise 1001, "", "only description" '@c
                RaiseEvent Txt(Err.Number & "|" & Err.Source & "|" & Err.Description)
                Err.Raise 1002, "s" '@d
                d = 1 / d '@e
                RaiseEvent Txt(Err.Number & "|" & Err.Source)
                Err.Raise -1 '@f
                RaiseEvent Lng(Err.Number)
                Err.Raise 65536 '@g
                RaiseEvent Lng(Err.Number)
                Err.Raise 0.4 '@h
                RaiseEvent Lng(Err.Number)
                Err.Raise 65535.4 '@i
                RaiseEvent Lng(Err.Number)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("2|")), R("Txt", S("1000|only source")), R("Txt", S("1001||only description")), R("Txt", S("11|")), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(65535))],
            errors: [Er(2, 5, true), Er(1000, 7, true), Er(1001, 9, true), Er(1002, 11, true), Er(11, 12, true), Er(5, 14, true), Er(5, 16, true), Er(5, 18, true), Er(65535, 20, true)]);

        Eval("S14-propagation-chain", "An error passes through procedures without handlers (and one whose handler was disabled) to the first enabled handler; Resume Next continues after the call in the catching procedure", ["CS §12.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                On Error GoTo H
                A
                RaiseEvent Txt("after A")
                Exit Sub
                H:
                RaiseEvent Lng(Err.Number)
                Resume Next
            End Sub

            Private Sub A()
                RaiseEvent Txt("a")
                B
                RaiseEvent Txt("not after B")
            End Sub

            Private Sub B()
                On Error Resume Next
                On Error GoTo 0
                RaiseEvent Txt("b")
                C
                RaiseEvent Txt("not after C")
            End Sub

            Private Sub C()
                RaiseEvent Txt("c")
                Err.Raise 1234 '@x
                RaiseEvent Txt("not after raise")
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("a")), R("Txt", S("b")), R("Txt", S("c")), R("Lng", L(1234)), R("Txt", S("after A"))],
            errors: [Er(1234, 28, true)]);

        Eval("S14-handler-raises-new-error", "A callee's handler that raises a new error passes it to the caller's handler; both errors are reported as handled", ["CS §12.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                On Error GoTo H
                Inner
                Exit Sub
                H:
                RaiseEvent Txt(Err.Number & "|" & Err.Source)
            End Sub

            Private Sub Inner()
                Dim d As Double
                On Error GoTo IH
                d = 1 / d '@div
                Exit Sub
            IH:
                RaiseEvent Lng(Err.Number)
                Err.Raise 2000, "inner" '@raise
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(11)), R("Txt", S("2000|inner"))],
            errors: [Er(11, 13, true), Er(2000, 17, true)]);

        Eval("S14-unhandled-in-handler", "An error inside the outermost active handler fails the execution; the first error is reported handled, the second unhandled", ["CS §12.2", "CS §12.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim d As Double
                On Error GoTo H
                d = 1 / d '@a
                Exit Sub
                H:
                RaiseEvent Lng(Err.Number)
                Err.Raise 3000 '@b
                RaiseEvent Txt("never")
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(11))],
            errors: [Er(11, 5, true), Er(3000, 9, false)],
            error: Fail(3000, 9));

        Eval("S14-resume-next-loop", "A handler with Resume Next inside a loop handles one error per iteration; each is reported; the loop continues", ["CS §12.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim i As Long
                Dim n As Long
                Dim a(3) As Long
                On Error GoTo H
                For i = 2 To 5
                    a(i) = i '@x
                    n = n + 1
                Next
                RaiseEvent Txt(n & "|" & a(2) & "|" & a(3))
                Exit Sub
                H:
                RaiseEvent Lng(i)
                Resume Next
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(4)), R("Lng", L(5)), R("Txt", S("4|2|3"))],
            errors: [Er(9, 8, true), Er(9, 8, true)]);

        Eval("S14-resume-label-retry", "Resume label continues at a label before the failing statement, so the work is retried with new values", ["CS §12.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim d As Double
                Dim tries As Long
                On Error GoTo H
                Again:
                tries = tries + 1
                RaiseEvent Dbl(10 / d) '@div
                RaiseEvent Lng(tries)
                Exit Sub
                H:
                d = d + 2
                Resume Again
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Dbl", D("4014000000000000")), R("Lng", L(2))],
            errors: [Er(11, 8, true)]);

        Eval("S14-end", "End stops the instance at once: status ended, later statements and callers do not run", ["CS §12.2", "CS §7.2", "CS §9.7"],
            Src("""
            Version 1.0
            Public Sub Main()
                RaiseEvent Txt("one")
                Finish
                RaiseEvent Txt("never")
            End Sub

            Private Sub Finish()
                RaiseEvent Txt("two")
                End
                RaiseEvent Txt("never")
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("one")), R("Txt", S("two"))],
            status: "ended");

        Eval("S14-error-numbers", "The run-time error numbers of CS §12.3 that script-eval can produce: 5, 6, 7, 9, 10, 11, 13, 14, 20, 28 and 91", ["CS §12.2", "CS §12.3"],
            Src("""
            Version 1.0
            Dim Fixed(1) As Long
            Public Sub Main()
                Dim c As Character
                Dim s As String
                Dim d As Double
                Dim i As Integer
                Dim a() As Long
                On Error Resume Next
                s = Chr$(-1): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                i = 40000: RaiseEvent Lng(Err.Number): Err.Clear '@e2
                ReDim a(1 To 2000000): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                d = Fixed(2): RaiseEvent Lng(Err.Number): Err.Clear '@e4
                Fill Fixed: RaiseEvent Lng(Err.Number): Err.Clear '@e5
                d = 1 / d: RaiseEvent Lng(Err.Number): Err.Clear '@e6
                d = CDbl("x"): RaiseEvent Lng(Err.Number): Err.Clear '@e7
                s = Space$(65537): RaiseEvent Lng(Err.Number): Err.Clear '@e8
                Unload c: RaiseEvent Lng(Err.Number): Err.Clear '@e9
                Call Deep: RaiseEvent Lng(Err.Number): Err.Clear '@e10
            End Sub

            Private Sub Fill(A() As Long)
                ReDim A(5) '@fill
            End Sub

            Private Sub Deep()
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
            [R("Lng", L(5)), R("Lng", L(6)), R("Lng", L(7)), R("Lng", L(9)), R("Lng", L(10)), R("Lng", L(11)), R("Lng", L(13)), R("Lng", L(14)), R("Lng", L(91)), R("Lng", L(28))],
            errors: [Er(5, 10, true), Er(6, 11, true), Er(7, 12, true), Er(9, 13, true), Er(10, 23, true), Er(11, 15, true), Er(13, 16, true), Er(14, 17, true), Er(91, 18, true), Er(28, 27, true)]);
    }
}
