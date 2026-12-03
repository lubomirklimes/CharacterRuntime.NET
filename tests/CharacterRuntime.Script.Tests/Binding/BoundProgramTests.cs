using CharacterRuntime.Script.Binding;
using CharacterRuntime.Script.Syntax;
using CharacterRuntime.Script.Tests.Syntax;
using CharacterRuntime.Script.Values;
using Xunit;
using static CharacterRuntime.Script.Tests.Binding.BindingTestSupport;

namespace CharacterRuntime.Script.Tests.Binding;

/// <summary>The bound tree: statement forms, storage layout, arguments, labels, analyses and facts.</summary>
public sealed class BoundProgramTests
{
    const string Decls = """
        Type Point
            X As Double
            Y As Double
        End Type
        Dim Owl As Character
        Dim WithEvents Editor As CodeEditor
        Dim Values() As Long
        Dim Path(1 To 3) As Point
        Event Done(ByVal Score As Long)
        Sub Bump(N As Long)
            N = N + 1
        End Sub
        """;

    public static TheoryData<string, Type> Forms => new()
    {
        { "Dim N As Long\nN = 1", typeof(BoundAssignment) },
        { "Dim N As Long\nLet N = 1", typeof(BoundAssignment) },
        { "Path(1).X = 2", typeof(BoundAssignment) },
        { "Dim P As Point\nP = Path(2)", typeof(BoundAssignment) },
        { "Dim A() As Long\nA = Values", typeof(BoundAssignment) },
        { "Set Owl = LoadCharacter(\"owl\")", typeof(BoundSet) },
        { "Set Editor = HostObject(\"editor\")", typeof(BoundSet) },
        { "Owl.Left = 10", typeof(BoundPropertyAssignment) },
        { "Editor.ReadOnly = True", typeof(BoundPropertyAssignment) },
        { "Owl.Play \"Wave\", Interrupt:=True", typeof(BoundCallStatement) },
        { "Call Owl.Play(\"Wave\")", typeof(BoundCallStatement) },
        { "Dim N As Long\nBump N", typeof(BoundCallStatement) },
        { "Randomize 7", typeof(BoundCallStatement) },
        { "Err.Raise 5", typeof(BoundCallStatement) },
        { "Err.Clear", typeof(BoundCallStatement) },
        { "Editor.HighlightLine 3", typeof(BoundCallStatement) },
        { "If True Then Sleep 1 Else Sleep 2", typeof(BoundIf) },
        { "If True Then\nSleep 1\nElseIf False Then\nSleep 2\nElse\nSleep 3\nEnd If", typeof(BoundIf) },
        { "Select Case 3\nCase 1, 2 To 4, Is > 5\nSleep 1\nCase Else\nSleep 2\nEnd Select", typeof(BoundSelect) },
        { "Dim I As Integer\nFor I = 1 To 3 Step 2\nNext I", typeof(BoundFor) },
        { "Do While False\nLoop", typeof(BoundDo) },
        { "Do\nLoop Until True", typeof(BoundDo) },
        { "While False\nWend", typeof(BoundDo) },
        { "With Owl\n.Show\nEnd With", typeof(BoundWith) },
        { "Parallel Any\nBranch\nSleep 1\nBranch\nWait For Editor.RunFinished\nEnd Parallel", typeof(BoundParallel) },
        { "ReDim Preserve Values(1 To 5)", typeof(BoundReDim) },
        { "Erase Values, Path", typeof(BoundErase) },
        { "Exit Sub", typeof(BoundExit) },
        { "On Error Resume Next", typeof(BoundOnError) },
        { "On Error GoTo 0", typeof(BoundOnError) },
        { "RaiseEvent Done(42)", typeof(BoundRaiseEvent) },
        { "Sleep 100", typeof(BoundSleep) },
        { "Dim B As Boolean\nWait For Editor.RunFinished(B)", typeof(BoundWaitFor) },
        { "Unload Owl", typeof(BoundUnload) },
        { "DoEvents", typeof(BoundDoEvents) },
        { "End", typeof(BoundEnd) },
    };

