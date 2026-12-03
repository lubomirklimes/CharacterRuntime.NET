using static CharacterRuntime.Conformance.Canonical;

namespace CharacterRuntime.Conformance.Fixtures.Script;

// Expectations written by hand from CharacterScript.md; floating-point values (bit patterns) computed with an independent exact
// reference (rational arithmetic; fdlibm 5.3 compiled from the netlib sources without contraction), never with a CharacterScript
// implementation. Statement positions are (line, ordinal) pairs resolved by ScriptSuite.StatementId.
public static partial class ScriptSuite
{
    /// <summary>S06: strings and other built-ins (CS §6.6, §11.1).</summary>
    static void Strings()
    {
        Eval("S06-concatenation", "+ joins two Strings; & converts numbers and Booleans with CStr", ["CS §6.6", "CS §11.3"],
            Src("""
            Version 1.0
            Public Sub Main()
                RaiseEvent Txt("a" + "b")
                RaiseEvent Txt("a" & 1)
                RaiseEvent Txt(1.5 & "x")
                RaiseEvent Txt(True & "")
                RaiseEvent Txt("" + "")
                RaiseEvent Txt("a" & "b" + "c")
                RaiseEvent Txt(CSng(1) / 3 & "")
                RaiseEvent Txt(-1 & 2)
                RaiseEvent Txt("x" & vbTab & "y")
                RaiseEvent Txt("q" & vbCrLf)
                RaiseEvent Txt("q" & vbLf)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("ab")), R("Txt", S("a1")), R("Txt", S("1.5x")), R("Txt", S("True")), R("Txt", S("")), R("Txt", S("abc")), R("Txt", S("0.3333333")), R("Txt", S("-12")), R("Txt", S("x\u0009y")), R("Txt", S("q\u000d\u000a")), R("Txt", S("q\u000a"))]);

        Eval("S06-length-and-slices", "Len, Left$, Right$ and Mid$ count Unicode scalar values (a non-BMP scalar is one)", ["CS §11.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim s As String
                s = "a😀b😀c"
                RaiseEvent Lng(Len(s))
                RaiseEvent Lng(Len(""))
                RaiseEvent Txt(Left$(s, 2))
                RaiseEvent Txt(Right$(s, 2))
                RaiseEvent Txt(Left(s, 10))
                RaiseEvent Txt(Mid$(s, 2, 2))
                RaiseEvent Txt(Mid$(s, 4))
                RaiseEvent Txt(Mid$(s, 6))
                RaiseEvent Txt(Mid$(s, 1, 0))
                RaiseEvent Txt(Mid(s, 3, 100))
                RaiseEvent Txt(Left$(s, 0))
                RaiseEvent Txt(Right$(s, 7))
                On Error Resume Next
                s = Left$(s, -1): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                s = Right$(s, -1): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                s = Mid$(s, 0): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                s = Mid$(s, 1, -1): RaiseEvent Lng(Err.Number): Err.Clear '@e4
                RaiseEvent Txt(s)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(5)), R("Lng", L(0)), R("Txt", S("a\U0001f600")), R("Txt", S("\U0001f600c")), R("Txt", S("a\U0001f600b\U0001f600c")), R("Txt", S("\U0001f600b")), R("Txt", S("\U0001f600c")), R("Txt", S("")), R("Txt", S("")), R("Txt", S("b\U0001f600c")), R("Txt", S("")), R("Txt", S("a\U0001f600b\U0001f600c")), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Txt", S("a\U0001f600b\U0001f600c"))],
            errors: [Er(5, 18, true), Er(5, 19, true), Er(5, 20, true), Er(5, 21, true)]);

        Eval("S06-search", "InStr and InStrRev with start positions, empty strings and non-BMP scalars", ["CS §11.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim s As String
                s = "a😀b😀"
                RaiseEvent Lng(InStr(s, "b"))
                RaiseEvent Lng(InStr(3, s, "😀"))
                RaiseEvent Lng(InStr(s, "😀"))
                RaiseEvent Lng(InStr("", ""))
                RaiseEvent Lng(InStr("abc", ""))
                RaiseEvent Lng(InStr(5, "abc", ""))
                RaiseEvent Lng(InStr(3, "abc", ""))
                RaiseEvent Lng(InStr("abc", "d"))
                RaiseEvent Lng(InStr(4, "abc", "c"))
                RaiseEvent Lng(InStr("aaa", "aa"))
                RaiseEvent Lng(InStrRev(s, "😀"))
                RaiseEvent Lng(InStrRev("abcabc", "bc"))
                RaiseEvent Lng(InStrRev("abcabc", "bc", 4))
                RaiseEvent Lng(InStrRev("abcabc", "bc", 3))
                RaiseEvent Lng(InStrRev("abcabc", "bc", 2))
                RaiseEvent Lng(InStrRev("abc", "", 2))
                RaiseEvent Lng(InStrRev("abc", "", 5))
                RaiseEvent Lng(InStrRev("abc", ""))
                RaiseEvent Lng(InStrRev("", "a"))
                RaiseEvent Lng(InStrRev("abc", "c", -1))
                RaiseEvent Lng(InStrRev("aaa", "aa"))
                Dim n As Long
                On Error Resume Next
                n = InStr(0, "abc", "a"): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                n = InStrRev("abc", "a", 0): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                n = InStrRev("abc", "a", -2): RaiseEvent Lng(Err.Number): Err.Clear '@e3
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(3)), R("Lng", L(4)), R("Lng", L(2)), R("Lng", L(0)), R("Lng", L(1)), R("Lng", L(0)), R("Lng", L(3)), R("Lng", L(0)), R("Lng", L(0)), R("Lng", L(1)), R("Lng", L(4)), R("Lng", L(5)), R("Lng", L(2)), R("Lng", L(2)), R("Lng", L(0)), R("Lng", L(2)), R("Lng", L(0)), R("Lng", L(3)), R("Lng", L(0)), R("Lng", L(3)), R("Lng", L(2)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5))],
            errors: [Er(5, 28, true), Er(5, 29, true), Er(5, 30, true)]);

        Eval("S06-case-mapping", "UCase$ and LCase$ use the simple case mapping of Unicode 15.1, independent of locale", ["CS §11.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                RaiseEvent Txt(UCase$("straße"))
                RaiseEvent Txt(UCase$("é"))
                RaiseEvent Txt(LCase$("ÀB"))
                RaiseEvent Txt(UCase$("ǆ"))
                RaiseEvent Txt(UCase$("ﬁ"))
                RaiseEvent Txt(LCase$("İ"))
                RaiseEvent Txt(UCase$("𐐨"))
                RaiseEvent Txt(UCase$("ς"))
                RaiseEvent Txt(UCase$("ŉ"))
                RaiseEvent Txt(LCase$("ABC123"))
                RaiseEvent Txt(UCase("ı"))
                RaiseEvent Txt(LCase("K"))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("STRAßE")), R("Txt", S("É")), R("Txt", S("àb")), R("Txt", S("Ǆ")), R("Txt", S("ﬁ")), R("Txt", S("i")), R("Txt", S("\U00010400")), R("Txt", S("Σ")), R("Txt", S("ŉ")), R("Txt", S("abc123")), R("Txt", S("I")), R("Txt", S("k"))]);

        Eval("S06-trim-space-string", "Trim$ removes spaces only; Space$ and String$", ["CS §11.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                RaiseEvent Txt(Trim$("  a b  "))
                RaiseEvent Txt(LTrim$("  a "))
                RaiseEvent Txt(RTrim$("  a "))
                RaiseEvent Txt(Trim$(vbTab & "a "))
                RaiseEvent Txt(Trim$(" a"))
                RaiseEvent Txt(Space$(3))
                RaiseEvent Txt(Space$(0))
                RaiseEvent Txt(String$(3, "ab"))
                RaiseEvent Txt(String$(2, 65))
                RaiseEvent Txt(String$(2, "😀"))
                RaiseEvent Txt(String$(2, &H1F600))
                RaiseEvent Txt(String$(0, "a"))
                RaiseEvent Lng(Len(String$(1, 0)))
                Dim s As String
                On Error Resume Next
                s = Space$(-1): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                s = String$(1, ""): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                s = String$(1, &HD800): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                s = String$(-1, 65): RaiseEvent Lng(Err.Number): Err.Clear '@e4
                s = String$(1, &H110000): RaiseEvent Lng(Err.Number): Err.Clear '@e5
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("a b")), R("Txt", S("a ")), R("Txt", S("  a")), R("Txt", S("\u0009a")), R("Txt", S(" a")), R("Txt", S("   ")), R("Txt", S("")), R("Txt", S("aaa")), R("Txt", S("AA")), R("Txt", S("\U0001f600\U0001f600")), R("Txt", S("\U0001f600\U0001f600")), R("Txt", S("")), R("Lng", L(1)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5))],
            errors: [Er(5, 18, true), Er(5, 19, true), Er(5, 20, true), Er(5, 21, true), Er(5, 22, true)]);

        Eval("S06-replace", "Replace with start and count (VB6 semantics)", ["CS §11.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                RaiseEvent Txt(Replace("abcabc", "b", "X"))
                RaiseEvent Txt(Replace("abcabc", "b", "X", 3))
                RaiseEvent Txt(Replace("abcabc", "b", "X", 1, 1))
                RaiseEvent Txt(Replace("aaa", "aa", "b"))
                RaiseEvent Txt(Replace("abc", "", "X"))
                RaiseEvent Txt(Replace("abc", "", "X", 2))
                RaiseEvent Txt(Replace("abc", "b", "X", 4))
                RaiseEvent Txt(Replace("abc", "b", "X", 1, 0))
                RaiseEvent Txt(Replace("a😀b", "😀", "-"))
                RaiseEvent Txt(Replace("abab", "ab", ""))
                RaiseEvent Txt(Replace("ABab", "ab", "x"))
                RaiseEvent Txt(Replace("abcabc", "c", "", 2, -1))
                Dim s As String
                On Error Resume Next
                s = Replace("abc", "b", "X", 0): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                s = Replace("abc", "b", "X", 1, -2): RaiseEvent Lng(Err.Number): Err.Clear '@e2
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("aXcaXc")), R("Txt", S("caXc")), R("Txt", S("aXcabc")), R("Txt", S("ba")), R("Txt", S("abc")), R("Txt", S("bc")), R("Txt", S("")), R("Txt", S("abc")), R("Txt", S("a-b")), R("Txt", S("")), R("Txt", S("ABx")), R("Txt", S("bab")), R("Lng", L(5)), R("Lng", L(5))],
            errors: [Er(5, 17, true), Er(5, 18, true)]);

        Eval("S06-codes", "Asc returns the code point as Long; Chr$ refuses surrogates and values beyond U+10FFFF", ["CS §11.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                RaiseEvent Lng(Asc("A"))
                RaiseEvent Lng(Asc("😀"))
                RaiseEvent Lng(Asc("éa"))
                RaiseEvent Txt(Chr$(65))
                RaiseEvent Txt(Chr$(&H1F600))
                RaiseEvent Txt(Chr(&HFFFF))
                RaiseEvent Lng(Len(Chr$(0)))
                RaiseEvent Bool(vbTab = Chr$(9))
                RaiseEvent Lng(Len(vbCrLf))
                RaiseEvent Lng(Asc(vbLf))
                Dim s As String
                Dim n As Long
                On Error Resume Next
                n = Asc(""): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                s = Chr$(&HD800): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                s = Chr$(&HDFFF): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                s = Chr$(&H110000): RaiseEvent Lng(Err.Number): Err.Clear '@e4
                s = Chr$(-1): RaiseEvent Lng(Err.Number): Err.Clear '@e5
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(65)), R("Lng", L(128512)), R("Lng", L(233)), R("Txt", S("A")), R("Txt", S("\U0001f600")), R("Txt", S("\uffff")), R("Lng", L(1)), R("Bool", T(true)), R("Lng", L(2)), R("Lng", L(10)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5))],
            errors: [Er(5, 16, true), Er(5, 17, true), Er(5, 18, true), Er(5, 19, true), Er(5, 20, true)]);

        Eval("S06-string-limit", "A string of 65,536 scalar values is allowed; a longer result is error 14", ["CS §6.6", "CS §17"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim s As String
                Dim t As String
                s = String$(65536, "a")
                RaiseEvent Lng(Len(s))
                On Error Resume Next
                t = s & "b": RaiseEvent Lng(Err.Number): Err.Clear '@e1
                t = s + s: RaiseEvent Lng(Err.Number): Err.Clear '@e2
                t = Space$(65537): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                t = String$(65537, "a"): RaiseEvent Lng(Err.Number): Err.Clear '@e4
                t = Replace(String$(40000, "a"), "a", "bb"): RaiseEvent Lng(Err.Number): Err.Clear '@e5
                t = String$(65536, "😀"): RaiseEvent Lng(Err.Number): Err.Clear '@e6
                RaiseEvent Lng(Len(t))
                RaiseEvent Lng(Len(Left$(s, 65535) & "😀"))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(65536)), R("Lng", L(14)), R("Lng", L(14)), R("Lng", L(14)), R("Lng", L(14)), R("Lng", L(14)), R("Lng", L(0)), R("Lng", L(65536)), R("Lng", L(65536))],
            errors: [Er(14, 8, true), Er(14, 9, true), Er(14, 10, true), Er(14, 11, true), Er(14, 12, true)]);

        Eval("S06-len", "Len counts Unicode scalar values: non-BMP scalars, combining marks and U+0000 count one each", ["CS §11.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim s As String
                Dim n As Long
                Dim d As Double
                On Error Resume Next
                RaiseEvent Lng(Len(""))
                RaiseEvent Lng(Len("abc"))
                RaiseEvent Lng(Len("😀"))
                RaiseEvent Lng(Len("😀𐍈😀"))
                RaiseEvent Lng(Len("é"))
                RaiseEvent Lng(Len(Chr$(0)))
                RaiseEvent Lng(Len(String$(65536, "😀")))
                RaiseEvent Lng(Len(vbCrLf & vbTab))
                RaiseEvent Lng(Len(CStr(-1.5)))
                RaiseEvent Lng(Len("ﬃ"))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(0)), R("Lng", L(3)), R("Lng", L(1)), R("Lng", L(3)), R("Lng", L(2)), R("Lng", L(1)), R("Lng", L(65536)), R("Lng", L(3)), R("Lng", L(4)), R("Lng", L(1))]);

        Eval("S06-left-right", "Left$ and Right$: n = 0, n equal to and beyond the length, non-BMP scalars, argument conversion and errors", ["CS §11.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim s As String
                Dim n As Long
                Dim d As Double
                On Error Resume Next
                RaiseEvent Txt(Left$("abc", 0))
                RaiseEvent Txt(Left$("abc", 3))
                RaiseEvent Txt(Left$("abc", 4))
                RaiseEvent Txt(Left$("", 2))
                RaiseEvent Txt(Right$("abc", 0))
                RaiseEvent Txt(Right$("abc", 99))
                RaiseEvent Txt(Left$("😀𐍈b", 2))
                RaiseEvent Txt(Right$("a😀𐍈", 1))
                RaiseEvent Txt(Left$("abc", 1.5))
                RaiseEvent Txt(Left$("abc", 2.5))
                RaiseEvent Txt(Right$("abc", CByte(2)))
                RaiseEvent Txt(Left("abc", 2147483647))
                RaiseEvent Txt(Right("abc", 1))
                s = Left$("abc", -1): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                s = Right$("abc", -1): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                s = Left$("abc", -0.6): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                s = Left$("abc", 3E+09): RaiseEvent Lng(Err.Number): Err.Clear '@e4
                s = Right$("abc", -3E+09): RaiseEvent Lng(Err.Number): Err.Clear '@e5
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("")), R("Txt", S("abc")), R("Txt", S("abc")), R("Txt", S("")), R("Txt", S("")), R("Txt", S("abc")), R("Txt", S("\U0001f600\U00010348")), R("Txt", S("\U00010348")), R("Txt", S("ab")), R("Txt", S("ab")), R("Txt", S("bc")), R("Txt", S("abc")), R("Txt", S("c")), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(6)), R("Lng", L(6))],
            errors: [Er(5, 20, true), Er(5, 21, true), Er(5, 22, true), Er(6, 23, true), Er(6, 24, true)]);

        Eval("S06-mid", "Mid$: start past the end, length 0, omitted or beyond the end, non-BMP scalars, conversion and errors", ["CS §11.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim s As String
                Dim n As Long
                Dim d As Double
                On Error Resume Next
                RaiseEvent Txt(Mid$("abc", 1))
                RaiseEvent Txt(Mid$("abc", 3))
                RaiseEvent Txt(Mid$("abc", 4))
                RaiseEvent Txt(Mid$("abc", 100, 2))
                RaiseEvent Txt(Mid$("abc", 2, 0))
                RaiseEvent Txt(Mid$("abc", 2, 100))
                RaiseEvent Txt(Mid$("abc", 2, 1))
                RaiseEvent Txt(Mid$("", 1))
                RaiseEvent Txt(Mid$("😀x𐍈", 2, 2))
                RaiseEvent Txt(Mid$("abcdef", 2.5, 1.5))
                RaiseEvent Txt(Mid("abc", 2147483647))
                RaiseEvent Txt(Mid$("abc", 1, 2147483647))
                s = Mid$("abc", 0): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                s = Mid$("abc", -1, 1): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                s = Mid$("abc", 1, -1): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                s = Mid$("", 0): RaiseEvent Lng(Err.Number): Err.Clear '@e4
                s = Mid$("abc", 3E+09): RaiseEvent Lng(Err.Number): Err.Clear '@e5
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("abc")), R("Txt", S("c")), R("Txt", S("")), R("Txt", S("")), R("Txt", S("")), R("Txt", S("bc")), R("Txt", S("b")), R("Txt", S("")), R("Txt", S("x\U00010348")), R("Txt", S("bc")), R("Txt", S("")), R("Txt", S("abc")), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(6))],
            errors: [Er(5, 19, true), Er(5, 20, true), Er(5, 21, true), Er(5, 22, true), Er(6, 23, true)]);

        Eval("S06-instr", "InStr: start defaults to 1; empty strings; start past the end; non-BMP positions; errors", ["CS §11.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim s As String
                Dim n As Long
                Dim d As Double
                On Error Resume Next
                RaiseEvent Lng(InStr("abcabc", "c"))
                RaiseEvent Lng(InStr(4, "abcabc", "c"))
                RaiseEvent Lng(InStr(7, "abcabc", "c"))
                RaiseEvent Lng(InStr(6, "abcabc", "c"))
                RaiseEvent Lng(InStr("abc", ""))
                RaiseEvent Lng(InStr(3, "abc", ""))
                RaiseEvent Lng(InStr(4, "abc", ""))
                RaiseEvent Lng(InStr("", ""))
                RaiseEvent Lng(InStr("", "a"))
                RaiseEvent Lng(InStr("😀a𐍈a" , "a"))
                RaiseEvent Lng(InStr(3, "😀a𐍈a", "a"))
                RaiseEvent Lng(InStr("aAa", "A"))
                RaiseEvent Lng(InStr("abc", "abcd"))
                RaiseEvent Lng(InStr(1.5, "abcabc", "a"))
                RaiseEvent Lng(InStr("ababab", "bab"))
                n = InStr(0, "abc", "a"): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                n = InStr(-1, "abc", "a"): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                n = InStr(3E+09, "abc", "a"): RaiseEvent Lng(Err.Number): Err.Clear '@e3
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(3)), R("Lng", L(6)), R("Lng", L(0)), R("Lng", L(6)), R("Lng", L(1)), R("Lng", L(3)), R("Lng", L(0)), R("Lng", L(0)), R("Lng", L(0)), R("Lng", L(2)), R("Lng", L(4)), R("Lng", L(2)), R("Lng", L(0)), R("Lng", L(4)), R("Lng", L(2)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(6))],
            errors: [Er(5, 22, true), Er(5, 23, true), Er(6, 24, true)]);

        Eval("S06-instrrev", "InStrRev: default start -1, explicit starts, empty strings, non-BMP positions and errors", ["CS §11.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim s As String
                Dim n As Long
                Dim d As Double
                On Error Resume Next
                RaiseEvent Lng(InStrRev("abcabc", "a"))
                RaiseEvent Lng(InStrRev("abcabc", "a", 3))
                RaiseEvent Lng(InStrRev("abcabc", "abc", 5))
                RaiseEvent Lng(InStrRev("abcabc", "abc", 6))
                RaiseEvent Lng(InStrRev("abc", "", -1))
                RaiseEvent Lng(InStrRev("abc", "", 1))
                RaiseEvent Lng(InStrRev("abc", "", 4))
                RaiseEvent Lng(InStrRev("", ""))
                RaiseEvent Lng(InStrRev("abc", "x"))
                RaiseEvent Lng(InStrRev("a😀a𐍈", "a"))
                RaiseEvent Lng(InStrRev("aaaa", "aa"))
                RaiseEvent Lng(InStrRev("abc", "c", 2))
                RaiseEvent Lng(InStrRev("abc", "a", 1.5))
                n = InStrRev("abc", "a", 0): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                n = InStrRev("abc", "a", -2): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                n = InStrRev("abc", "a", 3E+09): RaiseEvent Lng(Err.Number): Err.Clear '@e3
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(4)), R("Lng", L(1)), R("Lng", L(1)), R("Lng", L(4)), R("Lng", L(3)), R("Lng", L(1)), R("Lng", L(0)), R("Lng", L(0)), R("Lng", L(0)), R("Lng", L(3)), R("Lng", L(3)), R("Lng", L(0)), R("Lng", L(1)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(6))],
            errors: [Er(5, 20, true), Er(5, 21, true), Er(6, 22, true)]);

        Eval("S06-case-special", "UCase$/LCase$ special cases: no full mappings (ß, ǰ, ﬃ), title-case digraphs, dotted and dotless i, final sigma, non-BMP scripts", ["CS §11.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim s As String
                Dim n As Long
                Dim d As Double
                On Error Resume Next
                RaiseEvent Txt(UCase$("ß"))
                RaiseEvent Txt(LCase$("ẞ"))
                RaiseEvent Txt(UCase$("ǅ"))
                RaiseEvent Txt(LCase$("ǅ"))
                RaiseEvent Txt(UCase$("ǆ"))
                RaiseEvent Txt(LCase$("Ǆ"))
                RaiseEvent Txt(LCase$("İ"))
                RaiseEvent Txt(UCase$("i"))
                RaiseEvent Txt(UCase$("ı"))
                RaiseEvent Txt(LCase$("I"))
                RaiseEvent Txt(LCase$("Σ"))
                RaiseEvent Txt(LCase$("ΑΣ"))
                RaiseEvent Txt(UCase$("ς"))
                RaiseEvent Txt(UCase$("ǰ"))
                RaiseEvent Txt(UCase$("ΐ"))
                RaiseEvent Txt(UCase$("ﬃ"))
                RaiseEvent Txt(LCase$("K"))
                RaiseEvent Txt(LCase$("Ω"))
                RaiseEvent Txt(UCase$("µ"))
                RaiseEvent Txt(UCase$("ÿ"))
                RaiseEvent Txt(LCase$("Ÿ"))
                RaiseEvent Txt(UCase$("ა"))
                RaiseEvent Txt(LCase$("Ა"))
                RaiseEvent Txt(UCase$("𐐨"))
                RaiseEvent Txt(LCase$("𐒰"))
                RaiseEvent Txt(LCase$("𞤀"))
                RaiseEvent Txt(UCase$("ǈ"))
                RaiseEvent Txt(LCase$("ǈ"))
                RaiseEvent Txt(UCase$("ꭰ"))
                RaiseEvent Txt(UCase$("Straße 1"))
                RaiseEvent Txt(LCase$("ÀÉÎ"))
                RaiseEvent Txt(UCase$(""))
                RaiseEvent Txt(UCase$("😀"))
                RaiseEvent Txt(LCase$("123 ?!"))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("ß")), R("Txt", S("ß")), R("Txt", S("Ǆ")), R("Txt", S("ǆ")), R("Txt", S("Ǆ")), R("Txt", S("ǆ")), R("Txt", S("i")), R("Txt", S("I")), R("Txt", S("I")), R("Txt", S("i")), R("Txt", S("σ")), R("Txt", S("ασ")), R("Txt", S("Σ")), R("Txt", S("ǰ")), R("Txt", S("ΐ")), R("Txt", S("ﬃ")), R("Txt", S("k")), R("Txt", S("ω")), R("Txt", S("Μ")), R("Txt", S("Ÿ")), R("Txt", S("ÿ")), R("Txt", S("Ა")), R("Txt", S("ა")), R("Txt", S("\U00010400")), R("Txt", S("\U000104d8")), R("Txt", S("\U0001e922")), R("Txt", S("Ǉ")), R("Txt", S("ǉ")), R("Txt", S("Ꭰ")), R("Txt", S("STRAßE 1")), R("Txt", S("àéî")), R("Txt", S("")), R("Txt", S("\U0001f600")), R("Txt", S("123 ?!"))]);

        Eval("S06-trim", "Trim$, LTrim$ and RTrim$ remove U+0020 only (not tabs, NBSP, ideographic space or line ends)", ["CS §11.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim s As String
                Dim n As Long
                Dim d As Double
                On Error Resume Next
                RaiseEvent Txt(Trim$(""))
                RaiseEvent Txt(Trim$("   "))
                RaiseEvent Txt(LTrim$("   "))
                RaiseEvent Txt(Trim$(" a "))
                RaiseEvent Txt(LTrim$(" a "))
                RaiseEvent Txt(RTrim$(" a "))
                RaiseEvent Txt(Trim$(vbTab & " a" & vbTab))
                RaiseEvent Txt(Trim$(" a "))
                RaiseEvent Txt(Trim$("　a "))
                RaiseEvent Txt(Trim$(" " & vbLf))
                RaiseEvent Txt(Trim(" 😀 "))
                RaiseEvent Lng(Len(RTrim$("a" & Space$(1000))))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("")), R("Txt", S("")), R("Txt", S("")), R("Txt", S("a")), R("Txt", S("a ")), R("Txt", S(" a")), R("Txt", S("\u0009 a\u0009")), R("Txt", S(" a ")), R("Txt", S("　a")), R("Txt", S("\u000a")), R("Txt", S("\U0001f600")), R("Lng", L(1))]);

        Eval("S06-space-string", "Space$ and String$: zero, the maximum, conversion of n and of the code point, argument errors before the length error", ["CS §11.1", "CS §11"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim s As String
                Dim n As Long
                Dim d As Double
                On Error Resume Next
                RaiseEvent Txt(Space$(0))
                RaiseEvent Lng(Len(Space$(65536)))
                RaiseEvent Txt(Space$(1.5))
                RaiseEvent Txt(Space$(2.5))
                RaiseEvent Txt(String$(3, "xyz"))
                RaiseEvent Txt(String$(2, 65.5))
                RaiseEvent Txt(String$(1, 0))
                RaiseEvent Txt(String$(1, &H10FFFF))
                RaiseEvent Txt(String$(1, &HE000))
                RaiseEvent Txt(String$(0, "z"))
                RaiseEvent Lng(Len(String$(65536, 32)))
                s = Space$(-1): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                s = Space$(65537): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                s = Space$(3E+09): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                s = String$(-1, "a"): RaiseEvent Lng(Err.Number): Err.Clear '@e4
                s = String$(65537, "a"): RaiseEvent Lng(Err.Number): Err.Clear '@e5
                s = String$(65537, ""): RaiseEvent Lng(Err.Number): Err.Clear '@e6
                s = String$(65537, &HD800): RaiseEvent Lng(Err.Number): Err.Clear '@e7
                s = String$(1, -1): RaiseEvent Lng(Err.Number): Err.Clear '@e8
                s = String$(1, &HDFFF): RaiseEvent Lng(Err.Number): Err.Clear '@e9
                s = String$(1, 3E+09): RaiseEvent Lng(Err.Number): Err.Clear '@e10
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("")), R("Lng", L(65536)), R("Txt", S("  ")), R("Txt", S("  ")), R("Txt", S("xxx")), R("Txt", S("BB")), R("Txt", S("\u0000")), R("Txt", S("\U0010ffff")), R("Txt", S("")), R("Txt", S("")), R("Lng", L(65536)), R("Lng", L(5)), R("Lng", L(14)), R("Lng", L(6)), R("Lng", L(5)), R("Lng", L(14)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(6))],
            errors: [Er(5, 18, true), Er(14, 19, true), Er(6, 20, true), Er(5, 21, true), Er(14, 22, true), Er(5, 23, true), Er(5, 24, true), Er(5, 25, true), Er(5, 26, true), Er(6, 27, true)]);

        Eval("S06-replace-edges", "Replace: overlapping occurrences, count, start, empty find and replacement, argument checks before the length check", ["CS §11.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim s As String
                Dim n As Long
                Dim d As Double
                On Error Resume Next
                RaiseEvent Txt(Replace("aaaa", "aa", "a"))
                RaiseEvent Txt(Replace("aaa", "a", "aa"))
                RaiseEvent Txt(Replace("abcabc", "abc", "", 1, 1))
                RaiseEvent Txt(Replace("abcabc", "b", "XY", 2, 1))
                RaiseEvent Txt(Replace("abc", "abc", "x"))
                RaiseEvent Txt(Replace("abc", "abcd", "x"))
                RaiseEvent Txt(Replace("", "a", "b"))
                RaiseEvent Txt(Replace("abc", "", "x", 4))
                RaiseEvent Txt(Replace("abc", "c", "x", 3))
                RaiseEvent Txt(Replace("😀a😀", "😀", "b"))
                RaiseEvent Txt(Replace("abab", "b", "c", 1, 0))
                RaiseEvent Txt(Replace("abab", "b", "c", 1.5, 1))
                s = Replace("abc", "", "x", 0): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                s = Replace("", "a", "b", 0): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                s = Replace("abc", "b", "c", 5, -2): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                s = Replace(String$(40000, "a"), "a", "bb", 0): RaiseEvent Lng(Err.Number): Err.Clear '@e4
                s = Replace(String$(40000, "a"), "a", "bb"): RaiseEvent Lng(Err.Number): Err.Clear '@e5
                s = Replace("abc", "b", "c", 3E+09): RaiseEvent Lng(Err.Number): Err.Clear '@e6
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("aa")), R("Txt", S("aaaaaa")), R("Txt", S("abc")), R("Txt", S("XYcabc")), R("Txt", S("x")), R("Txt", S("abc")), R("Txt", S("")), R("Txt", S("")), R("Txt", S("x")), R("Txt", S("bab")), R("Txt", S("abab")), R("Txt", S("cab")), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(14)), R("Lng", L(6))],
            errors: [Er(5, 19, true), Er(5, 20, true), Er(5, 21, true), Er(5, 22, true), Er(14, 23, true), Er(6, 24, true)]);

        Eval("S06-asc-chr", "Asc returns the first scalar's code point; Chr$ accepts every scalar value from 0 to &H10FFFF except surrogates", ["CS §11.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim s As String
                Dim n As Long
                Dim d As Double
                On Error Resume Next
                RaiseEvent Lng(Asc("abc"))
                RaiseEvent Lng(Asc("𐍈a"))
                RaiseEvent Lng(Asc(Chr$(0)))
                RaiseEvent Lng(Asc(Chr$(&H10FFFF)))
                RaiseEvent Lng(Asc(Chr$(&HD7FF)))
                RaiseEvent Lng(Asc(Chr$(&HE000)))
                RaiseEvent Txt(Chr$(1.5))
                RaiseEvent Txt(Chr(CByte(65)))
                RaiseEvent Txt(Chr$(&H10348))
                RaiseEvent Lng(Len(Chr$(&H10348)))
                n = Asc(""): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                s = Chr$(&HD800): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                s = Chr$(&HDBFF): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                s = Chr$(&HDC00): RaiseEvent Lng(Err.Number): Err.Clear '@e4
                s = Chr$(&H110000): RaiseEvent Lng(Err.Number): Err.Clear '@e5
                s = Chr$(-1): RaiseEvent Lng(Err.Number): Err.Clear '@e6
                s = Chr$(3E+09): RaiseEvent Lng(Err.Number): Err.Clear '@e7
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(97)), R("Lng", L(66376)), R("Lng", L(0)), R("Lng", L(1114111)), R("Lng", L(55295)), R("Lng", L(57344)), R("Txt", S("\u0002")), R("Txt", S("A")), R("Txt", S("\U00010348")), R("Lng", L(1)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(6))],
            errors: [Er(5, 17, true), Er(5, 18, true), Er(5, 19, true), Er(5, 20, true), Er(5, 21, true), Er(5, 22, true), Er(6, 23, true)]);

        Eval("S06-str", "Str$ puts a space before non-negative numbers of every type, including -0 and Booleans converted first", ["CS §11.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim s As String
                Dim n As Long
                Dim d As Double
                On Error Resume Next
                RaiseEvent Txt(Str$(CByte(5)))
                RaiseEvent Txt(Str$(-32768))
                RaiseEvent Txt(Str$(CInt(0)))
                RaiseEvent Txt(Str$(2147483647))
                RaiseEvent Txt(Str$(CSng(-0.1)))
                RaiseEvent Txt(Str$(CSng(16777216)))
                RaiseEvent Txt(Str$(1E+15))
                RaiseEvent Txt(Str$(-1E-07))
                RaiseEvent Txt(Str(0.5))
                RaiseEvent Txt(Str$(CInt(True)))
                RaiseEvent Txt(Str$(-0.0))
                RaiseEvent Txt(Str$(5E-324))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S(" 5")), R("Txt", S("-32768")), R("Txt", S(" 0")), R("Txt", S(" 2147483647")), R("Txt", S("-0.1")), R("Txt", S(" 1.677722E+07")), R("Txt", S(" 1E+15")), R("Txt", S("-1E-07")), R("Txt", S(" 0.5")), R("Txt", S("-1")), R("Txt", S(" 0")), R("Txt", S(" 4.94065645841247E-324"))]);

        Eval("S06-val", "Val: whitespace removal, longest number-string prefix, trailing '.', hex and octal prefixes cut after 8 and 11 digits, underflow to signed zero, overflow error 6", ["CS §11.2", "decision F.3"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim d As Double
                On Error Resume Next
                RaiseEvent Dbl(Val("1."))
                RaiseEvent Dbl(Val("5."))
                RaiseEvent Dbl(Val("-.5"))
                RaiseEvent Dbl(Val("."))
                RaiseEvent Dbl(Val("1.5E+"))
                RaiseEvent Dbl(Val("1d2"))
                RaiseEvent Dbl(Val("12e3e4"))
                RaiseEvent Dbl(Val("  12  "))
                RaiseEvent Dbl(Val("1 000"))
                RaiseEvent Dbl(Val("+&H10"))
                RaiseEvent Dbl(Val("&HG"))
                RaiseEvent Dbl(Val("&h1f"))
                RaiseEvent Dbl(Val("&H8000"))
                RaiseEvent Dbl(Val("&H123456789"))
                RaiseEvent Dbl(Val("&O37777777777"))
                RaiseEvent Dbl(Val("&O7777"))
                RaiseEvent Dbl(Val("1e308"))
                RaiseEvent Dbl(Val("1e-400"))
                RaiseEvent Dbl(Val("-1e-400"))
                RaiseEvent Dbl(Val("4.9406564584124654e-324"))
                RaiseEvent Dbl(Val("2.4703282292062328e-324"))
                RaiseEvent Dbl(Val("2.4703282292062327e-324"))
                RaiseEvent Dbl(Val("１２"))
                RaiseEvent Dbl(Val("0x10"))
                RaiseEvent Dbl(Val("1,5"))
                RaiseEvent Dbl(Val("-"))
                RaiseEvent Dbl(Val("--1"))
                RaiseEvent Dbl(Val("1e+"))
                RaiseEvent Dbl(Val("1" & vbCrLf & "2"))
                d = Val("&O777777777777"): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                d = Val("1e309"): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                d = Val("-1.8e308"): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                d = Val("&O40000000000"): RaiseEvent Lng(Err.Number): Err.Clear '@e4
                d = CDbl("1e400"): RaiseEvent Lng(Err.Number): Err.Clear '@e5
                d = CDbl("1."): RaiseEvent Lng(Err.Number): Err.Clear '@e6
                RaiseEvent Dbl(d)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Dbl", D("3ff0000000000000")), R("Dbl", D("4014000000000000")), R("Dbl", D("bfe0000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("3ff8000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("40c7700000000000")), R("Dbl", D("4028000000000000")), R("Dbl", D("408f400000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("403f000000000000")), R("Dbl", D("40e0000000000000")), R("Dbl", D("41b2345678000000")), R("Dbl", D("bff0000000000000")), R("Dbl", D("40affe0000000000")), R("Dbl", D("7fe1ccf385ebc8a0")), R("Dbl", D("0000000000000000")), R("Dbl", D("8000000000000000")), R("Dbl", D("0000000000000001")), R("Dbl", D("0000000000000001")), R("Dbl", D("0000000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("4028000000000000")), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(0)), R("Dbl", D("3ff0000000000000"))],
            errors: [Er(6, 34, true), Er(6, 35, true), Er(6, 36, true), Er(6, 37, true), Er(6, 38, true)]);

        Eval("S06-hex-oct", "Hex$ and Oct$ of CLng(n): every integer type, Banker's rounding of fractions, negatives in two's complement, error 6 beyond Long", ["CS §11.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim s As String
                Dim n As Long
                Dim d As Double
                On Error Resume Next
                RaiseEvent Txt(Hex$(CByte(255)))
                RaiseEvent Txt(Hex$(CInt(-1)))
                RaiseEvent Txt(Hex$(-2147483647 - 1))
                RaiseEvent Txt(Oct$(-2147483647 - 1))
                RaiseEvent Txt(Hex$(1.5))
                RaiseEvent Txt(Oct$(7.5))
                RaiseEvent Txt(Hex$(&HABCDEF))
                RaiseEvent Txt(Hex(CSng(255)))
                RaiseEvent Txt(Oct(64))
                RaiseEvent Txt(Hex$(-0.5))
                RaiseEvent Txt(Hex$(2147483647.4))
                s = Hex$(3E+09): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                s = Oct$(-2147483648.6): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                s = Hex$(2147483647.5): RaiseEvent Lng(Err.Number): Err.Clear '@e3
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("FF")), R("Txt", S("FFFFFFFF")), R("Txt", S("80000000")), R("Txt", S("20000000000")), R("Txt", S("2")), R("Txt", S("10")), R("Txt", S("ABCDEF")), R("Txt", S("FF")), R("Txt", S("100")), R("Txt", S("0")), R("Txt", S("7FFFFFFF")), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(6))],
            errors: [Er(6, 18, true), Er(6, 19, true), Er(6, 20, true)]);

        Eval("S06-cstr-single", "CStr of Singles: 7 significant digits, plain from 1E-05 to below 1E+07, scientific otherwise, rounding half to even on the exact value", ["CS §11.3"],
            Src("""
            Version 1.0
            Public Sub Main()
                RaiseEvent Txt(CStr(CSng(0.1)))
                RaiseEvent Txt(CStr(CSng(1/ CSng(3))))
                RaiseEvent Txt(CStr(CSng(2/ CSng(3))))
                RaiseEvent Txt(CStr(CSng(9999999)))
                RaiseEvent Txt(CStr(CSng(9999999.5)))
                RaiseEvent Txt(CStr(CSng(1E+07)))
                RaiseEvent Txt(CStr(CSng(16777216)))
                RaiseEvent Txt(CStr(CSng(1234567.5)))
                RaiseEvent Txt(CStr(CSng(123456.75)))
                RaiseEvent Txt(CStr(CSng(0.0001)))
                RaiseEvent Txt(CStr(CSng(0.00001)))
                RaiseEvent Txt(CStr(CSng(0.000001)))
                RaiseEvent Txt(CStr(CSng(0.00001234567)))
                RaiseEvent Txt(CStr(CSng(3.4028234663852886E+38)))
                RaiseEvent Txt(CStr(CSng(1.401298464324817E-45)))
                RaiseEvent Txt(CStr(CSng(1.1754943508222875E-38)))
                RaiseEvent Txt(CStr(CSng(-2.5)))
                RaiseEvent Txt(CStr(CSng(0.3)))
                RaiseEvent Txt(CStr(CSng(100)))
                RaiseEvent Txt(CStr(CSng(1E-05)))
                RaiseEvent Txt(CStr(CSng(999999.94)))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("0.1")), R("Txt", S("0.3333333")), R("Txt", S("0.6666667")), R("Txt", S("9999999")), R("Txt", S("1E+07")), R("Txt", S("1E+07")), R("Txt", S("1.677722E+07")), R("Txt", S("1234568")), R("Txt", S("123456.8")), R("Txt", S("0.0001")), R("Txt", S("0.00001")), R("Txt", S("1E-06")), R("Txt", S("0.00001234567")), R("Txt", S("3.402823E+38")), R("Txt", S("1.401298E-45")), R("Txt", S("1.175494E-38")), R("Txt", S("-2.5")), R("Txt", S("0.3")), R("Txt", S("100")), R("Txt", S("0.00001")), R("Txt", S("999999.9"))]);

