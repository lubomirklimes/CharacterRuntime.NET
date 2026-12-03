using static CharacterRuntime.Conformance.Canonical;

namespace CharacterRuntime.Conformance.Fixtures.Script;

// Expectations written by hand from CharacterScript.md; floating-point values (bit patterns) computed with an independent exact
// reference (rational arithmetic; fdlibm 5.3 compiled from the netlib sources without contraction), never with a CharacterScript
// implementation. Statement positions are (line, ordinal) pairs resolved by ScriptSuite.StatementId.
public static partial class ScriptSuite
{
    /// <summary>S04: numeric types, conversions, operators, comparison and formatting (CS §6, §11.2, §11.3).</summary>
    static void Numeric()
    {
        Eval("S04-integer-boundaries", "Byte, Integer and Long hold their boundary values; -32768 and -2147483648 are negated literals", ["CS §6.1", "CS §4.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim b As Byte
                Dim i As Integer
                Dim l As Long
                Dim d As Double
                b = 255
                RaiseEvent Byt(b)
                b = 0
                RaiseEvent Byt(b)
                i = 32767
                RaiseEvent Intg(i)
                i = -32768
                RaiseEvent Intg(i)
                l = 2147483647
                RaiseEvent Lng(l)
                l = -2147483648
                RaiseEvent Lng(l)
                l = -2147483647 - 1
                RaiseEvent Lng(l)
                d = -2147483648
                RaiseEvent Dbl(d)
                RaiseEvent Txt(CStr(-32768))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Byt", B(255)), R("Byt", B(0)), R("Intg", I(32767)), R("Intg", I(-32768)), R("Lng", L(2147483647)), R("Lng", L(-2147483648)), R("Lng", L(-2147483648)), R("Dbl", D("c1e0000000000000")), R("Txt", S("-32768"))]);

        Eval("S04-integer-overflow", "Error 6 one step beyond every integer range, for intermediate results and for negation", ["CS §6.1", "CS §6.2", "CS §6.3"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim b As Byte
                Dim i As Integer
                Dim l As Long
                Dim d As Double
                On Error Resume Next
                i = 256
                b = i: RaiseEvent Lng(Err.Number): Err.Clear '@e1
                i = -1
                b = i: RaiseEvent Lng(Err.Number): Err.Clear '@e2
                l = 32768
                i = l: RaiseEvent Lng(Err.Number): Err.Clear '@e3
                l = -32769
                i = l: RaiseEvent Lng(Err.Number): Err.Clear '@e4
                d = 2147483648
                l = d: RaiseEvent Lng(Err.Number): Err.Clear '@e5
                d = -2147483649
                l = d: RaiseEvent Lng(Err.Number): Err.Clear '@e6
                i = 32767
                i = i + 1: RaiseEvent Lng(Err.Number): Err.Clear '@e7
                RaiseEvent Intg(i)
                i = -32768
                i = -i: RaiseEvent Lng(Err.Number): Err.Clear '@e8
                l = -i: RaiseEvent Lng(Err.Number): Err.Clear '@e9
                i = Abs(i): RaiseEvent Lng(Err.Number): Err.Clear '@e10
                i = i - 1: RaiseEvent Lng(Err.Number): Err.Clear '@e11
                l = 2147483647
                l = l + 1: RaiseEvent Lng(Err.Number): Err.Clear '@e12
                l = -2147483647 - 1
                l = -l: RaiseEvent Lng(Err.Number): Err.Clear '@e13
                l = Abs(l): RaiseEvent Lng(Err.Number): Err.Clear '@e14
                l = l \ -1: RaiseEvent Lng(Err.Number): Err.Clear '@e15
                RaiseEvent Lng(l)
                RaiseEvent Dbl(Abs(-2147483648))
                i = 200
                i = i * i: RaiseEvent Lng(Err.Number): Err.Clear '@e16
                l = i * i: RaiseEvent Lng(Err.Number): Err.Clear '@e17
                l = CLng(i) * i: RaiseEvent Lng(Err.Number): Err.Clear '@e18
                RaiseEvent Lng(l)
                b = 1
                b = b - CByte(2): RaiseEvent Lng(Err.Number): Err.Clear '@e19
                b = 200
                b = b + b: RaiseEvent Lng(Err.Number): Err.Clear '@e20
                b = 16
                b = b * b: RaiseEvent Lng(Err.Number): Err.Clear '@e21
                i = b * b: RaiseEvent Lng(Err.Number): Err.Clear '@e22
                i = b * 16: RaiseEvent Lng(Err.Number): Err.Clear '@e23
                RaiseEvent Intg(i)
                b = 5
                RaiseEvent Intg(-b)
                b = 0
                RaiseEvent Intg(-b)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(6)), R("Intg", I(32767)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(-2147483648)), R("Dbl", D("41e0000000000000")), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(0)), R("Lng", L(40000)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(0)), R("Intg", I(256)), R("Intg", I(-5)), R("Intg", I(0))],
            errors: [Er(6, 9, true), Er(6, 11, true), Er(6, 13, true), Er(6, 15, true), Er(6, 17, true), Er(6, 19, true), Er(6, 21, true), Er(6, 24, true), Er(6, 25, true), Er(6, 26, true), Er(6, 27, true), Er(6, 29, true), Er(6, 31, true), Er(6, 32, true), Er(6, 33, true), Er(6, 37, true), Er(6, 38, true), Er(6, 42, true), Er(6, 44, true), Er(6, 46, true), Er(6, 47, true)]);

        Eval("S04-float-overflow", "Infinite Single and Double results are error 6; underflow to a subnormal is not an error", ["CS §6.1", "CS §6.2", "CS §6.3"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim s As Single
                Dim d As Double
                On Error Resume Next
                d = 1E+308
                d = d * 10: RaiseEvent Lng(Err.Number): Err.Clear '@e1
                RaiseEvent Dbl(d)
                s = 3E+38
                s = s * 2: RaiseEvent Lng(Err.Number): Err.Clear '@e2
                RaiseEvent Sngl(s)
                d = 1E+39
                s = d: RaiseEvent Lng(Err.Number): Err.Clear '@e3
                s = -d: RaiseEvent Lng(Err.Number): Err.Clear '@e4
                d = 1E-308
                RaiseEvent Dbl(d / 1E+10)
                d = 5E-324
                RaiseEvent Dbl(d)
                RaiseEvent Dbl(d / 2)
                RaiseEvent Dbl(d * -1)
                s = d
                RaiseEvent Sngl(s)
                d = -1E-300
                s = d
                RaiseEvent Bool(CDbl(s) = 0)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(6)), R("Dbl", D("7fe1ccf385ebc8a0")), R("Lng", L(6)), R("Sngl", Sg("7f61b1e6")), R("Lng", L(6)), R("Lng", L(6)), R("Dbl", D("00000000000316a2")), R("Dbl", D("0000000000000001")), R("Dbl", D("0000000000000000")), R("Dbl", D("8000000000000001")), R("Sngl", Sg("00000000")), R("Bool", T(true))],
            errors: [Er(6, 7, true), Er(6, 10, true), Er(6, 13, true), Er(6, 14, true)]);

