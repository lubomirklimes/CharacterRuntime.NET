using static CharacterRuntime.Conformance.Canonical;

namespace CharacterRuntime.Conformance.Fixtures.Script;

// Expectations written by hand from CharacterScript.md; floating-point values (bit patterns) computed with an independent exact
// reference (rational arithmetic; fdlibm 5.3 compiled from the netlib sources without contraction), never with a CharacterScript
// implementation. Statement positions are (line, ordinal) pairs resolved by ScriptSuite.StatementId.
public static partial class ScriptSuite
{
    /// <summary>S07: procedures, ByVal and ByRef references, Optional and named arguments, recursion (CS §7.3, §7.4).</summary>
    static void Procedures()
    {
        Eval("S07-byref-default", "A parameter without ByVal is ByRef; parenthesized arguments, expressions and constants pass temporaries", ["CS §7.3", "CS §7.4"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim x As Long
                x = 1
                Inc x
                RaiseEvent Lng(x)
                Inc (x)
                RaiseEvent Lng(x)
                Call Inc(x)
                RaiseEvent Lng(x)
                Call Inc((x))
                RaiseEvent Lng(x)
                Inc x + 0
                RaiseEvent Lng(x)
                Inc 5
                Inc Twice(x)
                RaiseEvent Lng(x)
                Bump x
                RaiseEvent Lng(x)
                Pass x
                RaiseEvent Lng(x)
            End Sub

            Private Sub Inc(N As Long)
                N = N + 1
            End Sub

            Private Sub Bump(ByVal N As Long)
                N = N + 100
            End Sub

            Private Sub Pass(N As Long)
                Inc N
            End Sub

            Private Function Twice(ByVal N As Long) As Long
                Twice = 2 * N
            End Function

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(2)), R("Lng", L(2)), R("Lng", L(3)), R("Lng", L(3)), R("Lng", L(3)), R("Lng", L(3)), R("Lng", L(3)), R("Lng", L(4))]);

