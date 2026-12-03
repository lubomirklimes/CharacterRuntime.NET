using static CharacterRuntime.Conformance.Canonical;

namespace CharacterRuntime.Conformance.Fixtures.Script;

// Expectations written by hand from CharacterScript.md; floating-point values (bit patterns) computed with an independent exact
// reference (rational arithmetic; fdlibm 5.3 compiled from the netlib sources without contraction), never with a CharacterScript
// implementation. Statement positions are (line, ordinal) pairs resolved by ScriptSuite.StatementId.
public static partial class ScriptSuite
{
    /// <summary>S09: records (CS §5.3, decision D-13).</summary>
    static void Records()
    {
        Eval("S09-defaults-and-copy", "Fields default recursively; assignment copies records by value, recursively", ["CS §5.3"],
            Src("""
            Version 1.0
            Private Type Point
                X As Double
                Y As Double
            End Type

            Private Type Waypoint
                Place As Point
                Pause As Long
                Note As String
                Done As Boolean
            End Type

            Type Shape
                Corners(1 To 4) As Point
                Name As String
            End Type
            Public Sub Main()
                Dim p As Point
                Dim q As Point
                Dim w As Waypoint
                Dim w2 As Waypoint
                RaiseEvent Dbl(p.X)
                RaiseEvent Dbl(w.Place.Y)
                RaiseEvent Lng(w.Pause)
                RaiseEvent Bool(w.Note = "")
                RaiseEvent Bool(w.Done)
                q.X = 1
                p = q
                q.X = 2
                RaiseEvent Dbl(p.X)
                RaiseEvent Dbl(q.X)
                w.Place = p
                w.Note = "a"
                w2 = w
                w.Place.Y = 5
                w.Note = "b"
                RaiseEvent Dbl(w2.Place.Y)
                RaiseEvent Dbl(w2.Place.X)
                RaiseEvent Txt(w2.Note)
                RaiseEvent Dbl(w.Place.Y)
                RaiseEvent Dbl(p.Y)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Dbl", D("0000000000000000")), R("Dbl", D("0000000000000000")), R("Lng", L(0)), R("Bool", T(true)), R("Bool", T(false)), R("Dbl", D("3ff0000000000000")), R("Dbl", D("4000000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("3ff0000000000000")), R("Txt", S("a")), R("Dbl", D("4014000000000000")), R("Dbl", D("0000000000000000"))]);

        Eval("S09-array-field", "A fixed-size array field is part of the record value", ["CS §5.3"],
            Src("""
            Version 1.0
            Private Type Point
                X As Double
                Y As Double
            End Type

            Private Type Waypoint
                Place As Point
                Pause As Long
                Note As String
                Done As Boolean
            End Type

            Type Shape
                Corners(1 To 4) As Point
                Name As String
            End Type
            Public Sub Main()
                Dim s As Shape
                Dim t As Shape
                s.Corners(4).Y = 3
                s.Name = "box"
                t = s
                s.Corners(4).Y = 9
                RaiseEvent Lng(LBound(s.Corners))
                RaiseEvent Lng(UBound(s.Corners))
                RaiseEvent Dbl(t.Corners(4).Y)
                RaiseEvent Dbl(s.Corners(4).Y)
                RaiseEvent Txt(t.Name)
                On Error Resume Next
                s.Corners(5).X = 1: RaiseEvent Lng(Err.Number): Err.Clear '@e1
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(1)), R("Lng", L(4)), R("Dbl", D("4008000000000000")), R("Dbl", D("4022000000000000")), R("Txt", S("box")), R("Lng", L(9))],
            errors: [Er(9, 31, true)]);

