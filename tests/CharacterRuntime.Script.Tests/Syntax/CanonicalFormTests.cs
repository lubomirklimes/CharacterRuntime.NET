using CharacterRuntime.Script.Syntax;
using Xunit;
using static CharacterRuntime.Script.Tests.Syntax.SyntaxTestSupport;

namespace CharacterRuntime.Script.Tests.Syntax;

/// <summary>The canonical form (CharacterScript.md §16.1): node kinds and members of every statement form, precedence, literals,
/// keyword spelling, statement ids and the serialization.</summary>
public sealed class CanonicalFormTests
{
    static string Canonical(string statement) => Json(FirstStatement(statement));

    /// <summary>The expression of <c>X = expression</c> without positions.</summary>
    static string Expr(string expression) => Json(StripPositions(FirstStatement("X = " + expression)["value"]));

    static object? StripPositions(object? value) => value switch
    {
        SortedDictionary<string, object?> map => new SortedDictionary<string, object?>(
            map.Where(p => p.Key is not ("line" or "column" or "id")).ToDictionary(p => p.Key, p => StripPositions(p.Value)), StringComparer.Ordinal),
        List<object?> list => list.Select(StripPositions).ToList(),
        _ => value,
    };

    static string Shape(string statement) => Json(StripPositions(FirstStatement(statement)));

    [Fact]
    public void Assignment()
    {
        Assert.Equal("""{"column":1,"id":0,"kind":"AssignmentStatement","let":false,"line":3,"target":{"column":1,"kind":"NameExpression","line":3,"name":"X"},"value":{"column":5,"kind":"LiteralExpression","line":3,"type":"Integer","value":1}}""",
            Canonical("X = 1"));
        Assert.Contains("\"let\":true", Canonical("Let X = 1"));
    }

