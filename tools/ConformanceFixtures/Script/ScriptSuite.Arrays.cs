using static CharacterRuntime.Conformance.Canonical;

namespace CharacterRuntime.Conformance.Fixtures.Script;

// Expectations written by hand from CharacterScript.md; floating-point values (bit patterns) computed with an independent exact
// reference (rational arithmetic; fdlibm 5.3 compiled from the netlib sources without contraction), never with a CharacterScript
// implementation. Statement positions are (line, ordinal) pairs resolved by ScriptSuite.StatementId.
public static partial class ScriptSuite
{
    /// <summary>S08: arrays (CS §5.2).</summary>
    static void Arrays()
    {
        Eval("S08-fixed-bounds", "Fixed-size arrays: default bounds, explicit and negative lower bounds, defaults, 8 dimensions", ["CS §5.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim a(10) As Long
                Dim m(1 To 3, -2 To 4) As Single
                Dim s(2) As String
                Dim t(1) As Boolean
                Dim e(1, 1, 1, 1, 1, 1, 1, 1) As Byte
                RaiseEvent Lng(LBound(a))
                RaiseEvent Lng(UBound(a))
                RaiseEvent Lng(LBound(m))
                RaiseEvent Lng(UBound(m, 1))
                RaiseEvent Lng(LBound(m, 2))
                RaiseEvent Lng(UBound(m, 2))
                RaiseEvent Lng(a(10))
                RaiseEvent Sngl(m(3, -2))
                RaiseEvent Bool(s(2) = "")
                RaiseEvent Bool(t(1))
                RaiseEvent Lng(UBound(e, 8))
                e(1, 0, 1, 0, 1, 0, 1, 1) = 200
                m(2, -1) = 0.1
                a(2.5) = 7
                a(3.5) = 8
                RaiseEvent Byt(e(1, 0, 1, 0, 1, 0, 1, 1))
                RaiseEvent Sngl(m(2, -1))
                RaiseEvent Lng(a(2))
                RaiseEvent Lng(a(4))
                RaiseEvent Byt(e(0, 0, 1, 0, 1, 0, 1, 1))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(0)), R("Lng", L(10)), R("Lng", L(1)), R("Lng", L(3)), R("Lng", L(-2)), R("Lng", L(4)), R("Lng", L(0)), R("Sngl", Sg("00000000")), R("Bool", T(true)), R("Bool", T(false)), R("Lng", L(1)), R("Byt", B(200)), R("Sngl", Sg("3dcccccd")), R("Lng", L(7)), R("Lng", L(8)), R("Byt", B(0))]);

