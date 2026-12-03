using static CharacterRuntime.Conformance.Canonical;

namespace CharacterRuntime.Conformance.Fixtures.Script;

// Expectations written by hand from CharacterScript.md, never with a CharacterScript implementation. Statement positions are
// (line, ordinal) pairs resolved by ScriptSuite.StatementId. Line 1 of every source is "Version 1.0".
public static partial class ScriptSuite
{
    const string BasicEvents = "\n" + """

        Event Byt(ByVal V As Byte)
        Event Intg(ByVal V As Integer)
        Event Lng(ByVal V As Long)
        Event Sngl(ByVal V As Single)
        Event Dbl(ByVal V As Double)
        Event Bool(ByVal V As Boolean)
        Event Txt(ByVal V As String)
        """;

    /// <summary>S04: <c>CBool</c> of a String matches "True" / "False" with ASCII case folding only (CS §11.2).</summary>
    static void BasicCBoolAscii()
    {
        // Lines 4-8 are accepted (A-Z/a-z folded; spaces and tabs around the text removed). Lines 10-21 are error 13: each text
        // differs from "true"/"false" by a non-ASCII scalar (Unicode case folding or lookalikes would accept some of them: U+017F
        // LATIN SMALL LETTER LONG S has the simple uppercase mapping "S"), or by a blank that is neither a space nor a tab.
        Eval("S04-basic-cbool-ascii-case", "CBool of a String: \"True\"/\"False\" in any ASCII case; non-ASCII lookalikes (long s, fullwidth, Cyrillic, mathematical letters) and other blanks are error 13", ["CS §11.2"],
            Src("""
            Version 1.0
            Dim t As Boolean
            Public Sub Main()
                RaiseEvent Bool(CBool("TRUE"))
                RaiseEvent Bool(CBool("tRuE"))
                RaiseEvent Bool(CBool("False"))
                RaiseEvent Bool(CBool("fALSE"))
                RaiseEvent Bool(CBool(Chr$(9) & " true" & Chr$(9) & "  "))
                On Error Resume Next
                t = CBool("fal" & Chr$(&H17F) & "e"): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                t = CBool("FAL" & Chr$(&H17F) & "E"): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                t = CBool(Chr$(&HFF34) & "RUE"): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                t = CBool(Chr$(&HFF46) & Chr$(&HFF41) & Chr$(&HFF4C) & Chr$(&HFF53) & Chr$(&HFF45)): RaiseEvent Lng(Err.Number): Err.Clear '@e4
                t = CBool("f" & Chr$(&H430) & "lse"): RaiseEvent Lng(Err.Number): Err.Clear '@e5
                t = CBool("TRU" & Chr$(&H415)): RaiseEvent Lng(Err.Number): Err.Clear '@e6
                t = CBool(Chr$(&H1D42D) & "rue"): RaiseEvent Lng(Err.Number): Err.Clear '@e7
                t = CBool("tr" & Chr$(&H1D1C) & "e"): RaiseEvent Lng(Err.Number): Err.Clear '@e8
                t = CBool(Chr$(&HA0) & "True"): RaiseEvent Lng(Err.Number): Err.Clear '@e9
                t = CBool("True" & Chr$(10)): RaiseEvent Lng(Err.Number): Err.Clear '@e10
                t = CBool("Tr ue"): RaiseEvent Lng(Err.Number): Err.Clear '@e11
                t = CBool("True" & Chr$(0)): RaiseEvent Lng(Err.Number): Err.Clear '@e12
                RaiseEvent Bool(t)
            End Sub
            """ + BasicEvents),
            [R("Bool", T(true)), R("Bool", T(true)), R("Bool", T(false)), R("Bool", T(false)), R("Bool", T(true)),
             .. Enumerable.Repeat(R("Lng", L(13)), 12), R("Bool", T(false))],
            errors: [.. Enumerable.Range(10, 12).Select(line => Er(13, line, true))]);
    }

