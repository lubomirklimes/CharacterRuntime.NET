using static CharacterRuntime.Conformance.Canonical;

namespace CharacterRuntime.Conformance.Fixtures.Script;

// Expectations written by hand from CharacterScript.md; floating-point values (bit patterns) computed with an independent exact
// reference (rational arithmetic; fdlibm 5.3 compiled from the netlib sources without contraction), never with a CharacterScript
// implementation. Statement positions are (line, ordinal) pairs resolved by ScriptSuite.StatementId.
public static partial class ScriptSuite
{
    /// <summary>S01: lexical structure (CS §3.1, §4, §15.1).</summary>
    static void Lexical()
    {
        ParseFails("S01-invalid-encoding", "Invalid UTF-8 is invalid-encoding (reported where the invalid sequence starts)", ["CS §4.1"],
            Obj(("sourceBase64", B64([0x56, 0x65, 0x72, 0x73, 0x69, 0x6F, 0x6E, 0x20, 0x31, 0x2E, 0x30, 0x0A, 0x50, 0x75, 0x62, 0x6C, 0x69, 0x63, 0x20, 0x53, 0x75, 0x62, 0x20, 0x4D, 0x61, 0x69, 0x6E, 0x28, 0x29, 0x0A, 0x20, 0x20, 0x20, 0x20, 0x52, 0x61, 0x69, 0x73, 0x65, 0x45, 0x76, 0x65, 0x6E, 0x74, 0x20, 0x53, 0x61, 0x79, 0x28, 0x22, 0x61, 0x62, 0xC3, 0x28, 0x22, 0x29, 0x0A, 0x45, 0x6E, 0x64, 0x20, 0x53, 0x75, 0x62, 0x0A, 0x0A, 0x45, 0x76, 0x65, 0x6E, 0x74, 0x20, 0x4F, 0x75, 0x74, 0x28, 0x42, 0x79, 0x56, 0x61, 0x6C, 0x20, 0x56, 0x20, 0x41, 0x73, 0x20, 0x4C, 0x6F, 0x6E, 0x67, 0x29, 0x0A, 0x45, 0x76, 0x65, 0x6E, 0x74, 0x20, 0x53, 0x61, 0x79, 0x28, 0x42, 0x79, 0x56, 0x61, 0x6C, 0x20, 0x56, 0x20, 0x41, 0x73, 0x20, 0x53, 0x74, 0x72, 0x69, 0x6E, 0x67, 0x29]))),
            [PDiag("invalid-encoding", 3, 23)]);

        ParseFails("S01-invalid-character", "Outside strings and comments only ASCII is allowed; non-ASCII in strings and comments is fine", ["CS §4.1", "CS §4.2", "CS §16.3"],
            Obj(("source", Src("""
            Version 1.0
            Public Sub Main()
                RaiseEvent Say("× é 😀") ' × é 😀
                RaiseEvent Out(2 × 3)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """))),
            [PDiag("invalid-character", 4, 22)]);

        ParseFails("S01-line-too-long", "A physical line may have 1,000 bytes (UTF-8 bytes, not characters); 1,001 is line-too-long", ["CS §4.1", "CS §17"],
            Obj(("source", Src("""
            Version 1.0
            Public Sub Main()
                RaiseEvent Say("éééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééabcd")
                RaiseEvent Say("éééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééabcde")
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """))),
            [PDiag("line-too-long", 4, 1)]);

        ParseFails("S01-unsupported-version-zero", "Version 0.x is unsupported-version", ["CS §3.1", "decision G.3"],
            Obj(("source", Src("""
            Version 0.9
            Public Sub Main()
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """))),
            [PDiag("unsupported-version", 1, 9)]);

        ParseFails("S01-identifier-length", "An identifier may have 255 characters; a longer one is unexpected-token", ["CS §4.2", "decision G.5"],
            Obj(("source", Src("""
            Version 1.0
            Public Sub Main()
                Dim Abbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb As Long
                Abbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb = 1
                Dim Abbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb As Long
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """))),
            [PDiag("unexpected-token", 5, 9)]);

        ParseFails("S01-unterminated-string", "A string literal must close on its line", ["CS §4.1", "CS §4.2", "CS §16.3"],
            Obj(("source", Src("""
            Version 1.0
            Public Sub Main()
                RaiseEvent Say("abc)
                RaiseEvent Say("closed")
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """))),
            [PDiag("unterminated-string", 3, 20)]);

        ParseFails("S01-invalid-number", "A floating literal that rounds to infinity is invalid-number; the largest finite one is accepted", ["CS §4.1", "CS §4.2", "CS §16.3"],
            Obj(("source", Src("""
            Version 1.0
            Public Sub Main()
                Dim d As Double
                d = 1.7976931348623157E+308
                d = 1.8E+308
                d = 1E400
                RaiseEvent Out(CLng(d))
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """))),
            [PDiag("invalid-number", 5, 9), PDiag("invalid-number", 6, 9)]);

        ParseFails("S01-type-suffix", "Type suffixes after names and numbers are refused; $ only after the string-function names", ["CS §4.1", "CS §4.2", "CS §16.3"],
            Obj(("source", Src("""
            Version 1.0
            Public Sub Main()
                Dim x As Long
                Dim s As String
                s = Left$("abc", 1) & Mid$("abc", 2) & UCase$(s)
                x = x%
                x = 1&
                x = 2#
                s = s$
                RaiseEvent Out(x)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """))),
            [PDiag("type-suffix", 6, 10), PDiag("type-suffix", 7, 10), PDiag("type-suffix", 8, 10), PDiag("type-suffix", 9, 10)]);

        ParseFails("S01-line-numbers", "A number at the start of a line is unexpected-token (there are no line numbers)", ["CS §4.1", "CS §4.2", "CS §16.3"],
            Obj(("source", Src("""
            Version 1.0
            Public Sub Main()
            10 RaiseEvent Out(1)
                RaiseEvent Out(2)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """))),
            [PDiag("unexpected-token", 3, 1)]);

        ParseFails("S01-missing-version", "The first logical line that is not blank or a comment must be Version", ["CS §3.1", "CS §15.2"],
            Obj(("source", Src("""
            ' a comment
            Public Sub Main()
                RaiseEvent Out(1)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """))),
            [PDiag("missing-version", 2, 1)]);

        ParseFails("S01-unsupported-version-major", "A higher major version is unsupported-version", ["CS §3.1", "decision B.4"],
            Obj(("source", Src("""
            Version 2.0
            Public Sub Main()
                RaiseEvent Out(1)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """))),
            [PDiag("unsupported-version", 1, 9)]);

        ParseFails("S01-unsupported-version-minor", "A higher minor version of the same major is unsupported-version", ["CS §3.1", "decision B.4"],
            Obj(("source", Src("""
            Version 1.1
            Public Sub Main()
                RaiseEvent Out(1)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """))),
            [PDiag("unsupported-version", 1, 9)]);

        ParseFails("S01-version-forms", "The version is written digits.digits: no exponent, no integer form", ["CS §3.1", "decision B.4"],
            Obj(("source", Src("""
            Version 1
            Public Sub Main()
                RaiseEvent Out(1)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """))),
            [PDiag("unexpected-token", 1, 9)]);

        ParseFails("S01-version-exponent", "A version with an exponent is unexpected-token", ["CS §3.1", "decision B.4"],
            Obj(("source", Src("""
            Version 1.0E0
            Public Sub Main()
                RaiseEvent Out(1)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """))),
            [PDiag("unexpected-token", 1, 9)]);

        ParseFails("S01-reserved-word", "Keywords cannot be identifiers (any case)", ["CS §4.3"],
            Obj(("source", Src("""
            Version 1.0
            Public Sub Main()
                Dim Loop As Long
                Dim wend As Long
                RaiseEvent Out(1)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """))),
            [PDiag("reserved-word", 3, 9), PDiag("reserved-word", 4, 9)]);

        ParseFails("S01-not-supported", "Reserved words without a meaning in version 1 give not-supported at the unsupported keyword", ["CS §4.3", "CS §7.2", "decision I.3"],
            Obj(("source", Src("""
            Version 1.0
            Public Sub Main()
                Dim v As Variant
                GoSub Later
                Stop
                RaiseEvent Out(1)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """))),
            [PDiag("not-supported", 3, 14), PDiag("not-supported", 4, 5), PDiag("not-supported", 5, 5)]);

        ParseFails("S01-label-not-alone", "A label must be alone on its line", ["CS §4.2", "CS §15.5"],
            Obj(("source", Src("""
            Version 1.0
            Public Sub Main()
                On Error GoTo Handler
                RaiseEvent Out(1)
            Handler: RaiseEvent Out(2)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """))),
            [PDiag("label-not-alone", 5, 1)]);

        ParseFails("S01-call-parentheses", "Name(a, b) as a statement is call-parentheses (at the parenthesis); Name (a) and Name() are accepted", ["CS §7.3", "CS §15.5", "decision I.3"],
            Obj(("source", Src("""
            Version 1.0
            Public Sub Main()
                One (1)
                None()
                Two(1, 2)
                Call Two(1, 2)
            End Sub

            Private Sub One(ByVal A As Long)
                RaiseEvent Out(A)
            End Sub

            Private Sub None()
                RaiseEvent Out(0)
            End Sub

            Private Sub Two(ByVal A As Long, ByVal B As Long)
                RaiseEvent Out(A + B)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """))),
            [PDiag("call-parentheses", 5, 8)]);

        ParseFails("S01-nested-single-line-if", "A single-line If cannot contain another If", ["CS §15.5"],
            Obj(("source", Src("""
            Version 1.0
            Public Sub Main()
                If True Then If True Then RaiseEvent Out(1)
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """))),
            [PDiag("nested-single-line-if", 3, 18)]);

        ParseFails("S01-block-mismatch", "A block closed by the wrong end", ["CS §15.3"],
            Obj(("source", Src("""
            Version 1.0
            Public Sub Main()
                Dim i As Long
                For i = 1 To 2
                    RaiseEvent Out(i)
                Loop
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """))),
            [PDiag("block-mismatch", 6, 5)]);

        ParseFails("S01-case-is-operators", "Case Is takes = <> < > <= >= only", ["CS §15.3", "decision B.3"],
            Obj(("source", Src("""
            Version 1.0
            Public Sub Main()
                Select Case 1
                Case Is Is 2
                    RaiseEvent Out(1)
                End Select
            End Sub

            Event Out(ByVal V As Long)
            Event Say(ByVal V As String)
            """))),
            [PDiag("unexpected-token", 4, 13)]);

        Eval("S01-literal-types", "Literal types: 32767 Integer, 32768 Long, 2147483648 Double; &H and &O are 32-bit Long", ["CS §4.2", "decision D-15"],
            Src("""
            Version 1.0
            Public Sub Main()
                RaiseEvent Txt(CStr(32767 / CSng(3)))
                RaiseEvent Txt(CStr(32768 / CSng(3)))
                RaiseEvent Txt(CStr(32768 * 32768))
                RaiseEvent Txt(CStr(2147483647 / CSng(3)))
                RaiseEvent Txt(CStr(2147483648 * 2147483648))
                RaiseEvent Lng(&HFFFF)
                RaiseEvent Lng(&HFFFFFFFF)
                RaiseEvent Lng(&H7FFFFFFF)
                RaiseEvent Lng(&h1f)
                RaiseEvent Lng(&O17)
                RaiseEvent Lng(&O37777777777)
                RaiseEvent Txt(CStr(1E3))
                RaiseEvent Txt(CStr(1.5E-3))
                RaiseEvent Txt(CStr(.5))
                RaiseEvent Txt(CStr(2.))
                RaiseEvent Txt(CStr(1e+2))
                RaiseEvent Dbl(0.1)
                RaiseEvent Dbl(9007199254740993)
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
            [R("Txt", S("10922.33")), R("Txt", S("10922.6666666667")), R("Txt", S("1073741824")), R("Txt", S("715827882.333333")), R("Txt", S("4.61168601842739E+18")), R("Lng", L(65535)), R("Lng", L(-1)), R("Lng", L(2147483647)), R("Lng", L(31)), R("Lng", L(15)), R("Lng", L(-1)), R("Txt", S("1000")), R("Txt", S("0.0015")), R("Txt", S("0.5")), R("Txt", S("2")), R("Txt", S("100")), R("Dbl", D("3fb999999999999a")), R("Dbl", D("4340000000000000")), R("Txt", S("-32768"))]);

        Eval("S01-continuation-and-comments", "Line continuation, ' comments, Rem, and a comment that cannot be continued", ["CS §4.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim x As Long
                x = 1 + _
                    2 + _
                  3
                RaiseEvent Lng(x) ' comment _
                x = 10: Rem a comment statement
                Rem another
                RaiseEvent Lng(x)
                RaiseEvent Txt("it's" & "")   ' quote inside a string
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(6)), R("Lng", L(10)), R("Txt", S("it's"))]);

        Eval("S01-strings", "A doubled quote stands for one quote; any scalar value except line ends may appear in a string", ["CS §4.2"],
            "Version 1.0\u000aPublic Sub Main()\u000a    RaiseEvent Txt(\"say \"\"hi\"\"\")\u000a    RaiseEvent Txt(\"\"\"\")\u000a    RaiseEvent Lng(Len(\"\U0001f600é\u0009\"))\u000a    RaiseEvent Txt(\"a\u0009b\")\u000aEnd Sub\u000a\u000aEvent Byt(ByVal V As Byte)\u000aEvent Intg(ByVal V As Integer)\u000aEvent Lng(ByVal V As Long)\u000aEvent Sngl(ByVal V As Single)\u000aEvent Dbl(ByVal V As Double)\u000aEvent Bool(ByVal V As Boolean)\u000aEvent Txt(ByVal V As String)\u000a",
            [R("Txt", S("say \"hi\"")), R("Txt", S("\"")), R("Lng", L(3)), R("Txt", S("a\u0009b"))]);

        Eval("S01-case-insensitive", "Keywords and names are matched ignoring ASCII case", ["CS §4.2", "CS §15.1"],
            Src("""
            Version 1.0
            Public Sub Main()
                DIM Total AS LONG
                total = 5
                TOTAL = Total + 1
                raiseevent Lng(total)
                If total = 6 THEN raiseEvent Txt("six") ELSE RaiseEvent Txt("other")
                CALL Helper(TOTAL)
            End Sub

            PRIVATE SUB helper(BYVAL n AS LONG)
                RaiseEvent Lng(N + 1)
            END SUB

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(6)), R("Txt", S("six")), R("Lng", L(7))]);

        Eval("S01-bom-crlf-version", "A leading byte-order mark, CR LF line ends, comments and blank lines before Version 01.00", ["CS §4.1", "CS §3.1", "decision B.4"],
            "\ufeff' leading comment\u000d\u000a\u000d\u000aVersion 01.00\u000d\u000aPublic Sub Main()\u000d\u000a    RaiseEvent Txt(\"ok\" & vbCrLf)\u000d\u000aEnd Sub\u000d\u000aEvent Txt(ByVal V As String)\u000d\u000a",
            [R("Txt", S("ok\u000d\u000a"))]);
    }
}