        Eval("S08-index-errors", "Error 9 for every index outside its bounds and for a wrong rank; error 6 for an index outside the Long range", ["CS §5.2", "CS §12.3"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim a(10) As Long
                Dim m(1 To 3, -2 To 4) As Long
                Dim d() As Long
                Dim x As Long
                Dim big As Double
                big = 3E+9
                On Error Resume Next
                x = a(-1): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                x = a(11): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                a(11) = 1: RaiseEvent Lng(Err.Number): Err.Clear '@e3
                x = m(0, 0): RaiseEvent Lng(Err.Number): Err.Clear '@e4
                x = m(1, 5): RaiseEvent Lng(Err.Number): Err.Clear '@e5
                x = m(4, -2): RaiseEvent Lng(Err.Number): Err.Clear '@e6
                x = m(1, -3): RaiseEvent Lng(Err.Number): Err.Clear '@e7
                x = a(big): RaiseEvent Lng(Err.Number): Err.Clear '@e8
                x = d(0): RaiseEvent Lng(Err.Number): Err.Clear '@e9
                x = UBound(d): RaiseEvent Lng(Err.Number): Err.Clear '@e10
                x = LBound(d): RaiseEvent Lng(Err.Number): Err.Clear '@e11
                x = UBound(a, 2): RaiseEvent Lng(Err.Number): Err.Clear '@e12
                x = LBound(a, 0): RaiseEvent Lng(Err.Number): Err.Clear '@e13
                x = a(10.5): RaiseEvent Lng(Err.Number): Err.Clear '@e14
                ReDim d(1 To 2, 1 To 3)
                x = d(1): RaiseEvent Lng(Err.Number): Err.Clear '@e15
                x = d(1, 2, 3): RaiseEvent Lng(Err.Number): Err.Clear '@e16
                x = UBound(d, 3): RaiseEvent Lng(Err.Number): Err.Clear '@e17
                x = d(2, 3): RaiseEvent Lng(Err.Number): Err.Clear '@e18
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(6)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(0)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(0))],
            errors: [Er(9, 10, true), Er(9, 11, true), Er(9, 12, true), Er(9, 13, true), Er(9, 14, true), Er(9, 15, true), Er(9, 16, true), Er(6, 17, true), Er(9, 18, true), Er(9, 19, true), Er(9, 20, true), Er(9, 21, true), Er(9, 22, true), Er(9, 25, true), Er(9, 26, true), Er(9, 27, true)]);

        Eval("S08-redim", "ReDim creates new default-initialized storage, may change the rank, evaluates bounds left to right", ["CS §5.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim d() As Long
                ReDim d(2)
                d(2) = 5
                ReDim d(-1 To 3)
                RaiseEvent Lng(LBound(d))
                RaiseEvent Lng(d(2))
                ReDim d(1 To 2, 1 To 3)
                RaiseEvent Lng(UBound(d, 2))
                RaiseEvent Lng(UBound(d, 1))
                ReDim d(Side(1) To Side(4))
                RaiseEvent Lng(UBound(d) - LBound(d))
                ReDim d(1, 1, 1, 1, 1, 1, 1, 1)
                RaiseEvent Lng(UBound(d, 8))
                On Error Resume Next
                ReDim d(1, 1, 1, 1, 1, 1, 1, 1, 1): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                ReDim d(3 To 2): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                RaiseEvent Lng(UBound(d, 8))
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
            [R("Lng", L(-1)), R("Lng", L(0)), R("Lng", L(3)), R("Lng", L(2)), R("Lng", L(1)), R("Lng", L(4)), R("Lng", L(3)), R("Lng", L(1)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(1))],
            errors: [Er(9, 17, true), Er(9, 18, true)]);

        Eval("S08-redim-preserve", "ReDim Preserve keeps elements by index tuple; only the last upper bound may change (error 9 otherwise, array unchanged)", ["CS §5.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim d() As Long
                Dim m() As Long
                Dim e() As Long
                Dim i As Long
                ReDim d(3)
                For i = 0 To 3
                    d(i) = (i + 1) * 10
                Next
                ReDim Preserve d(5)
                RaiseEvent Lng(d(3))
                RaiseEvent Lng(d(5))
                ReDim Preserve d(1)
                RaiseEvent Lng(UBound(d))
                RaiseEvent Lng(d(1))
                ReDim m(1, 2)
                m(1, 2) = 12
                m(0, 1) = 1
                ReDim Preserve m(1, 4)
                RaiseEvent Lng(m(1, 2))
                RaiseEvent Lng(m(0, 1))
                RaiseEvent Lng(m(1, 4))
                On Error Resume Next
                ReDim Preserve d(1 To 2): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                RaiseEvent Lng(UBound(d))
                RaiseEvent Lng(d(1))
                ReDim Preserve m(2, 4): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                ReDim Preserve m(1): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                ReDim Preserve m(1, 2, 3): RaiseEvent Lng(Err.Number): Err.Clear '@e4
                RaiseEvent Lng(m(1, 2))
                ReDim Preserve e(2)
                RaiseEvent Lng(UBound(e))
                RaiseEvent Lng(e(2))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(40)), R("Lng", L(0)), R("Lng", L(1)), R("Lng", L(20)), R("Lng", L(12)), R("Lng", L(1)), R("Lng", L(0)), R("Lng", L(9)), R("Lng", L(1)), R("Lng", L(20)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(12)), R("Lng", L(2)), R("Lng", L(0))],
            errors: [Er(9, 25, true), Er(9, 28, true), Er(9, 29, true), Er(9, 30, true)]);

        Eval("S08-erase", "Erase resets a fixed-size array and releases a dynamic one", ["CS §5.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim a(2) As Long
                Dim s(1) As String
                Dim d() As Long
                Dim x As Long
                a(1) = 5
                s(1) = "x"
                ReDim d(3)
                Erase a, s, d
                RaiseEvent Lng(a(1))
                RaiseEvent Bool(s(1) = "")
                RaiseEvent Lng(UBound(a))
                On Error Resume Next
                x = UBound(d): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                x = d(0): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                Erase d: RaiseEvent Lng(Err.Number): Err.Clear '@e3
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(0)), R("Bool", T(true)), R("Lng", L(2)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(0))],
            errors: [Er(9, 15, true), Er(9, 16, true)]);

        Eval("S08-array-parameters", "Array parameters are by reference; the callee may ReDim a dynamic argument and gets error 10 for a fixed one", ["CS §5.2", "CS §7.4"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim d() As Long
                Dim a(1 To 3) As Long
                Fill d
                RaiseEvent Lng(UBound(d))
                RaiseEvent Lng(d(0))
                Fill2 a
                RaiseEvent Lng(a(3))
                RaiseEvent Lng(Total(a))
                RaiseEvent Lng(Total(d))
                On Error Resume Next
                Fill a '@fixed
                RaiseEvent Lng(Err.Number)
                RaiseEvent Lng(UBound(a))
            End Sub

            Private Sub Fill(V() As Long)
                ReDim V(2) '@redim
                V(0) = 7
            End Sub

            Private Sub Fill2(V() As Long)
                V(UBound(V)) = 9
            End Sub

            Private Function Total(V() As Long) As Long
                Dim i As Long
                For i = LBound(V) To UBound(V)
                    Total = Total + V(i)
                Next
            End Function

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(2)), R("Lng", L(7)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(7)), R("Lng", L(10)), R("Lng", L(3))],
            errors: [Er(10, 19, true)]);

        Eval("S08-array-assignment", "Assigning an array to a dynamic array copies bounds and elements", ["CS §5.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim a(1 To 2, 0 To 1) As Long
                Dim d() As Long
                Dim c() As Long
                a(2, 1) = 5
                d = a
                RaiseEvent Lng(LBound(d, 1))
                RaiseEvent Lng(UBound(d, 2))
                RaiseEvent Lng(d(2, 1))
                a(2, 1) = 6
                c = d
                d(2, 1) = 7
                RaiseEvent Lng(d(2, 1))
                RaiseEvent Lng(c(2, 1))
                RaiseEvent Lng(a(2, 1))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(1)), R("Lng", L(1)), R("Lng", L(5)), R("Lng", L(7)), R("Lng", L(5)), R("Lng", L(6))]);

        Eval("S08-allocation-limits", "Element counts are computed exactly: above the limit (including products that wrap in 32 bits) is error 7 and the array is unchanged", ["CS §5.2", "CS §17"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim d() As Byte
                Dim x As Long
                ReDim d(4)
                d(4) = 9
                On Error Resume Next
                ReDim d(1 To 65536, 1 To 65537): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                ReDim d(1 To 1000, 1 To 1001): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                ReDim d(1000000): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                ReDim d(-2147483648 To 2147483647): RaiseEvent Lng(Err.Number): Err.Clear '@e4
                ReDim d(1 To 65536, 1 To 65536, 1 To 65536, 1 To 65536): RaiseEvent Lng(Err.Number): Err.Clear '@e5
                ReDim Preserve d(1000000): RaiseEvent Lng(Err.Number): Err.Clear '@e6
                RaiseEvent Lng(UBound(d))
                RaiseEvent Byt(d(4))
                ReDim d(1 To 999, 1 To 1000): RaiseEvent Lng(Err.Number): Err.Clear '@e7
                RaiseEvent Lng(UBound(d, 2))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(7)), R("Lng", L(7)), R("Lng", L(7)), R("Lng", L(7)), R("Lng", L(7)), R("Lng", L(7)), R("Lng", L(4)), R("Byt", B(9)), R("Lng", L(0)), R("Lng", L(1000))],
            errors: [Er(7, 8, true), Er(7, 9, true), Er(7, 10, true), Er(7, 11, true), Er(7, 12, true), Er(7, 13, true)]);

        Eval("S08-check-order", "ReDim checks in order: bound conversion (6), lock (10), rank and bounds (9), Preserve rules (9), element limit (7)", ["CS §5.2"],
            Src("""
            Version 1.0
            Dim A() As Long
            Public Sub Main()
                Dim big As Double
                big = 3E+9
                ReDim A(3)
                Locked A(0), big
                On Error Resume Next
                ReDim A(3 To 2): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                ReDim Preserve A(1 To 2000000): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                ReDim A(2000000): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                ReDim A(1 To 0, 1 To 3000000): RaiseEvent Lng(Err.Number): Err.Clear '@e4
                ReDim Preserve A(3, 2000000): RaiseEvent Lng(Err.Number): Err.Clear '@e5
                ReDim Preserve A(2000000): RaiseEvent Lng(Err.Number): Err.Clear '@e6
                RaiseEvent Lng(UBound(A))
            End Sub

            Private Sub Locked(N As Long, ByVal Big As Double)
                On Error Resume Next
                ReDim A(Big) '@b
                RaiseEvent Lng(Err.Number): Err.Clear
                ReDim A(3 To 2) '@l1
                RaiseEvent Lng(Err.Number): Err.Clear
                ReDim A(2000000) '@l2
                RaiseEvent Lng(Err.Number): Err.Clear
                ReDim Preserve A(1 To 5) '@l3
                RaiseEvent Lng(Err.Number): Err.Clear
                Erase A '@l4
                RaiseEvent Lng(Err.Number): Err.Clear
                N = 1
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(6)), R("Lng", L(10)), R("Lng", L(10)), R("Lng", L(10)), R("Lng", L(10)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(7)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(7)), R("Lng", L(3))],
            errors: [Er(6, 20, true), Er(10, 22, true), Er(10, 24, true), Er(10, 26, true), Er(10, 28, true), Er(9, 9, true), Er(9, 10, true), Er(7, 11, true), Er(9, 12, true), Er(9, 13, true), Er(7, 14, true)]);

        Eval("S08-bounds-per-dimension", "LBound and UBound of every dimension; the dimension argument is converted to Long; errors 9 and 6", ["CS §5.2", "CS §11.6"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim m(1 To 3, -2 To 4, 5) As Long
                Dim a() As Long
                Dim x As Long
                RaiseEvent Lng(LBound(m))
                RaiseEvent Lng(UBound(m))
                RaiseEvent Lng(LBound(m, 2))
                RaiseEvent Lng(UBound(m, 2))
                RaiseEvent Lng(LBound(m, 3))
                RaiseEvent Lng(UBound(m, 3))
                RaiseEvent Lng(UBound(m, 1.5))
                RaiseEvent Lng(UBound(m, 2.5))
                On Error Resume Next
                x = LBound(m, 0): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                x = UBound(m, 4): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                x = UBound(m, -1): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                x = UBound(m, 3E+09): RaiseEvent Lng(Err.Number): Err.Clear '@e4
                x = UBound(a): RaiseEvent Lng(Err.Number): Err.Clear '@e5
                x = LBound(a, 1): RaiseEvent Lng(Err.Number): Err.Clear '@e6
                ReDim a(-5 To -1, 2)
                RaiseEvent Lng(LBound(a))
                RaiseEvent Lng(UBound(a))
                RaiseEvent Lng(LBound(a, 2))
                RaiseEvent Lng(UBound(a, 2))
                ReDim a(-2147483647 - 1 To -2147483647 - 1)
                RaiseEvent Bool(LBound(a) = UBound(a))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(1)), R("Lng", L(3)), R("Lng", L(-2)), R("Lng", L(4)), R("Lng", L(0)), R("Lng", L(5)), R("Lng", L(4)), R("Lng", L(4)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(6)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(-5)), R("Lng", L(-1)), R("Lng", L(0)), R("Lng", L(2)), R("Bool", T(true))],
            errors: [Er(9, 15, true), Er(9, 16, true), Er(9, 17, true), Er(6, 18, true), Er(9, 19, true), Er(9, 20, true)]);

        Eval("S08-multidimensional", "Elements of a multidimensional array are addressed by index tuples; every index converts with Banker's rounding; rank errors on dynamic arrays", ["CS §5.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim m(1 To 2, 1 To 3) As Long
                Dim d() As Long
                Dim r As Long
                Dim c As Long
                Dim x As Long
                For r = 1 To 2
                    For c = 1 To 3
                        m(r, c) = 10 * r + c
                    Next
                Next
                RaiseEvent Lng(m(2, 3))
                RaiseEvent Lng(m(1.5, 2.5))
                RaiseEvent Lng(m(2, 1) + m(1, 2))
                x = 0
                For r = LBound(m, 1) To UBound(m, 1)
                    For c = LBound(m, 2) To UBound(m, 2)
                        x = x + m(r, c)
                    Next
                Next
                RaiseEvent Lng(x)
                ReDim d(0 To 1, 0 To 1, 0 To 1)
                d(1, 0, 1) = 5
                RaiseEvent Lng(d(1, 0, 1))
                RaiseEvent Lng(d(0, 0, 1))
                On Error Resume Next
                x = d(1, 0): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                x = d(1, 0, 1, 0): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                x = d(1, 2, 0): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                x = m(0, 1): RaiseEvent Lng(Err.Number): Err.Clear '@e4
                x = m(2, 3.5): RaiseEvent Lng(Err.Number): Err.Clear '@e5
                x = m(2.5, 1): RaiseEvent Lng(Err.Number): Err.Clear '@e6
                x = m(2.6, 1): RaiseEvent Lng(Err.Number): Err.Clear '@e7
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(23)), R("Lng", L(22)), R("Lng", L(33)), R("Lng", L(102)), R("Lng", L(5)), R("Lng", L(0)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(0)), R("Lng", L(9))],
            errors: [Er(9, 28, true), Er(9, 29, true), Er(9, 30, true), Er(9, 31, true), Er(9, 32, true), Er(9, 34, true)]);

        Eval("S08-locks", "An array is locked while an element reference is alive: ReDim, ReDim Preserve, Erase and array assignment are error 10 and change nothing; the lock ends with the call", ["CS §5.2", "CS §7.4"],
            Src("""
            Version 1.0
            Dim A() As Long
            Public Sub Main()
                Dim x As Long
                ReDim A(1 To 3)
                A(2) = 5
                Hold A(2)
                RaiseEvent Lng(A(2))
                ReDim Preserve A(1 To 4)
                RaiseEvent Lng(UBound(A))
                RaiseEvent Lng(A(2))
                Erase A
                On Error Resume Next
                x = UBound(A): RaiseEvent Lng(Err.Number): Err.Clear '@e1
            End Sub

            Private Sub Hold(E As Long)
                Dim B() As Long
                ReDim B(1)
                On Error Resume Next
                ReDim A(1 To 9) '@l1
                RaiseEvent Lng(Err.Number): Err.Clear
                ReDim Preserve A(1 To 9) '@l2
                RaiseEvent Lng(Err.Number): Err.Clear
                Erase A '@l3
                RaiseEvent Lng(Err.Number): Err.Clear
                A = B '@l4
                RaiseEvent Lng(Err.Number): Err.Clear
                RaiseEvent Lng(UBound(A))
                RaiseEvent Lng(A(2))
                E = E + 1
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(10)), R("Lng", L(10)), R("Lng", L(10)), R("Lng", L(10)), R("Lng", L(3)), R("Lng", L(5)), R("Lng", L(6)), R("Lng", L(4)), R("Lng", L(6)), R("Lng", L(9))],
            errors: [Er(10, 21, true), Er(10, 23, true), Er(10, 25, true), Er(10, 27, true), Er(9, 14, true)]);

        Eval("S08-preserve-dimensions", "ReDim Preserve in two dimensions: only the last upper bound may change; growing and shrinking it keeps the common index tuples", ["CS §5.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim m() As Long
                Dim e() As String
                Dim r As Long
                Dim c As Long
                Dim x As Long
                ReDim m(1 To 2, 1 To 3)
                For r = 1 To 2
                    For c = 1 To 3
                        m(r, c) = 10 * r + c
                    Next
                Next
                ReDim Preserve m(1 To 2, 1 To 4)
                RaiseEvent Lng(m(2, 3))
                RaiseEvent Lng(m(1, 4))
                RaiseEvent Lng(UBound(m, 2))
                ReDim Preserve m(1 To 2, 1 To 2)
                RaiseEvent Lng(m(2, 2))
                RaiseEvent Lng(m(1, 1))
                On Error Resume Next
                x = m(2, 3): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                ReDim Preserve m(1 To 3, 1 To 2): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                ReDim Preserve m(0 To 2, 1 To 2): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                ReDim Preserve m(1 To 2, 0 To 2): RaiseEvent Lng(Err.Number): Err.Clear '@e4
                ReDim Preserve m(1 To 2): RaiseEvent Lng(Err.Number): Err.Clear '@e5
                ReDim Preserve m(1 To 2, 1 To 2, 1 To 2): RaiseEvent Lng(Err.Number): Err.Clear '@e6
                ReDim Preserve m(1 To 2, 3 To 2): RaiseEvent Lng(Err.Number): Err.Clear '@e7
                RaiseEvent Lng(UBound(m, 2) * 100 + m(2, 2))
                ReDim Preserve e(2 To 3)
                e(3) = "z"
                ReDim Preserve e(2 To 5)
                RaiseEvent Txt(e(3))
                RaiseEvent Bool(e(5) = "")
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(23)), R("Lng", L(0)), R("Lng", L(4)), R("Lng", L(22)), R("Lng", L(11)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(222)), R("Txt", S("z")), R("Bool", T(true))],
            errors: [Er(9, 22, true), Er(9, 23, true), Er(9, 24, true), Er(9, 25, true), Er(9, 26, true), Er(9, 27, true), Er(9, 28, true)]);

        Eval("S08-redim-bounds", "ReDim bounds: conversion with Banker's rounding, one-element arrays, upper below lower, overflow; a failing ReDim leaves the array unchanged", ["CS §5.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim a() As Long
                Dim d As Double
                ReDim a(2.5)
                RaiseEvent Lng(UBound(a))
                ReDim a(3.5)
                RaiseEvent Lng(UBound(a))
                ReDim a(5 To 5)
                a(5) = 1
                RaiseEvent Lng(a(5))
                On Error Resume Next
                d = 3E+09
                ReDim a(-1): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                ReDim a(1 To 0): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                ReDim a(d): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                ReDim a(-d To 1): RaiseEvent Lng(Err.Number): Err.Clear '@e4
                ReDim a(1 To 2, 2 To 1): RaiseEvent Lng(Err.Number): Err.Clear '@e5
                RaiseEvent Lng(LBound(a) * 10 + a(5))
                ReDim a(Side(1) To Side(0)) '@order
                RaiseEvent Lng(UBound(a))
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
            [R("Lng", L(2)), R("Lng", L(4)), R("Lng", L(1)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(9)), R("Lng", L(51)), R("Lng", L(1)), R("Lng", L(0)), R("Lng", L(5))],
            errors: [Er(9, 14, true), Er(9, 15, true), Er(6, 16, true), Er(6, 17, true), Er(9, 18, true), Er(9, 20, true)]);

        Eval("S08-erase-forms", "Erase of several arrays at once: fixed arrays are reset (String, Boolean, Single), dynamic ones released; Erase of an array without storage", ["CS §5.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim s(1) As String
                Dim t(1) As Boolean
                Dim g(1) As Single
                Dim d() As Long
                Dim x As Long
                s(1) = "a": t(1) = True: g(1) = 1.5
                ReDim d(3)
                Erase s, t, g, d
                RaiseEvent Bool(s(1) = "")
                RaiseEvent Bool(t(1))
                RaiseEvent Sngl(g(1))
                RaiseEvent Lng(UBound(s))
                On Error Resume Next
                x = UBound(d): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                Erase d: RaiseEvent Lng(Err.Number): Err.Clear '@e2
                ReDim d(1 To 2)
                RaiseEvent Lng(UBound(d))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Bool", T(true)), R("Bool", T(false)), R("Sngl", Sg("00000000")), R("Lng", L(1)), R("Lng", L(9)), R("Lng", L(0)), R("Lng", L(2))],
            errors: [Er(9, 16, true)]);

        Eval("S08-assignment-copies", "Array assignment copies bounds and elements (Strings included) from a fixed or dynamic array; later changes do not affect the copy", ["CS §5.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim f(1 To 2, 0 To 1) As String
                Dim a() As String
                Dim b() As String
                f(2, 1) = "x"
                a = f
                f(2, 1) = "y"
                RaiseEvent Txt(a(2, 1))
                RaiseEvent Lng(LBound(a, 1) * 10 + UBound(a, 2))
                b = a
                ReDim a(0)
                a(0) = "z"
                RaiseEvent Txt(b(2, 1))
                RaiseEvent Lng(UBound(b, 1))
                RaiseEvent Txt(a(0))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("x")), R("Lng", L(11)), R("Txt", S("x")), R("Lng", L(2)), R("Txt", S("z"))]);

        Eval("S08-element-defaults", "Elements of every scalar type default to 0, \"\" or False, also after ReDim", ["CS §5.2", "CS §5.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim b(1) As Byte
                Dim i(1) As Integer
                Dim l() As Long
                Dim g(1) As Single
                Dim d(1) As Double
                Dim t(1) As Boolean
                Dim s() As String
                ReDim l(1)
                ReDim s(1)
                RaiseEvent Byt(b(1))
                RaiseEvent Intg(i(1))
                RaiseEvent Lng(l(1))
                RaiseEvent Sngl(g(1))
                RaiseEvent Dbl(d(1))
                RaiseEvent Bool(t(1))
                RaiseEvent Lng(Len(s(1)))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Byt", B(0)), R("Intg", I(0)), R("Lng", L(0)), R("Sngl", Sg("00000000")), R("Dbl", D("0000000000000000")), R("Bool", T(false)), R("Lng", L(0))]);

        Eval("S08-assignment-order", "An element assignment evaluates the target's indexes, then the right-hand side, then checks the bounds: errors of the right-hand side come first; nothing is written", ["CS §5.2", "CS §6.8", "CS §12.2", "decision F.4"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim a(2) As Long
                Dim d As Double
                On Error Resume Next
                a(Side(5)) = Side(1) '@x1
                RaiseEvent Lng(Err.Number)
                Err.Clear
                a(Side(9)) = Side(2) / d '@x2
                RaiseEvent Lng(Err.Number)
                Err.Clear
                a(Side(1)) = Side(7) '@x3
                RaiseEvent Lng(a(1))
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
            [R("Lng", L(5)), R("Lng", L(1)), R("Lng", L(9)), R("Lng", L(9)), R("Lng", L(2)), R("Lng", L(11)), R("Lng", L(1)), R("Lng", L(7)), R("Lng", L(7))],
            errors: [Er(9, 6, true), Er(11, 9, true)]);
    }
}