    [Theory, MemberData(nameof(Forms))]
    public void StatementForms(string statements, Type expected)
    {
        var parsed = SyntaxTestSupport.Parse(Decls + "\nPublic Sub Main()\n" + statements + "\nEnd Sub\n");
        var program = CharacterScript.Bind(parsed.Tree!, ExampleEnvironment, out var diagnostics);
        Assert.DoesNotContain(diagnostics, d => d.IsError);
        Assert.IsType(expected, program.Entry("Main")!.Body!.Statements[^1]);
    }

    [Fact]
    public void StatementsById()
    {
        var program = Program("Public Sub Main()\nDim N As Long\nIf N = 1 Then\nN = 2\nElse\nN = 3\nEnd If\nEnd Sub\n");
        var main = program.Entry("Main")!;
        var @if = (BoundIf)main.Body!.Statements[0];
        int dimId = main.Declaration.Body[0].StatementId;
        Assert.False(program.StatementsById.ContainsKey(dimId));
        Assert.Same(@if, program.StatementsById[@if.Id]);
        Assert.Same(@if, program.StatementsById[@if.Id + 2]);   // the Else clause maps to its block
        Assert.Same(@if.Clauses[0].Body.Statements[0], program.StatementsById[@if.Id + 1]);
    }

    [Fact]
    public void FrameLayoutAndStorage()
    {
        var program = Program("""
            Dim A As Long
            Dim B(1 To 10) As Double
            Type P
                X As Long
                C(1 To 4) As Long
            End Type
            Function F(ByVal X As Long, Y As Long, Z() As Long, Optional ByVal W As Integer = 3) As Long
                Dim L As Long
                Dim Q As P
                Static S As String
                Dim D() As Long
                F = X + Y + W + L + Q.X + Len(S) + UBound(Z) + UBound(D)
            End Function
            Public Sub Main()
                Dim Z() As Long
                ReDim Z(1)
                A = F(1, A, Z) + B(1)
            End Sub
            """);
        var f = program.Procedures.Single(p => p.Name == "F");
        Assert.Equal(["X", "Y", "Z", "W", "F", "L", "Q", "D"], f.FrameSlots.Select(v => v.Name));
        Assert.Equal(Enumerable.Range(0, 8), f.FrameSlots.Select(v => v.Slot));
        Assert.Equal([ParameterPassing.ByVal, ParameterPassing.ByRef, ParameterPassing.Array, ParameterPassing.ByVal], f.Parameters.Select(v => v.Passing));
        Assert.Equal(3, f.Parameters[3].Default!.Value.AsInteger);
        Assert.Equal(ScriptScalarType.Integer, f.Parameters[3].Default!.Value.Type);
        Assert.Equal(1 + 1 + 1 + 1 + 5, f.FrameCells);     // X, W, F, L, Q (1 + 4 cells); Y and Z are references; D has no storage
        Assert.Equal(["S"], f.Statics.Select(v => v.Name));
        Assert.Equal(0, f.Statics[0].Slot);
        Assert.Equal([0, 1], program.ModuleVariables.Select(v => v.Slot));
        Assert.Equal(1 + 10 + 1, program.ModuleCells);
        Assert.Equal(5, program.Records[0].CellCount);
        var sum = (BoundBinary)((BoundConversion)((BoundAssignment)program.Entry("Main")!.Body!.Statements[1]).Value).Operand;
        var call = (BoundProcedureCall)((BoundConversion)sum.Left).Operand;
        Assert.Equal([ArgumentKind.Value, ArgumentKind.Reference, ArgumentKind.Array, ArgumentKind.Default], call.Arguments.Select(a => a.Kind));
        Assert.Equal(3, call.Arguments[3].Default!.Value.AsInteger);
        Assert.Equal([0, 1, 2], call.EvaluationOrder);
    }