        Eval("S09-record-arrays", "Arrays of records: default elements, ReDim Preserve keeps whole records, array assignment copies them", ["CS §5.3"],
            Src("""
            Version 1.0
            Private Type Point
                X As Double
                Y As Double
            End Type

            Private Type Waypoint
                Place As Point
                Pause As Long
                Note As String
                Done As Boolean
            End Type

            Type Shape
                Corners(1 To 4) As Point
                Name As String
            End Type
            Public Sub Main()
                Dim path() As Waypoint
                Dim pts(1 To 20) As Point
                Dim copy() As Waypoint
                ReDim path(1 To 2)
                path(2).Pause = 7
                path(2).Place.X = 1.5
                ReDim Preserve path(1 To 3)
                RaiseEvent Lng(path(2).Pause)
                RaiseEvent Dbl(path(2).Place.X)
                RaiseEvent Dbl(path(3).Place.X)
                RaiseEvent Dbl(pts(20).Y)
                copy = path
                path(2).Pause = 8
                RaiseEvent Lng(copy(2).Pause)
                RaiseEvent Lng(UBound(copy))
                pts(3) = path(2).Place
                RaiseEvent Dbl(pts(3).X)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(7)), R("Dbl", D("3ff8000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("0000000000000000")), R("Lng", L(7)), R("Lng", L(3)), R("Dbl", D("3ff8000000000000"))]);

        Eval("S09-byref", "Records are passed by reference; a field and a field of an array element may be passed ByRef (the element locks the array)", ["CS §5.3", "CS §7.4"],
            Src("""
            Version 1.0
            Private Type Point
                X As Double
                Y As Double
            End Type

            Private Type Waypoint
                Place As Point
                Pause As Long
                Note As String
                Done As Boolean
            End Type

            Type Shape
                Corners(1 To 4) As Point
                Name As String
            End Type
            Dim Route() As Waypoint
            Public Sub Main()
                Dim p As Point
                Move p
                RaiseEvent Dbl(p.X)
                Nudge p.Y
                RaiseEvent Dbl(p.Y)
                ReDim Route(1 To 2)
                NudgeLocked Route(2).Place.X
                RaiseEvent Dbl(Route(2).Place.X)
                RaiseEvent Lng(UBound(Route))
            End Sub

            Private Sub Move(P As Point)
                P.X = 10
            End Sub

            Private Sub Nudge(V As Double)
                V = V + 1
            End Sub

            Private Sub NudgeLocked(V As Double)
                On Error Resume Next
                ReDim Route(1 To 5) '@locked
                RaiseEvent Lng(Err.Number)
                V = V + 1
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Dbl", D("4024000000000000")), R("Dbl", D("3ff0000000000000")), R("Lng", L(10)), R("Dbl", D("3ff0000000000000")), R("Lng", L(2))],
            errors: [Er(10, 41, true)]);

        Eval("S09-function-result", "A Function returning a record returns a copy; With on a record", ["CS §5.3"],
            Src("""
            Version 1.0
            Private Type Point
                X As Double
                Y As Double
            End Type

            Private Type Waypoint
                Place As Point
                Pause As Long
                Note As String
                Done As Boolean
            End Type

            Type Shape
                Corners(1 To 4) As Point
                Name As String
            End Type
            Dim Home As Point
            Public Sub Main()
                Dim p As Point
                Home.X = 4
                p = Origin()
                p.X = 9
                RaiseEvent Dbl(Home.X)
                RaiseEvent Dbl(Origin().X)
                RaiseEvent Dbl(Origin().Y)
                With p
                    .Y = 3
                    .X = .Y * 2
                End With
                RaiseEvent Dbl(p.X)
                RaiseEvent Dbl(p.Y)
            End Sub

            Private Function Origin() As Point
                Origin = Home
                Origin.Y = -1
            End Function

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Dbl", D("4010000000000000")), R("Dbl", D("4010000000000000")), R("Dbl", D("bff0000000000000")), R("Dbl", D("4018000000000000")), R("Dbl", D("4008000000000000"))]);

        Eval("S09-storage-cells", "A record occupies the cells of its fields: 499,999 Points plus one Long fit in 1,000,000 cells, 500,000 do not", ["CS §5.3", "CS §17.1"],
            Src("""
            Version 1.0
            Private Type Point
                X As Double
                Y As Double
            End Type

            Private Type Waypoint
                Place As Point
                Pause As Long
                Note As String
                Done As Boolean
            End Type

            Type Shape
                Corners(1 To 4) As Point
                Name As String
            End Type
            Public Sub Main()
                Dim x As Long
                Dim pts() As Point
                On Error Resume Next
                ReDim pts(1 To 500000): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                ReDim pts(1 To 499999): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                RaiseEvent Lng(UBound(pts))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(7)), R("Lng", L(0)), R("Lng", L(499999))],
            errors: [Er(7, 22, true)]);

        Validate("S09-record-limits", "Static limits on records: a record type over 1,000,000 cells, a fixed-size array field over 1,000,000 elements", ["CS §5.3", "CS §17.1"],
            Src("""
            Version 1.0
            Private Type Big
                A(1 To 600000) As Byte
                B(1 To 600000) As Byte
            End Type

            Private Type Wide
                C(1000000) As Byte
            End Type

            Public Sub Main()
                RaiseEvent Out(1)
            End Sub

            Event Out(ByVal V As Long)
            """),
            [Diag("limit-exceeded", "error", 2, 14), Diag("limit-exceeded", "error", 7, 14), Diag("limit-exceeded", "error", 8, 5)]);

