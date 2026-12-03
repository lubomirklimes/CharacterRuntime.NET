using static CharacterRuntime.Conformance.Canonical;

namespace CharacterRuntime.Conformance.Fixtures.Script;

// Expectations written by hand from CharacterScript.md; floating-point values (bit patterns) computed with an independent exact
// reference (rational arithmetic; fdlibm 5.3 compiled from the netlib sources without contraction), never with a CharacterScript
// implementation. Statement positions are (line, ordinal) pairs resolved by ScriptSuite.StatementId.
public static partial class ScriptSuite
{
    /// <summary>S03: static validation (CS §5, §7, §9.4, §9.5, §10, §16.3, §17).</summary>
    static void Static()
    {
        Validate("S03-valid-script", "A script using declarations, procedures, arrays, records and control flow validates without diagnostics", ["CS §5", "CS §7", "CS §16.3"],
            Src("""
            Version 1.0
            Const Limit As Integer = 3
            Dim Total As Long

            Private Type Point
                X As Double
                Y As Double
            End Type

            Public Sub Main()
                Dim i As Integer
                Dim p As Point
                Dim a() As Long
                ReDim a(1 To Limit)
                For i = 1 To Limit
                    a(i) = Square(i)
                Next
                Accumulate a
                p.X = Total
                Select Case Total
                Case Is > 10
                    RaiseEvent Say("large")
                Case 1 To 10
                    RaiseEvent Say("small")
                Case Else
                    RaiseEvent Say("none")
                End Select
                RaiseEvent Out(CLng(p.X))
            End Sub

            Private Function Square(ByVal N As Integer) As Long
                Square = CLng(N) * N
            End Function

            Private Sub Accumulate(Values() As Long)
                Dim k As Long
                For k = LBound(Values) To UBound(Values)
                    Total = Total + Values(k)
                Next
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            []);

        Validate("S03-missing-type", "Every declaration needs an As clause: Dim a, b As Long is an error for a (missing-type suppresses unused-variable, CS §16.3)", ["CS §5.1", "CS §16.3"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim a, b As Long
                b = 1
                RaiseEvent Out(b)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("missing-type", "error", 3, 9)]);

        Validate("S03-duplicate-declaration", "A name declared twice in one scope, and a built-in constant name redeclared", ["CS §5.1", "CS §4.3"],
            Src("""
            Version 1.0
            Const Pi As Double = 3.14

            Public Sub Main()
                Dim x As Long
                Dim x As Long
                x = 1
                RaiseEvent Out(x)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("duplicate-declaration", "error", 2, 7), Diag("duplicate-declaration", "error", 6, 9)]);

        Validate("S03-duplicate-procedure", "Two procedures with the same name (names compare case-insensitively)", ["CS §5.1", "CS §4.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Helper
            End Sub

            Private Sub Helper()
                RaiseEvent Out(1)
            End Sub

            Private Sub HELPER()
                RaiseEvent Out(2)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("duplicate-declaration", "error", 10, 13)]);

        Validate("S03-shadowed-name", "A procedure-level name may not repeat a module-level name", ["CS §5.1"],
            Src("""
            Version 1.0
            Dim Count As Long

            Public Sub Main()
                Dim count As Long
                count = 1
                RaiseEvent Out(count)
            End Sub

            Private Sub Other()
                Count = Count + 1
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("shadowed-name", "error", 5, 9)]);

        Validate("S03-unknown-name", "An undeclared name", ["CS §5.1", "CS §15.5"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim x As Long
                x = y + 1
                RaiseEvent Out(x)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("unknown-name", "error", 4, 9)]);

        Validate("S03-unknown-type", "With interface descriptions supplied (none), a type name that is no scalar, record or built-in object type is unknown-type, also as a function result type", ["CS §5.1", "CS §10.2", "decision J.1", "decision J.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                RaiseEvent Out(1)
            End Sub

            Private Function Make() As Pointt
            End Function

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("unknown-type", "error", 6, 28)],
            environment: Obj(("interfaces", List())));

        Validate("S03-type-mismatch", "No implicit conversion between String, Boolean and numbers; conditions must be Boolean; records do not compare", ["CS §6.2", "CS §6.5", "CS §6.6", "CS §5.3"],
            Src("""
            Version 1.0
            Private Type Point
                X As Double
            End Type

            Public Sub Main()
                Dim x As Long
                Dim s As String
                Dim t As Boolean
                Dim p As Point
                Dim q As Point
                x = "1"
                s = "a" + 1
                t = True + 1
                If x Then RaiseEvent Out(1)
                If p = q Then RaiseEvent Out(2)
                s = x
                RaiseEvent Out(x)
                RaiseEvent Say(s)
                If t Then RaiseEvent Out(3)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("type-mismatch", "error", 12, 9), Diag("type-mismatch", "error", 13, 9), Diag("type-mismatch", "error", 14, 9), Diag("type-mismatch", "error", 15, 8), Diag("type-mismatch", "error", 16, 8), Diag("type-mismatch", "error", 17, 9)]);

        Validate("S03-byref-type-mismatch", "A ByRef argument that is a variable must have exactly the parameter's type", ["CS §7.4"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim i As Integer
                i = 1
                Inc i
                Inc (i)
                Inc i + 0
                RaiseEvent Out(i)
            End Sub

            Private Sub Inc(N As Long)
                N = N + 1
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("byref-type-mismatch", "error", 5, 9)]);

        Validate("S03-array-and-record-byval", "Array and record parameters cannot be ByVal", ["CS §5.2", "CS §5.3"],
            Src("""
            Version 1.0
            Private Type Point
                X As Double
            End Type

            Public Sub Main()
                Dim a(1) As Long
                Dim p As Point
                First a
                Second p
            End Sub

            Private Sub First(ByVal V() As Long)
                RaiseEvent Out(V(0))
            End Sub

            Private Sub Second(ByVal P As Point)
                RaiseEvent Out(CLng(P.X))
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("array-byval", "error", 13, 19), Diag("record-byval", "error", 17, 20)]);

        Validate("S03-fixed-arrays", "Assigning to or ReDim of a fixed-size array; wrong number of indexes on a fixed array", ["CS §5.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim a(2) As Long
                Dim b(2) As Long
                b(1) = 1
                a = b
                ReDim a(5)
                RaiseEvent Out(a(1, 2))
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("array-fixed", "error", 6, 5), Diag("redim-fixed", "error", 7, 11), Diag("index-count", "error", 8, 20)]);

        Validate("S03-recursive-type", "A record type that contains itself", ["CS §5.3"],
            Src("""
            Version 1.0
            Private Type Node
                Value As Long
                Child As Node
            End Type

            Public Sub Main()
                Dim n As Node
                n.Value = 1
                RaiseEvent Out(n.Value)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("recursive-type", "error", 4, 5)]);

        Validate("S03-set-rules", "Set is required for object types and not allowed for others", ["CS §7.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim c As Character
                Dim x As Long
                c = Nothing
                Set x = 5
                If c Is Nothing Then RaiseEvent Out(x)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("set-required", "error", 5, 5), Diag("set-not-allowed", "error", 6, 5)]);

        Validate("S03-read-only", "Constants and Pi cannot be assigned", ["CS §5.1", "CS §11.4"],
            Src("""
            Version 1.0
            Const N As Long = 1

            Public Sub Main()
                N = 2
                Pi = 3
                RaiseEvent Out(N)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("read-only", "error", 5, 5), Diag("read-only", "error", 6, 5)]);

        Validate("S03-loop-variable-assigned", "The For variable cannot be assigned in the body, directly or through a ByRef parameter the callee writes", ["CS §7.2", "CS §7.4"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim i As Long
                For i = 1 To 3
                    i = 5
                Next
                For i = 1 To 3
                    Inc i
                    Show i
                Next
            End Sub

            Private Sub Inc(N As Long)
                N = N + 1
            End Sub

            Private Sub Show(N As Long)
                RaiseEvent Out(N)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("loop-variable-assigned", "error", 5, 9), Diag("loop-variable-assigned", "error", 8, 13)]);

        Validate("S03-invalid-exit", "Exit For outside a For loop and Exit Function in a Sub", ["CS §7.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim n As Long
                Do While n < 3
                    n = n + 1
                    If n = 2 Then Exit For
                Loop
                RaiseEvent Out(n)
                Exit Function
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("invalid-exit", "error", 6, 23), Diag("invalid-exit", "error", 9, 5)]);

        Validate("S03-invalid-entry", "Public Function is not an entry point", ["CS §3.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                RaiseEvent Out(Answer())
            End Sub

            Public Function Answer() As Long
                Answer = 42
            End Function

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("invalid-entry", "error", 6, 1)]);

        Validate("S03-unknown-label", "On Error GoTo names a label of the same procedure", ["CS §12.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                On Error GoTo Elsewhere
                RaiseEvent Out(1)
            End Sub

            Private Sub Other()
            Elsewhere:
                RaiseEvent Out(2)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("unknown-label", "error", 3, 19)]);

        Validate("S03-arguments", "Missing, unknown, duplicate and surplus arguments of script procedures; missing-argument is reported independently of unknown and duplicate ones", ["CS §7.3", "decision I.4"],
            Src("""
            Version 1.0
            Public Sub Main()
                Two 1
                Two 1, C:=2
                Two 1, A:=2
                Two 1, 2, 3
                Two B:=1, A:=2
            End Sub

            Private Sub Two(ByVal A As Long, ByVal B As Long)
                RaiseEvent Out(A + B)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("missing-argument", "error", 3, 5), Diag("missing-argument", "error", 4, 5), Diag("unknown-argument", "error", 4, 12), Diag("missing-argument", "error", 5, 5), Diag("duplicate-argument", "error", 5, 12), Diag("too-many-arguments", "error", 6, 15)]);

        Validate("S03-builtin-named-arguments", "Built-in functions and Randomize take positional arguments only", ["CS §11", "decision B.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim n As Long
                n = Len(S:="abc")
                Randomize Seed:=1
                RaiseEvent Out(n)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("unknown-argument", "error", 4, 13), Diag("unknown-argument", "error", 5, 15)]);

        Validate("S03-dynamic-name", "LoadCharacter, HostCharacter, HostObject and LoadResource need constant names", ["CS §8.1", "CS §10.2", "CS §10.3"],
            Src("""
            Version 1.0
            Const Prefix As String = "o"

            Public Sub Main()
                Dim c As Character
                Dim r As Resource
                Dim id As String
                id = "owl"
                Set c = LoadCharacter(Prefix & "wl")
                Set c = LoadCharacter(id)
                Set c = HostCharacter(id & "")
                Set r = LoadResource(id)
                If c Is Nothing Then RaiseEvent Say(r.Name)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("dynamic-name", "error", 10, 27), Diag("dynamic-name", "error", 11, 27), Diag("dynamic-name", "error", 12, 26)]);

        Validate("S03-with-required", "A leading dot needs an enclosing With", ["CS §7.2", "CS §15.5"],
            Src("""
            Version 1.0
            Private Type Point
                X As Double
            End Type

            Public Sub Main()
                Dim p As Point
                With p
                    .X = 1
                End With
                .X = 2
                RaiseEvent Out(CLng(p.X))
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("with-required", "error", 11, 5)]);

        Validate("S03-handlers", "A handler's parameters must match its event and be ByVal; an event kind observed by a handler and Wait For", ["CS §9.5"],
            Src("""
            Version 1.0
            Dim WithEvents Owl As Character

            Public Sub Main()
                Set Owl = LoadCharacter("owl")
                Wait For Owl.Click
            End Sub

            Private Sub Owl_Click()
                RaiseEvent Out(1)
            End Sub

            Private Sub Owl_DoubleClick(ByVal Times As Long)
                RaiseEvent Out(Times)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("event-observed-twice", "error", 6, 5), Diag("handler-signature", "error", 13, 13)]);

        Validate("S03-parallel-event-twice", "Two branches of one Parallel waiting for the same event kind: event-observed-twice at the Parallel keyword", ["CS §9.4", "decision G.4"],
            Src("""
            Version 1.0
            Dim WithEvents Owl As Character

            Public Sub Main()
                Set Owl = LoadCharacter("owl")
                Parallel Any
                Branch
                    Wait For Owl.Click
                Branch
                    Wait For Owl.Click
                End Parallel
                Parallel Any
                Branch
                    Wait For Owl.Click
                Branch
                    Wait For Owl.DoubleClick
                End Parallel
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("event-observed-twice", "error", 6, 5)]);

        Validate("S03-parallel-rules", "Two branches writing one variable or leasing one character (reported at Parallel); End in a branch or in a procedure a branch calls", ["CS §9.4", "decision G.4"],
            Src("""
            Version 1.0
            Dim Owl As Character

            Public Sub Main()
                Dim x As Long
                Set Owl = LoadCharacter("owl")
                Parallel
                Branch
                    x = 1
                    Owl.Play "Wave"
                Branch
                    x = 2
                    Owl.Play "Greet"
                End Parallel
                Parallel
                Branch
                    End
                Branch
                    Finish
                End Parallel
                RaiseEvent Out(x)
            End Sub

            Private Sub Finish()
                End
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("branch-assignment", "error", 7, 5), Diag("character-conflict", "error", 7, 5), Diag("invalid-in-branch", "error", 17, 9), Diag("invalid-in-branch", "error", 19, 9)]);

        Validate("S03-invalid-doevents", "DoEvents inside an event handler or a procedure it calls", ["CS §9.5"],
            Src("""
            Version 1.0
            Dim WithEvents Owl As Character

            Public Sub Main()
                Set Owl = LoadCharacter("owl")
                DoEvents
            End Sub

            Private Sub Owl_Click()
                DoEvents
                Pump
            End Sub

            Private Sub Pump()
                DoEvents
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("invalid-doevents", "error", 10, 5), Diag("invalid-doevents", "error", 11, 5)]);

        Validate("S03-constants", "Constant expressions: non-constant operands and run-time errors during constant evaluation", ["CS §5.1", "CS §6.3"],
            Src("""
            Version 1.0
            Const Big As Integer = 40000
            Const Twice As Integer = 32767 * 2
            Const Ratio As Double = 1 / 0
            Const Code As String = Chr$(65) & "B"
            Const Small As Byte = CByte(255.4)

            Public Sub Main()
                Dim n As Long
                Dim a(n) As Long
                Const Copy As Long = n
                RaiseEvent Out(a(0) + Copy + Big + Twice + CLng(Ratio) + Small)
                RaiseEvent Say(Code)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("constant-error", "error", 2, 24), Diag("constant-error", "error", 3, 26), Diag("constant-error", "error", 4, 25), Diag("constant-required", "error", 10, 11), Diag("constant-required", "error", 11, 26)]);

        Validate("S03-limits", "Static limits: 9 dimensions, more than 1,000,000 elements, 17 parameters, 9 branches", ["CS §17", "CS §5.2", "decision B.6"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim a(1, 1, 1, 1, 1, 1, 1, 1, 1) As Byte
                Dim b(1000000) As Byte
                a(0, 0, 0, 0, 0, 0, 0, 0, 0) = 1
                b(0) = 1
                Many 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17
                Parallel
                Branch
                    Sleep 1
                Branch
                    Sleep 2
                Branch
                    Sleep 3
                Branch
                    Sleep 4
                Branch
                    Sleep 5
                Branch
                    Sleep 6
                Branch
                    Sleep 7
                Branch
                    Sleep 8
                Branch
                    Sleep 9
                End Parallel
            End Sub

            Private Sub Many(ByVal P1 As Long, ByVal P2 As Long, ByVal P3 As Long, ByVal P4 As Long, ByVal P5 As Long, ByVal P6 As Long, _
                ByVal P7 As Long, ByVal P8 As Long, ByVal P9 As Long, ByVal P10 As Long, ByVal P11 As Long, ByVal P12 As Long, ByVal P13 As Long, _
                ByVal P14 As Long, ByVal P15 As Long, ByVal P16 As Long, ByVal P17 As Long)
                RaiseEvent Out(P1 + P2 + P3 + P4 + P5 + P6 + P7 + P8 + P9 + P10 + P11 + P12 + P13 + P14 + P15 + P16 + P17)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("limit-exceeded", "error", 3, 9), Diag("limit-exceeded", "error", 4, 9), Diag("limit-exceeded", "error", 25, 5), Diag("limit-exceeded", "error", 30, 1)]);

        Validate("S03-storage-limits", "Module variables plus every Static local over 1,000,000 cells is a static limit-exceeded", ["CS §17.1"],
            Src("""
            Version 1.0
            Dim A(1 To 600000) As Byte

            Public Sub Main()
                A(1) = 1
                RaiseEvent Out(Keep())
            End Sub

            Private Function Keep() As Long
                Static B(1 To 400001) As Byte
                B(1) = B(1) + 1
                Keep = A(1) + B(1)
            End Function

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("limit-exceeded", "error", 10, 12)]);

        Validate("S03-warnings", "Warnings do not block: an unused variable, unreachable code, a preempted state", ["CS §16.3", "CS §9.1"],
            Src("""
            Version 1.0
            Dim Owl As Character

            Public Sub Main()
                Dim spare As Long
                Set Owl = LoadCharacter("owl")
                Owl.PlayState "Hearing"
                Owl.Play "Wave"
                Exit Sub
                RaiseEvent Out(1)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("unused-variable", "warning", 5, 9), Diag("state-preempted", "warning", 7, 5), Diag("unreachable-code", "warning", 10, 5)]);

        Validate("S03-resolution", "With an environment: characters, animations, states, resources and host members are resolved", ["CS §16.3", "CS §8.1", "CS §10.2", "CS §10.3"],
            Src("""
            Version 1.0
            Dim Owl As Character
            Dim Guide As Character
            Dim Fox As Character
            Dim WithEvents Editor As CodeEditor

            Public Sub Main()
                Dim n As Long
                Set Owl = LoadCharacter("owl")
                Set Fox = LoadCharacter("fox")
                Set Guide = HostCharacter("Guide")
                Set Editor = HostObject("editor")
                Owl.Play "wave"
                Owl.Play "Dance"
                Owl.PlayState "Flying"
                Sleep 1
                Owl.Speak "Hi", Audio:=LoadResource("intro")
                Owl.Speak "Hi", Audio:=LoadResource("outro")
                RaiseEvent Say(LoadResString("notes"))
                Editor.HighlightLine Editor.LineCount()
                n = Editor.CurrentLine
                Editor.Scroll n
                Guide.Show
                If Fox Is Nothing Then RaiseEvent Out(n)
            End Sub

            Private Sub Editor_RunFinished(ByVal Success As Boolean)
                If Success Then RaiseEvent Out(1)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("character-unresolved", "error", 10, 29), Diag("unknown-animation", "error", 14, 14), Diag("unknown-state", "error", 15, 19), Diag("resource-unresolved", "error", 18, 41), Diag("unknown-member", "error", 22, 12)],
            environment: Obj(("characters", List(Obj(("id", "owl"), ("animations", List("Wave", "Greet")), ("states", List("Hearing", "Speaking"))))),
                ("resources", List(Obj(("id", "intro"), ("type", "audio/wav"), ("durationMs", 1200L)), Obj(("id", "notes"), ("type", "text/plain")))),
                ("interfaces", List(Obj(("interface", "CodeEditor"), ("members", List(
                    Obj(("name", "HighlightLine"), ("kind", "sub"), ("parameters", List(Obj(("name", "Line"), ("type", "Long"))))),
                    Obj(("name", "LineCount"), ("kind", "function"), ("parameters", List()), ("returns", "Long")),
                    Obj(("name", "CurrentLine"), ("kind", "property"), ("type", "Long"), ("access", "read")))),
                    ("events", List(Obj(("name", "RunFinished"), ("parameters", List(Obj(("name", "Success"), ("type", "Boolean")))))))))),
                ("hostCharacters", List("Guide")),
                ("hostObjects", List(Obj(("name", "editor"), ("interface", "CodeEditor"))))));

        Validate("S03-resolution-interface-checks", "Read-only host properties, host member argument types and a handler for an event the interface lacks", ["CS §10.2", "CS §9.5"],
            Src("""
            Version 1.0
            Dim WithEvents Editor As CodeEditor

            Public Sub Main()
                Set Editor = HostObject("editor")
                Editor.CurrentLine = 3
                Editor.HighlightLine "three"
            End Sub

            Private Sub Editor_RunFinished(ByVal Success As Long)
                RaiseEvent Out(Success)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("read-only", "error", 6, 12), Diag("type-mismatch", "error", 7, 26), Diag("handler-signature", "error", 10, 13)],
            environment: Obj(("characters", List(Obj(("id", "owl"), ("animations", List("Wave", "Greet")), ("states", List("Hearing", "Speaking"))))),
                ("resources", List(Obj(("id", "intro"), ("type", "audio/wav"), ("durationMs", 1200L)), Obj(("id", "notes"), ("type", "text/plain")))),
                ("interfaces", List(Obj(("interface", "CodeEditor"), ("members", List(
                    Obj(("name", "HighlightLine"), ("kind", "sub"), ("parameters", List(Obj(("name", "Line"), ("type", "Long"))))),
                    Obj(("name", "LineCount"), ("kind", "function"), ("parameters", List()), ("returns", "Long")),
                    Obj(("name", "CurrentLine"), ("kind", "property"), ("type", "Long"), ("access", "read")))),
                    ("events", List(Obj(("name", "RunFinished"), ("parameters", List(Obj(("name", "Success"), ("type", "Boolean")))))))))),
                ("hostCharacters", List("Guide")),
                ("hostObjects", List(Obj(("name", "editor"), ("interface", "CodeEditor"))))));

        Validate("S03-unchecked-members", "Without interface descriptions host members are reported as unchecked, never as valid", ["CS §10.2", "CS §16.3"],
            Src("""
            Version 1.0
            Dim Editor As CodeEditor

            Public Sub Main()
                Set Editor = HostObject("editor")
                Editor.HighlightLine 5
                RaiseEvent Out(Editor.LineCount())
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """),
            [Diag("unchecked-member", "warning", 6, 12), Diag("unchecked-member", "warning", 7, 27)]);
    }
}
