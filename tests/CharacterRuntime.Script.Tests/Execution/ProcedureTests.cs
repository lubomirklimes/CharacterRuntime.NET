using CharacterRuntime.Script.Execution;
using CharacterRuntime.Script.Values;
using Xunit;
using static CharacterRuntime.Script.Tests.Execution.ExecutionTestSupport;

namespace CharacterRuntime.Script.Tests.Execution;

/// <summary>Procedures, functions, parameter passing and recursion (CharacterScript.md §7.3, §7.4).</summary>
public sealed class ProcedureTests
{
    [Fact]
    public void Swap_ByRefDefault_AndParenthesizedArgumentIsTemporary()
    {
        // §7.4 example
        var r = EvalMain("""
            Dim X As Integer, Y As Integer
            X = 1: Y = 2
            Swap X, Y
            RaiseEvent Out(CStr(X) & CStr(Y))
            Swap (X), Y
            RaiseEvent Out(CStr(X) & CStr(Y))
            """, """
            Private Sub Swap(A As Integer, B As Integer)
                Dim T As Integer
                T = A: A = B: B = T
            End Sub
            """);
        r.Completed();
        Assert.Equal(["21", "22"], r.Out());
    }

    [Fact]
    public void ByVal_IsLocalCopy_AndAliasingSeesWritesAtOnce()
    {
        var r = EvalMain("""
            Dim A As Long
            A = 5
            Twice A
            RaiseEvent Out(CStr(A))
            Both A, A
            RaiseEvent Out(CStr(A))
            M = 1
            SeeModule M
            RaiseEvent Out(CStr(M))
            """, """
            Dim M As Long
            Sub Twice(ByVal V As Long)
                V = V * 2
            End Sub
            Sub Both(P As Long, Q As Long)
                P = 10
                Q = Q + P
            End Sub
            Sub SeeModule(P As Long)
                P = 7
                RaiseEvent Out("seen " & CStr(M))
            End Sub
            """);
        r.Completed();
        Assert.Equal(["5", "20", "seen 7", "7"], r.Out());
    }

    [Fact]
    public void ElementAndFieldByRef_PassLocations()
    {
        var r = EvalMain("""
            Dim A(2) As Long
            Dim P As Point
            Bump A(1)
            Bump A(1)
            Bump P.Y
            RaiseEvent Out(CStr(A(0)) & CStr(A(1)) & CStr(P.X) & CStr(P.Y))
            """, """
            Type Point
                X As Long
                Y As Long
            End Type
            Sub Bump(V As Long)
                V = V + 1
            End Sub
            """);
        r.Completed();
        Assert.Equal(["0201"], r.Out());
    }

    [Fact]
    public void ByRefParameterPassesItsLocationOn()
    {
        var r = EvalMain("""
            Dim V As Long
            Outer V
            RaiseEvent Out(CStr(V))
            """, """
            Sub Outer(P As Long)
                Inner P
            End Sub
            Sub Inner(Q As Long)
                Q = 42
            End Sub
            """);
        r.Completed();
        Assert.Equal(["42"], r.Out());
    }

    [Fact]
    public void ObjectByRef_SetNothingClearsCaller()
    {
        var host = new TestHost();
        var (_, e) = Start(OutEvent + """
            Dim C As Character
            Public Sub Main()
                Set C = LoadCharacter("owl")
                Keep C
                RaiseEvent Out(CStr(C Is Nothing))
                Clear C
                RaiseEvent Out(CStr(C Is Nothing))
            End Sub
            Sub Keep(ByVal X As Character)
                Set X = Nothing
            End Sub
            Sub Clear(X As Character)
                Set X = Nothing
            End Sub
            """, host);
        Assert.Equal(ScriptExecutionStatus.Completed, e.Status);
        Assert.Equal(["Out False", "Out True"], host.Out);
    }

    [Fact]
    public void OptionalDefaults_AndNamedArguments()
    {
        var r = EvalMain("""
            Show 1
            Show 1, 2
            Show C:=5, A:=3
            Dim V As Long
            V = 9
            Opt
            Opt V
            RaiseEvent Out(CStr(V))
            """, """
            Sub Show(ByVal A As Long, Optional ByVal B As Long = 20, Optional ByVal C As Long = 30)
                RaiseEvent Out(CStr(A) & " " & CStr(B) & " " & CStr(C))
            End Sub
            Sub Opt(Optional P As Long = 4)
                P = P + 1
                RaiseEvent Out("P " & CStr(P))
            End Sub
            """);
        r.Completed();
        Assert.Equal(["1 20 30", "1 2 30", "3 20 5", "P 5", "P 10", "10"], r.Out());
    }

    [Fact]
    public void NamedArguments_EvaluatedInWrittenOrder()
    {
        var r = EvalMain("""
            Two B:=Track(2), A:=Track(1)
            RaiseEvent Out(Trail)
            """, """
            Dim Trail As String
            Function Track(ByVal V As Long) As Long
                Trail = Trail & CStr(V)
                Track = V
            End Function
            Sub Two(ByVal A As Long, ByVal B As Long)
            End Sub
            """);
        r.Completed();
        Assert.Equal(["21"], r.Out());
    }