        Eval("S06-cstr-double", "CStr of Doubles: 15 significant digits, plain from 1E-05 to below 1E+15, scientific with at least two exponent digits otherwise", ["CS §11.3"],
            Src("""
            Version 1.0
            Public Sub Main()
                RaiseEvent Txt(CStr(1E+15))
                RaiseEvent Txt(CStr(999999999999999))
                RaiseEvent Txt(CStr(999999999999999.4))
                RaiseEvent Txt(CStr(999999999999999.5))
                RaiseEvent Txt(CStr(1E+14))
                RaiseEvent Txt(CStr(123456789.123456789))
                RaiseEvent Txt(CStr(0.1 + 0.2))
                RaiseEvent Txt(CStr(1 / 3))
                RaiseEvent Txt(CStr(2 / 3))
                RaiseEvent Txt(CStr(1E-05))
                RaiseEvent Txt(CStr(1E-06))
                RaiseEvent Txt(CStr(0.000123456789012345678))
                RaiseEvent Txt(CStr(5E-324))
                RaiseEvent Txt(CStr(1.7976931348623157E+308))
                RaiseEvent Txt(CStr(1E+100))
                RaiseEvent Txt(CStr(1E-100))
                RaiseEvent Txt(CStr(-1E-07))
                RaiseEvent Txt(CStr(100))
                RaiseEvent Txt(CStr(0.5))
                RaiseEvent Txt(CStr(1234567890123456789))
                RaiseEvent Txt(CStr(2 ^ 53))
                RaiseEvent Txt(CStr(1.25E-05))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("1E+15")), R("Txt", S("999999999999999")), R("Txt", S("999999999999999")), R("Txt", S("1E+15")), R("Txt", S("100000000000000")), R("Txt", S("123456789.123457")), R("Txt", S("0.3")), R("Txt", S("0.333333333333333")), R("Txt", S("0.666666666666667")), R("Txt", S("0.00001")), R("Txt", S("1E-06")), R("Txt", S("0.000123456789012346")), R("Txt", S("4.94065645841247E-324")), R("Txt", S("1.79769313486232E+308")), R("Txt", S("1E+100")), R("Txt", S("1E-100")), R("Txt", S("-1E-07")), R("Txt", S("100")), R("Txt", S("0.5")), R("Txt", S("1.23456789012346E+18")), R("Txt", S("9.00719925474099E+15")), R("Txt", S("0.0000125"))]);

        Eval("S06-type-mismatch-13", "Conversion functions given a String that is not a number string raise 13; Booleans and empty strings", ["CS §11.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim s As String
                Dim n As Long
                Dim d As Double
                Dim i As Integer
                Dim t As Boolean
                On Error Resume Next
                i = CInt(""): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                i = CInt(" "): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                n = CLng("1e"): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                d = CDbl("&H"): RaiseEvent Lng(Err.Number): Err.Clear '@e4
                d = CDbl("+&H10"): RaiseEvent Lng(Err.Number): Err.Clear '@e5
                d = CSng("0x10"): RaiseEvent Lng(Err.Number): Err.Clear '@e6
                t = CBool("T"): RaiseEvent Lng(Err.Number): Err.Clear '@e7
                t = CBool("yes"): RaiseEvent Lng(Err.Number): Err.Clear '@e8
                n = CLng("1 2"): RaiseEvent Lng(Err.Number): Err.Clear '@e9
                n = CLng("12abc"): RaiseEvent Lng(Err.Number): Err.Clear '@e10
                i = CByte("-1"): RaiseEvent Lng(Err.Number): Err.Clear '@e11
                t = CBool(" true "): RaiseEvent Lng(Err.Number): Err.Clear '@e12
                d = CDbl("1."): RaiseEvent Lng(Err.Number): Err.Clear '@e13
                d = CDbl("-.5"): RaiseEvent Lng(Err.Number): Err.Clear '@e14
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(13)), R("Lng", L(13)), R("Lng", L(13)), R("Lng", L(13)), R("Lng", L(13)), R("Lng", L(13)), R("Lng", L(13)), R("Lng", L(13)), R("Lng", L(13)), R("Lng", L(13)), R("Lng", L(6)), R("Lng", L(0)), R("Lng", L(0)), R("Lng", L(0))],
            errors: [Er(13, 9, true), Er(13, 10, true), Er(13, 11, true), Er(13, 12, true), Er(13, 13, true), Er(13, 14, true), Er(13, 15, true), Er(13, 16, true), Er(13, 17, true), Er(13, 18, true), Er(6, 19, true)]);
    }
}