        Eval("S04-result-types", "Result types of the arithmetic operators, observed through formatting and overflow", ["CS §6.3", "CS §11.3"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim b As Byte
                Dim i As Integer
                Dim l As Long
                Dim s As Single
                Dim d As Double
                i = 7
                s = 1
                RaiseEvent Txt(CStr(7 / 2))
                RaiseEvent Txt(CStr(i / 2))
                RaiseEvent Txt(CStr(s / 3))
                RaiseEvent Txt(CStr(CDbl(s) / 3))
                l = 3
                RaiseEvent Txt(CStr(s / l))
                b = 3
                RaiseEvent Txt(CStr(s / b))
                RaiseEvent Txt(CStr(s / s))
                RaiseEvent Txt(CStr(s / 3.0))
                s = 0.1
                l = 0
                i = 0
                RaiseEvent Txt(CStr(s + i))
                RaiseEvent Txt(CStr(s + l))
                l = 1
                i = 1
                RaiseEvent Txt(CStr(s * i))
                RaiseEvent Txt(CStr(s * l))
                RaiseEvent Txt(CStr(s - 0))
                RaiseEvent Txt(CStr(s - 0.0))
                RaiseEvent Txt(CStr(CSng(2) ^ 2))
                RaiseEvent Txt(CStr(2 ^ 0.5))
                RaiseEvent Txt(CStr(CSng(1) ^ -1))
                RaiseEvent Txt(CStr(-s))
                i = 200
                l = 200
                RaiseEvent Lng(i * l)
                On Error Resume Next
                b = 200
                i = b * i: RaiseEvent Lng(Err.Number): Err.Clear '@e1
                RaiseEvent Intg(7 \ 2)
                RaiseEvent Byt(CByte(7) \ CByte(2))
                RaiseEvent Lng(CLng(7) Mod 4)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("3.5")), R("Txt", S("3.5")), R("Txt", S("0.3333333")), R("Txt", S("0.333333333333333")), R("Txt", S("0.333333333333333")), R("Txt", S("0.3333333")), R("Txt", S("1")), R("Txt", S("0.333333333333333")), R("Txt", S("0.1")), R("Txt", S("0.100000001490116")), R("Txt", S("0.1")), R("Txt", S("0.100000001490116")), R("Txt", S("0.1")), R("Txt", S("0.100000001490116")), R("Txt", S("4")), R("Txt", S("1.4142135623731")), R("Txt", S("1")), R("Txt", S("-0.1")), R("Lng", L(40000)), R("Lng", L(6)), R("Intg", I(3)), R("Byt", B(3)), R("Lng", L(3))],
            errors: [Er(6, 40, true)]);

        Eval("S04-single-rounding", "Conversion to Single rounds to nearest, ties to even; CSng of a string rounds twice", ["CS §6.2", "CS §11.2", "CS §6.5"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim s As Single
                s = 0.1
                RaiseEvent Sngl(s)
                RaiseEvent Dbl(CDbl(s))
                RaiseEvent Bool(CSng(0.1) = 0.1)
                RaiseEvent Bool(CSng(0.5) = 0.5)
                RaiseEvent Bool(s = CSng(0.1))
                RaiseEvent Sngl(CSng(16777217))
                RaiseEvent Sngl(CSng(16777219))
                RaiseEvent Sngl(CSng(16777218))
                RaiseEvent Sngl(CSng(2147483647))
                RaiseEvent Sngl(CSng(1.000000059604644775390625))
                RaiseEvent Sngl(CSng("1.000000059604644775390625000000001"))
                RaiseEvent Sngl(CSng(1.000000059604644775390625000000001))
                RaiseEvent Sngl(CSng(1E-46))
                RaiseEvent Sngl(CSng(1E-45))
                RaiseEvent Sngl(CSng(3.4028235E+38))
                RaiseEvent Dbl(CDbl(CSng(1) / 3))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Sngl", Sg("3dcccccd")), R("Dbl", D("3fb99999a0000000")), R("Bool", T(false)), R("Bool", T(true)), R("Bool", T(true)), R("Sngl", Sg("4b800000")), R("Sngl", Sg("4b800002")), R("Sngl", Sg("4b800001")), R("Sngl", Sg("4f000000")), R("Sngl", Sg("3f800000")), R("Sngl", Sg("3f800000")), R("Sngl", Sg("3f800000")), R("Sngl", Sg("00000000")), R("Sngl", Sg("00000001")), R("Sngl", Sg("7f7fffff")), R("Dbl", D("3fd5555560000000"))]);

        Eval("S04-narrowing", "Assignment, ByVal arguments and the C functions round half to even before the range check", ["CS §6.2", "CS §7.4"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim b As Byte
                Dim i As Integer
                Dim l As Long
                Dim d As Double
                i = 2.5
                RaiseEvent Intg(i)
                i = 3.5
                RaiseEvent Intg(i)
                i = -2.5
                RaiseEvent Intg(i)
                i = -3.5
                RaiseEvent Intg(i)
                i = 0.5
                RaiseEvent Intg(i)
                i = 1.5000001
                RaiseEvent Intg(i)
                i = 32767.4
                RaiseEvent Intg(i)
                b = -0.5
                RaiseEvent Byt(b)
                b = 254.5
                RaiseEvent Byt(b)
                RaiseEvent Intg(CInt(2.5))
                RaiseEvent Intg(CInt(3.5))
                RaiseEvent Byt(CByte(-0.5))
                RaiseEvent Lng(CLng(-1.5))
                RaiseEvent Lng(CLng(2147483646.5))
                RaiseEvent Intg(CInt(CSng(2.5)))
                RaiseEvent Lng(CLng(0.49999999999999994))
                On Error Resume Next
                d = 255.5
                b = d: RaiseEvent Lng(Err.Number): Err.Clear '@e1
                b = CByte(d): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                d = 2147483647.5
                l = CLng(d): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                d = 32767.5
                i = d: RaiseEvent Lng(Err.Number): Err.Clear '@e4
                d = -32768.5
                i = d: RaiseEvent Lng(Err.Number): Err.Clear '@e5
                RaiseEvent Intg(i)
                Show 2.5
                Show 3.5
                d = 40000
                Show d: RaiseEvent Lng(Err.Number): Err.Clear '@e6
            End Sub

            Private Sub Show(ByVal X As Integer)
                RaiseEvent Intg(X)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Intg", I(2)), R("Intg", I(4)), R("Intg", I(-2)), R("Intg", I(-4)), R("Intg", I(0)), R("Intg", I(2)), R("Intg", I(32767)), R("Byt", B(0)), R("Byt", B(254)), R("Intg", I(2)), R("Intg", I(4)), R("Byt", B(0)), R("Lng", L(-2)), R("Lng", L(2147483646)), R("Intg", I(2)), R("Lng", L(0)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(0)), R("Intg", I(-32768)), R("Intg", I(2)), R("Intg", I(4)), R("Lng", L(6))],
            errors: [Er(6, 34, true), Er(6, 35, true), Er(6, 37, true), Er(6, 39, true), Er(6, 46, true)]);

        Eval("S04-integer-division", "\\ and Mod round their operands first; the remainder takes the dividend's sign; zero divisors", ["CS §6.3"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim i As Integer
                Dim l As Long
                Dim d As Double
                RaiseEvent Lng(7.5 \ 2)
                RaiseEvent Lng(19 Mod 6.7)
                RaiseEvent Intg(-7 Mod 3)
                RaiseEvent Intg(7 Mod -3)
                RaiseEvent Intg(-7 \ 2)
                RaiseEvent Lng(6.5 \ 1)
                RaiseEvent Lng(2.5 Mod 2)
                RaiseEvent Byt(CByte(7) Mod CByte(3))
                RaiseEvent Lng(-2147483647 \ 2)
                RaiseEvent Dbl(7 / 2)
                RaiseEvent Dbl(-7 / 2)
                On Error Resume Next
                i = 0
                l = 5 \ i: RaiseEvent Lng(Err.Number): Err.Clear '@e1
                l = 5 Mod i: RaiseEvent Lng(Err.Number): Err.Clear '@e2
                d = 0.4
                l = 5 \ d: RaiseEvent Lng(Err.Number): Err.Clear '@e3
                d = 3E+9
                l = d \ 2: RaiseEvent Lng(Err.Number): Err.Clear '@e4
                d = 0
                d = 1 / d: RaiseEvent Lng(Err.Number): Err.Clear '@e5
                d = 0
                d = d / d: RaiseEvent Lng(Err.Number): Err.Clear '@e6
                d = i / i: RaiseEvent Lng(Err.Number): Err.Clear '@e7
                d = -1 / i: RaiseEvent Lng(Err.Number): Err.Clear '@e8
                l = 1
                d = l / CSng(0): RaiseEvent Lng(Err.Number): Err.Clear '@e9
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(4)), R("Lng", L(5)), R("Intg", I(-1)), R("Intg", I(1)), R("Intg", I(-3)), R("Lng", L(6)), R("Lng", L(0)), R("Byt", B(1)), R("Lng", L(-1073741823)), R("Dbl", D("400c000000000000")), R("Dbl", D("c00c000000000000")), R("Lng", L(11)), R("Lng", L(11)), R("Lng", L(11)), R("Lng", L(6)), R("Lng", L(11)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(11)), R("Lng", L(11))],
            errors: [Er(11, 19, true), Er(11, 20, true), Er(11, 22, true), Er(6, 24, true), Er(11, 26, true), Er(6, 28, true), Er(6, 29, true), Er(11, 30, true), Er(11, 32, true)]);

        Eval("S04-comparison", "Comparisons widen to Double and compare exactly; strings compare by scalar value", ["CS §6.5"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim d As Double
                d = 0
                d = -d
                RaiseEvent Bool(1 = 1.0)
                RaiseEvent Bool(CSng(0.1) = 0.1)
                RaiseEvent Bool(CSng(0.1) < 0.1)
                RaiseEvent Bool(CSng(0.1) > 0.1)
                RaiseEvent Bool(CByte(3) < -1)
                RaiseEvent Bool(2147483647 < 2147483648)
                RaiseEvent Bool(16777217 = CSng(16777217))
                RaiseEvent Bool(d = 0)
                RaiseEvent Txt(CStr(d))
                RaiseEvent Txt(Str$(d))
                RaiseEvent Bool(d < 0)
                RaiseEvent Bool("a" < "b")
                RaiseEvent Bool("ab" > "a")
                RaiseEvent Bool("B" < "a")
                RaiseEvent Bool("" < "a")
                RaiseEvent Bool("é" > "z")
                RaiseEvent Bool(Chr$(&H1F600) > Chr$(&HFFFD))
                RaiseEvent Bool("😀" > "｡")
                RaiseEvent Bool("a" = "A")
                RaiseEvent Bool(True = True)
                RaiseEvent Bool(True <> False)
                RaiseEvent Bool("1" & "2" = "12")
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Bool", T(true)), R("Bool", T(false)), R("Bool", T(false)), R("Bool", T(true)), R("Bool", T(false)), R("Bool", T(true)), R("Bool", T(false)), R("Bool", T(true)), R("Txt", S("0")), R("Txt", S(" 0")), R("Bool", T(false)), R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(false)), R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(true))]);

        Eval("S04-logic-bitwise", "Not, And, Or, Xor, Eqv and Imp on Booleans and bitwise on integer types; no short-circuit", ["CS §6.5", "CS §6.8"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim l As Long
                Dim d As Double
                RaiseEvent Intg(Not 10)
                RaiseEvent Byt(Not CByte(10))
                RaiseEvent Lng(Not CLng(0))
                RaiseEvent Byt(CByte(12) And CByte(10))
                RaiseEvent Intg(CByte(12) Or 10)
                RaiseEvent Intg(12 Xor 10)
                RaiseEvent Intg(12 Eqv 10)
                RaiseEvent Intg(12 Imp 10)
                RaiseEvent Lng(&HFFFF And 255)
                RaiseEvent Lng(&HFFFFFFFF And &H7F)
                RaiseEvent Lng(&H80000000 Or 1)
                RaiseEvent Lng(2.5 And 7)
                RaiseEvent Lng(3.5 Or 0)
                RaiseEvent Lng(CSng(1.5) Xor 0)
                RaiseEvent Bool(True And False)
                RaiseEvent Bool(True Xor True)
                RaiseEvent Bool(Not True)
                RaiseEvent Bool(True Imp False)
                RaiseEvent Bool(False Imp False)
                RaiseEvent Bool(True Eqv False)
                RaiseEvent Bool(Not 1 = 2)
                RaiseEvent Bool(Side(1) Or Side(2))
                RaiseEvent Bool(Side(3) And Side(4) And False)
                On Error Resume Next
                d = 3E+9
                l = d And 1: RaiseEvent Lng(Err.Number): Err.Clear '@e1
            End Sub

            Private Function Side(ByVal N As Long) As Boolean
                RaiseEvent Lng(N)
                Side = True
            End Function

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Intg", I(-11)), R("Byt", B(245)), R("Lng", L(-1)), R("Byt", B(8)), R("Intg", I(14)), R("Intg", I(6)), R("Intg", I(-7)), R("Intg", I(-5)), R("Lng", L(255)), R("Lng", L(127)), R("Lng", L(-2147483647)), R("Lng", L(2)), R("Lng", L(4)), R("Lng", L(2)), R("Bool", T(false)), R("Bool", T(false)), R("Bool", T(false)), R("Bool", T(false)), R("Bool", T(true)), R("Bool", T(false)), R("Bool", T(true)), R("Lng", L(1)), R("Lng", L(2)), R("Bool", T(true)), R("Lng", L(3)), R("Lng", L(4)), R("Bool", T(false)), R("Lng", L(6))],
            errors: [Er(6, 30, true)]);

        Eval("S04-boolean-conversions", "Booleans convert to numbers and back only through the conversion functions", ["CS §6.2", "CS §11.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim b As Byte
                Dim t As Boolean
                t = True
                RaiseEvent Intg(CInt(True))
                RaiseEvent Lng(CLng(False))
                RaiseEvent Dbl(CDbl(t))
                RaiseEvent Sngl(CSng(t))
                RaiseEvent Bool(CBool(5))
                RaiseEvent Bool(CBool(0))
                RaiseEvent Bool(CBool(0.1))
                RaiseEvent Bool(CBool("true"))
                RaiseEvent Bool(CBool("FALSE"))
                RaiseEvent Bool(CBool(" 2 "))
                RaiseEvent Bool(CBool("0"))
                RaiseEvent Bool(CBool("&H0"))
                RaiseEvent Txt(CStr(t))
                RaiseEvent Txt("x" & False)
                On Error Resume Next
                b = CByte(t): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                t = CBool("yes"): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                t = CBool(""): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                RaiseEvent Bool(t)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Intg", I(-1)), R("Lng", L(0)), R("Dbl", D("bff0000000000000")), R("Sngl", Sg("bf800000")), R("Bool", T(true)), R("Bool", T(false)), R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(false)), R("Bool", T(true)), R("Bool", T(false)), R("Bool", T(false)), R("Txt", S("True")), R("Txt", S("xFalse")), R("Lng", L(6)), R("Lng", L(13)), R("Lng", L(13)), R("Bool", T(true))],
            errors: [Er(6, 21, true), Er(13, 22, true), Er(13, 23, true)]);

        Eval("S04-formatting", "CStr of Single (7 digits) and Double (15 digits): plain and scientific notation thresholds", ["CS §11.3"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim d As Double
                Dim s As Single
                RaiseEvent Txt(CStr(0.5))
                RaiseEvent Txt(CStr(3.25))
                RaiseEvent Txt(CStr(0.00001))
                RaiseEvent Txt(CStr(0.000001))
                RaiseEvent Txt(CStr(0.0001))
                RaiseEvent Txt(CStr(123456789012345))
                RaiseEvent Txt(CStr(1234567890123456))
                RaiseEvent Txt(CStr(1E+15))
                RaiseEvent Txt(CStr(1E+14))
                RaiseEvent Txt(CStr(1.5E-07))
                RaiseEvent Txt(CStr(-2.5E+100))
                RaiseEvent Txt(CStr(100000))
                RaiseEvent Txt(CStr(999999999999999.5))
                RaiseEvent Txt(CStr(0.000012345678901234567))
                d = 1.7976931348623157E+308
                RaiseEvent Txt(CStr(d))
                RaiseEvent Txt(CStr(2.5))
                RaiseEvent Txt(CStr(1E-05))
                RaiseEvent Txt(CStr(1 / 3))
                RaiseEvent Txt(CStr(2 / 3))
                RaiseEvent Txt(CStr(0.1 + 0.2))
                RaiseEvent Txt(CStr(0.1 + 0.2 = 0.3))
                d = 5E-324
                RaiseEvent Txt(CStr(d))
                RaiseEvent Txt(CStr(-d))
                RaiseEvent Txt(CStr(CDbl(CSng(0.1))))
                RaiseEvent Txt(CStr(CSng(0.1)))
                RaiseEvent Txt(CStr(CSng(1 / 3)))
                RaiseEvent Txt(CStr(CSng(16777216)))
                RaiseEvent Txt(CStr(CSng(1234567)))
                RaiseEvent Txt(CStr(CSng(12345678)))
                RaiseEvent Txt(CStr(CSng(1E-05)))
                RaiseEvent Txt(CStr(CSng(1E-06)))
                RaiseEvent Txt(CStr(CSng(3.4E+38)))
                RaiseEvent Txt(CStr(CSng(9999999.5)))
                RaiseEvent Txt(CStr(CSng(0.00001234567)))
                RaiseEvent Txt(CStr(CSng(-1.5)))
                RaiseEvent Txt(Str$(5))
                RaiseEvent Txt(Str$(-5))
                RaiseEvent Txt(Str$(0.5))
                RaiseEvent Txt(Str$(CSng(0.1)))
                RaiseEvent Txt(Str$(-0.5))
                RaiseEvent Txt("a" & 1.5)
                RaiseEvent Txt(1 & 2)
                RaiseEvent Txt(CSng(0.1) & "")
                RaiseEvent Txt(CDbl(CSng(0.1)) & "")
                RaiseEvent Txt(CStr(-32768))
                RaiseEvent Txt(CStr(CByte(7)))
                RaiseEvent Txt(Hex$(255))
                RaiseEvent Txt(Hex$(-1))
                RaiseEvent Txt(Hex$(0))
                RaiseEvent Txt(Oct$(8))
                RaiseEvent Txt(Oct$(-1))
                RaiseEvent Txt(Hex$(2.5))
                RaiseEvent Txt(Hex$(&H7FFFFFFF))
                RaiseEvent Txt(Hex(-32768))
                RaiseEvent Txt(Oct(0))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("0.5")), R("Txt", S("3.25")), R("Txt", S("0.00001")), R("Txt", S("1E-06")), R("Txt", S("0.0001")), R("Txt", S("123456789012345")), R("Txt", S("1.23456789012346E+15")), R("Txt", S("1E+15")), R("Txt", S("100000000000000")), R("Txt", S("1.5E-07")), R("Txt", S("-2.5E+100")), R("Txt", S("100000")), R("Txt", S("1E+15")), R("Txt", S("0.0000123456789012346")), R("Txt", S("1.79769313486232E+308")), R("Txt", S("2.5")), R("Txt", S("0.00001")), R("Txt", S("0.333333333333333")), R("Txt", S("0.666666666666667")), R("Txt", S("0.3")), R("Txt", S("False")), R("Txt", S("4.94065645841247E-324")), R("Txt", S("-4.94065645841247E-324")), R("Txt", S("0.100000001490116")), R("Txt", S("0.1")), R("Txt", S("0.3333333")), R("Txt", S("1.677722E+07")), R("Txt", S("1234567")), R("Txt", S("1.234568E+07")), R("Txt", S("0.00001")), R("Txt", S("1E-06")), R("Txt", S("3.4E+38")), R("Txt", S("1E+07")), R("Txt", S("0.00001234567")), R("Txt", S("-1.5")), R("Txt", S(" 5")), R("Txt", S("-5")), R("Txt", S(" 0.5")), R("Txt", S(" 0.1")), R("Txt", S("-0.5")), R("Txt", S("a1.5")), R("Txt", S("12")), R("Txt", S("0.1")), R("Txt", S("0.100000001490116")), R("Txt", S("-32768")), R("Txt", S("7")), R("Txt", S("FF")), R("Txt", S("FFFFFFFF")), R("Txt", S("0")), R("Txt", S("10")), R("Txt", S("37777777777")), R("Txt", S("2")), R("Txt", S("7FFFFFFF")), R("Txt", S("FFFF8000")), R("Txt", S("0"))]);

        Eval("S04-parsing", "Val and the conversion functions parse number strings with correct rounding", ["CS §11.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim d As Double
                Dim l As Long
                Dim i As Integer
                RaiseEvent Dbl(Val("12 34abc"))
                RaiseEvent Dbl(Val("&HFFFF"))
                RaiseEvent Dbl(Val("&HFFFFFFFF"))
                RaiseEvent Dbl(Val("&O17"))
                RaiseEvent Dbl(Val(""))
                RaiseEvent Dbl(Val("abc"))
                RaiseEvent Dbl(Val("  -1.5e3x"))
                RaiseEvent Dbl(Val("1e"))
                RaiseEvent Dbl(Val(".5"))
                RaiseEvent Dbl(Val("1.2.3"))
                RaiseEvent Dbl(Val("+7"))
                RaiseEvent Dbl(Val("0.1"))
                RaiseEvent Dbl(Val("9007199254740993"))
                RaiseEvent Dbl(Val("2.2250738585072011e-308"))
                RaiseEvent Dbl(Val("1.7976931348623158e308"))
                RaiseEvent Dbl(Val("4.9406564584124654e-324"))
                RaiseEvent Dbl(Val("1 2 . 5"))
                RaiseEvent Dbl(Val("-"))
                RaiseEvent Dbl(Val("&H"))
                RaiseEvent Dbl(Val(vbTab & "4" & vbCrLf & "2"))
                RaiseEvent Dbl(CDbl("1.5"))
                RaiseEvent Dbl(CDbl(" 2 "))
                RaiseEvent Dbl(CDbl("-1E-3"))
                RaiseEvent Lng(CLng("2.5"))
                RaiseEvent Lng(CLng("&HFFFFFFFF"))
                RaiseEvent Byt(CByte(" 255 "))
                RaiseEvent Sngl(CSng("0.1"))
                RaiseEvent Intg(CInt("-3.5"))
                RaiseEvent Dbl(CDbl("&O777"))
                On Error Resume Next
                d = CDbl("1,5"): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                d = CDbl(""): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                d = CDbl("1 5"): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                d = CDbl("1e"): RaiseEvent Lng(Err.Number): Err.Clear '@e4
                d = CDbl("&H"): RaiseEvent Lng(Err.Number): Err.Clear '@e5
                i = CInt("40000"): RaiseEvent Lng(Err.Number): Err.Clear '@e6
                l = CLng("abc"): RaiseEvent Lng(Err.Number): Err.Clear '@e7
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Dbl", D("4093480000000000")), R("Dbl", D("40efffe000000000")), R("Dbl", D("bff0000000000000")), R("Dbl", D("402e000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("c097700000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3fe0000000000000")), R("Dbl", D("3ff3333333333333")), R("Dbl", D("401c000000000000")), R("Dbl", D("3fb999999999999a")), R("Dbl", D("4340000000000000")), R("Dbl", D("000fffffffffffff")), R("Dbl", D("7fefffffffffffff")), R("Dbl", D("0000000000000001")), R("Dbl", D("4029000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("4045000000000000")), R("Dbl", D("3ff8000000000000")), R("Dbl", D("4000000000000000")), R("Dbl", D("bf50624dd2f1a9fc")), R("Lng", L(2)), R("Lng", L(-1)), R("Byt", B(255)), R("Sngl", Sg("3dcccccd")), R("Intg", I(-4)), R("Dbl", D("407ff00000000000")), R("Lng", L(13)), R("Lng", L(13)), R("Lng", L(13)), R("Lng", L(13)), R("Lng", L(13)), R("Lng", L(6)), R("Lng", L(13))],
            errors: [Er(13, 36, true), Er(13, 37, true), Er(13, 38, true), Er(13, 39, true), Er(13, 40, true), Er(6, 41, true), Er(13, 42, true)]);

        Eval("S04-for-numerics", "For bounds convert to the loop variable's type; Single and Double steps accumulate exactly; an Integer loop to 32767 overflows", ["CS §7.2", "CS §6.3"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim i As Integer
                Dim n As Long
                Dim s As Single
                Dim d As Double
                For i = 1.5 To 3.5
                    n = n + 1
                Next
                RaiseEvent Lng(n)
                RaiseEvent Intg(i)
                n = 0
                For s = 0 To 1 Step 0.1
                    n = n + 1
                Next
                RaiseEvent Lng(n)
                RaiseEvent Sngl(s)
                n = 0
                For d = 0 To 1 Step 0.1
                    n = n + 1
                Next
                RaiseEvent Lng(n)
                RaiseEvent Dbl(d)
                n = 0
                For i = 1 To 3 Step -1
                    n = n + 1
                Next
                RaiseEvent Lng(n)
                RaiseEvent Intg(i)
                On Error Resume Next
                n = 0
                For i = 32765 To 32767 '@loop
                    n = n + 1
                Next
                RaiseEvent Lng(n)
                RaiseEvent Lng(Err.Number)
                Err.Clear
                n = 0
                d = 0
                For i = 1 To 3 Step d '@step
                    n = n + 1
                Next
                RaiseEvent Lng(n)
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
            [R("Lng", L(3)), R("Intg", I(5)), R("Lng", L(10)), R("Sngl", Sg("3f800001")), R("Lng", L(11)), R("Dbl", D("3ff1999999999999")), R("Lng", L(0)), R("Intg", I(1)), R("Lng", L(3)), R("Lng", L(6)), R("Lng", L(0)), R("Lng", L(5))],
            errors: [Er(6, 32, true), Er(5, 40, true)]);

        Eval("S04-entry-arguments", "Entry arguments are converted to the parameter types as for assignment", ["CS §3.2", "CS §6.2"],
            Src("""
            Version 1.0
            Public Sub Run(ByVal X As Integer, ByVal Y As Double, Optional ByVal Z As String = "none")
                RaiseEvent Intg(X)
                RaiseEvent Dbl(Y)
                RaiseEvent Txt(Z)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Intg", I(2)), R("Dbl", D("401c000000000000")), R("Txt", S("12"))],
            entry: "Run",
            arguments: List(D("4004000000000000"), I(7), S("12")));

        Eval("S04-result-type-add", "Result type of + for every pair of numeric types (CS §6.3 table), observed by range and formatting", ["CS §6.3", "CS §6.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim b1 As Byte
                Dim b2 As Byte
                Dim i1 As Integer
                Dim i2 As Integer
                Dim l1 As Long
                Dim l2 As Long
                Dim s1 As Single
                Dim s2 As Single
                Dim d1 As Double
                Dim d2 As Double
                On Error Resume Next
                b1 = 0: b2 = 0
                RaiseEvent Byt(b1 + b2)
                b1 = 1: b2 = 255
                d1 = b1 + b2: RaiseEvent Lng(Err.Number): Err.Clear '@e1
                b1 = 0: i2 = -32768
                RaiseEvent Intg(b1 + i2)
                b1 = 1: i2 = 32767
                d1 = b1 + i2: RaiseEvent Lng(Err.Number): Err.Clear '@e2
                b1 = 0: l2 = -2147483648
                RaiseEvent Lng(b1 + l2)
                b1 = 1: l2 = 2147483647
                d1 = b1 + l2: RaiseEvent Lng(Err.Number): Err.Clear '@e3
                b1 = 0: s2 = CSng(0.1)
                RaiseEvent Txt(CStr(b1 + s2))
                b1 = 0: d2 = CSng(0.1)
                RaiseEvent Txt(CStr(b1 + d2))
                i1 = -32768: b2 = 0
                RaiseEvent Intg(i1 + b2)
                i1 = 32766: b2 = 2
                d1 = i1 + b2: RaiseEvent Lng(Err.Number): Err.Clear '@e4
                i1 = -32768: i2 = 0
                RaiseEvent Intg(i1 + i2)
                i1 = -32768: i2 = -1
                d1 = i1 + i2: RaiseEvent Lng(Err.Number): Err.Clear '@e5
                i1 = -1: l2 = -2147483647
                RaiseEvent Lng(i1 + l2)
                i1 = -2: l2 = -2147483647
                d1 = i1 + l2: RaiseEvent Lng(Err.Number): Err.Clear '@e6
                i1 = 0: s2 = CSng(0.1)
                RaiseEvent Txt(CStr(i1 + s2))
                i1 = 0: d2 = CSng(0.1)
                RaiseEvent Txt(CStr(i1 + d2))
                l1 = -2147483648: b2 = 0
                RaiseEvent Lng(l1 + b2)
                l1 = 2147483646: b2 = 2
                d1 = l1 + b2: RaiseEvent Lng(Err.Number): Err.Clear '@e7
                l1 = -2147483648: i2 = 0
                RaiseEvent Lng(l1 + i2)
                l1 = -2147483648: i2 = -1
                d1 = l1 + i2: RaiseEvent Lng(Err.Number): Err.Clear '@e8
                l1 = -2147483648: l2 = 0
                RaiseEvent Lng(l1 + l2)
                l1 = -2147483648: l2 = -1
                d1 = l1 + l2: RaiseEvent Lng(Err.Number): Err.Clear '@e9
                l1 = 0: s2 = CSng(0.1)
                RaiseEvent Txt(CStr(l1 + s2))
                l1 = 0: d2 = CSng(0.1)
                RaiseEvent Txt(CStr(l1 + d2))
                s1 = CSng(0.1): b2 = 0
                RaiseEvent Txt(CStr(s1 + b2))
                s1 = CSng(0.1): i2 = 0
                RaiseEvent Txt(CStr(s1 + i2))
                s1 = CSng(0.1): l2 = 0
                RaiseEvent Txt(CStr(s1 + l2))
                s1 = CSng(0.1): s2 = 0
                RaiseEvent Txt(CStr(s1 + s2))
                s1 = CSng(0.1): d2 = 0
                RaiseEvent Txt(CStr(s1 + d2))
                d1 = CSng(0.1): b2 = 0
                RaiseEvent Txt(CStr(d1 + b2))
                d1 = CSng(0.1): i2 = 0
                RaiseEvent Txt(CStr(d1 + i2))
                d1 = CSng(0.1): l2 = 0
                RaiseEvent Txt(CStr(d1 + l2))
                d1 = CSng(0.1): s2 = 0
                RaiseEvent Txt(CStr(d1 + s2))
                d1 = CSng(0.1): d2 = 0
                RaiseEvent Txt(CStr(d1 + d2))
                s1 = 3E+38: s2 = 3E+38
                d1 = s1 + s2: RaiseEvent Lng(Err.Number): Err.Clear '@e10
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Byt", B(0)), R("Lng", L(6)), R("Intg", I(-32768)), R("Lng", L(6)), R("Lng", L(-2147483648)), R("Lng", L(6)), R("Txt", S("0.1")), R("Txt", S("0.100000001490116")), R("Intg", I(-32768)), R("Lng", L(6)), R("Intg", I(-32768)), R("Lng", L(6)), R("Lng", L(-2147483648)), R("Lng", L(6)), R("Txt", S("0.1")), R("Txt", S("0.100000001490116")), R("Lng", L(-2147483648)), R("Lng", L(6)), R("Lng", L(-2147483648)), R("Lng", L(6)), R("Lng", L(-2147483648)), R("Lng", L(6)), R("Txt", S("0.100000001490116")), R("Txt", S("0.100000001490116")), R("Txt", S("0.1")), R("Txt", S("0.1")), R("Txt", S("0.100000001490116")), R("Txt", S("0.1")), R("Txt", S("0.100000001490116")), R("Txt", S("0.100000001490116")), R("Txt", S("0.100000001490116")), R("Txt", S("0.100000001490116")), R("Txt", S("0.100000001490116")), R("Txt", S("0.100000001490116")), R("Lng", L(6))],
            errors: [Er(6, 17, true), Er(6, 21, true), Er(6, 25, true), Er(6, 33, true), Er(6, 37, true), Er(6, 41, true), Er(6, 49, true), Er(6, 53, true), Er(6, 57, true), Er(6, 83, true)]);

        Eval("S04-result-type-subtract", "Result type of - for every pair of numeric types (CS §6.3 table), observed by range and formatting", ["CS §6.3", "CS §6.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim b1 As Byte
                Dim b2 As Byte
                Dim i1 As Integer
                Dim i2 As Integer
                Dim l1 As Long
                Dim l2 As Long
                Dim s1 As Single
                Dim s2 As Single
                Dim d1 As Double
                Dim d2 As Double
                On Error Resume Next
                b1 = 0: b2 = 0
                RaiseEvent Byt(b1 - b2)
                b1 = 0: b2 = 1
                d1 = b1 - b2: RaiseEvent Lng(Err.Number): Err.Clear '@e1
                b1 = 0: i2 = -32767
                RaiseEvent Intg(b1 - i2)
                b1 = 0: i2 = -32768
                d1 = b1 - i2: RaiseEvent Lng(Err.Number): Err.Clear '@e2
                b1 = 0: l2 = -2147483647
                RaiseEvent Lng(b1 - l2)
                b1 = 0: l2 = -2147483648
                d1 = b1 - l2: RaiseEvent Lng(Err.Number): Err.Clear '@e3
                b1 = 0: s2 = CSng(0.1)
                RaiseEvent Txt(CStr(b1 - s2))
                b1 = 0: d2 = CSng(0.1)
                RaiseEvent Txt(CStr(b1 - d2))
                i1 = -32768: b2 = 0
                RaiseEvent Intg(i1 - b2)
                i1 = -32768: b2 = 1
                d1 = i1 - b2: RaiseEvent Lng(Err.Number): Err.Clear '@e4
                i1 = -32768: i2 = 0
                RaiseEvent Intg(i1 - i2)
                i1 = -32768: i2 = 1
                d1 = i1 - i2: RaiseEvent Lng(Err.Number): Err.Clear '@e5
                i1 = -2: l2 = 2147483646
                RaiseEvent Lng(i1 - l2)
                i1 = -2: l2 = 2147483647
                d1 = i1 - l2: RaiseEvent Lng(Err.Number): Err.Clear '@e6
                i1 = 0: s2 = CSng(0.1)
                RaiseEvent Txt(CStr(i1 - s2))
                i1 = 0: d2 = CSng(0.1)
                RaiseEvent Txt(CStr(i1 - d2))
                l1 = -2147483648: b2 = 0
                RaiseEvent Lng(l1 - b2)
                l1 = -2147483648: b2 = 1
                d1 = l1 - b2: RaiseEvent Lng(Err.Number): Err.Clear '@e7
                l1 = -2147483648: i2 = 0
                RaiseEvent Lng(l1 - i2)
                l1 = -2147483648: i2 = 1
                d1 = l1 - i2: RaiseEvent Lng(Err.Number): Err.Clear '@e8
                l1 = -2147483648: l2 = 0
                RaiseEvent Lng(l1 - l2)
                l1 = -2147483648: l2 = 1
                d1 = l1 - l2: RaiseEvent Lng(Err.Number): Err.Clear '@e9
                l1 = 0: s2 = CSng(0.1)
                RaiseEvent Txt(CStr(l1 - s2))
                l1 = 0: d2 = CSng(0.1)
                RaiseEvent Txt(CStr(l1 - d2))
                s1 = CSng(0.1): b2 = 0
                RaiseEvent Txt(CStr(s1 - b2))
                s1 = CSng(0.1): i2 = 0
                RaiseEvent Txt(CStr(s1 - i2))
                s1 = CSng(0.1): l2 = 0
                RaiseEvent Txt(CStr(s1 - l2))
                s1 = CSng(0.1): s2 = 0
                RaiseEvent Txt(CStr(s1 - s2))
                s1 = CSng(0.1): d2 = 0
                RaiseEvent Txt(CStr(s1 - d2))
                d1 = CSng(0.1): b2 = 0
                RaiseEvent Txt(CStr(d1 - b2))
                d1 = CSng(0.1): i2 = 0
                RaiseEvent Txt(CStr(d1 - i2))
                d1 = CSng(0.1): l2 = 0
                RaiseEvent Txt(CStr(d1 - l2))
                d1 = CSng(0.1): s2 = 0
                RaiseEvent Txt(CStr(d1 - s2))
                d1 = CSng(0.1): d2 = 0
                RaiseEvent Txt(CStr(d1 - d2))
                s1 = -3E+38: s2 = 3E+38
                d1 = s1 - s2: RaiseEvent Lng(Err.Number): Err.Clear '@e10
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Byt", B(0)), R("Lng", L(6)), R("Intg", I(32767)), R("Lng", L(6)), R("Lng", L(2147483647)), R("Lng", L(6)), R("Txt", S("-0.1")), R("Txt", S("-0.100000001490116")), R("Intg", I(-32768)), R("Lng", L(6)), R("Intg", I(-32768)), R("Lng", L(6)), R("Lng", L(-2147483648)), R("Lng", L(6)), R("Txt", S("-0.1")), R("Txt", S("-0.100000001490116")), R("Lng", L(-2147483648)), R("Lng", L(6)), R("Lng", L(-2147483648)), R("Lng", L(6)), R("Lng", L(-2147483648)), R("Lng", L(6)), R("Txt", S("-0.100000001490116")), R("Txt", S("-0.100000001490116")), R("Txt", S("0.1")), R("Txt", S("0.1")), R("Txt", S("0.100000001490116")), R("Txt", S("0.1")), R("Txt", S("0.100000001490116")), R("Txt", S("0.100000001490116")), R("Txt", S("0.100000001490116")), R("Txt", S("0.100000001490116")), R("Txt", S("0.100000001490116")), R("Txt", S("0.100000001490116")), R("Lng", L(6))],
            errors: [Er(6, 17, true), Er(6, 21, true), Er(6, 25, true), Er(6, 33, true), Er(6, 37, true), Er(6, 41, true), Er(6, 49, true), Er(6, 53, true), Er(6, 57, true), Er(6, 83, true)]);

        Eval("S04-result-type-multiply", "Result type of * for every pair of numeric types (CS §6.3 table), observed by range and formatting", ["CS §6.3", "CS §6.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim b1 As Byte
                Dim b2 As Byte
                Dim i1 As Integer
                Dim i2 As Integer
                Dim l1 As Long
                Dim l2 As Long
                Dim s1 As Single
                Dim s2 As Single
                Dim d1 As Double
                Dim d2 As Double
                On Error Resume Next
                b1 = 0: b2 = 0
                RaiseEvent Byt(b1 * b2)
                b1 = 2: b2 = 128
                d1 = b1 * b2: RaiseEvent Lng(Err.Number): Err.Clear '@e1
                b1 = 1: i2 = -32768
                RaiseEvent Intg(b1 * i2)
                b1 = 128: i2 = 256
                d1 = b1 * i2: RaiseEvent Lng(Err.Number): Err.Clear '@e2
                b1 = 1: l2 = -2147483648
                RaiseEvent Lng(b1 * l2)
                b1 = 2: l2 = 1073741824
                d1 = b1 * l2: RaiseEvent Lng(Err.Number): Err.Clear '@e3
                b1 = 1: s2 = CSng(0.1)
                RaiseEvent Txt(CStr(b1 * s2))
                b1 = 1: d2 = CSng(0.1)
                RaiseEvent Txt(CStr(b1 * d2))
                i1 = -32768: b2 = 1
                RaiseEvent Intg(i1 * b2)
                i1 = 256: b2 = 128
                d1 = i1 * b2: RaiseEvent Lng(Err.Number): Err.Clear '@e4
                i1 = -32768: i2 = 1
                RaiseEvent Intg(i1 * i2)
                i1 = -32768: i2 = -1
                d1 = i1 * i2: RaiseEvent Lng(Err.Number): Err.Clear '@e5
                i1 = -32768: l2 = 65536
                RaiseEvent Lng(i1 * l2)
                i1 = -2: l2 = -1073741824
                d1 = i1 * l2: RaiseEvent Lng(Err.Number): Err.Clear '@e6
                i1 = 1: s2 = CSng(0.1)
                RaiseEvent Txt(CStr(i1 * s2))
                i1 = 1: d2 = CSng(0.1)
                RaiseEvent Txt(CStr(i1 * d2))
                l1 = -2147483648: b2 = 1
                RaiseEvent Lng(l1 * b2)
                l1 = 1073741824: b2 = 2
                d1 = l1 * b2: RaiseEvent Lng(Err.Number): Err.Clear '@e7
                l1 = -2147483648: i2 = 1
                RaiseEvent Lng(l1 * i2)
                l1 = -2147483648: i2 = -1
                d1 = l1 * i2: RaiseEvent Lng(Err.Number): Err.Clear '@e8
                l1 = -2147483648: l2 = 1
                RaiseEvent Lng(l1 * l2)
                l1 = -2147483648: l2 = -1
                d1 = l1 * l2: RaiseEvent Lng(Err.Number): Err.Clear '@e9
                l1 = 1: s2 = CSng(0.1)
                RaiseEvent Txt(CStr(l1 * s2))
                l1 = 1: d2 = CSng(0.1)
                RaiseEvent Txt(CStr(l1 * d2))
                s1 = CSng(0.1): b2 = 1
                RaiseEvent Txt(CStr(s1 * b2))
                s1 = CSng(0.1): i2 = 1
                RaiseEvent Txt(CStr(s1 * i2))
                s1 = CSng(0.1): l2 = 1
                RaiseEvent Txt(CStr(s1 * l2))
                s1 = CSng(0.1): s2 = 1
                RaiseEvent Txt(CStr(s1 * s2))
                s1 = CSng(0.1): d2 = 1
                RaiseEvent Txt(CStr(s1 * d2))
                d1 = CSng(0.1): b2 = 1
                RaiseEvent Txt(CStr(d1 * b2))
                d1 = CSng(0.1): i2 = 1
                RaiseEvent Txt(CStr(d1 * i2))
                d1 = CSng(0.1): l2 = 1
                RaiseEvent Txt(CStr(d1 * l2))
                d1 = CSng(0.1): s2 = 1
                RaiseEvent Txt(CStr(d1 * s2))
                d1 = CSng(0.1): d2 = 1
                RaiseEvent Txt(CStr(d1 * d2))
                s1 = 3E+38: s2 = 3E+38
                d1 = s1 * s2: RaiseEvent Lng(Err.Number): Err.Clear '@e10
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Byt", B(0)), R("Lng", L(6)), R("Intg", I(-32768)), R("Lng", L(6)), R("Lng", L(-2147483648)), R("Lng", L(6)), R("Txt", S("0.1")), R("Txt", S("0.100000001490116")), R("Intg", I(-32768)), R("Lng", L(6)), R("Intg", I(-32768)), R("Lng", L(6)), R("Lng", L(-2147483648)), R("Lng", L(6)), R("Txt", S("0.1")), R("Txt", S("0.100000001490116")), R("Lng", L(-2147483648)), R("Lng", L(6)), R("Lng", L(-2147483648)), R("Lng", L(6)), R("Lng", L(-2147483648)), R("Lng", L(6)), R("Txt", S("0.100000001490116")), R("Txt", S("0.100000001490116")), R("Txt", S("0.1")), R("Txt", S("0.1")), R("Txt", S("0.100000001490116")), R("Txt", S("0.1")), R("Txt", S("0.100000001490116")), R("Txt", S("0.100000001490116")), R("Txt", S("0.100000001490116")), R("Txt", S("0.100000001490116")), R("Txt", S("0.100000001490116")), R("Txt", S("0.100000001490116")), R("Lng", L(6))],
            errors: [Er(6, 17, true), Er(6, 21, true), Er(6, 25, true), Er(6, 33, true), Er(6, 37, true), Er(6, 41, true), Er(6, 49, true), Er(6, 53, true), Er(6, 57, true), Er(6, 83, true)]);

        Eval("S04-result-type-divide", "Result type of / for every pair (Single only with Byte, Integer or Single; otherwise Double)", ["CS §6.3"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim b1 As Byte
                Dim b2 As Byte
                Dim i1 As Integer
                Dim i2 As Integer
                Dim l1 As Long
                Dim l2 As Long
                Dim s1 As Single
                Dim s2 As Single
                Dim d1 As Double
                Dim d2 As Double
                b1 = 1: b2 = 3
                RaiseEvent Txt(CStr(b1 / b2))
                b1 = 1: i2 = 3
                RaiseEvent Txt(CStr(b1 / i2))
                b1 = 1: l2 = 3
                RaiseEvent Txt(CStr(b1 / l2))
                b1 = 1: s2 = 3
                RaiseEvent Txt(CStr(b1 / s2))
                b1 = 1: d2 = 3
                RaiseEvent Txt(CStr(b1 / d2))
                i1 = 1: b2 = 3
                RaiseEvent Txt(CStr(i1 / b2))
                i1 = 1: i2 = 3
                RaiseEvent Txt(CStr(i1 / i2))
                i1 = 1: l2 = 3
                RaiseEvent Txt(CStr(i1 / l2))
                i1 = 1: s2 = 3
                RaiseEvent Txt(CStr(i1 / s2))
                i1 = 1: d2 = 3
                RaiseEvent Txt(CStr(i1 / d2))
                l1 = 1: b2 = 3
                RaiseEvent Txt(CStr(l1 / b2))
                l1 = 1: i2 = 3
                RaiseEvent Txt(CStr(l1 / i2))
                l1 = 1: l2 = 3
                RaiseEvent Txt(CStr(l1 / l2))
                l1 = 1: s2 = 3
                RaiseEvent Txt(CStr(l1 / s2))
                l1 = 1: d2 = 3
                RaiseEvent Txt(CStr(l1 / d2))
                s1 = 1: b2 = 3
                RaiseEvent Txt(CStr(s1 / b2))
                s1 = 1: i2 = 3
                RaiseEvent Txt(CStr(s1 / i2))
                s1 = 1: l2 = 3
                RaiseEvent Txt(CStr(s1 / l2))
                s1 = 1: s2 = 3
                RaiseEvent Txt(CStr(s1 / s2))
                s1 = 1: d2 = 3
                RaiseEvent Txt(CStr(s1 / d2))
                d1 = 1: b2 = 3
                RaiseEvent Txt(CStr(d1 / b2))
                d1 = 1: i2 = 3
                RaiseEvent Txt(CStr(d1 / i2))
                d1 = 1: l2 = 3
                RaiseEvent Txt(CStr(d1 / l2))
                d1 = 1: s2 = 3
                RaiseEvent Txt(CStr(d1 / s2))
                d1 = 1: d2 = 3
                RaiseEvent Txt(CStr(d1 / d2))
                On Error Resume Next
                s1 = 3E+38: s2 = 0.1
                d1 = s1 / s2: RaiseEvent Lng(Err.Number): Err.Clear '@e1
                d1 = s1
                RaiseEvent Txt(CStr(d1 / s2))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("0.333333333333333")), R("Txt", S("0.333333333333333")), R("Txt", S("0.333333333333333")), R("Txt", S("0.3333333")), R("Txt", S("0.333333333333333")), R("Txt", S("0.333333333333333")), R("Txt", S("0.333333333333333")), R("Txt", S("0.333333333333333")), R("Txt", S("0.3333333")), R("Txt", S("0.333333333333333")), R("Txt", S("0.333333333333333")), R("Txt", S("0.333333333333333")), R("Txt", S("0.333333333333333")), R("Txt", S("0.333333333333333")), R("Txt", S("0.333333333333333")), R("Txt", S("0.3333333")), R("Txt", S("0.3333333")), R("Txt", S("0.333333333333333")), R("Txt", S("0.3333333")), R("Txt", S("0.333333333333333")), R("Txt", S("0.333333333333333")), R("Txt", S("0.333333333333333")), R("Txt", S("0.333333333333333")), R("Txt", S("0.333333333333333")), R("Txt", S("0.333333333333333")), R("Lng", L(6)), R("Txt", S("2.99999996079427E+39"))],
            errors: [Er(6, 65, true)]);

        Eval("S04-result-type-integer-division", "\\ and Mod: Byte for two Bytes, Integer for Byte/Integer pairs, otherwise Long; operands are converted first", ["CS §6.3"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim b1 As Byte
                Dim b2 As Byte
                Dim i1 As Integer
                Dim i2 As Integer
                Dim l1 As Long
                Dim l2 As Long
                Dim s1 As Single
                Dim s2 As Single
                Dim d1 As Double
                Dim d2 As Double
                On Error Resume Next
                b1 = 200: b2 = 7
                RaiseEvent Byt(b1 \ b2)
                RaiseEvent Byt(b1 Mod b2)
                b1 = 200: i2 = -1
                RaiseEvent Intg(b1 \ i2)
                RaiseEvent Intg(b1 Mod i2)
                i1 = -32768: i2 = -1
                l1 = i1 \ i2: RaiseEvent Lng(Err.Number): Err.Clear '@e1
                RaiseEvent Intg(i1 Mod i2)
                l1 = -32768: i2 = -1
                RaiseEvent Lng(l1 \ i2)
                i1 = -32768: b2 = 3
                RaiseEvent Intg(i1 \ b2)
                RaiseEvent Intg(i1 Mod b2)
                s1 = 40000: i2 = 1
                RaiseEvent Lng(s1 \ i2)
                d1 = 100000.5: b2 = 7
                RaiseEvent Lng(d1 Mod b2)
                d1 = 2147483647.5: i2 = 1
                l1 = d1 \ i2: RaiseEvent Lng(Err.Number): Err.Clear '@e2
                d1 = -2147483648.5: i2 = 1
                RaiseEvent Lng(d1 \ i2)
                l1 = -2147483647 - 1: l2 = -1
                l1 = l1 \ l2: RaiseEvent Lng(Err.Number): Err.Clear '@e3
                RaiseEvent Lng(l1 Mod l2)
                s1 = 2.5: s2 = 1.5
                RaiseEvent Lng(s1 \ s2)
                RaiseEvent Lng(s1 Mod s2)
                d1 = -5.5: d2 = 4
                RaiseEvent Lng(d1 \ d2)
                RaiseEvent Lng(d1 Mod d2)
                d1 = 5.5: d2 = 0.4
                l1 = d1 Mod d2: RaiseEvent Lng(Err.Number): Err.Clear '@e4
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Byt", B(28)), R("Byt", B(4)), R("Intg", I(-200)), R("Intg", I(0)), R("Lng", L(6)), R("Intg", I(0)), R("Lng", L(32768)), R("Intg", I(-10922)), R("Intg", I(-2)), R("Lng", L(40000)), R("Lng", L(5)), R("Lng", L(6)), R("Lng", L(-2147483648)), R("Lng", L(6)), R("Lng", L(0)), R("Lng", L(1)), R("Lng", L(0)), R("Lng", L(-1)), R("Lng", L(-2)), R("Lng", L(11))],
            errors: [Er(6, 21, true), Er(6, 33, true), Er(6, 37, true), Er(11, 46, true)]);

        Eval("S04-unary-minus", "Unary minus keeps the operand's type except Byte -> Integer; -0 for Single and Double; minimum values overflow", ["CS §6.3"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim b1 As Byte
                Dim b2 As Byte
                Dim i1 As Integer
                Dim i2 As Integer
                Dim l1 As Long
                Dim l2 As Long
                Dim s1 As Single
                Dim s2 As Single
                Dim d1 As Double
                Dim d2 As Double
                On Error Resume Next
                b1 = 255
                RaiseEvent Intg(-b1)
                b1 = 0
                RaiseEvent Intg(-b1)
                i1 = -32767
                RaiseEvent Intg(-i1)
                i1 = -32768
                i2 = -i1: RaiseEvent Lng(Err.Number): Err.Clear '@e1
                l2 = -i1: RaiseEvent Lng(Err.Number): Err.Clear '@e2
                l1 = -32768
                RaiseEvent Lng(-l1)
                l1 = -2147483647 - 1
                l2 = -l1: RaiseEvent Lng(Err.Number): Err.Clear '@e3
                s1 = 0
                RaiseEvent Sngl(-s1)
                d1 = 0
                RaiseEvent Dbl(-d1)
                RaiseEvent Dbl(-(-d1))
                s1 = CSng(0.1)
                RaiseEvent Txt(CStr(-s1))
                RaiseEvent Sngl(-s1)
                d1 = -2147483648
                RaiseEvent Dbl(-d1)
                RaiseEvent Dbl(-2 ^ 2)
                RaiseEvent Dbl(2 ^ -2)
                RaiseEvent Dbl(-(2 ^ 2))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Intg", I(-255)), R("Intg", I(0)), R("Intg", I(32767)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(32768)), R("Lng", L(6)), R("Sngl", Sg("80000000")), R("Dbl", D("8000000000000000")), R("Dbl", D("0000000000000000")), R("Txt", S("-0.1")), R("Sngl", Sg("bdcccccd")), R("Dbl", D("41e0000000000000")), R("Dbl", D("c010000000000000")), R("Dbl", D("3fd0000000000000")), R("Dbl", D("c010000000000000"))],
            errors: [Er(6, 21, true), Er(6, 22, true), Er(6, 26, true)]);

        Eval("S04-intermediate-overflow", "Every intermediate integer result is range-checked in its own type, even when the final value would fit", ["CS §6.3"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim b1 As Byte
                Dim b2 As Byte
                Dim i1 As Integer
                Dim i2 As Integer
                Dim l1 As Long
                Dim l2 As Long
                Dim s1 As Single
                Dim s2 As Single
                Dim d1 As Double
                Dim d2 As Double
                On Error Resume Next
                i1 = 200: i2 = 200
                i1 = i1 * i2 \ i2: RaiseEvent Lng(Err.Number): Err.Clear '@e1
                l1 = i1 * i2 \ i2: RaiseEvent Lng(Err.Number): Err.Clear '@e2
                l1 = CLng(i1) * i2 \ i2: RaiseEvent Lng(Err.Number): Err.Clear '@e3
                RaiseEvent Lng(l1)
                b1 = 200: b2 = 100
                b1 = b1 + b2 - b2: RaiseEvent Lng(Err.Number): Err.Clear '@e4
                i1 = b1 + b2 - b2: RaiseEvent Lng(Err.Number): Err.Clear '@e5
                i1 = CInt(b1) + b2 - b2: RaiseEvent Lng(Err.Number): Err.Clear '@e6
                RaiseEvent Intg(i1)
                l1 = 1073741824: l2 = 2
                l1 = l1 * l2 \ l2: RaiseEvent Lng(Err.Number): Err.Clear '@e7
                d1 = l1 * l2 / l2: RaiseEvent Lng(Err.Number): Err.Clear '@e8
                d1 = CDbl(l1) * l2 / l2: RaiseEvent Lng(Err.Number): Err.Clear '@e9
                RaiseEvent Dbl(d1)
                i1 = 32767: i2 = 1
                i1 = i1 + i2 - i2: RaiseEvent Lng(Err.Number): Err.Clear '@e10
                i1 = i1 - i2 + i2: RaiseEvent Lng(Err.Number): Err.Clear '@e11
                RaiseEvent Intg(i1)
                d1 = 1E+308: d2 = 10
                d1 = d1 * d2 / d2: RaiseEvent Lng(Err.Number): Err.Clear '@e12
                RaiseEvent Dbl(d1)
                s1 = 1E+30
                s2 = s1 * s1 / s1: RaiseEvent Lng(Err.Number): Err.Clear '@e13
                d2 = CDbl(s1) * s1 / s1: RaiseEvent Lng(Err.Number): Err.Clear '@e14
                RaiseEvent Dbl(d2)
                i1 = 300: b2 = 200
                i1 = b2 * i1: RaiseEvent Lng(Err.Number): Err.Clear '@e15
                l1 = b2 * i1: RaiseEvent Lng(Err.Number): Err.Clear '@e16
                l1 = b2 * CLng(i1): RaiseEvent Lng(Err.Number): Err.Clear '@e17
                RaiseEvent Lng(l1)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(0)), R("Lng", L(200)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(0)), R("Intg", I(200)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(0)), R("Dbl", D("41d0000000000000")), R("Lng", L(6)), R("Lng", L(0)), R("Intg", I(32767)), R("Lng", L(6)), R("Dbl", D("7fe1ccf385ebc8a0")), R("Lng", L(6)), R("Lng", L(0)), R("Dbl", D("46293e5940000000")), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(0)), R("Lng", L(60000))],
            errors: [Er(6, 15, true), Er(6, 16, true), Er(6, 20, true), Er(6, 21, true), Er(6, 25, true), Er(6, 26, true), Er(6, 30, true), Er(6, 34, true), Er(6, 37, true), Er(6, 41, true), Er(6, 42, true)]);

        Eval("S04-convert-to-byte", "Conversion to Byte from every numeric type: range, Banker's rounding at every .5 boundary, error 6", ["CS §6.2", "CS §11.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim b1 As Byte
                Dim b2 As Byte
                Dim i1 As Integer
                Dim i2 As Integer
                Dim l1 As Long
                Dim l2 As Long
                Dim s1 As Single
                Dim s2 As Single
                Dim d1 As Double
                Dim d2 As Double
                On Error Resume Next
                i1 = 0
                b2 = i1: RaiseEvent Lng(Err.Number): Err.Clear '@e1
                RaiseEvent Byt(b2)
                i1 = 255
                b2 = i1: RaiseEvent Lng(Err.Number): Err.Clear '@e2
                RaiseEvent Byt(b2)
                i1 = 256
                b2 = i1: RaiseEvent Lng(Err.Number): Err.Clear '@e3
                i1 = -1
                b2 = i1: RaiseEvent Lng(Err.Number): Err.Clear '@e4
                l1 = 255
                b2 = l1: RaiseEvent Lng(Err.Number): Err.Clear '@e5
                RaiseEvent Byt(b2)
                l1 = -32768
                b2 = l1: RaiseEvent Lng(Err.Number): Err.Clear '@e6
                l1 = 70000
                b2 = l1: RaiseEvent Lng(Err.Number): Err.Clear '@e7
                d1 = 0.5
                b2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e8
                RaiseEvent Byt(b2)
                d1 = 1.5
                b2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e9
                RaiseEvent Byt(b2)
                d1 = 2.5
                b2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e10
                RaiseEvent Byt(b2)
                d1 = 254.5
                b2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e11
                RaiseEvent Byt(b2)
                d1 = 253.5
                b2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e12
                RaiseEvent Byt(b2)
                d1 = 255.4
                b2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e13
                RaiseEvent Byt(b2)
                d1 = 255.5
                b2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e14
                d1 = -0.5
                b2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e15
                RaiseEvent Byt(b2)
                d1 = -0.4
                b2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e16
                RaiseEvent Byt(b2)
                d1 = -0.51
                b2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e17
                d1 = -1
                b2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e18
                s1 = 0.5
                b2 = s1: RaiseEvent Lng(Err.Number): Err.Clear '@e19
                RaiseEvent Byt(b2)
                s1 = 1.5
                b2 = s1: RaiseEvent Lng(Err.Number): Err.Clear '@e20
                RaiseEvent Byt(b2)
                s1 = 254.5
                b2 = s1: RaiseEvent Lng(Err.Number): Err.Clear '@e21
                RaiseEvent Byt(b2)
                s1 = 255.5
                b2 = s1: RaiseEvent Lng(Err.Number): Err.Clear '@e22
                s1 = -0.5
                b2 = s1: RaiseEvent Lng(Err.Number): Err.Clear '@e23
                RaiseEvent Byt(b2)
                RaiseEvent Byt(CByte(False))
                b2 = CByte(True): RaiseEvent Lng(Err.Number): Err.Clear '@e24
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(0)), R("Byt", B(0)), R("Lng", L(0)), R("Byt", B(255)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(0)), R("Byt", B(255)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(0)), R("Byt", B(0)), R("Lng", L(0)), R("Byt", B(2)), R("Lng", L(0)), R("Byt", B(2)), R("Lng", L(0)), R("Byt", B(254)), R("Lng", L(0)), R("Byt", B(254)), R("Lng", L(0)), R("Byt", B(255)), R("Lng", L(6)), R("Lng", L(0)), R("Byt", B(0)), R("Lng", L(0)), R("Byt", B(0)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(0)), R("Byt", B(0)), R("Lng", L(0)), R("Byt", B(2)), R("Lng", L(0)), R("Byt", B(254)), R("Lng", L(6)), R("Lng", L(0)), R("Byt", B(0)), R("Byt", B(0)), R("Lng", L(6))],
            errors: [Er(6, 21, true), Er(6, 23, true), Er(6, 28, true), Er(6, 30, true), Er(6, 50, true), Er(6, 58, true), Er(6, 60, true), Er(6, 71, true), Er(6, 76, true)]);

        Eval("S04-convert-to-integer", "Conversion to Integer from every numeric type: range, Banker's rounding at .5 boundaries, error 6", ["CS §6.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim b1 As Byte
                Dim b2 As Byte
                Dim i1 As Integer
                Dim i2 As Integer
                Dim l1 As Long
                Dim l2 As Long
                Dim s1 As Single
                Dim s2 As Single
                Dim d1 As Double
                Dim d2 As Double
                On Error Resume Next
                b1 = 255
                i2 = b1: RaiseEvent Lng(Err.Number): Err.Clear '@e1
                RaiseEvent Intg(i2)
                l1 = 32767
                i2 = l1: RaiseEvent Lng(Err.Number): Err.Clear '@e2
                RaiseEvent Intg(i2)
                l1 = 32768
                i2 = l1: RaiseEvent Lng(Err.Number): Err.Clear '@e3
                l1 = -32768
                i2 = l1: RaiseEvent Lng(Err.Number): Err.Clear '@e4
                RaiseEvent Intg(i2)
                l1 = -32769
                i2 = l1: RaiseEvent Lng(Err.Number): Err.Clear '@e5
                d1 = 32766.5
                i2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e6
                RaiseEvent Intg(i2)
                d1 = 32767.4999
                i2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e7
                RaiseEvent Intg(i2)
                d1 = 32767.5
                i2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e8
                d1 = -32767.5
                i2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e9
                RaiseEvent Intg(i2)
                d1 = -32768.5
                i2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e10
                RaiseEvent Intg(i2)
                d1 = -32768.5000001
                i2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e11
                d1 = -1.5
                i2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e12
                RaiseEvent Intg(i2)
                d1 = -2.5
                i2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e13
                RaiseEvent Intg(i2)
                d1 = 0.5
                i2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e14
                RaiseEvent Intg(i2)
                d1 = 1.5
                i2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e15
                RaiseEvent Intg(i2)
                s1 = 32767
                i2 = s1: RaiseEvent Lng(Err.Number): Err.Clear '@e16
                RaiseEvent Intg(i2)
                s1 = 32767.5
                i2 = s1: RaiseEvent Lng(Err.Number): Err.Clear '@e17
                s1 = -32768.5
                i2 = s1: RaiseEvent Lng(Err.Number): Err.Clear '@e18
                RaiseEvent Intg(i2)
                s1 = 2.5
                i2 = s1: RaiseEvent Lng(Err.Number): Err.Clear '@e19
                RaiseEvent Intg(i2)
                s1 = 3.5
                i2 = s1: RaiseEvent Lng(Err.Number): Err.Clear '@e20
                RaiseEvent Intg(i2)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(0)), R("Intg", I(255)), R("Lng", L(0)), R("Intg", I(32767)), R("Lng", L(6)), R("Lng", L(0)), R("Intg", I(-32768)), R("Lng", L(6)), R("Lng", L(0)), R("Intg", I(32766)), R("Lng", L(0)), R("Intg", I(32767)), R("Lng", L(6)), R("Lng", L(0)), R("Intg", I(-32768)), R("Lng", L(0)), R("Intg", I(-32768)), R("Lng", L(6)), R("Lng", L(0)), R("Intg", I(-2)), R("Lng", L(0)), R("Intg", I(-2)), R("Lng", L(0)), R("Intg", I(0)), R("Lng", L(0)), R("Intg", I(2)), R("Lng", L(0)), R("Intg", I(32767)), R("Lng", L(6)), R("Lng", L(0)), R("Intg", I(-32768)), R("Lng", L(0)), R("Intg", I(2)), R("Lng", L(0)), R("Intg", I(4))],
            errors: [Er(6, 21, true), Er(6, 26, true), Er(6, 34, true), Er(6, 42, true), Er(6, 59, true)]);

        Eval("S04-convert-to-long", "Conversion to Long from Single and Double: Banker's rounding at the range ends, error 6", ["CS §6.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim b1 As Byte
                Dim b2 As Byte
                Dim i1 As Integer
                Dim i2 As Integer
                Dim l1 As Long
                Dim l2 As Long
                Dim s1 As Single
                Dim s2 As Single
                Dim d1 As Double
                Dim d2 As Double
                On Error Resume Next
                d1 = 2147483646.5
                l2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e1
                RaiseEvent Lng(l2)
                d1 = 2147483647.49
                l2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e2
                RaiseEvent Lng(l2)
                d1 = 2147483647.5
                l2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e3
                d1 = -2147483647.5
                l2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e4
                RaiseEvent Lng(l2)
                d1 = -2147483648.5
                l2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e5
                RaiseEvent Lng(l2)
                d1 = -2147483648.51
                l2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e6
                d1 = -0.5
                l2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e7
                RaiseEvent Lng(l2)
                d1 = 0.5000000000000001
                l2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e8
                RaiseEvent Lng(l2)
                d1 = 4503599627370497
                l2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e9
                s1 = 2147483520
                l2 = s1: RaiseEvent Lng(Err.Number): Err.Clear '@e10
                RaiseEvent Lng(l2)
                s1 = 2147483648
                l2 = s1: RaiseEvent Lng(Err.Number): Err.Clear '@e11
                s1 = -2147483648
                l2 = s1: RaiseEvent Lng(Err.Number): Err.Clear '@e12
                RaiseEvent Lng(l2)
                s1 = 16777217
                l2 = s1: RaiseEvent Lng(Err.Number): Err.Clear '@e13
                RaiseEvent Lng(l2)
                s1 = 0.5
                l2 = s1: RaiseEvent Lng(Err.Number): Err.Clear '@e14
                RaiseEvent Lng(l2)
                s1 = 1.5
                l2 = s1: RaiseEvent Lng(Err.Number): Err.Clear '@e15
                RaiseEvent Lng(l2)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(0)), R("Lng", L(2147483646)), R("Lng", L(0)), R("Lng", L(2147483647)), R("Lng", L(6)), R("Lng", L(0)), R("Lng", L(-2147483648)), R("Lng", L(0)), R("Lng", L(-2147483648)), R("Lng", L(6)), R("Lng", L(0)), R("Lng", L(0)), R("Lng", L(0)), R("Lng", L(1)), R("Lng", L(6)), R("Lng", L(0)), R("Lng", L(2147483520)), R("Lng", L(6)), R("Lng", L(0)), R("Lng", L(-2147483648)), R("Lng", L(0)), R("Lng", L(16777216)), R("Lng", L(0)), R("Lng", L(0)), R("Lng", L(0)), R("Lng", L(2))],
            errors: [Er(6, 21, true), Er(6, 29, true), Er(6, 37, true), Er(6, 42, true)]);

        Eval("S04-convert-to-single", "Conversion to Single: exact for Byte and Integer, rounding for Long and Double (ties to even), overflow error 6, underflow to (signed) zero", ["CS §6.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim b1 As Byte
                Dim b2 As Byte
                Dim i1 As Integer
                Dim i2 As Integer
                Dim l1 As Long
                Dim l2 As Long
                Dim s1 As Single
                Dim s2 As Single
                Dim d1 As Double
                Dim d2 As Double
                On Error Resume Next
                i1 = -32768
                RaiseEvent Sngl(CSng(i1))
                b1 = 255
                RaiseEvent Sngl(CSng(b1))
                l1 = 16777217
                RaiseEvent Sngl(CSng(l1))
                l1 = 16777219
                RaiseEvent Sngl(CSng(l1))
                l1 = 33554435
                RaiseEvent Sngl(CSng(l1))
                l1 = 2147483647
                RaiseEvent Sngl(CSng(l1))
                l1 = -2147483647
                RaiseEvent Sngl(CSng(l1))
                d1 = 3.4028235677973362E+38
                s2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e1
                RaiseEvent Sngl(s2)
                d1 = 3.4028235677973366E+38
                s2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e2
                d1 = -3.4028235677973362E+38
                s2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e3
                RaiseEvent Sngl(s2)
                d1 = 1E-45
                s2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e4
                RaiseEvent Sngl(s2)
                d1 = 7E-46
                s2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e5
                RaiseEvent Sngl(s2)
                d1 = 7.006492321624085E-46
                s2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e6
                RaiseEvent Sngl(s2)
                d1 = 7.006492321624087E-46
                s2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e7
                RaiseEvent Sngl(s2)
                d1 = -1E-46
                s2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e8
                RaiseEvent Sngl(s2)
                d1 = 1.1754942E-38
                s2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e9
                RaiseEvent Sngl(s2)
                d1 = 0.1
                s2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e10
                RaiseEvent Sngl(s2)
                d1 = 0.3333333333333333
                s2 = d1: RaiseEvent Lng(Err.Number): Err.Clear '@e11
                RaiseEvent Sngl(s2)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Sngl", Sg("c7000000")), R("Sngl", Sg("437f0000")), R("Sngl", Sg("4b800000")), R("Sngl", Sg("4b800002")), R("Sngl", Sg("4c000001")), R("Sngl", Sg("4f000000")), R("Sngl", Sg("cf000000")), R("Lng", L(0)), R("Sngl", Sg("7f7fffff")), R("Lng", L(6)), R("Lng", L(0)), R("Sngl", Sg("ff7fffff")), R("Lng", L(0)), R("Sngl", Sg("00000001")), R("Lng", L(0)), R("Sngl", Sg("00000000")), R("Lng", L(0)), R("Sngl", Sg("00000000")), R("Lng", L(0)), R("Sngl", Sg("00000001")), R("Lng", L(0)), R("Sngl", Sg("80000000")), R("Lng", L(0)), R("Sngl", Sg("007fffff")), R("Lng", L(0)), R("Sngl", Sg("3dcccccd")), R("Lng", L(0)), R("Sngl", Sg("3eaaaaab"))],
            errors: [Er(6, 32, true)]);

        Eval("S04-signed-zero", "Signed zero: produced by negation, products, underflow and the functions that keep the sign; compares equal to 0; formats as 0", ["CS §6.3", "CS §6.4", "CS §6.5", "CS §11.4"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim z As Double
                Dim n As Double
                Dim s As Single
                z = 0
                n = -z
                RaiseEvent Dbl(n)
                RaiseEvent Dbl(z * -1)
                RaiseEvent Dbl(n * n)
                RaiseEvent Dbl(n + z)
                RaiseEvent Dbl(n - z)
                RaiseEvent Dbl(n + n)
                RaiseEvent Dbl(z - z)
                RaiseEvent Dbl(-1E-300 * 1E-300)
                RaiseEvent Dbl(n / 7)
                RaiseEvent Bool(n = z)
                RaiseEvent Bool(n < z)
                RaiseEvent Txt(CStr(n))
                RaiseEvent Txt(Str$(n))
                RaiseEvent Dbl(Int(-0.5))
                RaiseEvent Dbl(Fix(-0.5))
                RaiseEvent Dbl(Round(-0.4))
                RaiseEvent Dbl(Round(-0.5))
                RaiseEvent Dbl(Int(n))
                RaiseEvent Dbl(Sqr(n))
                RaiseEvent Dbl(Val("-0"))
                RaiseEvent Dbl(CDbl("-0.0"))
                RaiseEvent Dbl(Val("-1E-400"))
                RaiseEvent Sngl(CSng(n))
                RaiseEvent Dbl(CDbl(CSng(n)))
                RaiseEvent Lng(CLng(n))
                RaiseEvent Dbl(n ^ 3)
                RaiseEvent Dbl(n ^ 2)
                RaiseEvent Dbl(n ^ 0.5)
                RaiseEvent Dbl(n ^ 0)
                RaiseEvent Intg(Sgn(n))
                RaiseEvent Dbl(Atn(n))
                RaiseEvent Dbl(Sin(n))
                RaiseEvent Dbl(Tan(n))
                RaiseEvent Dbl(Abs(n))
                RaiseEvent Dbl(n * 0)
                RaiseEvent Dbl(0 - n)
                s = 0
                s = -s
                RaiseEvent Sngl(s)
                RaiseEvent Sngl(s * 2)
                RaiseEvent Txt(CStr(s))
                On Error Resume Next
                z = 1 / n: RaiseEvent Lng(Err.Number): Err.Clear '@e1
                z = n / n: RaiseEvent Lng(Err.Number): Err.Clear '@e2
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Dbl", D("8000000000000000")), R("Dbl", D("8000000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("8000000000000000")), R("Dbl", D("8000000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("8000000000000000")), R("Dbl", D("8000000000000000")), R("Bool", T(true)), R("Bool", T(false)), R("Txt", S("0")), R("Txt", S(" 0")), R("Dbl", D("bff0000000000000")), R("Dbl", D("8000000000000000")), R("Dbl", D("8000000000000000")), R("Dbl", D("8000000000000000")), R("Dbl", D("8000000000000000")), R("Dbl", D("8000000000000000")), R("Dbl", D("8000000000000000")), R("Dbl", D("8000000000000000")), R("Dbl", D("8000000000000000")), R("Sngl", Sg("80000000")), R("Dbl", D("8000000000000000")), R("Lng", L(0)), R("Dbl", D("8000000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("3ff0000000000000")), R("Intg", I(0)), R("Dbl", D("8000000000000000")), R("Dbl", D("8000000000000000")), R("Dbl", D("8000000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("8000000000000000")), R("Dbl", D("0000000000000000")), R("Sngl", Sg("80000000")), R("Sngl", Sg("80000000")), R("Txt", S("0")), R("Lng", L(11)), R("Lng", L(6))],
            errors: [Er(11, 50, true), Er(6, 51, true)]);

        Eval("S04-mixed-comparisons", "Comparisons of every type pair widen exactly to Double; -0 = 0; a Long beyond 2^24 against a Single", ["CS §6.5"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim b1 As Byte
                Dim b2 As Byte
                Dim i1 As Integer
                Dim i2 As Integer
                Dim l1 As Long
                Dim l2 As Long
                Dim s1 As Single
                Dim s2 As Single
                Dim d1 As Double
                Dim d2 As Double
                b1 = 255: i1 = 255: l1 = 255: s1 = 255: d1 = 255
                RaiseEvent Bool(b1 = i1)
                RaiseEvent Bool(b1 = l1)
                RaiseEvent Bool(b1 = s1)
                RaiseEvent Bool(b1 = d1)
                RaiseEvent Bool(i1 = l1)
                RaiseEvent Bool(i1 = s1)
                RaiseEvent Bool(l1 = s1)
                RaiseEvent Bool(d1 = i1)
                RaiseEvent Bool(d1 = l1)
                RaiseEvent Bool(d1 = s1)
                l1 = 16777217: s1 = l1: d1 = l1
                RaiseEvent Bool(l1 = s1)
                RaiseEvent Bool(l1 > s1)
                RaiseEvent Bool(d1 = l1)
                RaiseEvent Bool(s1 = 16777216)
                RaiseEvent Bool(s1 < d1)
                s1 = CSng(0.1): d1 = 0.1
                RaiseEvent Bool(s1 = d1)
                RaiseEvent Bool(s1 > d1)
                RaiseEvent Bool(s1 >= d1)
                RaiseEvent Bool(s1 <= d1)
                RaiseEvent Bool(s1 <> d1)
                RaiseEvent Bool(CDbl(s1) = s1)
                i1 = -1: b1 = 0
                RaiseEvent Bool(i1 < b1)
                RaiseEvent Bool(b1 > i1)
                d1 = 0: d1 = -d1: s1 = 0
                RaiseEvent Bool(d1 = s1)
                RaiseEvent Bool(d1 >= s1)
                RaiseEvent Bool(d1 < s1)
                d1 = 2147483647.5: l1 = 2147483647
                RaiseEvent Bool(d1 > l1)
                RaiseEvent Bool(CDbl(l1) + 0.5 = d1)
                d1 = 9007199254740993: l1 = 1
                RaiseEvent Bool(d1 = 9007199254740992)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(false)), R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(false)), R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(false)), R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(false)), R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(true))]);

        Eval("S04-bitwise-types", "And, Or, Xor, Eqv, Imp, Not: Byte for two Bytes, Integer for Byte/Integer, Long otherwise; Single and Double via CLng", ["CS §6.5"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim b1 As Byte
                Dim b2 As Byte
                Dim i1 As Integer
                Dim i2 As Integer
                Dim l1 As Long
                Dim l2 As Long
                Dim s1 As Single
                Dim s2 As Single
                Dim d1 As Double
                Dim d2 As Double
                On Error Resume Next
                b1 = 12: b2 = 10
                RaiseEvent Byt(b1 And b2)
                RaiseEvent Byt(b1 Or b2)
                RaiseEvent Byt(b1 Xor b2)
                RaiseEvent Byt(b1 Eqv b2)
                RaiseEvent Byt(b1 Imp b2)
                RaiseEvent Byt(Not b1)
                b1 = 0
                RaiseEvent Byt(Not b1)
                RaiseEvent Byt(b1 Eqv b1)
                b1 = 12: i2 = 10
                RaiseEvent Intg(b1 And i2)
                RaiseEvent Intg(b1 Or i2)
                RaiseEvent Intg(b1 Xor i2)
                RaiseEvent Intg(b1 Eqv i2)
                RaiseEvent Intg(b1 Imp i2)
                i1 = -32768: i2 = 32767
                RaiseEvent Intg(i1 And i2)
                RaiseEvent Intg(i1 Or i2)
                RaiseEvent Intg(i1 Xor i2)
                RaiseEvent Intg(i1 Eqv i2)
                RaiseEvent Intg(i1 Imp i2)
                RaiseEvent Intg(Not i1)
                RaiseEvent Intg(Not i2)
                l1 = -2147483647 - 1: i2 = -1
                RaiseEvent Lng(l1 And i2)
                RaiseEvent Lng(l1 Or i2)
                RaiseEvent Lng(l1 Xor i2)
                RaiseEvent Lng(l1 Eqv i2)
                RaiseEvent Lng(l1 Imp i2)
                RaiseEvent Lng(Not l1)
                l1 = 65535: b2 = 255
                RaiseEvent Lng(l1 And b2)
                RaiseEvent Lng(l1 Xor b2)
                s1 = 2.5: d2 = 3.5
                RaiseEvent Lng(s1 Or d2)
                RaiseEvent Lng(Not s1)
                RaiseEvent Lng(Not d2)
                RaiseEvent Lng(s1 And b2)
                d1 = -0.5
                RaiseEvent Lng(Not d1)
                d1 = 2147483647.5
                l2 = d1 And 1: RaiseEvent Lng(Err.Number): Err.Clear '@e1
                l2 = Not d1: RaiseEvent Lng(Err.Number): Err.Clear '@e2
                s1 = 3E+09
                l2 = s1 Or 0: RaiseEvent Lng(Err.Number): Err.Clear '@e3
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Byt", B(8)), R("Byt", B(14)), R("Byt", B(6)), R("Byt", B(249)), R("Byt", B(251)), R("Byt", B(243)), R("Byt", B(255)), R("Byt", B(255)), R("Intg", I(8)), R("Intg", I(14)), R("Intg", I(6)), R("Intg", I(-7)), R("Intg", I(-5)), R("Intg", I(0)), R("Intg", I(-1)), R("Intg", I(-1)), R("Intg", I(0)), R("Intg", I(32767)), R("Intg", I(32767)), R("Intg", I(-32768)), R("Lng", L(-2147483648)), R("Lng", L(-1)), R("Lng", L(2147483647)), R("Lng", L(-2147483648)), R("Lng", L(-1)), R("Lng", L(2147483647)), R("Lng", L(255)), R("Lng", L(65280)), R("Lng", L(6)), R("Lng", L(-3)), R("Lng", L(-5)), R("Lng", L(2)), R("Lng", L(-1)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(6))],
            errors: [Er(6, 56, true), Er(6, 57, true), Er(6, 59, true)]);

        Eval("S04-literal-types", "Literal types: decimal Integer up to 32767, then Long, then Double; &H and &O are always Long (D-15); floating literals are Double", ["CS §4.2", "CS §6.3"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim i As Integer
                Dim d As Double
                On Error Resume Next
                i = 2
                d = 32767 * i: RaiseEvent Lng(Err.Number): Err.Clear '@e1
                RaiseEvent Lng(32768 * i)
                RaiseEvent Lng(-32768 * i)
                d = 2147483647 * i: RaiseEvent Lng(Err.Number): Err.Clear '@e2
                RaiseEvent Dbl(2147483648 * i)
                RaiseEvent Dbl(-2147483648 * i)
                RaiseEvent Lng(&HFFFF * i)
                RaiseEvent Lng(&H7FFF * i)
                RaiseEvent Lng(&HFFFFFFFF * i)
                RaiseEvent Lng(&H80000000 \ i)
                RaiseEvent Lng(&O177777 * i)
                RaiseEvent Lng(&O37777777777 * i)
                RaiseEvent Lng(&hff * i)
                RaiseEvent Lng(&o7 * i)
                d = &H40000000 * i: RaiseEvent Lng(Err.Number): Err.Clear '@e3
                i = 1
                RaiseEvent Txt(CStr(1.000000001 * i))
                RaiseEvent Txt(CStr(2. * i))
                RaiseEvent Txt(CStr(.5 * i))
                RaiseEvent Txt(CStr(1E3 * i))
                RaiseEvent Txt(CStr(1.5E-3 * i))
                RaiseEvent Dbl(9007199254740993 * i)
                RaiseEvent Dbl(123456789012345678 * i)
                RaiseEvent Dbl(0.1 * i)
                RaiseEvent Dbl(1.7976931348623157E+308 * i)
                RaiseEvent Dbl(4.9406564584124654E-324 * i)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(6)), R("Lng", L(65536)), R("Lng", L(-65536)), R("Lng", L(6)), R("Dbl", D("41f0000000000000")), R("Dbl", D("c1f0000000000000")), R("Lng", L(131070)), R("Lng", L(65534)), R("Lng", L(-2)), R("Lng", L(-1073741824)), R("Lng", L(131070)), R("Lng", L(-2)), R("Lng", L(510)), R("Lng", L(14)), R("Lng", L(6)), R("Txt", S("1.000000001")), R("Txt", S("2")), R("Txt", S("0.5")), R("Txt", S("1000")), R("Txt", S("0.0015")), R("Dbl", D("4340000000000000")), R("Dbl", D("437b69b4ba630f35")), R("Dbl", D("3fb999999999999a")), R("Dbl", D("7fefffffffffffff")), R("Dbl", D("0000000000000001"))],
            errors: [Er(6, 7, true), Er(6, 10, true), Er(6, 21, true)]);

        Eval("S04-single-arithmetic", "Single + - * / are the correctly rounded binary32 results of the exact operation", ["CS §6.3", "CS §6.9"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim a As Single
                Dim b As Single
                a = 0.1: b = 0.2
                RaiseEvent Sngl(a + b)
                RaiseEvent Sngl(a - b)
                RaiseEvent Sngl(a * b)
                RaiseEvent Sngl(a / b)
                a = 1: b = 3
                RaiseEvent Sngl(a + b)
                RaiseEvent Sngl(a - b)
                RaiseEvent Sngl(a * b)
                RaiseEvent Sngl(a / b)
                a = 16777216: b = 1
                RaiseEvent Sngl(a + b)
                RaiseEvent Sngl(a - b)
                RaiseEvent Sngl(a * b)
                RaiseEvent Sngl(a / b)
                a = 3E+38: b = -1E+38
                RaiseEvent Sngl(a + b)
                RaiseEvent Sngl(a / b)
                a = 1E-38: b = 1E-07
                RaiseEvent Sngl(a + b)
                RaiseEvent Sngl(a - b)
                RaiseEvent Sngl(a * b)
                RaiseEvent Sngl(a / b)
                a = 0.7: b = 0.3
                RaiseEvent Sngl(a + b)
                RaiseEvent Sngl(a - b)
                RaiseEvent Sngl(a * b)
                RaiseEvent Sngl(a / b)
                a = 123456.7: b = 0.003
                RaiseEvent Sngl(a + b)
                RaiseEvent Sngl(a - b)
                RaiseEvent Sngl(a * b)
                RaiseEvent Sngl(a / b)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Sngl", Sg("3e99999a")), R("Sngl", Sg("bdcccccd")), R("Sngl", Sg("3ca3d70b")), R("Sngl", Sg("3f000000")), R("Sngl", Sg("40800000")), R("Sngl", Sg("c0000000")), R("Sngl", Sg("40400000")), R("Sngl", Sg("3eaaaaab")), R("Sngl", Sg("4b800000")), R("Sngl", Sg("4b7fffff")), R("Sngl", Sg("4b800000")), R("Sngl", Sg("4b800000")), R("Sngl", Sg("7f16769a")), R("Sngl", Sg("c0400000")), R("Sngl", Sg("33d6bf95")), R("Sngl", Sg("b3d6bf95")), R("Sngl", Sg("00000001")), R("Sngl", Sg("0c01ceb3")), R("Sngl", Sg("3f800000")), R("Sngl", Sg("3ecccccc")), R("Sngl", Sg("3e570a3e")), R("Sngl", Sg("40155555")), R("Sngl", Sg("47f1205a")), R("Sngl", Sg("47f1205a")), R("Sngl", Sg("43b92f60")), R("Sngl", Sg("4c1cfbbb"))]);

        Eval("S04-double-arithmetic", "Double + - * / are IEEE binary64 round to nearest, ties to even, without fused operations", ["CS §6.3", "CS §6.9"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim a As Double
                Dim b As Double
                Dim c As Double
                On Error Resume Next
                a = 0.1: b = 0.2
                RaiseEvent Dbl(a + b)
                RaiseEvent Dbl(a - b)
                RaiseEvent Dbl(a * b)
                RaiseEvent Dbl(a / b)
                a = 1E+16: b = 1.0
                RaiseEvent Dbl(a + b)
                RaiseEvent Dbl(a - b)
                RaiseEvent Dbl(a * b)
                RaiseEvent Dbl(a / b)
                a = 1.0: b = 3.0
                RaiseEvent Dbl(a + b)
                RaiseEvent Dbl(a - b)
                RaiseEvent Dbl(a * b)
                RaiseEvent Dbl(a / b)
                a = 9007199254740992.0: b = 1.0
                RaiseEvent Dbl(a + b)
                RaiseEvent Dbl(a - b)
                RaiseEvent Dbl(a * b)
                RaiseEvent Dbl(a / b)
                a = 0.1: b = 3.0
                RaiseEvent Dbl(a + b)
                RaiseEvent Dbl(a - b)
                RaiseEvent Dbl(a * b)
                RaiseEvent Dbl(a / b)
                a = 1E+308: b = -1E+308
                RaiseEvent Dbl(a + b)
                c = a - b: RaiseEvent Lng(Err.Number): Err.Clear '@e1
                c = a * b: RaiseEvent Lng(Err.Number): Err.Clear '@e2
                RaiseEvent Dbl(a / b)
                a = 5E-324: b = 0.5
                RaiseEvent Dbl(a + b)
                RaiseEvent Dbl(a - b)
                RaiseEvent Dbl(a * b)
                RaiseEvent Dbl(a / b)
                a = 1.0000000000000002: b = 0.9999999999999999
                RaiseEvent Dbl(a + b)
                RaiseEvent Dbl(a - b)
                RaiseEvent Dbl(a * b)
                RaiseEvent Dbl(a / b)
                a = 0.1: b = 10: c = -1
                RaiseEvent Dbl(a * b + c)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Dbl", D("3fd3333333333334")), R("Dbl", D("bfb999999999999a")), R("Dbl", D("3f947ae147ae147c")), R("Dbl", D("3fe0000000000000")), R("Dbl", D("4341c37937e08000")), R("Dbl", D("4341c37937e08000")), R("Dbl", D("4341c37937e08000")), R("Dbl", D("4341c37937e08000")), R("Dbl", D("4010000000000000")), R("Dbl", D("c000000000000000")), R("Dbl", D("4008000000000000")), R("Dbl", D("3fd5555555555555")), R("Dbl", D("4340000000000000")), R("Dbl", D("433fffffffffffff")), R("Dbl", D("4340000000000000")), R("Dbl", D("4340000000000000")), R("Dbl", D("4008cccccccccccd")), R("Dbl", D("c007333333333333")), R("Dbl", D("3fd3333333333334")), R("Dbl", D("3fa1111111111111")), R("Dbl", D("0000000000000000")), R("Lng", L(6)), R("Lng", L(6)), R("Dbl", D("bff0000000000000")), R("Dbl", D("3fe0000000000000")), R("Dbl", D("bfe0000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("0000000000000002")), R("Dbl", D("4000000000000000")), R("Dbl", D("3cb8000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000002")), R("Dbl", D("0000000000000000"))],
            errors: [Er(6, 34, true), Er(6, 35, true)]);

        Eval("S04-concatenation-formatting", "& formats each numeric type with CStr: integer types, Single 7 digits, Double 15 digits, Booleans", ["CS §6.6", "CS §11.3"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim b1 As Byte
                Dim b2 As Byte
                Dim i1 As Integer
                Dim i2 As Integer
                Dim l1 As Long
                Dim l2 As Long
                Dim s1 As Single
                Dim s2 As Single
                Dim d1 As Double
                Dim d2 As Double
                b1 = 255: i1 = -32768: l1 = -2147483647 - 1: s1 = CSng(2) / 3: d1 = 2 / 3
                RaiseEvent Txt(b1 & "|" & i1 & "|" & l1)
                RaiseEvent Txt(s1 & "|" & d1)
                RaiseEvent Txt(True & "|" & False)
                RaiseEvent Txt(1 & 2 & 3)
                RaiseEvent Txt(1 + 2 & 3)
                RaiseEvent Txt(1 & 2 + 3)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("255|-32768|-2147483648")), R("Txt", S("0.6666667|0.666666666666667")), R("Txt", S("True|False")), R("Txt", S("123")), R("Txt", S("33")), R("Txt", S("15"))]);
    }
}
