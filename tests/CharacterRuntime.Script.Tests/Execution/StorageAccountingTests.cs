using CharacterRuntime.Script.Execution;
using CharacterRuntime.Script.Values;
using Xunit;
using static CharacterRuntime.Script.Tests.Execution.ExecutionTestSupport;

namespace CharacterRuntime.Script.Tests.Execution;

/// <summary>The logical storage accounting of CharacterScript.md §17.1 over the whole instance: argument temporaries are allocated when
/// they are made, so pending arguments of nested calls cannot hold copies beyond the limits; every way a call can end releases what it
/// allocated; nested records and arrays count all their cells.</summary>
public sealed class StorageAccountingTests
{
    const string Pair = """
        Type Pair
            A As Long
            B As Long
        End Type
        Dim M As Pair

        """;

    [Fact]
    public void ArgumentTemporariesAreAllocatedWhenTheyAreMade()
    {
        // module 2 cells + Main's local 1 = 3; storageCells 6. A record temporary is allocated before later arguments are evaluated:
        // the second (M) needs 2 more cells (7 > 6), so error 7 is raised there and Mark is never called.
        var r = EvalMain("""
            Dim n As Long
            On Error Resume Next
            n = K((M), (M), Mark(1))
            RaiseEvent Out("a " & CStr(Err.Number)): Err.Clear
            n = K2((M), Mark(2), (M))
            RaiseEvent Out("b " & CStr(Err.Number)): Err.Clear
            J (M)
            RaiseEvent Out("c " & CStr(Err.Number))
            """, Pair + """

            Private Function K(P As Pair, Q As Pair, R As Long) As Long
                K = 1
            End Function
            Private Function K2(P As Pair, R As Long, Q As Pair) As Long
                K2 = 1
            End Function
            Private Function Mark(ByVal V As Long) As Long
                RaiseEvent Out("mark " & CStr(V))
                Mark = V
            End Function
            Private Sub J(P As Pair)
                RaiseEvent Out("j")
            End Sub
            """, new ScriptLimits { MaxStorageCells = 6 });
        r.Completed();
        // b: (M) holds 2 cells (5), then Mark's frame needs 2 (7 > 6); c: nothing leaked, J fits (5)
        Assert.Equal(["a 7", "b 7", "j", "c 0"], r.Out());
    }

    [Fact]
    public void NestedPendingTemporariesCountTowardsTheLimit()
    {
        // each level holds a 400,000-cell copy while the inner call's arguments are evaluated: the third copy exceeds 1,000,000
        var r = EvalMain("""
            Dim n As Long
            On Error Resume Next
            n = K((M), K((M), K((M), 0)))
            RaiseEvent Out(CStr(Err.Number) & " " & CStr(n)): Err.Clear
            n = K((M), 5)
            RaiseEvent Out(CStr(Err.Number) & " " & CStr(n))
            """, """
            Type Big
                A(1 To 400000) As Long
            End Type
            Dim M As Big
            Private Function K(P As Big, ByVal N As Long) As Long
                K = N + 1
            End Function
            """);
        r.Completed();
        Assert.Equal(["7 0", "0 6"], r.Out());
    }

    [Fact]
    public void FailedCallsReleaseTheirTemporaries()
    {
        var host = new TestHost();
        var (instance, execution) = Start(OutEvent + Pair + """
            Public Sub Main()
                On Error Resume Next
                Deep 1, (M)
                RaiseEvent Out(CStr(Err.Number))
                Err.Clear
                Fail (M), (M)
                RaiseEvent Out(CStr(Err.Number))
            End Sub
            Private Sub Deep(ByVal D As Long, P As Pair)
                Deep D + 1, (M)
            End Sub
            Private Sub Fail(P As Pair, Q As Pair)
                Err.Raise 5
            End Sub
            """, host);
        host.Advance(instance, 0);
        Assert.Equal(ScriptExecutionStatus.Completed, execution.Status);
        Assert.Equal(["Out 28", "Out 5"], host.Out);
        // only the module variable is left: every temporary and frame was released (call depth, errors)
        Assert.Equal(2, instance.Account.Cells);
        Assert.Equal(0, instance.Account.StringData);
    }