        Eval("S07-aliasing", "The same location passed twice ByRef, or a module variable passed ByRef, is seen through both names at once", ["CS §7.3", "CS §7.4"],
            Src("""
            Version 1.0
            Dim G As Long
            Public Sub Main()
                Dim x As Long
                x = 1
                Two x, x
                RaiseEvent Lng(x)
                G = 3
                ViaModule G
                RaiseEvent Lng(G)
            End Sub

            Private Sub Two(A As Long, B As Long)
                A = A + 1
                RaiseEvent Lng(B)
                B = B * 10
                RaiseEvent Lng(A)
            End Sub

            Private Sub ViaModule(A As Long)
                A = 5
                RaiseEvent Lng(G)
                G = G + 1
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(2)), R("Lng", L(20)), R("Lng", L(20)), R("Lng", L(5)), R("Lng", L(6))]);

        Eval("S07-element-reference", "An array element passed ByRef: the index is evaluated once at the call, and the array is locked during the call", ["CS §7.3", "CS §7.4", "CS §5.2"],
            Src("""
            Version 1.0
            Dim A() As Long
            Dim K As Long
            Public Sub Main()
                ReDim A(3)
                K = 1
                Shift A(K)
                RaiseEvent Lng(A(1))
                RaiseEvent Lng(A(2))
                RaiseEvent Lng(K)
                Locked A(0)
                RaiseEvent Lng(UBound(A))
                RaiseEvent Lng(A(0))
                ReDim A(5)
                RaiseEvent Lng(UBound(A))
            End Sub

            Private Sub Shift(N As Long)
                K = K + 1
                N = N + 1
            End Sub

            Private Sub Locked(N As Long)
                Dim B() As Long
                On Error Resume Next
                ReDim A(9) '@r1
                RaiseEvent Lng(Err.Number): Err.Clear
                Erase A '@r2
                RaiseEvent Lng(Err.Number): Err.Clear
                ReDim B(1)
                A = B '@r3
                RaiseEvent Lng(Err.Number): Err.Clear
                N = 7
                RaiseEvent Lng(UBound(A))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(1)), R("Lng", L(0)), R("Lng", L(2)), R("Lng", L(10)), R("Lng", L(10)), R("Lng", L(10)), R("Lng", L(3)), R("Lng", L(3)), R("Lng", L(7)), R("Lng", L(5))],
            errors: [Er(10, 26, true), Er(10, 28, true), Er(10, 31, true)]);

        Eval("S07-optional-named", "Optional parameters take their defaults; named arguments in any order after positional ones", ["CS §7.3", "CS §7.4"],
            Src("""
            Version 1.0
            Public Sub Main()
                Opt 1
                Opt 1, 2
                Opt 1, C:="z"
                Opt C:="y", A:=3
                Call Opt(4, B:=5)
                OptRef
                OptRef
                Dim v As Long
                v = 1
                OptRef v
                OptRef B:=v
                RaiseEvent Lng(v)
            End Sub

            Private Sub Opt(ByVal A As Long, Optional ByVal B As Long = 10, Optional ByVal C As String = "c")
                RaiseEvent Txt(A & "," & B & "," & C)
            End Sub

            Private Sub OptRef(Optional B As Long = 7)
                B = B + 1
                RaiseEvent Lng(B)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("1,10,c")), R("Txt", S("1,2,c")), R("Txt", S("1,10,z")), R("Txt", S("3,10,y")), R("Txt", S("4,5,c")), R("Lng", L(8)), R("Lng", L(8)), R("Lng", L(2)), R("Lng", L(3)), R("Lng", L(3))]);

        Eval("S07-functions", "Function results start at the default, Exit Function, a function called as a statement, Static locals", ["CS §7.3", "CS §7.4", "CS §5.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                RaiseEvent Lng(Nothing0())
                RaiseEvent Lng(Early(1))
                RaiseEvent Lng(Early(-1))
                Counter
                Call Counter
                RaiseEvent Lng(Counter())
                RaiseEvent Lng(Counter)
                RaiseEvent Lng(Fresh())
                RaiseEvent Lng(Fresh())
                RaiseEvent Txt(Label())
            End Sub

            Private Function Nothing0() As Long
            End Function

            Private Function Early(ByVal N As Long) As Long
                Early = -5
                If N < 0 Then Exit Function
                Early = N
            End Function

            Private Function Counter() As Long
                Static C As Long
                C = C + 1
                Counter = C
            End Function

            Private Function Fresh() As Long
                Dim C As Long
                C = C + 1
                Fresh = C
            End Function

            Private Function Label() As String
            End Function

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(0)), R("Lng", L(1)), R("Lng", L(-5)), R("Lng", L(3)), R("Lng", L(4)), R("Lng", L(1)), R("Lng", L(1)), R("Txt", S(""))]);

        Eval("S07-recursion", "Recursion with own frames and ByRef parameters reaching outer frames", ["CS §7.3", "CS §7.4"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim total As Long
                Down 5, total
                RaiseEvent Lng(total)
                RaiseEvent Lng(Fact(12))
                RaiseEvent Lng(Fib(15))
            End Sub

            Private Sub Down(ByVal N As Long, Total As Long)
                If N > 0 Then
                    Total = Total + N
                    Down N - 1, Total
                End If
            End Sub

            Private Function Fact(ByVal N As Long) As Long
                If N <= 1 Then Fact = 1 Else Fact = N * Fact(N - 1)
            End Function

            Private Function Fib(ByVal N As Long) As Long
                If N < 2 Then
                    Fib = N
                Else
                    Fib = Fib(N - 1) + Fib(N - 2)
                End If
            End Function

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(15)), R("Lng", L(479001600)), R("Lng", L(610))]);

        Eval("S07-argument-order", "Arguments are evaluated left to right, each completely, before the call; ByVal converts as assignment", ["CS §6.8", "CS §7.4"],
            Src("""
            Version 1.0
            Public Sub Main()
                Three Side(1), Side(2), Side(3)
                Conv 2.5, 3.5
            End Sub

            Private Function Side(ByVal N As Long) As Long
                RaiseEvent Lng(N)
                Side = N
            End Function

            Private Sub Three(ByVal A As Long, ByVal B As Long, ByVal C As Long)
                RaiseEvent Txt(A & "|" & B & "|" & C)
            End Sub

            Private Sub Conv(ByVal A As Integer, ByVal B As Byte)
                RaiseEvent Txt(A & "|" & B)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(1)), R("Lng", L(2)), R("Lng", L(3)), R("Txt", S("1|2|3")), R("Txt", S("2|4"))]);

        Eval("S07-reference-across-sleep", "A ByRef reference survives a blocking point inside the callee", ["CS §7.3", "CS §7.4", "CS §9.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim x As Long
                x = 1
                Slow x
                RaiseEvent Lng(x)
            End Sub

            Private Sub Slow(N As Long)
                Sleep 10
                N = N + 1
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(2))]);

        Eval("S07-alias-element-and-array", "An element passed ByRef together with its whole array: both names see each other's writes; the element reference locks the array", ["CS §7.3", "CS §7.4", "CS §5.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim a() As Long
                ReDim a(2)
                a(1) = 1
                P a(1), a
                RaiseEvent Lng(a(1))
                RaiseEvent Lng(UBound(a))
            End Sub

            Private Sub P(E As Long, Arr() As Long)
                Arr(1) = 5
                RaiseEvent Lng(E)
                E = E + 1
                RaiseEvent Lng(Arr(1))
                On Error Resume Next
                ReDim Arr(5) '@lock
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
            [R("Lng", L(5)), R("Lng", L(6)), R("Lng", L(10)), R("Lng", L(6)), R("Lng", L(2))],
            errors: [Er(10, 17, true)]);

        Eval("S07-alias-record-field", "A field passed ByRef together with its record: writes through either name are seen at once", ["CS §7.3", "CS §7.4", "CS §5.3"],
            Src("""
            Version 1.0
            Private Type Point
                X As Double
                Y As Double
            End Type
            Public Sub Main()
                Dim p As Point
                p.X = 1
                Nudge p.X, p
                RaiseEvent Dbl(p.X)
                RaiseEvent Dbl(p.Y)
            End Sub

            Private Sub Nudge(V As Double, Pt As Point)
                Pt.X = 2
                RaiseEvent Dbl(V)
                V = V + 1
                RaiseEvent Dbl(Pt.X)
                Pt.Y = 7
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Dbl", D("4000000000000000")), R("Dbl", D("4008000000000000")), R("Dbl", D("4008000000000000")), R("Dbl", D("401c000000000000"))]);

        Eval("S07-parenthesized-temporaries", "Parenthesized arguments, constants, function results, elements in parentheses and expressions pass temporaries", ["CS §7.3", "CS §7.4"],
            Src("""
            Version 1.0
            Const K As Long = 4
            Public Sub Main()
                Dim x As Integer
                Dim y As Integer
                Dim a(1) As Integer
                x = 1: y = 2
                Swap x, y
                RaiseEvent Txt(x & "," & y)
                Swap (x), y
                RaiseEvent Txt(x & "," & y)
                Call Swap((x), (y))
                RaiseEvent Txt(x & "," & y)
                a(1) = 9
                Swap (a(1)), x
                RaiseEvent Txt(a(1) & "," & x)
                Swap a(1), y
                RaiseEvent Txt(a(1) & "," & y)
                Inc K
                RaiseEvent Lng(K)
                Inc Twice(3)
                Inc CLng(x)
                RaiseEvent Intg(x)
            End Sub

            Private Sub Swap(A As Integer, B As Integer)
                Dim T As Integer
                T = A: A = B: B = T
            End Sub

            Private Sub Inc(N As Long)
                N = N + 1
            End Sub

            Private Function Twice(ByVal N As Long) As Long
                Twice = 2 * N
            End Function

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("2,1")), R("Txt", S("2,2")), R("Txt", S("2,2")), R("Txt", S("9,9")), R("Txt", S("2,9")), R("Lng", L(4)), R("Intg", I(9))]);

        Eval("S07-optional-defaults", "Optional defaults of every scalar type, converted as for assignment; an omitted ByRef Optional is a temporary holding the default", ["CS §7.3", "CS §7.4", "CS §6.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Defaults
                Defaults 1, 2, 3, 4, "x", False
                Dim v As Long
                v = 10
                ByRefDefault
                ByRefDefault v
                ByRefDefault
                RaiseEvent Lng(v)
            End Sub

            Private Sub Defaults(Optional ByVal I As Integer = 2.5, Optional ByVal B As Byte = 255, Optional ByVal L As Long = -1, Optional ByVal D As Double = 1 / 3, Optional ByVal S As String = "abc", Optional ByVal T As Boolean = True)
                RaiseEvent Txt(I & "|" & B & "|" & L & "|" & D & "|" & S & "|" & T)
            End Sub

            Private Sub ByRefDefault(Optional N As Long = 42)
                N = N + 1
                RaiseEvent Lng(N)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("2|255|-1|0.333333333333333|abc|True")), R("Txt", S("1|2|3|4|x|False")), R("Lng", L(43)), R("Lng", L(11)), R("Lng", L(43)), R("Lng", L(11))]);

        Eval("S07-named-arguments", "Named arguments in any order after positional ones, skipping Optional parameters; named ByRef arguments pass references", ["CS §7.3", "CS §7.4"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim x As Long
                Three C:=3, A:=1, B:=2
                Three 1, C:=3, B:=2
                Three 1, C:=9
                x = 5
                Inc N:=x
                RaiseEvent Lng(x)
                RaiseEvent Lng(Sum(B:=2, A:=1))
                RaiseEvent Lng(Sum(10, B:=1))
            End Sub

            Private Sub Three(ByVal A As Long, Optional ByVal B As Long = 20, Optional ByVal C As Long = 30)
                RaiseEvent Txt(A & "|" & B & "|" & C)
            End Sub

            Private Sub Inc(N As Long)
                N = N + 1
            End Sub

            Private Function Sum(ByVal A As Long, ByVal B As Long) As Long
                Sum = A - B
            End Function

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("1|2|3")), R("Txt", S("1|2|3")), R("Txt", S("1|20|9")), R("Lng", L(6)), R("Lng", L(-1)), R("Lng", L(9))]);

        Eval("S07-byval-conversion-errors", "ByVal arguments convert as assignment; a failing conversion raises at the call statement and the callee does not run", ["CS §7.3", "CS §7.4", "CS §6.2", "CS §12.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                On Error Resume Next
                Small 1.5: RaiseEvent Lng(Err.Number): Err.Clear '@e1
                Small 40000: RaiseEvent Lng(Err.Number): Err.Clear '@e2
                Tiny -1: RaiseEvent Lng(Err.Number): Err.Clear '@e3
                Tiny 255.5: RaiseEvent Lng(Err.Number): Err.Clear '@e4
                Real 1E+39: RaiseEvent Lng(Err.Number): Err.Clear '@e5
                Real 1E-50: RaiseEvent Lng(Err.Number): Err.Clear '@e6
            End Sub

            Private Sub Small(ByVal X As Integer)
                RaiseEvent Intg(X)
            End Sub

            Private Sub Tiny(ByVal X As Byte)
                RaiseEvent Byt(X)
            End Sub

            Private Sub Real(ByVal X As Single)
                RaiseEvent Sngl(X)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Intg", I(2)), R("Lng", L(0)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(6)), R("Sngl", Sg("00000000")), R("Lng", L(0))],
            errors: [Er(6, 5, true), Er(6, 6, true), Er(6, 7, true), Er(6, 8, true)]);

        Eval("S07-static-locals", "Static locals keep their values across calls and recursion; two procedures' Statics are independent; Static arrays and Strings", ["CS §7.3", "CS §7.4", "CS §5.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim k As Long
                For k = 1 To 3
                    Tick
                Next
                Other
                Tick
                Rec 3
            End Sub

            Private Sub Tick()
                Static N As Long
                Static S As String
                N = N + 1
                S = S & "a"
                RaiseEvent Txt(N & "|" & S)
            End Sub

            Private Sub Other()
                Static N As Long
                N = N + 1
                RaiseEvent Lng(N)
            End Sub

            Private Sub Rec(ByVal D As Long)
                Static Hits(3) As Long
                Hits(D) = Hits(D) + 1
                Static Total As Long
                Total = Total + 1
                RaiseEvent Lng(Total)
                If D > 0 Then Rec D - 1
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("1|a")), R("Txt", S("2|aa")), R("Txt", S("3|aaa")), R("Lng", L(1)), R("Txt", S("4|aaaa")), R("Lng", L(1)), R("Lng", L(2)), R("Lng", L(3)), R("Lng", L(4))]);

        Eval("S07-fresh-locals", "Every call gets fresh, default-initialized locals (scalars, fixed arrays, records), also in recursion", ["CS §7.3", "CS §7.4", "CS §5.1"],
            Src("""
            Version 1.0
            Private Type Point
                X As Double
                Y As Double
            End Type
            Public Sub Main()
                Level 2
            End Sub

            Private Sub Level(ByVal D As Long)
                Dim N As Long
                Dim A(2) As Long
                Dim P As Point
                Dim S As String
                RaiseEvent Txt(N & "|" & A(2) & "|" & P.Y & "|" & S)
                N = 9: A(2) = 9: P.Y = 9: S = "x"
                If D > 0 Then Level D - 1
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("0|0|0|")), R("Txt", S("0|0|0|")), R("Txt", S("0|0|0|"))]);

        Eval("S07-mutual-recursion", "Procedures may call each other before their definition; mutual recursion; Ackermann with deep nesting", ["CS §7.3", "CS §7.4"],
            Src("""
            Version 1.0
            Public Sub Main()
                RaiseEvent Bool(IsEven(10))
                RaiseEvent Bool(IsEven(7))
                RaiseEvent Lng(Ack(2, 3))
                RaiseEvent Lng(Ack(3, 2))
            End Sub

            Private Function IsEven(ByVal N As Long) As Boolean
                If N = 0 Then IsEven = True Else IsEven = IsOdd(N - 1)
            End Function

            Private Function IsOdd(ByVal N As Long) As Boolean
                If N = 0 Then IsOdd = False Else IsOdd = IsEven(N - 1)
            End Function

            Private Function Ack(ByVal M As Long, ByVal N As Long) As Long
                If M = 0 Then
                    Ack = N + 1
                ElseIf N = 0 Then
                    Ack = Ack(M - 1, 1)
                Else
                    Ack = Ack(M - 1, Ack(M, N - 1))
                End If
            End Function

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Bool", T(true)), R("Bool", T(false)), R("Lng", L(9)), R("Lng", L(29))]);

        Eval("S07-call-forms", "Statement and Call forms with and without arguments; a function called as a statement discards its value; Exit Sub from a loop", ["CS §7.3", "CS §7.4"],
            Src("""
            Version 1.0
            Public Sub Main()
                Hello
                Call Hello
                Say "a", 1
                Call Say("b", 2)
                Shout 3
                Call Shout(4)
                Shout (5)
                Loops
            End Sub

            Private Sub Hello()
                RaiseEvent Txt("hello")
            End Sub

            Private Sub Say(ByVal S As String, ByVal N As Long)
                RaiseEvent Txt(S & N)
            End Sub

            Private Function Shout(ByVal N As Long) As Long
                RaiseEvent Lng(N)
                Shout = N
            End Function

            Private Sub Loops()
                Dim i As Long
                For i = 1 To 10
                    RaiseEvent Lng(i)
                    If i = 2 Then Exit Sub
                Next
                RaiseEvent Lng(99)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("hello")), R("Txt", S("hello")), R("Txt", S("a1")), R("Txt", S("b2")), R("Lng", L(3)), R("Lng", L(4)), R("Lng", L(5)), R("Lng", L(1)), R("Lng", L(2))]);

        Eval("S07-entry-named-arguments", "Entry arguments given by name, in any order, with Optional parameters omitted", ["CS §3.2", "CS §10.1"],
            Src("""
            Version 1.0
            Public Sub Run(ByVal A As Long, Optional ByVal B As Long = 5, Optional ByVal C As String = "c")
                RaiseEvent Txt(A & "," & B & "," & C)
            End Sub

            Public Sub Small(ByVal X As Integer, Y As Byte)
                Y = Y + 1
                RaiseEvent Txt(X & "," & Y)
            End Sub

            Private Sub Hidden()
            End Sub

            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("3,5,x"))],
            entry: "Run",
            arguments: Obj(("C", S("x")), ("A", I(3))));

        Eval("S07-entry-case-insensitive", "Entries are found ignoring case; a ByRef entry parameter is the execution's own copy", ["CS §3.2", "CS §10.1"],
            Src("""
            Version 1.0
            Public Sub Run(ByVal A As Long, Optional ByVal B As Long = 5, Optional ByVal C As String = "c")
                RaiseEvent Txt(A & "," & B & "," & C)
            End Sub

            Public Sub Small(ByVal X As Integer, Y As Byte)
                Y = Y + 1
                RaiseEvent Txt(X & "," & Y)
            End Sub

            Private Sub Hidden()
            End Sub

            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("2,255"))],
            entry: "small",
            arguments: List(D("4004000000000000"), L(254)));

        Refuse("S07-entry-refused-type", "An entry argument that does not convert to its parameter type refuses the start (argument-type)", ["CS §3.2", "CS §10.1", "CF §13.4"],
            Src("""
            Version 1.0
            Public Sub Run(ByVal A As Long, Optional ByVal B As Long = 5, Optional ByVal C As String = "c")
                RaiseEvent Txt(A & "," & B & "," & C)
            End Sub

            Public Sub Small(ByVal X As Integer, Y As Byte)
                Y = Y + 1
                RaiseEvent Txt(X & "," & Y)
            End Sub

            Private Sub Hidden()
            End Sub

            Event Txt(ByVal V As String)
            """),
            ["argument-type"],
            entry: "Small",
            arguments: List(L(40000), B(1)));

        Refuse("S07-entry-refused-string", "A String argument for a numeric parameter refuses the start (argument-type)", ["CS §3.2", "CS §10.1", "CF §13.4"],
            Src("""
            Version 1.0
            Public Sub Run(ByVal A As Long, Optional ByVal B As Long = 5, Optional ByVal C As String = "c")
                RaiseEvent Txt(A & "," & B & "," & C)
            End Sub

            Public Sub Small(ByVal X As Integer, Y As Byte)
                Y = Y + 1
                RaiseEvent Txt(X & "," & Y)
            End Sub

            Private Sub Hidden()
            End Sub

            Event Txt(ByVal V As String)
            """),
            ["argument-type"],
            entry: "Run",
            arguments: List(S("12")));

        Refuse("S07-entry-refused-missing", "A missing required entry argument refuses the start (argument-missing)", ["CS §3.2", "CS §10.1", "CF §13.4"],
            Src("""
            Version 1.0
            Public Sub Run(ByVal A As Long, Optional ByVal B As Long = 5, Optional ByVal C As String = "c")
                RaiseEvent Txt(A & "," & B & "," & C)
            End Sub

            Public Sub Small(ByVal X As Integer, Y As Byte)
                Y = Y + 1
                RaiseEvent Txt(X & "," & Y)
            End Sub

            Private Sub Hidden()
            End Sub

            Event Txt(ByVal V As String)
            """),
            ["argument-missing"],
            entry: "Run",
            arguments: Obj(("B", L(1))));

        Refuse("S07-entry-refused-unknown-argument", "An entry argument naming no parameter refuses the start (argument-unknown)", ["CS §3.2", "CS §10.1", "CF §13.4"],
            Src("""
            Version 1.0
            Public Sub Run(ByVal A As Long, Optional ByVal B As Long = 5, Optional ByVal C As String = "c")
                RaiseEvent Txt(A & "," & B & "," & C)
            End Sub

            Public Sub Small(ByVal X As Integer, Y As Byte)
                Y = Y + 1
                RaiseEvent Txt(X & "," & Y)
            End Sub

            Private Sub Hidden()
            End Sub

            Event Txt(ByVal V As String)
            """),
            ["argument-unknown"],
            entry: "Run",
            arguments: Obj(("A", L(1)), ("Z", L(1))));

        Refuse("S07-entry-refused-private", "A Private Sub is not an entry point (unknown-entry)", ["CS §3.2", "CS §10.1", "CF §13.4"],
            Src("""
            Version 1.0
            Public Sub Run(ByVal A As Long, Optional ByVal B As Long = 5, Optional ByVal C As String = "c")
                RaiseEvent Txt(A & "," & B & "," & C)
            End Sub

            Public Sub Small(ByVal X As Integer, Y As Byte)
                Y = Y + 1
                RaiseEvent Txt(X & "," & Y)
            End Sub

            Private Sub Hidden()
            End Sub

            Event Txt(ByVal V As String)
            """),
            ["unknown-entry"],
            entry: "Hidden");

        Refuse("S07-entry-refused-missing-main", "Without an explicit entry the host runs Main; a script without Main refuses (unknown-entry)", ["CS §3.2", "CS §10.1", "CF §13.4"],
            Src("""
            Version 1.0
            Public Sub Run(ByVal A As Long, Optional ByVal B As Long = 5, Optional ByVal C As String = "c")
                RaiseEvent Txt(A & "," & B & "," & C)
            End Sub

            Public Sub Small(ByVal X As Integer, Y As Byte)
                Y = Y + 1
                RaiseEvent Txt(X & "," & Y)
            End Sub

            Private Sub Hidden()
            End Sub

            Event Txt(ByVal V As String)
            """),
            ["unknown-entry"]);
    }
}