    public static TheoryData<string, string> Statements => new()
    {
        { "Set C = Nothing", """{"kind":"SetStatement","target":{"kind":"NameExpression","name":"C"},"value":{"kind":"LiteralExpression","type":"Nothing","value":null}}""" },
        { "C.Play \"Wave\", Interrupt:=True", """{"arguments":[{"kind":"Argument","name":null,"value":{"kind":"LiteralExpression","type":"String","value":"Wave"}},{"kind":"Argument","name":"Interrupt","value":{"kind":"LiteralExpression","type":"Boolean","value":true}}],"call":false,"callee":{"kind":"MemberAccess","member":"Play","target":{"kind":"NameExpression","name":"C"}},"kind":"CallStatement"}""" },
        { "Call F(1)", """{"arguments":[{"kind":"Argument","name":null,"value":{"kind":"LiteralExpression","type":"Integer","value":1}}],"call":true,"callee":{"kind":"NameExpression","name":"F"},"kind":"CallStatement"}""" },
        { "F (X)", """{"arguments":[{"kind":"Argument","name":null,"value":{"expression":{"kind":"NameExpression","name":"X"},"kind":"ParenthesizedExpression"}}],"call":false,"callee":{"kind":"NameExpression","name":"F"},"kind":"CallStatement"}""" },
        { "F", """{"arguments":[],"call":false,"callee":{"kind":"NameExpression","name":"F"},"kind":"CallStatement"}""" },
        { "Dim A(1 To 3) As Long, B", """{"kind":"DimStatement","variables":[{"bounds":[{"kind":"ArrayBound","lower":{"kind":"LiteralExpression","type":"Integer","value":1},"upper":{"kind":"LiteralExpression","type":"Integer","value":3}}],"kind":"Variable","name":"A","type":"Long"},{"bounds":null,"kind":"Variable","name":"B","type":null}],"withEvents":false}""" },
        { "Dim D() As Double", """{"kind":"DimStatement","variables":[{"bounds":[],"kind":"Variable","name":"D","type":"Double"}],"withEvents":false}""" },
        { "Static N As Integer", """{"kind":"StaticStatement","variables":[{"bounds":null,"kind":"Variable","name":"N","type":"Integer"}]}""" },
        { "Const K As Long = 2, L = \"a\"", """{"constants":[{"kind":"Constant","name":"K","type":"Long","value":{"kind":"LiteralExpression","type":"Integer","value":2}},{"kind":"Constant","name":"L","type":null,"value":{"kind":"LiteralExpression","type":"String","value":"a"}}],"kind":"ConstStatement"}""" },
        { "ReDim Preserve A(5), B(1 To 2) As Long", """{"items":[{"bounds":[{"kind":"ArrayBound","lower":null,"upper":{"kind":"LiteralExpression","type":"Integer","value":5}}],"kind":"ReDimItem","target":{"kind":"NameExpression","name":"A"},"type":null},{"bounds":[{"kind":"ArrayBound","lower":{"kind":"LiteralExpression","type":"Integer","value":1},"upper":{"kind":"LiteralExpression","type":"Integer","value":2}}],"kind":"ReDimItem","target":{"kind":"NameExpression","name":"B"},"type":"Long"}],"kind":"ReDimStatement","preserve":true}""" },
        { "Erase A, B", """{"kind":"EraseStatement","targets":[{"kind":"NameExpression","name":"A"},{"kind":"NameExpression","name":"B"}]}""" },
        { "exit sub", """{"kind":"ExitStatement","target":"Sub"}""" },
        { "On Error GoTo Fail", """{"kind":"OnErrorStatement","label":"Fail","mode":"GoTo"}""" },
        { "On Error GoTo 0", """{"kind":"OnErrorStatement","label":null,"mode":"Disable"}""" },
        { "On Error Resume Next", """{"kind":"OnErrorStatement","label":null,"mode":"ResumeNext"}""" },
        { "Resume Next", """{"kind":"ResumeStatement","label":null}""" },
        { "Resume Retry", """{"kind":"ResumeStatement","label":"Retry"}""" },
        { "RaiseEvent Done(1)", """{"arguments":[{"kind":"Argument","name":null,"value":{"kind":"LiteralExpression","type":"Integer","value":1}}],"kind":"RaiseEventStatement","name":"Done"}""" },
        { "Sleep 500", """{"duration":{"kind":"LiteralExpression","type":"Integer","value":500},"kind":"SleepStatement"}""" },
        { "Wait For Editor.RunFinished(Ok)", """{"captures":["Ok"],"event":"RunFinished","kind":"WaitForStatement","object":"Editor"}""" },
        { "Unload C", """{"kind":"UnloadStatement","target":{"kind":"NameExpression","name":"C"}}""" },
        { "DoEvents", """{"kind":"DoEventsStatement"}""" },
        { "End", """{"kind":"EndStatement"}""" },
        { "If A Then B = 1 Else C", """{"condition":{"kind":"NameExpression","name":"A"},"else":[{"arguments":[],"call":false,"callee":{"kind":"NameExpression","name":"C"},"kind":"CallStatement"}],"kind":"SingleLineIf","then":[{"kind":"AssignmentStatement","let":false,"target":{"kind":"NameExpression","name":"B"},"value":{"kind":"LiteralExpression","type":"Integer","value":1}}]}""" },
        { "If A Then\nElseIf B Then\nElse\nEnd If", """{"body":[],"condition":{"kind":"NameExpression","name":"A"},"else":{"body":[],"kind":"ElseClause"},"elseIfs":[{"body":[],"condition":{"kind":"NameExpression","name":"B"},"kind":"ElseIfClause"}],"kind":"IfBlock"}""" },
        { "Select Case X\nCase 1, 2 To 3, Is >= 4\nCase Else\nEnd Select", """{"cases":[{"body":[],"items":[{"kind":"CaseValue","value":{"kind":"LiteralExpression","type":"Integer","value":1}},{"kind":"CaseRange","lower":{"kind":"LiteralExpression","type":"Integer","value":2},"upper":{"kind":"LiteralExpression","type":"Integer","value":3}},{"kind":"CaseIs","operator":">=","value":{"kind":"LiteralExpression","type":"Integer","value":4}}],"kind":"CaseClause"}],"else":{"body":[],"kind":"CaseElseClause"},"expression":{"kind":"NameExpression","name":"X"},"kind":"SelectBlock"}""" },
        { "For I = 1 To 10 Step 2\nNext I", """{"body":[],"end":{"kind":"LiteralExpression","type":"Integer","value":10},"kind":"ForBlock","next":"I","start":{"kind":"LiteralExpression","type":"Integer","value":1},"step":{"kind":"LiteralExpression","type":"Integer","value":2},"variable":"I"}""" },
        { "Do Until A\nLoop", """{"body":[],"doCondition":{"condition":{"kind":"NameExpression","name":"A"},"kind":"LoopCondition","until":true},"kind":"DoBlock","loopCondition":null}""" },
        { "Do\nLoop While A", """{"body":[],"doCondition":null,"kind":"DoBlock","loopCondition":{"condition":{"kind":"NameExpression","name":"A"},"kind":"LoopCondition","until":false}}""" },
        { "While A\nWend", """{"body":[],"condition":{"kind":"NameExpression","name":"A"},"kind":"WhileBlock"}""" },
        { "With C\n.Show\nEnd With", """{"body":[{"arguments":[],"call":false,"callee":{"kind":"MemberAccess","member":"Show","target":null},"kind":"CallStatement"}],"expression":{"kind":"NameExpression","name":"C"},"kind":"WithBlock"}""" },
        { "Parallel Any\nBranch\nBranch\nEnd Parallel", """{"any":true,"branches":[{"body":[],"kind":"BranchClause"},{"body":[],"kind":"BranchClause"}],"kind":"ParallelBlock"}""" },
    };