    /// <summary>S15: work units of string built-ins and concatenation (CS §17, *Work units*), observed through the per-time limit
    /// <c>statementsPerTime</c> (error 1050, not catchable, at the statement whose units exceed the limit). Each case is run at its exact
    /// unit total (completes) and one below it (fails with 1050 at the stated statement). Units: 1 per executed statement and per loop
    /// header re-evaluation; a bulk operation of size n costs ⌊n / 1,024⌋, charged with the next statement; a string built-in call is
    /// ONE operation of n = its result's length + the lengths of all its string arguments, in scalar values; a concatenation is one
    /// operation of n = its result's length.</summary>
    static void BasicStringWorkUnits()
    {
        void Pair(string id, string title, string source, long total, object?[] raised, int failLine)
        {
            string[] rules = ["CS §17", "CS §9.3", "CF §13.1"];
            Eval(id + "-at-limit", title + $" (statementsPerTime {total}: exactly the total, completes)", rules, source, raised,
                limits: Obj(("statementsPerTime", total)));
            Eval(id + "-over-limit", title + $" (statementsPerTime {total - 1}: one unit short, 1050 at the last unit's statement)", rules, source, [],
                errors: [Er(1050, failLine, false)], error: Fail(1050, failLine), limits: Obj(("statementsPerTime", total - 1)));
        }

        // line 5: 1 (Space$: n = 600 + 0 → 0)          line 6: 2 (InStr: n = 0 (Long result) + 600 + 600 = 1,200 → 1, pending)
        // line 7: 3 + 1 = 4. A per-string threshold (each string < 1,024 costs 0) gives 3.
        Pair("S15-basic-work-builtin-argument-sum", "A string built-in is one bulk operation: the lengths of its string arguments are added before ⌊n / 1,024⌋ (two 600-value arguments cost 1 unit)",
            Src("""
            Version 1.0
            Dim s As String
            Dim n As Long
            Public Sub Main()
                s = Space$(600)
                n = InStr(s, s)
                RaiseEvent Lng(n)
            End Sub
            """ + BasicEvents), 4, [R("Lng", L(1))], 7);

        // line 5: 1 (Chr$: 1 → 0; String$: 600 + 1 → 0)  line 6: 2 (Len: 600 scalar values = 1,200 UTF-16 code units → 0)
        // line 7: 3 (concatenation: 1,200 → 1; Len: 1,200 → 1; 2 pending)   line 8: 4 + 2 = 6.
        // Counting UTF-16 code units instead gives 1 at line 6 and 2 + 2 at line 7: 9.
        Pair("S15-basic-work-scalar-lengths", "Bulk sizes of strings are counted in scalar values, not UTF-16 code units; a concatenation used as an argument is counted as itself and again as the argument",
            Src("""
            Version 1.0
            Dim s As String
            Dim n As Long
            Public Sub Main()
                s = String$(600, Chr$(&H1F600))
                n = Len(s)
                n = Len(s & s)
                RaiseEvent Lng(n)
            End Sub
            """ + BasicEvents), 6, [R("Lng", L(1200))], 8);

        // line 5: 1 (Space$: 1,023 → 0)   line 6: 2 (three Len calls of 1,023 → 0 each; adding them first would give ⌊3,069 / 1,024⌋ = 2)
        // line 7: 3 (Len(""): 0; InStr(s, ""): 1,023 + 0 → 0)   line 8: 4 (concatenation: exactly 1,024 → 1, pending)   line 9: 5 + 1 = 6.
        // n = 3 × 1,023 + 0 + 1 (InStr with find = "" gives start) = 3,070.
        Pair("S15-basic-work-per-call-floor", "Each call is its own bulk operation, floored separately (three 1,023-value calls cost 0); empty strings cost 0; a 1,024-value result costs 1",
            Src("""
            Version 1.0
            Dim s As String
            Dim n As Long
            Public Sub Main()
                s = Space$(1023)
                n = Len(s) + Len(s) + Len(s)
                n = n + Len("") + InStr(s, "")
                s = s & " "
                RaiseEvent Lng(n)
            End Sub
            """ + BasicEvents), 6, [R("Lng", L(3070))], 9);

        // line 5: 1 (Space$: 65,536 → 64, pending)   line 6: 2 + 64 = 66 (Left$: 65,536 + 65,536 = 131,072 → 128, pending)
        // line 7: 67 + 128 = 195 (Mid$: 65,535 + 65,536 = 131,071 → 127; concatenation: 65,536 → 64; 191 pending)
        // line 8: 196 + 191 = 387 (Len: 65,536 → 64, pending after the last statement; never checked).
        Pair("S15-basic-work-long-strings", "Strings at the 65,536-value length limit: ⌊n / 1,024⌋ of each operation (131,071 values cost 127 units)",
            Src("""
            Version 1.0
            Dim s As String
            Dim t As String
            Public Sub Main()
                s = Space$(65536)
                t = Left$(s, 65536)
                t = Mid$(t, 2) & "x"
                RaiseEvent Lng(Len(t))
            End Sub
            """ + BasicEvents), 387, [R("Lng", L(65536))], 8);

        // line 4: 1 (Space$(600): 600 → 0; UCase$: 600 + 600 = 1,200 → 1; Len: 600 → 0; 1 pending)
        // line 5: 2 + 1 = 3 (Space$(400): 400 → 0; LCase$: 800 → 0; Space$(700): 700 → 0; concatenation: 1,100 → 1; Len: 1,100 → 1;
        // 2 pending)   line 6: 4 + 2 = 6. n = 600 + 1,100 = 1,700.
        Pair("S15-basic-work-nested-builtins", "Nested built-in calls: each call counts its own result and its argument values (intermediate strings), so UCase$ of 600 values costs 1 unit",
            Src("""
            Version 1.0
            Dim n As Long
            Public Sub Main()
                n = Len(UCase$(Space$(600)))
                n = n + Len(LCase$(Space$(400)) & Space$(700))
                RaiseEvent Lng(n)
            End Sub
            """ + BasicEvents), 6, [R("Lng", L(1700))], 6);

        // line 6: 1 (Space$: 512 → 0)   line 7 (Do While, first evaluation): 2
        // each iteration: line 8 one unit; line 9 one unit (concatenation s & "": 512 → 0; InStr: 512 + 512 = 1,024 → 1, pending); then
        // the header re-evaluation of line 7 one unit + the pending 1: iteration 1: 3, 4, 6; iteration 2: 7, 8, 10; iteration 3: 11, 12,
        // 14 (i = 3 ends the loop)   line 11: 15. n = 3 × 1 = 3. A per-string threshold gives 12.
        const string loop = """
            Version 1.0
            Dim s As String
            Dim i As Long
            Dim n As Long
            Public Sub Main()
                s = Space$(512)
                Do While i < 3
                    i = i + 1
                    n = n + InStr(s, s & "")
                Loop
                RaiseEvent Lng(n)
            End Sub
            """;
        Pair("S15-basic-work-repeated-calls", "A string built-in called in a loop costs its units on every call (512 + 512 values: 1 unit each)",
            Src(loop + BasicEvents), 15, [R("Lng", L(3))], 11);

        // the same script with statementsPerTime 13: the third header re-evaluation reaches 14 (13 + the pending unit of InStr) and fails
        // at the Do statement (line 7). Without the InStr units the totals stay ≤ 12 and the run completes.
        Eval("S15-basic-work-repeated-calls-loop-header", "The bulk unit pending from the last statement of a loop body is charged with the loop header re-evaluation, where 1050 is raised (statementsPerTime 13)",
            ["CS §17", "CS §9.3", "CF §13.1"], Src(loop + BasicEvents), [], errors: [Er(1050, 7, false)], error: Fail(1050, 7),
            limits: Obj(("statementsPerTime", 13L)));
    }
}
