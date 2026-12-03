using CharacterRuntime.Script.Execution;
using CharacterRuntime.Script.Values;
using Xunit;
using static CharacterRuntime.Script.Tests.Execution.ExecutionTestSupport;

namespace CharacterRuntime.Script.Tests.Execution;

/// <summary>Arrays, records and the storage accounting (CharacterScript.md §5.2, §5.3, §17.1).</summary>
public sealed class StorageTests
{
    const string Waypoint = """
        Type Waypoint
            X As Long
            Y As Long
            Name As String
        End Type
        """;

    [Fact]
    public void ReDim_DefaultLowerBoundZero_Multidimensional_LBoundUBound()
    {
        var r = EvalMain("""
            Dim A() As Long
            ReDim A(3)
            RaiseEvent Out(CStr(LBound(A)) & " " & CStr(UBound(A)))
            ReDim A(1 To 2, -1 To 4)
            A(2, 4) = 7
            RaiseEvent Out(CStr(UBound(A, 1)) & " " & CStr(LBound(A, 2)) & " " & CStr(UBound(A, 2)) & " " & CStr(A(2, 4)))
            On Error Resume Next
            RaiseEvent Out(CStr(UBound(A, 3)))
            RaiseEvent Out(CStr(Err.Number))
            """);
        r.Completed();
        Assert.Equal(["0 3", "2 -1 4 7", "9"], r.Out());
    }

    [Fact]
    public void ReDim_MoreThanEightDimensions_IsError9_ArrayUnchanged()
    {
        // decision I.6: run-time error 9
        var r = EvalMain("""
            Dim A() As Long
            ReDim A(2)
            A(1) = 4
            On Error Resume Next
            ReDim A(1, 1, 1, 1, 1, 1, 1, 1, 1)
            RaiseEvent Out(CStr(Err.Number) & " " & CStr(UBound(A)) & " " & CStr(A(1)))
            Err.Clear
            ReDim A(1, 1, 1, 1, 1, 1, 1, 1)
            RaiseEvent Out(CStr(Err.Number))
            """);
        r.Completed();
        Assert.Equal(["9 2 4", "0"], r.Out());
    }

    [Fact]
    public void ReDim_OrderOfChecks_BoundsThen9Then7()
    {
        var r = EvalMain("""
            Dim A() As Long
            On Error Resume Next
            ReDim A(5 To 4)
            RaiseEvent Out(CStr(Err.Number)): Err.Clear
            ReDim A(1000000)
            RaiseEvent Out(CStr(Err.Number)): Err.Clear
            ReDim A(999999)
            RaiseEvent Out(CStr(Err.Number) & " " & CStr(UBound(A))): Err.Clear
            ReDim A(1 To 70000, 1 To 70000)
            RaiseEvent Out(CStr(Err.Number) & " " & CStr(UBound(A))): Err.Clear
            ReDim A(CInt(40000))
            RaiseEvent Out(CStr(Err.Number) & " " & CStr(UBound(A))): Err.Clear
            """);
        r.Completed();
        // per-array limit 1,000,000 elements (overflow-free product); the bound expression's own error 6 comes first
        Assert.Equal(["9", "7", "0 999999", "7 999999", "6 999999"], r.Out());
    }

    [Fact]
    public void ReDimPreserve_KeepsCommonTuples_OnlyLastUpperMayChange()
    {
        var r = EvalMain("""
            Dim A() As Long, I As Long, J As Long, S As String
            ReDim A(1 To 2, 1 To 3)
            For I = 1 To 2
                For J = 1 To 3
                    A(I, J) = I * 10 + J
                Next
            Next
            ReDim Preserve A(1 To 2, 1 To 4)
            For I = 1 To 2
                For J = 1 To 4
                    S = S & CStr(A(I, J)) & " "
                Next
            Next
            RaiseEvent Out(S)
            ReDim Preserve A(1 To 2, 1 To 1)
            RaiseEvent Out(CStr(A(1, 1)) & " " & CStr(A(2, 1)) & " " & CStr(UBound(A, 2)))
            On Error Resume Next
            ReDim Preserve A(1 To 3, 1 To 1)
            RaiseEvent Out(CStr(Err.Number) & " " & CStr(UBound(A, 1))): Err.Clear
            ReDim Preserve A(0 To 2, 1 To 1)
            RaiseEvent Out(CStr(Err.Number)): Err.Clear
            ReDim Preserve A(1 To 5)
            RaiseEvent Out(CStr(Err.Number)): Err.Clear
            Dim B() As String
            ReDim Preserve B(2)
            B(2) = "x"
            RaiseEvent Out(B(2) & CStr(UBound(B)))
            """);
        r.Completed();
        Assert.Equal(["11 12 13 0 21 22 23 0 ", "11 21 1", "9 2", "9", "9", "x2"], r.Out());
    }