    [Theory, MemberData(nameof(Statements))]
    public void StatementForms(string statement, string expected) => Assert.Equal(expected, Shape(statement));

    public static TheoryData<string, string> Precedence => new()
    {
        { "1 + 2 * 3", "(1 + (2 * 3))" },
        { "2 ^ 3 ^ 2", "((2 ^ 3) ^ 2)" },
        { "-2 ^ 2", "(- (2 ^ 2))" },
        { "A And B Or C Xor D", "(((A And B) Or C) Xor D)" },
        { "Not A = B", "(Not (A = B))" },
        { "A & B + C", "(A & (B + C))" },
        { "A Mod B \\ C * D", "(A Mod (B \\ (C * D)))" },
        { "A = B < C", "((A = B) < C)" },
        { "A Eqv B Imp C", "((A Eqv B) Imp C)" },
        { "X Is Nothing And Y", "((X Is Nothing) And Y)" },
        { "a mod b", "(a Mod b)" },
    };

    [Theory, MemberData(nameof(Precedence))]
    public void OperatorPrecedence(string expression, string expected)
    {
        var value = (SortedDictionary<string, object?>)FirstStatement("X = " + expression)["value"]!;
        Assert.Equal(expected, Render(value));
    }

    static string Render(SortedDictionary<string, object?> node) => (string)node["kind"]! switch
    {
        "BinaryExpression" => $"({Render((SortedDictionary<string, object?>)node["left"]!)} {node["operator"]} {Render((SortedDictionary<string, object?>)node["right"]!)})",
        "UnaryExpression" => $"({node["operator"]} {Render((SortedDictionary<string, object?>)node["operand"]!)})",
        "NameExpression" => (string)node["name"]!,
        "LiteralExpression" => node["value"] is null ? "Nothing" : Convert.ToString(node["value"], System.Globalization.CultureInfo.InvariantCulture)!,
        "ParenthesizedExpression" => Render((SortedDictionary<string, object?>)node["expression"]!),
        var kind => kind,
    };

