using CharacterRuntime.Script.Execution;
using Xunit;
using static CharacterRuntime.Script.Tests.Execution.ExecutionTestSupport;

namespace CharacterRuntime.Script.Tests.Execution;

/// <summary>Statements, control flow and expressions (CharacterScript.md §6, §7.1, §7.2), observed through <c>RaiseEvent</c>.</summary>
public sealed class StatementTests
{
    [Fact]
    public void ConformanceExample_RoundingAndMod()
    {
        // CF §13.4 example
        var r = EvalMain("""
            Dim N As Long
            N = 2.5
            RaiseEvent Out(CStr(N) & " " & CStr(3.5 \ 1) & " " & CStr(-7 Mod 3) & " " & Str$(5) & " " & CStr(-2 ^ 2))
            """);
        r.Completed();
        Assert.Equal(["2 4 -1  5 -4"], r.Out());
        Assert.Empty(r.Errors);
        Assert.Null(r.Error);
    }

    [Fact]
    public void IfElseIfElse_TakesFirstTrueClause()
    {
        var r = EvalMain("""
            Dim I As Integer
            For I = 1 To 4
                If I = 1 Then
                    RaiseEvent Out("one")
                ElseIf I < 3 Then
                    RaiseEvent Out("two")
                ElseIf I < 4 Then
                    RaiseEvent Out("three")
                Else
                    RaiseEvent Out("other")
                End If
            Next
            If I = 5 Then RaiseEvent Out("five") Else RaiseEvent Out("no")
            """);
        r.Completed();
        Assert.Equal(["one", "two", "three", "other", "five"], r.Out());
    }

    [Fact]
    public void SelectCase_ValuesRangesIsAndElse()
    {
        var r = EvalMain("""
            Dim I As Long
            For I = 0 To 7
                Select Case I
                    Case 0
                        RaiseEvent Out("zero")
                    Case 1, 2
                        RaiseEvent Out("small")
                    Case 3 To 4
                        RaiseEvent Out("range")
                    Case Is >= 6
                        RaiseEvent Out("big")
                    Case Else
                        RaiseEvent Out("else")
                End Select
            Next
            """);
        r.Completed();
        Assert.Equal(["zero", "small", "small", "range", "range", "else", "big", "big"], r.Out());
    }

    [Fact]
    public void SelectCase_SelectorEvaluatedOnceAndItemsUntilMatch()
    {
        // §7.2: e evaluated once, items in order until one matches
        var r = EvalMain("""
            Select Case Count()
                Case Count(), Count()
                    RaiseEvent Out("matched")
                Case Count()
                    RaiseEvent Out("late")
            End Select
            RaiseEvent Out(CStr(N))
            """, "Dim N As Long\nFunction Count() As Long\n    N = N + 1\n    Count = N\nEnd Function\n");
        r.Completed();
        // selector 1; first case items 2, 3 do not match; second case 4 does not match
        Assert.Equal(["4"], r.Out());
    }

    [Fact]
    public void For_FinalValueIsFirstFailingValue_AndNegativeStep()
    {
        var r = EvalMain("""
            Dim I As Integer
            Dim S As String
            For I = 10 To 1 Step -3
                S = S & CStr(I) & ","
            Next I
            RaiseEvent Out(S & CStr(I))
            For I = 5 To 1
                RaiseEvent Out("never")
            Next
            RaiseEvent Out(CStr(I))
            """);
        r.Completed();
        Assert.Equal(["10,7,4,1,-2", "5"], r.Out());
    }

    [Fact]
    public void For_BoundsEvaluatedOnceInOrder()
    {
        var r = EvalMain("""
            Dim I As Long
            Dim Count As Long
            For I = Track(1) To Track(3) Step Track(1)
                Count = Count + 1
            Next
            RaiseEvent Out(Trail & " " & CStr(Count))
            """, "Dim Trail As String\nFunction Track(ByVal V As Long) As Long\n    Trail = Trail & CStr(V)\n    Track = V\nEnd Function\n");
        r.Completed();
        Assert.Equal(["131 3"], r.Out());
    }

    [Fact]
    public void For_ZeroStepIsError5_AndIntegerOverflowIsError6()
    {
        var r = EvalMain("""
            Dim I As Integer
            For I = 1 To 2 Step 0
            Next
            """);
        Assert.Equal("failed", r.Status);
        Assert.Equal(5, r.Error!.Value.Number);

        r = EvalMain("""
            Dim I As Integer
            For I = 32766 To 32767
            Next
            """);
        Assert.Equal("failed", r.Status);
        Assert.Equal(6, r.Error!.Value.Number);
    }

    [Fact]
    public void DoLoops_AllForms()
    {
        var r = EvalMain("""
            Dim I As Long
            Do While I < 3
                I = I + 1
            Loop
            RaiseEvent Out(CStr(I))
            Do
                I = I + 1
            Loop Until I >= 10
            RaiseEvent Out(CStr(I))
            Do Until I = 0
                I = I - 2
            Loop
            RaiseEvent Out(CStr(I))
            Do
                I = I + 1
            Loop While I < 0
            RaiseEvent Out(CStr(I))
            While I < 5
                I = I + 2
            Wend
            RaiseEvent Out(CStr(I))
            Do
                I = I + 1
                If I = 9 Then Exit Do
            Loop
            RaiseEvent Out(CStr(I))
            """);
        r.Completed();
        Assert.Equal(["3", "10", "0", "1", "5", "9"], r.Out());
    }