    [Fact]
    public void Erase_FixedResetsDynamicReleases()
    {
        var r = EvalMain("""
            Dim F(1 To 2) As String, D() As Long
            F(1) = "a"
            ReDim D(4)
            Erase F, D
            RaiseEvent Out("[" & F(1) & "]" & CStr(UBound(F)))
            On Error Resume Next
            RaiseEvent Out(CStr(UBound(D)))
            RaiseEvent Out(CStr(Err.Number))
            """);
        r.Completed();
        Assert.Equal(["[]2", "9"], r.Out());
    }

    [Fact]
    public void ArrayAssignment_CopiesElements()
    {
        var r = EvalMain("""
            Dim A() As Long, B() As Long, F(1 To 3) As Long
            F(1) = 1: F(3) = 3
            A = F
            F(1) = 100
            RaiseEvent Out(CStr(LBound(A)) & " " & CStr(UBound(A)) & " " & CStr(A(1)) & " " & CStr(A(3)))
            A = B
            On Error Resume Next
            RaiseEvent Out(CStr(UBound(A)))
            RaiseEvent Out(CStr(Err.Number))
            """);
        r.Completed();
        Assert.Equal(["1 3 1 3", "9"], r.Out());
    }

    [Fact]
    public void ArrayParameters_ByReference_FixedArrayParameterReDimIs10()
    {
        var r = EvalMain("""
            Dim D() As Long, F(2) As Long
            Fill D
            RaiseEvent Out(CStr(UBound(D)) & " " & CStr(D(1)))
            On Error Resume Next
            Fill F
            RaiseEvent Out(CStr(Err.Number) & " " & CStr(UBound(F)))
            Err.Clear
            Clear F
            RaiseEvent Out(CStr(Err.Number))
            """, """
            Sub Fill(V() As Long)
                ReDim V(1 To 5)
                V(1) = 8
            End Sub
            Sub Clear(V() As Long)
                Erase V
            End Sub
            """);
        r.Completed();
        Assert.Equal(["5 8", "10 2", "10"], r.Out());
    }

    [Fact]
    public void Locking_ModuleArray_Error10AndUnchanged()
    {
        var r = EvalMain("""
            ReDim A(1 To 3)
            A(2) = 5
            Hold A(2)
            ReDim A(1)
            RaiseEvent Out(CStr(UBound(A)))
            """, """
            Dim A() As Long
            Sub Hold(E As Long)
                Dim B() As Long
                On Error Resume Next
                ReDim A(9)
                RaiseEvent Out(CStr(Err.Number))
                Err.Clear
                Erase A
                RaiseEvent Out(CStr(Err.Number))
                Err.Clear
                A = B
                RaiseEvent Out(CStr(Err.Number) & " " & CStr(UBound(A)) & " " & CStr(E))
            End Sub
            """);
        r.Completed();
        Assert.Equal(["10", "10", "10 3 5", "1"], r.Out());
    }

    [Fact]
    public void Records_CopyByValue_NestedAndArraysOfRecords()
    {
        var r = EvalMain("""
            Dim P As Waypoint, Q As Waypoint
            Dim Trip As Route
            Dim Path(1 To 2) As Waypoint
            P.X = 1: P.Name = "p"
            Q = P
            Q.X = 2
            Path(1) = Q
            Path(1).Name = "first"
            Trip.Start = Path(1)
            Trip.Stops(2).Y = 9
            RaiseEvent Out(CStr(P.X) & P.Name & " " & CStr(Q.X) & Q.Name & " " & CStr(Path(1).X) & Path(1).Name & " " & Trip.Start.Name & CStr(Trip.Stops(2).Y))
            """, Waypoint + """

            Type Route
                Start As Waypoint
                Stops(1 To 3) As Waypoint
            End Type
            """);
        r.Completed();
        Assert.Equal(["1p 2p 2first first9"], r.Out());
    }

    [Fact]
    public void Storage_ExampleCellsAndFrames()
    {
        // §17.1 example: Dim path(1 To 20) As Waypoint occupies 20 × 3 = 60 cells
        var host = new TestHost();
        var instance = Instance(Waypoint + """

            Dim Path(1 To 20) As Waypoint
            Dim Names() As String
            Public Sub Main()
                ReDim Names(1 To 1000)
                Names(1) = "abc"
                Sleep 10
                Inner "xy"
                Erase Names
            End Sub
            Sub Inner(ByVal S As String)
                Dim L(1 To 5) As Long
                Sleep 10
            End Sub
            """, host);
        Assert.Equal(60, instance.Account.Cells);
        instance.Run("Main", null, null, out _);
        host.Advance(instance, 0);
        Assert.Equal(60 + 1000, instance.Account.Cells);
        Assert.Equal(3, instance.Account.StringData);
        host.Advance(instance, 10);
        // Inner's frame: S (1) + L (5); "xy" is string data
        Assert.Equal(60 + 1000 + 6, instance.Account.Cells);
        Assert.Equal(5, instance.Account.StringData);
        host.Advance(instance, 20);
        Assert.Equal(60, instance.Account.Cells);
        Assert.Equal(0, instance.Account.StringData);
        Assert.True(instance.IsIdle);
    }