    public static TheoryData<string, string> Literals => new()
    {
        { "32767", """{"kind":"LiteralExpression","type":"Integer","value":32767}""" },
        { "32768", """{"kind":"LiteralExpression","type":"Long","value":32768}""" },
        { "2147483648", """{"kind":"LiteralExpression","type":"Double","value":"2147483648"}""" },
        { "1.50", """{"kind":"LiteralExpression","type":"Double","value":"1.50"}""" },
        { "1E3", """{"kind":"LiteralExpression","type":"Double","value":"1E3"}""" },
        { ".5", """{"kind":"LiteralExpression","type":"Double","value":".5"}""" },
        { "&HFF", """{"kind":"LiteralExpression","type":"Long","value":255}""" },
        { "&HFFFFFFFF", """{"kind":"LiteralExpression","type":"Long","value":-1}""" },
        { "&o17", """{"kind":"LiteralExpression","type":"Long","value":15}""" },
        { "\"say \"\"hi\"\"\"", """{"kind":"LiteralExpression","type":"String","value":"say \"hi\""}""" },
        { "true", """{"kind":"LiteralExpression","type":"Boolean","value":true}""" },
        { "Left$(S, 1)", """{"arguments":[{"kind":"Argument","name":null,"value":{"kind":"NameExpression","name":"S"}},{"kind":"Argument","name":null,"value":{"kind":"LiteralExpression","type":"Integer","value":1}}],"kind":"InvocationExpression","target":{"kind":"NameExpression","name":"Left$"}}""" },
        { "String(3, \"x\")", """{"arguments":[{"kind":"Argument","name":null,"value":{"kind":"LiteralExpression","type":"Integer","value":3}},{"kind":"Argument","name":null,"value":{"kind":"LiteralExpression","type":"String","value":"x"}}],"kind":"InvocationExpression","target":{"kind":"NameExpression","name":"String"}}""" },
        { "A(1).B.C(2)", """{"arguments":[{"kind":"Argument","name":null,"value":{"kind":"LiteralExpression","type":"Integer","value":2}}],"kind":"InvocationExpression","target":{"kind":"MemberAccess","member":"C","target":{"kind":"MemberAccess","member":"B","target":{"arguments":[{"kind":"Argument","name":null,"value":{"kind":"LiteralExpression","type":"Integer","value":1}}],"kind":"InvocationExpression","target":{"kind":"NameExpression","name":"A"}}}}}""" },
    };

    [Theory, MemberData(nameof(Literals))]
    public void LiteralsAndPostfix(string expression, string expected) => Assert.Equal(expected, Expr(expression));

    [Fact]
    public void ModuleDeclarations()
    {
        var tree = Tree("""
            Option Explicit
            Private Type P
                X As Long
                C(1 To 2) As Double
            End Type
            Dim WithEvents E As CodeEditor
            Const K = 1
            Event Done(ByVal N As Long)
            Private Function F(B() As Long, Optional ByVal A As Integer = 2) As Long
            End Function
            """);
        var root = ScriptCanonicalForm.Of(tree.Root);
        Assert.Equal("""{"kind":"VersionDirective","major":1,"minor":0}""", Json(StripPositions(root["version"])));
        var members = (List<object?>)root["members"]!;
        Assert.Equal(["OptionExplicitStatement", "TypeDeclaration", "DimStatement", "ConstStatement", "EventDeclaration", "FunctionProcedure"],
            members.Select(m => (string)((SortedDictionary<string, object?>)m!)["kind"]!));
        Assert.Equal("""{"fields":[{"bounds":null,"kind":"Field","name":"X","type":"Long"},{"bounds":[{"kind":"ArrayBound","lower":{"kind":"LiteralExpression","type":"Integer","value":1},"upper":{"kind":"LiteralExpression","type":"Integer","value":2}}],"kind":"Field","name":"C","type":"Double"}],"kind":"TypeDeclaration","name":"P","private":true}""",
            Json(StripPositions(members[1])));
        Assert.Contains("\"withEvents\":true", Json(members[2]));
        Assert.Equal("""{"kind":"EventDeclaration","name":"Done","parameters":[{"array":false,"default":null,"kind":"Parameter","name":"N","optional":false,"passing":"ByVal","type":"Long"}]}""",
            Json(StripPositions(members[4])));
        Assert.Equal("""{"access":"Private","body":[],"kind":"FunctionProcedure","name":"F","parameters":[{"array":true,"default":null,"kind":"Parameter","name":"B","optional":false,"passing":null,"type":"Long"},{"array":false,"default":{"kind":"LiteralExpression","type":"Integer","value":2},"kind":"Parameter","name":"A","optional":true,"passing":"ByVal","type":"Integer"}],"returnType":"Long"}""",
            Json(StripPositions(members[5])));
        // module-level statements have no id
        Assert.Contains("\"id\":null", Json(members[2]));
    }