    [Fact]
    public void CancellationReleasesFramesTemporariesAndLocks()
    {
        var host = new TestHost();
        var (instance, execution) = Start(OutEvent + Pair + """
            Dim A() As String
            Public Sub Main()
                ReDim A(1 To 3)
                A(1) = "abc"
                Hold A(1), (M), "xy" & "z"
            End Sub
            Private Sub Hold(S As String, P As Pair, T As String)
                Dim L(1 To 10) As String
                L(1) = "12345"
                Sleep 1000
            End Sub
            """, host);
        host.Advance(instance, 0);
        Assert.Equal(ScriptExecutionStatus.Running, execution.Status);
        // module 2 + A's 3 cells; Main's frame 0; Hold's temporaries 2 + 1, locals 10; strings "abc", "xyz", "12345"
        Assert.Equal(2 + 3 + 3 + 10, instance.Account.Cells);
        Assert.Equal(3 + 3 + 5, instance.Account.StringData);
        Assert.True(execution.Cancel());
        Assert.Equal(ScriptExecutionStatus.Cancelled, execution.Status);
        Assert.Equal(2 + 3, instance.Account.Cells);
        Assert.Equal(3, instance.Account.StringData);
        // the element reference's lock was released: the array can be resized by the next execution
        var next = instance.Run("Main", null, null, out var refusals);
        Assert.Empty(refusals);
        host.Advance(instance, 0);
        Assert.Equal(ScriptExecutionStatus.Running, next!.Status);
        Assert.Empty(host.Errors);
        instance.Dispose();
        Assert.Equal(0, instance.Account.Cells);
    }

    [Fact]
    public void NestedRecordsAndArraysOfRecordsCountEveryCell()
    {
        // Inner: 1 + 4 = 5 cells; Outer: 5 + 3 × 5 + 1 = 21; Dim w(1 To 2) As Outer: 42 cells; ReDim d(1 To 3) As Outer: 63 cells
        var host = new TestHost();
        var (instance, _) = Start(OutEvent + """
            Type Inner
                X As Long
                Tags(1 To 4) As String
            End Type
            Type Outer
                First As Inner
                Rest(1 To 3) As Inner
                Name As String
            End Type
            Dim W(1 To 2) As Outer
            Dim D() As Outer
            Public Sub Main()
                On Error Resume Next
                W(2).Rest(3).Tags(4) = "abcd"
                ReDim D(1 To 3)
                RaiseEvent Out(CStr(Err.Number))
                ReDim D(1 To 4)
                RaiseEvent Out(CStr(Err.Number) & " " & CStr(UBound(D)))
                D(1) = W(2)
                RaiseEvent Out(D(1).Rest(3).Tags(4))
            End Sub
            """, host, limits: new ScriptLimits { MaxStorageCells = 42 + 63 + 20 });
        host.Advance(instance, 0);
        // the fourth Outer (21 cells) would exceed 125: error 7 and D keeps its 3 elements
        Assert.Equal(["Out 0", "Out 7 3", "Out abcd"], host.Out);
        Assert.Equal(42 + 63, instance.Account.Cells);
        Assert.Equal(8, instance.Account.StringData);
    }

    [Fact]
    public void RepeatedCreateRunDisposeLeavesNothingBehind()
    {
        for (int i = 0; i < 200; i++)
        {
            var host = new TestHost();
            var (instance, execution) = Start(OutEvent + Pair + """
                Public Sub Main()
                    Dim S As String
                    S = String$(1000, "x")
                    M.A = Len(S)
                    Sleep 10
                End Sub
                """, host);
            host.Advance(instance, i % 2 == 0 ? 0 : 20);
            Assert.Equal(i % 2 == 0 ? ScriptExecutionStatus.Running : ScriptExecutionStatus.Completed, execution.Status);
            instance.Dispose();
            Assert.Equal(0, instance.Account.Cells);
            Assert.Equal(0, instance.Account.StringData);
            Assert.True(instance.IsDisposed);
        }
    }
}