    [Fact]
    public void Storage_LimitError7_ChangesNothing()
    {
        var r = EvalMain("""
            Dim A() As Long
            ReDim A(1 To 10)
            On Error Resume Next
            ReDim A(1 To 100)
            RaiseEvent Out(CStr(Err.Number) & " " & CStr(UBound(A))): Err.Clear
            Big
            RaiseEvent Out(CStr(Err.Number)): Err.Clear
            ReDim A(1 To 40)
            RaiseEvent Out(CStr(Err.Number) & " " & CStr(UBound(A))): Err.Clear
            """, """
            Sub Big()
                Dim L(1 To 60) As Long
                RaiseEvent Out("never")
            End Sub
            """, new ScriptLimits { MaxStorageCells = 50 });
        r.Completed();
        Assert.Equal(["7 10", "7", "0 40"], r.Out());
    }

    [Fact]
    public void Storage_StringData_Error7_CellKeepsOldValue()
    {
        var r = EvalMain("""
            Dim S As String, T As String
            S = String$(60, "a")
            On Error Resume Next
            T = String$(50, "b")
            RaiseEvent Out(CStr(Err.Number) & " " & CStr(Len(T))): Err.Clear
            S = "short"
            T = String$(50, "b")
            RaiseEvent Out(CStr(Err.Number) & " " & CStr(Len(T)))
            """, limits: new ScriptLimits { MaxStringData = 100 });
        r.Completed();
        Assert.Equal(["7 0", "0 50"], r.Out());
    }

    [Fact]
    public void Storage_ManyFramesAccounted_RecursionHitsError7()
    {
        // every frame allocates its locals: 30 frames × 10 cells exceed 200 cells
        var r = EvalMain("""
            On Error Resume Next
            Deep 1
            RaiseEvent Out(CStr(Err.Number) & " " & CStr(Deepest))
            """, """
            Dim Deepest As Long
            Sub Deep(ByVal N As Long)
                Dim L(1 To 9) As Long
                Deepest = N
                Deep N + 1
            End Sub
            """, new ScriptLimits { MaxStorageCells = 200 });
        r.Completed();
        // module: 1 cell; Main frame 0 cells; each Deep frame 1 + 9 = 10 cells: 19 frames fit (191 cells)
        Assert.Equal(["7 19"], r.Out());
    }

    [Fact]
    public void CreateInstance_LoweredStorageLimit_IsLimitExceeded_EntryFrameError7()
    {
        var program = Program("Dim A(99) As Long\nPublic Sub Main()\nEnd Sub\n");
        Assert.Null(ScriptInstance.Create(program, new TestHost(), 0, new ScriptLimits { MaxStorageCells = 99 }, out var refusals));
        Assert.Equal(["limit-exceeded"], refusals);
        Assert.NotNull(ScriptInstance.Create(program, new TestHost(), 0, new ScriptLimits { MaxStorageCells = 100 }, out _));

        var r = Eval("Public Sub Main()\n    Dim L(1 To 20) As Long\nEnd Sub\n", new ScriptLimits { MaxStorageCells = 10 });
        Assert.Equal("failed", r.Status);
        Assert.Equal((7, -1), r.Error);
    }

    [Fact]
    public void CreateInstance_RefusesNonExecutableProgram()
    {
        var parsed = CharacterScript.Parse("Version 1.0\nPublic Sub Main()\n    X = 1\nEnd Sub\n");
        var program = CharacterScript.Bind(parsed.Tree!, null, out _);
        Assert.Throws<ArgumentException>(() => ScriptInstance.Create(program, new TestHost(), 0, null, out _));
    }

    [Fact]
    public void StringLength_LoweredLimitIsError14()
    {
        var r = EvalMain("""
            Dim S As String
            On Error Resume Next
            S = String$(10, "a") & "b"
            RaiseEvent Out(CStr(Err.Number) & " " & CStr(Len(S)))
            """, limits: new ScriptLimits { MaxStringLength = 10 });
        r.Completed();
        Assert.Equal(["14 0"], r.Out());
    }

    [Fact]
    public void StringGrowth_HitsError14AtDefaultLimit()
    {
        var r = EvalMain("""
            Dim S As String
            S = "x"
            On Error GoTo Full
            Do
                S = S & S
            Loop
            Full:
            RaiseEvent Out(CStr(Err.Number) & " " & CStr(Len(S)))
            """);
        r.Completed();
        Assert.Equal(["14 65536"], r.Out());
    }
}