        Validate("S09-recursive-type-indirect", "A record type that contains itself through another record type", ["CS §5.3"],
            Src("""
            Version 1.0
            Private Type Outer
                Inner As Middle
            End Type

            Private Type Middle
                Back As Outer
            End Type

            Public Sub Main()
                RaiseEvent Out(1)
            End Sub

            Event Out(ByVal V As Long)
            """),
            [Diag("recursive-type", "error", 3, 5), Diag("recursive-type", "error", 7, 5)]);

        ParseFails("S09-public-type", "Public Type is not-supported: records do not cross the host boundary", ["CS §5.3", "decision D-13"],
            Obj(("source", Src("""
            Version 1.0
            Public Type Point
                X As Double
            End Type

            Public Sub Main()
            End Sub
            """))),
            [PDiag("not-supported", 2, 1)]);

        Eval("S09-nested-copy", "Copies of nested records, of records with array fields and of record arrays are independent of the original at every depth", ["CS §5.3"],
            Src("""
            Version 1.0
            Private Type Point
                X As Double
                Y As Double
            End Type

            Private Type Waypoint
                Place As Point
                Pause As Long
                Note As String
                Done As Boolean
            End Type

            Type Shape
                Corners(1 To 4) As Point
                Name As String
            End Type
            Public Sub Main()
                Dim w As Waypoint
                Dim w2 As Waypoint
                Dim s As Shape
                Dim t As Shape
                Dim a(1 To 2) As Shape
                Dim b() As Shape
                w.Place.X = 1: w.Note = "n"
                w2 = w
                w2.Place.X = 5: w2.Note = "m"
                s.Corners(2).X = 3
                t = s
                t.Corners(2).X = 4
                a(1) = s
                b = a
                a(1).Corners(2).X = 8
                a(1).Name = "a"
                RaiseEvent Dbl(w.Place.X)
                RaiseEvent Txt(w.Note)
                RaiseEvent Dbl(s.Corners(2).X)
                RaiseEvent Dbl(t.Corners(2).X)
                RaiseEvent Dbl(b(1).Corners(2).X)
                RaiseEvent Bool(b(1).Name = "")
                RaiseEvent Dbl(a(1).Corners(2).X)
                RaiseEvent Lng(UBound(b))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Dbl", D("3ff0000000000000")), R("Txt", S("n")), R("Dbl", D("4008000000000000")), R("Dbl", D("4010000000000000")), R("Dbl", D("4008000000000000")), R("Bool", T(true)), R("Dbl", D("4020000000000000")), R("Lng", L(2))]);

        Eval("S09-function-result-temporary", "A record returned by a Function is a copy; passed to a ByRef record parameter it is a temporary whose writes are discarded", ["CS §5.3", "CS §7.4"],
            Src("""
            Version 1.0
            Private Type Point
                X As Double
                Y As Double
            End Type

            Private Type Waypoint
                Place As Point
                Pause As Long
                Note As String
                Done As Boolean
            End Type

            Type Shape
                Corners(1 To 4) As Point
                Name As String
            End Type
            Dim Home As Point
            Public Sub Main()
                Home.X = 2
                Grow Origin()
                RaiseEvent Dbl(Home.X)
                Grow Home
                RaiseEvent Dbl(Home.X)
            End Sub

            Private Function Origin() As Point
                Origin = Home
            End Function

            Private Sub Grow(P As Point)
                P.X = P.X * 10
                RaiseEvent Dbl(P.X)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Dbl", D("4034000000000000")), R("Dbl", D("4000000000000000")), R("Dbl", D("4034000000000000")), R("Dbl", D("4034000000000000"))]);

        Eval("S09-with-nested", "Nested With on records and on a field; the inner With applies; With on an array element locks the array", ["CS §5.3", "CS §7.2", "CS §5.2"],
            Src("""
            Version 1.0
            Private Type Point
                X As Double
                Y As Double
            End Type

            Private Type Waypoint
                Place As Point
                Pause As Long
                Note As String
                Done As Boolean
            End Type

            Type Shape
                Corners(1 To 4) As Point
                Name As String
            End Type
            Dim Path() As Waypoint
            Public Sub Main()
                Dim w As Waypoint
                With w
                    .Pause = 3
                    With .Place
                        .X = 1
                        .Y = .X + 1
                    End With
                    .Note = "w" & .Pause
                End With
                ReDim Path(1 To 2)
                On Error Resume Next
                With Path(2)
                    .Pause = 9
                    ReDim Path(1 To 5) '@lock
                    RaiseEvent Lng(Err.Number)
                End With
                ReDim Preserve Path(1 To 3)
                RaiseEvent Dbl(w.Place.Y)
                RaiseEvent Txt(w.Note)
                RaiseEvent Lng(Path(2).Pause)
                RaiseEvent Lng(UBound(Path))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(10)), R("Dbl", D("4000000000000000")), R("Txt", S("w3")), R("Lng", L(9)), R("Lng", L(3))],
            errors: [Er(10, 33, true)]);

        Eval("S09-field-index-errors", "Indexes of array fields and of arrays of records are checked (error 9); a failing field assignment writes nothing", ["CS §5.3"],
            Src("""
            Version 1.0
            Private Type Point
                X As Double
                Y As Double
            End Type

            Private Type Waypoint
                Place As Point
                Pause As Long
                Note As String
                Done As Boolean
            End Type

            Type Shape
                Corners(1 To 4) As Point
                Name As String
            End Type
            Public Sub Main()
                Dim s As Shape
                Dim a(1 To 2) As Point
                Dim d As Double
                On Error Resume Next
                s.Corners(0).X = 1: RaiseEvent Lng(Err.Number): Err.Clear '@e1
                s.Corners(5).Y = 1: RaiseEvent Lng(Err.Number): Err.Clear '@e2
                a(3).X = 1: RaiseEvent Lng(Err.Number): Err.Clear '@e3
                d = a(0).Y: RaiseEvent Lng(Err.Number): Err.Clear '@e4
                a(1).X = 4
                a(1).X = 1 / d: RaiseEvent Lng(Err.Number): Err.Clear '@e5
                RaiseEvent Dbl(a(1).X)
                s.Corners(1.5).X = 2: RaiseEvent Lng(Err.Number): Err.Clear '@e6
                RaiseEvent Dbl(s.Corners(2).X)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(11)), R("Dbl", D("4010000000000000")), R("Lng", L(0)), R("Dbl", D("4000000000000000"))],
            errors: [Er(9, 23, true), Er(9, 24, true), Er(9, 25, true), Er(9, 26, true), Er(11, 28, true)]);

        Eval("S09-module-record", "A module-level record keeps its value between procedure calls and is shared by every procedure", ["CS §5.3"],
            Src("""
            Version 1.0
            Private Type Point
                X As Double
                Y As Double
            End Type

            Private Type Waypoint
                Place As Point
                Pause As Long
                Note As String
                Done As Boolean
            End Type

            Type Shape
                Corners(1 To 4) As Point
                Name As String
            End Type
            Dim State As Waypoint
            Public Sub Main()
                Step1
                Step1
                RaiseEvent Txt(State.Note & State.Pause)
            End Sub

            Private Sub Step1()
                State.Pause = State.Pause + 1
                State.Note = State.Note & "x"
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("xx2"))]);

        Eval("S09-record-strings-and-booleans", "String and Boolean fields default and copy like every scalar; Single fields convert on assignment", ["CS §5.3"],
            Src("""
            Version 1.0
            Private Type Point
                X As Double
                Y As Double
            End Type

            Private Type Waypoint
                Place As Point
                Pause As Long
                Note As String
                Done As Boolean
            End Type

            Type Shape
                Corners(1 To 4) As Point
                Name As String
            End Type
            Private Type Mixed
                S As String
                B As Boolean
                G As Single
                N As Byte
            End Type
            Public Sub Main()
                Dim m As Mixed
                Dim n As Mixed
                m.S = "abc": m.B = True: m.G = 0.1: m.N = 254.5
                n = m
                m.S = "": m.B = False
                RaiseEvent Txt(n.S)
                RaiseEvent Bool(n.B)
                RaiseEvent Sngl(n.G)
                RaiseEvent Byt(n.N)
                RaiseEvent Lng(Len(m.S))
                On Error Resume Next
                m.N = 256: RaiseEvent Lng(Err.Number): Err.Clear '@e1
                RaiseEvent Byt(m.N)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("abc")), R("Bool", T(true)), R("Sngl", Sg("3dcccccd")), R("Byt", B(254)), R("Lng", L(0)), R("Lng", L(6)), R("Byt", B(254))],
            errors: [Er(6, 36, true)]);
    }
}