    [Fact]
    public void ByRefArguments()
    {
        var program = Program("""
            Type P
                X As Long
            End Type
            Sub Swap(A As Long, B As Long)
                Dim T As Long
                T = A: A = B: B = T
            End Sub
            Sub Show(ByVal A As Long, B As Long)
                Dim C As Long
                C = A + B
            End Sub
            Public Sub Main()
                Dim X As Long, Y As Long, I As Integer, V(3) As Long, Q As P
                Swap X, (Y)
                Call Swap(V(1), Q.X)
                Swap I, Y
                Swap X + 1, 3
                Show B:=X, A:=I
            End Sub
            """.Replace("Swap I, Y", "Swap (I), Y"));
        var main = program.Entry("Main")!.Body!.Statements;
        static BoundProcedureCall Call(BoundStatement s) => (BoundProcedureCall)((BoundCallStatement)s).Call;
        Assert.Equal([ArgumentKind.Reference, ArgumentKind.Temporary], Call(main[0]).Arguments.Select(a => a.Kind));
        var second = Call(main[1]);
        Assert.IsType<BoundElementReference>(second.Arguments[0].Value);
        Assert.IsType<BoundFieldReference>(second.Arguments[1].Value);
        Assert.Equal(ScriptScalarType.Long, ((ScalarType)Call(main[2]).Arguments[0].Value!.Type).Scalar);
        Assert.Equal([ArgumentKind.Temporary, ArgumentKind.Temporary], Call(main[3]).Arguments.Select(a => a.Kind));
        var named = Call(main[4]);
        Assert.Equal([1, 0], named.EvaluationOrder);
        Assert.Equal([ArgumentKind.Value, ArgumentKind.Reference], named.Arguments.Select(a => a.Kind));
        var swap = program.Procedures.Single(p => p.Name == "Swap");
        Assert.Equal([true, true], swap.MayWriteParameter);
        Assert.Equal([false, false], program.Procedures.Single(p => p.Name == "Show").MayWriteParameter);
    }

    [Fact]
    public void MayWriteThroughCallsAndGlobals()
    {
        var program = Program("""
            Dim Total As Long
            Sub Inner(A As Long, B As Long)
                Total = A
                B = 1
            End Sub
            Sub Outer(X As Long, Y As Long)
                Inner X, Y
            End Sub
            Sub Rec(N As Long)
                If N > 0 Then Rec N
            End Sub
            Public Sub Main()
                Dim P As Long, Q As Long
                Outer P, Q
                Rec P
            End Sub
            """);
        var outer = program.Procedures.Single(p => p.Name == "Outer");
        Assert.Equal([false, true], outer.MayWriteParameter);
        Assert.Equal(["Total"], outer.MayWriteGlobals.Select(v => v.Name));
        Assert.Equal([false], program.Procedures.Single(p => p.Name == "Rec").MayWriteParameter);
    }

    [Fact]
    public void ParallelWriteSetsForTheRuntimeAliasCheck()
    {
        var program = Program("""
            Dim Total As Long
            Sub Fill(A() As Long)
                A(0) = 1
            End Sub
            Sub Work(R As Long, A() As Long)
                Parallel
                Branch
                    R = 1
                Branch
                    Fill A
                    Total = 2
                End Parallel
            End Sub
            Public Sub Main()
                Dim X As Long, B(2) As Long
                Work X, B
            End Sub
            """);
        var work = program.Procedures.Single(p => p.Name == "Work");
        var parallel = (BoundParallel)work.Body!.Statements[0];
        Assert.False(parallel.IsAny);
        Assert.Equal(["R"], parallel.Branches[0].WriteSet.Select(v => v.Name));
        Assert.Equal(["A", "Total"], parallel.Branches[1].WriteSet.Select(v => v.Name).Order());
        Assert.True(parallel.Branches[0].WriteSet[0].IsReference);
    }

    // The program of LabelsResolveToTheirScope with an Exit Sub inside the Branch: whatever the source's line ends, it is invalid-exit
    // (CharacterScript.md §7.2, §9.4) at the Exit Sub, and nothing else is reported.
    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void ExitSubInsideABranchIsRefusedWithEitherLineEnd(string lineEnd)
    {
        string[] lines =
        [
            "Public Sub Main()", "On Error GoTo Failed", "Parallel", "Branch", "On Error GoTo Inner", "Sleep 2", "Exit Sub",
            "Inner:", "Resume Next", "Branch", "Sleep 3", "End Parallel", "Exit Sub", "Failed:", "Resume Done", "Done:", "End Sub",
        ];
        var diagnostics = Diagnostics(string.Join(lineEnd, lines) + lineEnd);
        var exit = Assert.Single(diagnostics);
        Assert.Equal("invalid-exit", exit.Code);
        Assert.Equal(8, exit.Span.StartLine);   // after the version line the test support adds
    }