    [Fact]
    public void KeywordsAreCanonicalNamesAsWritten()
    {
        var a = Tree("public sub main()\ndim x as LONG\nx = x MOD 2\nend sub\n").ToCanonicalJson();
        Assert.Contains("\"access\":\"Public\"", a);
        Assert.Contains("\"type\":\"Long\"", a);
        Assert.Contains("\"operator\":\"Mod\"", a);
        Assert.Contains("\"name\":\"main\"", a);
        Assert.Contains("\"name\":\"x\"", a);
    }

    [Fact]
    public void TriviaDoesNotChangeTheCanonicalForm()
    {
        var a = Tree("Public Sub Main()\nDim X As Long\nX = 1 + 2\nEnd Sub\n").ToCanonicalJson();
        var b = Tree("Public Sub Main()   ' entry\n\n  Dim X As Long\n  X = 1 _\n      + 2 ' sum\nRem done\nEnd Sub\n").ToCanonicalJson();
        Assert.NotEqual(a, b);   // positions differ
        static string NoPositions(string body) => Json(StripPositions(ScriptCanonicalForm.Of(Tree(body).Root)));
        Assert.Equal(NoPositions("Public Sub Main()\nDim X As Long\nX = 1 + 2\nEnd Sub\n"),
            NoPositions("Public Sub Main()   ' entry\n\n  Dim X As Long\n  X = 1 _\n      + 2 ' sum\nRem done\nEnd Sub\n"));
    }

    [Fact]
    public void StatementIdsArePreOrderOverProceduresIncludingClauses()
    {
        var tree = Tree("""
            Dim M As Long
            Public Sub A()
                If M = 1 Then
                    M = 2
                ElseIf M = 3 Then
                    M = 4
                Else
                    Parallel
                    Branch
                        M = 5
                    Branch
                        If M Then M = 6 Else M = 7
                    End Parallel
                End If
            Start:
                M = 8
            End Sub
            Private Sub B()
                Select Case M
                Case 1
                Case Else
                    M = 9
                End Select
            End Sub
            """);
        Assert.Equal(["IfBlock", "AssignmentStatement", "ElseIfClause", "AssignmentStatement", "ElseClause", "ParallelBlock", "BranchClause",
            "AssignmentStatement", "BranchClause", "SingleLineIf", "AssignmentStatement", "AssignmentStatement", "AssignmentStatement",
            "SelectBlock", "CaseClause", "CaseElseClause", "AssignmentStatement"], tree.Statements.Select(s => s.Kind.ToString()));
        Assert.Equal(Enumerable.Range(0, 17), tree.Statements.Select(s => s.StatementId));
        Assert.Equal(-1, ((ScriptNode)tree.Root.Members[0]).StatementId);
    }

    [Fact]
    public void SerializationEscapes()
    {
        Assert.Equal("""{"a":[1,true,null,"q\"\\\u000a\u0001é"],"b":{}}""",
            Json(new SortedDictionary<string, object?>(StringComparer.Ordinal) { ["b"] = new SortedDictionary<string, object?>(StringComparer.Ordinal), ["a"] = new List<object?> { 1L, true, null, "q\"\\\n\u0001é" } }));
    }

    [Fact]
    public void InvalidLinesAreKeptAsInvalidStatements()
    {
        var result = Parse("Public Sub Main()\nX = (\nSleep 1\nEnd Sub\n");
        var json = result.Tree!.ToCanonicalJson();
        Assert.Contains("\"kind\":\"InvalidStatement\"", json);
        Assert.Contains("\"kind\":\"SleepStatement\"", json);
        Assert.Equal("Version 1.0\nPublic Sub Main()\nX = (\nSleep 1\nEnd Sub\n", result.Tree.ToFullString());
    }
}