    [Fact]
    public void ExitFor_LeavesInnermostLoop()
    {
        var r = EvalMain("""
            Dim I As Long, J As Long, S As String
            For I = 1 To 3
                For J = 1 To 3
                    If J = 2 Then Exit For
                    S = S & CStr(I) & CStr(J) & " "
                Next
            Next
            RaiseEvent Out(S)
            """);
        r.Completed();
        Assert.Equal(["11 21 31 "], r.Out());
    }

    [Fact]
    public void With_RecordIsReferenceAndEvaluatedOnce()
    {
        var r = EvalMain("""
            Dim Path(1 To 2) As Waypoint
            With Path(Pick())
                .X = 5
                .Y = .X * 2
            End With
            RaiseEvent Out(CStr(Path(2).X) & " " & CStr(Path(2).Y) & " " & CStr(Picks))
            """, """
            Type Waypoint
                X As Long
                Y As Long
            End Type
            Dim Picks As Long
            Function Pick() As Long
                Picks = Picks + 1
                Pick = 2
            End Function
            """);
        r.Completed();
        Assert.Equal(["5 10 1"], r.Out());
    }

    [Fact]
    public void EvaluationOrder_IndexThenValueThenBoundsCheck()
    {
        // §6.8: an out-of-range target index raises 9 after the right-hand side was evaluated; nothing is written
        var r = EvalMain("""
            Dim A(1 To 1) As Long
            On Error Resume Next
            A(Next1()) = Next1()
            RaiseEvent Out(CStr(Err.Number) & " " & CStr(N) & " " & CStr(A(1)))
            """, "Dim N As Long\nFunction Next1() As Long\n    N = N + 2\n    Next1 = N\nEnd Function\n");
        r.Completed();
        Assert.Equal(["9 4 0"], r.Out());
    }

    [Fact]
    public void Strings_ConcatenationAndBuiltins()
    {
        var r = EvalMain("""
            Dim S As String
            S = "Ahoj"
            S = S & ", " & UCase$("svete") & vbTab
            RaiseEvent Out(S & CStr(Len(S)))
            RaiseEvent Out(Mid$("abcdef", 2, 3) & Left$("xyz", 2) & Right$("xyz", 1))
            """);
        r.Completed();
        Assert.Equal(["Ahoj, SVETE\t12", "bcdxyz"], r.Out());
    }

    [Fact]
    public void UnfoldedConstantExpression_FailsAtRunTime()
    {
        // decision I.5: a foldable expression outside Const and declaration bounds that fails is a run-time error
        var r = EvalMain("""
            Dim X As Integer
            RaiseEvent Out("before")
            X = 32767 + 1
            RaiseEvent Out("after")
            """);
        Assert.Equal("failed", r.Status);
        Assert.Equal(6, r.Error!.Value.Number);
        Assert.Equal(["before"], r.Out());

        r = EvalMain("""
            On Error Resume Next
            RaiseEvent Out(CStr(1 \ 0))
            RaiseEvent Out(CStr(Err.Number))
            """);
        r.Completed();
        Assert.Equal(["11"], r.Out());
    }

    [Fact]
    public void Rnd_IsDeterministicPerSeed_AndRandomizeRestarts()
    {
        const string body = """
            Dim A As Single, B As Single
            A = Rnd
            Randomize 7
            B = Rnd
            Randomize 7
            RaiseEvent Out(CStr(B = Rnd))
            Randomize
            RaiseEvent Out(CStr(A = Rnd))
            """;
        var r1 = EvalMain(body, seed: 42);
        r1.Completed();
        Assert.Equal(["True", "True"], r1.Out());
    }

    [Fact]
    public void Rnd_MatchesGeneratorSequence()
    {
        // §11.5: (u >> 8) / 2^24 of the instance generator seeded with the instance seed
        var generator = new CharacterRuntime.Script.Values.ScriptRandom(5);
        var expected = Enumerable.Range(0, 3).Select(_ => TestHost.Text(generator.NextSingle())).ToList();
        var r = EvalMain("RaiseEvent Out(CStr(Rnd))\nRaiseEvent Out(CStr(Rnd()))\nRaiseEvent Out(CStr(Rnd))", seed: 5);
        r.Completed();
        Assert.Equal(expected, r.Out());
    }

    [Fact]
    public void End_EndsTheInstance()
    {
        var r = EvalMain("RaiseEvent Out(\"a\")\nEnd\nRaiseEvent Out(\"b\")");
        Assert.Equal("ended", r.Status);
        Assert.Equal(["a"], r.Out());
        Assert.Null(r.Error);
    }

    [Fact]
    public void Sleep_AdvancesLogicalClock()
    {
        var r = EvalMain("Sleep 100\nRaiseEvent Out(\"a\")\nSleep 0\nSleep 600000\nRaiseEvent Out(\"b\")");
        r.Completed();
        Assert.Equal(["a", "b"], r.Out());
        r = EvalMain("Sleep 600001");
        Assert.Equal(5, r.Error!.Value.Number);
        r = EvalMain("Sleep -1");
        Assert.Equal(5, r.Error!.Value.Number);
    }
}