    [Fact]
    public void LabelsResolveToTheirScope()
    {
        var program = Program("""
            Public Sub Main()
                On Error GoTo Failed
                Sleep 1
                Parallel
                Branch
                    On Error GoTo Inner
                    Sleep 2
                    Sleep 4
            Inner:
                    Resume Next
                Branch
                    Sleep 3
                End Parallel
                Exit Sub
            Failed:
                Resume Done
            Done:
            End Sub
            """);
        var body = program.Entry("Main")!.Body!;
        var onError = (BoundOnError)body.Statements[0];
        Assert.Same(body, onError.Label!.Block);
        Assert.Equal(4, onError.Label.Index);
        var branch = ((BoundParallel)body.Statements[2]).Branches[0];
        var inner = (BoundOnError)branch.Body.Statements[0];
        Assert.Same(branch.Body, inner.Label!.Block);
        Assert.Equal(3, inner.Label.Index);
        var resume = (BoundResume)body.Statements[4];
        Assert.Equal(5, resume.Label!.Index);
        Assert.Equal(5, body.Statements.Count);
    }

    [Fact]
    public void WithHoldsObjectsByValueAndRecordsByReference()
    {
        var program = Program("""
            Type P
                X As Double
            End Type
            Dim Owl As Character
            Public Sub Main()
                Dim Q(2) As P
                With Owl
                    .Show
                    With Q(1)
                        .X = .X + 1
                    End With
                End With
            End Sub
            """);
        var outer = (BoundWith)program.Entry("Main")!.Body!.Statements[0];
        var inner = (BoundWith)outer.Body.Statements[1];
        Assert.False(outer.IsReference);
        Assert.True(inner.IsReference);
        Assert.Equal((0, 1), (outer.Slot, inner.Slot));
        Assert.Equal(2, program.Entry("Main")!.WithSlots);
        var assignment = (BoundAssignment)inner.Body.Statements[0];
        var field = Assert.IsType<BoundFieldReference>(assignment.Target);
        Assert.Same(inner, Assert.IsType<BoundWithReference>(field.Record).With);
        var call = (BoundMemberCall)((BoundCallStatement)outer.Body.Statements[0]).Call;
        Assert.True(call.Member.IsRequest);
        Assert.Equal([null], call.Arguments.Select(a => a?.Constant?.AsBoolean is false ? (bool?)null : true));
    }

    [Fact]
    public void ForLoopStepAndFunctionResult()
    {
        var program = Program("""
            Function Twice(ByVal N As Single) As Single
                Twice = N
                Twice = Twice * 2
            End Function
            Public Sub Main()
                Dim I As Byte, X As Single
                For I = 1 To 3
                    X = Twice(I)
                Next
            End Sub
            """);
        var @for = (BoundFor)program.Entry("Main")!.Body!.Statements[0];
        Assert.Equal(ScriptScalarType.Byte, @for.Type.Scalar);
        Assert.Equal(ScriptValue.FromByte(1), @for.Step.Constant);
        var twice = program.Procedures.Single(p => p.Name == "Twice");
        var second = (BoundAssignment)twice.Body!.Statements[1];
        Assert.Same(twice.Result, ((BoundVariableReference)second.Target).Variable);
        Assert.Same(twice.Result, ((BoundVariableReference)((BoundBinary)second.Value).Left).Variable);
    }