    [Fact]
    public void Functions_ResultStartsAtDefault_RecursionAndRecords()
    {
        var r = EvalMain("""
            RaiseEvent Out(CStr(Fact(10)) & " " & CStr(Zero()) & "|" & Blank() & "|")
            Dim P As Point
            P = MakePoint(3, 4)
            RaiseEvent Out(CStr(P.X + P.Y) & " " & CStr(MakePoint(1, 2).Y))
            """, """
            Type Point
                X As Long
                Y As Long
            End Type
            Function Fact(ByVal N As Long) As Long
                If N <= 1 Then
                    Fact = 1
                Else
                    Fact = N * Fact(N - 1)
                End If
            End Function
            Function Zero() As Double
            End Function
            Function Blank() As String
            End Function
            Function MakePoint(ByVal X As Long, ByVal Y As Long) As Point
                MakePoint.X = X
                MakePoint.Y = Y
            End Function
            """);
        r.Completed();
        Assert.Equal(["3628800 0||", "7 2"], r.Out());
    }

    [Fact]
    public void Static_KeepsValueBetweenCalls_ExitSubAndExitFunction()
    {
        var r = EvalMain("""
            Counter
            Counter
            Counter
            RaiseEvent Out(CStr(Early(True)) & CStr(Early(False)))
            """, """
            Sub Counter()
                Static N As Long
                N = N + 1
                RaiseEvent Out(CStr(N))
                Exit Sub
                RaiseEvent Out("never")
            End Sub
            Function Early(ByVal B As Boolean) As Long
                Early = 1
                If B Then Exit Function
                Early = 2
            End Function
            """);
        r.Completed();
        Assert.Equal(["1", "2", "3", "12"], r.Out());
    }

    [Fact]
    public void CallDepth_EntryIsFrameOne_64Frames()
    {
        // §17: 64 frames; the entry is frame 1, so 63 nested calls fit below it (decision F.5)
        const string declarations = """
            Dim Deepest As Long
            Sub Down(ByVal N As Long, ByVal Max As Long)
                Deepest = N
                If N < Max Then Down N + 1, Max
            End Sub
            """;
        var r = EvalMain("Down 2, 64\nRaiseEvent Out(CStr(Deepest))", declarations);
        r.Completed();
        Assert.Equal(["64"], r.Out());

        r = EvalMain("Down 2, 65", declarations);
        Assert.Equal("failed", r.Status);
        Assert.Equal(28, r.Error!.Value.Number);

        r = EvalMain("Down 2, 10", declarations, new ScriptLimits { MaxCallDepth = 9 });
        Assert.Equal(28, r.Error!.Value.Number);
        r = EvalMain("Down 2, 10", declarations, new ScriptLimits { MaxCallDepth = 10 });
        r.Completed();
    }

    [Fact]
    public void InfiniteRecursion_IsError28_AndCatchable()
    {
        var r = EvalMain("""
            On Error Resume Next
            Forever 1
            RaiseEvent Out(CStr(Err.Number) & " " & CStr(Deepest))
            """, """
            Dim Deepest As Long
            Sub Forever(ByVal N As Long)
                Deepest = N
                Forever N + 1
            End Sub
            """);
        r.Completed();
        Assert.Equal(["28 63"], r.Out());
    }

    [Fact]
    public void EntryArguments_PositionalNamedAndConverted()
    {
        const string body = OutEvent + """
            Public Sub Greet(ByVal Name As String, Optional ByVal Times As Integer = 2, Optional Flag As Boolean = False)
                RaiseEvent Out(Name & CStr(Times) & CStr(Flag))
            End Sub
            """;
        var r = Eval(body, entry: "Greet", arguments: [ScriptValue.FromString("A")]);
        r.Completed();
        Assert.Equal(["A2False"], r.Out());
        r = Eval(body, entry: "greet", named: new Dictionary<string, ScriptValue> { ["NAME"] = ScriptValue.FromString("B"), ["times"] = ScriptValue.FromLong(5) });
        Assert.Equal(["B5False"], r.Out());
        r = Eval(body, entry: "Greet", arguments: [ScriptValue.FromString("C"), ScriptValue.FromDouble(2.5)]);
        Assert.Equal(["C2False"], r.Out());

        Assert.Equal(["argument-missing"], Eval(body, entry: "Greet").Refused);
        Assert.Equal(["unknown-entry"], Eval(body).Refused);
        Assert.Equal(["argument-type"], Eval(body, entry: "Greet", arguments: [ScriptValue.FromLong(1)]).Refused);
        Assert.Equal(["argument-type"], Eval(body, entry: "Greet", arguments: [ScriptValue.FromString("x"), ScriptValue.FromLong(40000)]).Refused);
        Assert.Equal(["argument-unknown"], Eval(body, entry: "Greet", arguments: [ScriptValue.FromString("x"), ScriptValue.FromLong(1), ScriptValue.FromBoolean(true), ScriptValue.FromLong(1)]).Refused);
        Assert.Equal(["argument-unknown"], Eval(body, entry: "Greet", arguments: [ScriptValue.FromString("x")], named: new Dictionary<string, ScriptValue> { ["Name"] = ScriptValue.FromString("y") }).Refused);
        Assert.Equal(["argument-missing", "argument-unknown"], Eval(body, entry: "Greet", named: new Dictionary<string, ScriptValue> { ["Other"] = ScriptValue.FromString("y") }).Refused);
    }

    [Fact]
    public void EntryByRefParameter_RefersToCopy()
    {
        const string body = OutEvent + """
            Public Sub Main(N As Long)
                N = N + 1
                RaiseEvent Out(CStr(N))
            End Sub
            """;
        var r = Eval(body, arguments: [ScriptValue.FromLong(1)]);
        r.Completed();
        Assert.Equal(["2"], r.Out());
    }
}