    [Fact]
    public void EventsHandlersAndEntries()
    {
        var program = Program("""
            Dim WithEvents Owl As Character
            Dim WithEvents Editor As CodeEditor
            Dim Editor_Count As Long
            Event Finished(ByVal Score As Long, ByVal Name As String)
            Private Sub Owl_Click()
            End Sub
            Private Sub Editor_LineChanged(ByVal Line As Long)
                Editor_Count = Line
            End Sub
            Public Sub Main(Optional ByVal Topic As String = "x")
                Set Owl = LoadCharacter("owl")
                Set Editor = HostObject("editor")
                Wait For Editor.RunFinished
                RaiseEvent Finished(Name:="a", Score:=1)
            End Sub
            Public Sub Second()
            End Sub
            """);
        Assert.Equal(["Main", "Second"], program.Procedures.Where(p => p.IsEntry).Select(p => p.Name));
        Assert.Equal(["Owl.Click", "Editor.LineChanged", "Editor.RunFinished"], program.ObservedEvents.Select(k => k.ToString()).Order(StringComparer.Ordinal).Reverse().OrderBy(s => s.StartsWith("Owl") ? 0 : s.Contains("Line") ? 1 : 2));
        Assert.Equal(2, program.Handlers.Count);
        Assert.All(program.Handlers, h => Assert.Same(h.Key, h.Value.HandledEvent));
        var raise = (BoundRaiseEvent)program.Entry("Main")!.Body!.Statements[3];
        Assert.Equal([ScriptScalarType.Long, ScriptScalarType.String], raise.Arguments.Select(a => ((ScalarType)a.Type).Scalar));
        var wait = (BoundWaitFor)program.Entry("Main")!.Body!.Statements[2];
        Assert.Contains(wait.Kind, program.ObservedEvents);
        var set = (BoundSet)program.Entry("Main")!.Body!.Statements[1];
        Assert.NotNull(set.WithEventsVariable);
        var hostObject = Assert.IsType<BoundIntrinsicCall>(set.Value);
        Assert.Equal(("editor", "CodeEditor"), (hostObject.Name, hostObject.Interface));
    }

    [Fact]
    public void InspectReportsFacts()
    {
        var tree = CharacterScript.Parse(SyntaxTestSupport.Example("14-pack-resources.charscript")).Tree!;
        var facts = CharacterScript.Inspect(tree);
        Assert.Equal((1, 0), (facts.VersionMajor, facts.VersionMinor));
        Assert.NotEmpty(facts.Entries);
        Assert.NotEmpty(facts.CharacterIds.Concat(facts.HostCharacters));
        var all = CharacterScript.Inspect(CharacterScript.Parse("""
            Version 1.0
            Dim WithEvents Editor As CodeEditor
            Dim Guide As Character
            Event Scored(ByVal Points As Long)
            Public Sub Main(ByVal Name As String, Optional Count As Integer = 2)
                Dim R As Resource, S As String
                Set Editor = HostObject("editor")
                Set Guide = HostCharacter("guide")
                Set Guide = LoadCharacter("owl")
                Set R = LoadResource("intro-audio")
                S = LoadResString("welcome-text")
                Wait For Editor.RunFinished
            End Sub
            Private Sub Helper()
            End Sub
            """).Tree!);
        var entry = Assert.Single(all.Entries);
        Assert.Equal("Main", entry.Name);
        Assert.Equal([new ScriptParameterFact("Name", ScriptScalarType.String), new ScriptParameterFact("Count", ScriptScalarType.Integer, true, true, ScriptValue.FromInteger(2))], entry.Parameters);
        Assert.Equal(["owl"], all.CharacterIds);
        Assert.Equal(["guide"], all.HostCharacters);
        Assert.Equal(["intro-audio"], all.ResourceIds);
        Assert.Equal(["welcome-text"], all.ResStringIds);
        Assert.Equal([new ScriptHostObjectDescription("editor", "CodeEditor")], all.HostObjects);
        Assert.Equal("Scored", Assert.Single(all.Events).Name);
        Assert.Equal(new ScriptObservedEventFact("Editor", "RunFinished", false), Assert.Single(all.ObservedEvents));
    }

    [Fact]
    public void InspectToleratesScriptsWithErrors()
    {
        var parsed = CharacterScript.Parse("Version 1.0\nPublic Sub Main(\nSet X = LoadCharacter(\"owl\")\nEnd Sub\nPublic Sub Other()\nDim C As Character\nSet C = LoadCharacter(\"fox\")\nY = (\nEnd Sub\n");
        var facts = CharacterScript.Inspect(parsed.Tree!);
        Assert.Contains("fox", facts.CharacterIds);
    }

    [Theory, MemberData(nameof(Examples))]
    public void EveryExampleStatementIsBoundOnce(string name)
    {
        var tree = CharacterScript.Parse(SyntaxTestSupport.Example(name)).Tree!;
        var program = CharacterScript.Bind(tree, ExampleEnvironment, out _);
        var executable = tree.Statements.Where(s => s is not (DimStatement or StaticStatement or ConstStatement)).Select(s => s.StatementId);
        Assert.Equal(executable.Order(), program.StatementsById.Keys.Order());
    }

    public static IEnumerable<object[]> Examples() => SyntaxTestSupport.ExampleNames();
}
