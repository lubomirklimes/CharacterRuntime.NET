using static CharacterRuntime.Conformance.Canonical;

namespace CharacterRuntime.Conformance.Fixtures.Script;

// Expectations written by hand from CharacterScript.md; floating-point values (bit patterns) computed with an independent exact
// reference (rational arithmetic; fdlibm 5.3 compiled from the netlib sources without contraction), never with a CharacterScript
// implementation. Statement positions are (line, ordinal) pairs resolved by ScriptSuite.StatementId.
public static partial class ScriptSuite
{
    /// <summary>S02: syntax and canonical tree (CS §15, §16.1, §16.5; decisions G.1, G.2).</summary>
    static void Syntax()
    {
        Tree("S02-module-declarations", "Module-level declarations (Const, Dim, WithEvents, Event, Type) carry no statement id; procedure-level Dim and Const do; ids run over all procedures", ["CS §16.1", "CS §16.5", "CS §15.2", "decision G.1"],
            Src("""
            Version 1.0
            Option Explicit
            Const Speed As Long = 4, Title = "owl"
            Dim Count As Integer, Grid(1 To 3, 5) As Double, Items() As String
            Dim WithEvents Owl As Character
            Event Moved(ByVal X As Long, ByVal Y As Double)
            Event Ping
            Private Type Point
                X As Double
                Corners(1 To 4) As Single
            End Type
            Type Tag
                Text As String
            End Type

            Public Sub Main()
                Dim n As Long
                Const Half = 0.5
            End Sub

            Private Function Twice(ByVal N As Long) As Long
                Twice = 2 * N
            End Function
            Sub Bare
            End Sub
            """),
            """
            {"column":1,"kind":"Script","line":1,"members":[{"column":1,"kind":"OptionExplicitStatement","line":2},{"column":1,"constants":[{"column":7,"kind":"Constant","line":3,"name":"Speed","type":"Long","value":{"column":23,"kind":"LiteralExpression","line":3,"type":"Integer","value":4}},{"column":26,"kind":"Constant","line":3,"name":"Title","type":null,"value":{"column":34,"kind":"LiteralExpression","line":3,"type":"String","value":"owl"}}],"id":null,"kind":"ConstStatement","line":3},{"column":1,"id":null,"kind":"DimStatement","line":4,"variables":[{"bounds":null,"column":5,"kind":"Variable","line":4,"name":"Count","type":"Integer"},{"bounds":[{"column":28,"kind":"ArrayBound","line":4,"lower":{"column":28,"kind":"LiteralExpression","line":4,"type":"Integer","value":1},"upper":{"column":33,"kind":"LiteralExpression","line":4,"type":"Integer","value":3}},{"column":36,"kind":"ArrayBound","line":4,"lower":null,"upper":{"column":36,"kind":"LiteralExpression","line":4,"type":"Integer","value":5}}],"column":23,"kind":"Variable","line":4,"name":"Grid","type":"Double"},{"bounds":[],"column":50,"kind":"Variable","line":4,"name":"Items","type":"String"}],"withEvents":false},{"column":1,"id":null,"kind":"DimStatement","line":5,"variables":[{"bounds":null,"column":16,"kind":"Variable","line":5,"name":"Owl","type":"Character"}],"withEvents":true},{"column":1,"kind":"EventDeclaration","line":6,"name":"Moved","parameters":[{"array":false,"column":13,"default":null,"kind":"Parameter","line":6,"name":"X","optional":false,"passing":"ByVal","type":"Long"},{"array":false,"column":30,"default":null,"kind":"Parameter","line":6,"name":"Y","optional":false,"passing":"ByVal","type":"Double"}]},{"column":1,"kind":"EventDeclaration","line":7,"name":"Ping","parameters":[]},{"column":1,"fields":[{"bounds":null,"column":5,"kind":"Field","line":9,"name":"X","type":"Double"},{"bounds":[{"column":13,"kind":"ArrayBound","line":10,"lower":{"column":13,"kind":"LiteralExpression","line":10,"type":"Integer","value":1},"upper":{"column":18,"kind":"LiteralExpression","line":10,"type":"Integer","value":4}}],"column":5,"kind":"Field","line":10,"name":"Corners","type":"Single"}],"kind":"TypeDeclaration","line":8,"name":"Point","private":true},{"column":1,"fields":[{"bounds":null,"column":5,"kind":"Field","line":13,"name":"Text","type":"String"}],"kind":"TypeDeclaration","line":12,"name":"Tag","private":false},{"access":"Public","body":[{"column":5,"id":0,"kind":"DimStatement","line":17,"variables":[{"bounds":null,"column":9,"kind":"Variable","line":17,"name":"n","type":"Long"}],"withEvents":false},{"column":5,"constants":[{"column":11,"kind":"Constant","line":18,"name":"Half","type":null,"value":{"column":18,"kind":"LiteralExpression","line":18,"type":"Double","value":"0.5"}}],"id":1,"kind":"ConstStatement","line":18}],"column":1,"kind":"SubProcedure","line":16,"name":"Main","parameters":[]},{"access":"Private","body":[{"column":5,"id":2,"kind":"AssignmentStatement","let":false,"line":22,"target":{"column":5,"kind":"NameExpression","line":22,"name":"Twice"},"value":{"column":13,"kind":"BinaryExpression","left":{"column":13,"kind":"LiteralExpression","line":22,"type":"Integer","value":2},"line":22,"operator":"*","right":{"column":17,"kind":"NameExpression","line":22,"name":"N"}}}],"column":1,"kind":"FunctionProcedure","line":21,"name":"Twice","parameters":[{"array":false,"column":24,"default":null,"kind":"Parameter","line":21,"name":"N","optional":false,"passing":"ByVal","type":"Long"}],"returnType":"Long"},{"access":null,"body":[],"column":1,"kind":"SubProcedure","line":24,"name":"Bare","parameters":[]}],"version":{"column":1,"kind":"VersionDirective","line":1,"major":1,"minor":0}}
            """);

        Tree("S02-procedure-headers", "Sub and Function headers: access, every parameter form (Optional, ByVal/ByRef/none, array, default expression), type keywords in canonical spelling, other type names as written", ["CS §16.1", "CS §16.5", "CS §15.2", "CS §7.3"],
            Src("""
            Version 1.0
            Private Sub P(ByRef B() As Long, C As Character, ByVal E As single, Optional ByVal A As Integer = -1, Optional D As String = "x" & "y")
            End Sub

            Public Function F() As Double
                F = 1.5
            End Function

            Function G(ByVal n As long) As string
                G = "n"
            End Function
            """),
            """
            {"column":1,"kind":"Script","line":1,"members":[{"access":"Private","body":[],"column":1,"kind":"SubProcedure","line":2,"name":"P","parameters":[{"array":true,"column":15,"default":null,"kind":"Parameter","line":2,"name":"B","optional":false,"passing":"ByRef","type":"Long"},{"array":false,"column":34,"default":null,"kind":"Parameter","line":2,"name":"C","optional":false,"passing":null,"type":"Character"},{"array":false,"column":50,"default":null,"kind":"Parameter","line":2,"name":"E","optional":false,"passing":"ByVal","type":"Single"},{"array":false,"column":69,"default":{"column":99,"kind":"UnaryExpression","line":2,"operand":{"column":100,"kind":"LiteralExpression","line":2,"type":"Integer","value":1},"operator":"-"},"kind":"Parameter","line":2,"name":"A","optional":true,"passing":"ByVal","type":"Integer"},{"array":false,"column":103,"default":{"column":126,"kind":"BinaryExpression","left":{"column":126,"kind":"LiteralExpression","line":2,"type":"String","value":"x"},"line":2,"operator":"&","right":{"column":132,"kind":"LiteralExpression","line":2,"type":"String","value":"y"}},"kind":"Parameter","line":2,"name":"D","optional":true,"passing":null,"type":"String"}]},{"access":"Public","body":[{"column":5,"id":0,"kind":"AssignmentStatement","let":false,"line":6,"target":{"column":5,"kind":"NameExpression","line":6,"name":"F"},"value":{"column":9,"kind":"LiteralExpression","line":6,"type":"Double","value":"1.5"}}],"column":1,"kind":"FunctionProcedure","line":5,"name":"F","parameters":[],"returnType":"Double"},{"access":null,"body":[{"column":5,"id":1,"kind":"AssignmentStatement","let":false,"line":10,"target":{"column":5,"kind":"NameExpression","line":10,"name":"G"},"value":{"column":9,"kind":"LiteralExpression","line":10,"type":"String","value":"n"}}],"column":1,"kind":"FunctionProcedure","line":9,"name":"G","parameters":[{"array":false,"column":12,"default":null,"kind":"Parameter","line":9,"name":"n","optional":false,"passing":"ByVal","type":"Long"}],"returnType":"String"}],"version":{"column":1,"kind":"VersionDirective","line":1,"major":1,"minor":0}}
            """);

        Tree("S02-simple-statements", "Every simple statement of CS §15.3, labels (no id) and the three On Error modes", ["CS §16.1", "CS §16.5", "CS §15.3", "CS §12.2", "decision G.1"],
            Src("""
            Version 1.0
            Dim A() As Long

            Public Sub Main()
                Dim x As Long, s As String
                Static n As Integer, t(2) As Byte
                Const K = 3
                ReDim Preserve A(1 To 5) As Long, B(2, 0 To 1)
                Erase A, B
                x = K
                Let x = x + 1
                Set c = LoadCharacter("owl")
                On Error GoTo Handler
                On Error GoTo 0
                On Error Resume Next
                RaiseEvent Moved(x, Y:=2)
                RaiseEvent Ping
                Sleep 250
                Wait For Owl.Click(px, py)
                Wait For Owl.Done
                Unload c
                DoEvents
                Exit Sub
            Handler:
                Resume Next
            Again:
                Resume Again
                End
            End Sub

            Private Function Q() As Long
                Exit Function
            End Function
            """),
            """
            {"column":1,"kind":"Script","line":1,"members":[{"column":1,"id":null,"kind":"DimStatement","line":2,"variables":[{"bounds":[],"column":5,"kind":"Variable","line":2,"name":"A","type":"Long"}],"withEvents":false},{"access":"Public","body":[{"column":5,"id":0,"kind":"DimStatement","line":5,"variables":[{"bounds":null,"column":9,"kind":"Variable","line":5,"name":"x","type":"Long"},{"bounds":null,"column":20,"kind":"Variable","line":5,"name":"s","type":"String"}],"withEvents":false},{"column":5,"id":1,"kind":"StaticStatement","line":6,"variables":[{"bounds":null,"column":12,"kind":"Variable","line":6,"name":"n","type":"Integer"},{"bounds":[{"column":28,"kind":"ArrayBound","line":6,"lower":null,"upper":{"column":28,"kind":"LiteralExpression","line":6,"type":"Integer","value":2}}],"column":26,"kind":"Variable","line":6,"name":"t","type":"Byte"}]},{"column":5,"constants":[{"column":11,"kind":"Constant","line":7,"name":"K","type":null,"value":{"column":15,"kind":"LiteralExpression","line":7,"type":"Integer","value":3}}],"id":2,"kind":"ConstStatement","line":7},{"column":5,"id":3,"items":[{"bounds":[{"column":22,"kind":"ArrayBound","line":8,"lower":{"column":22,"kind":"LiteralExpression","line":8,"type":"Integer","value":1},"upper":{"column":27,"kind":"LiteralExpression","line":8,"type":"Integer","value":5}}],"column":20,"kind":"ReDimItem","line":8,"target":{"column":20,"kind":"NameExpression","line":8,"name":"A"},"type":"Long"},{"bounds":[{"column":41,"kind":"ArrayBound","line":8,"lower":null,"upper":{"column":41,"kind":"LiteralExpression","line":8,"type":"Integer","value":2}},{"column":44,"kind":"ArrayBound","line":8,"lower":{"column":44,"kind":"LiteralExpression","line":8,"type":"Integer","value":0},"upper":{"column":49,"kind":"LiteralExpression","line":8,"type":"Integer","value":1}}],"column":39,"kind":"ReDimItem","line":8,"target":{"column":39,"kind":"NameExpression","line":8,"name":"B"},"type":null}],"kind":"ReDimStatement","line":8,"preserve":true},{"column":5,"id":4,"kind":"EraseStatement","line":9,"targets":[{"column":11,"kind":"NameExpression","line":9,"name":"A"},{"column":14,"kind":"NameExpression","line":9,"name":"B"}]},{"column":5,"id":5,"kind":"AssignmentStatement","let":false,"line":10,"target":{"column":5,"kind":"NameExpression","line":10,"name":"x"},"value":{"column":9,"kind":"NameExpression","line":10,"name":"K"}},{"column":5,"id":6,"kind":"AssignmentStatement","let":true,"line":11,"target":{"column":9,"kind":"NameExpression","line":11,"name":"x"},"value":{"column":13,"kind":"BinaryExpression","left":{"column":13,"kind":"NameExpression","line":11,"name":"x"},"line":11,"operator":"+","right":{"column":17,"kind":"LiteralExpression","line":11,"type":"Integer","value":1}}},{"column":5,"id":7,"kind":"SetStatement","line":12,"target":{"column":9,"kind":"NameExpression","line":12,"name":"c"},"value":{"arguments":[{"column":27,"kind":"Argument","line":12,"name":null,"value":{"column":27,"kind":"LiteralExpression","line":12,"type":"String","value":"owl"}}],"column":13,"kind":"InvocationExpression","line":12,"target":{"column":13,"kind":"NameExpression","line":12,"name":"LoadCharacter"}}},{"column":5,"id":8,"kind":"OnErrorStatement","label":"Handler","line":13,"mode":"GoTo"},{"column":5,"id":9,"kind":"OnErrorStatement","label":null,"line":14,"mode":"Disable"},{"column":5,"id":10,"kind":"OnErrorStatement","label":null,"line":15,"mode":"ResumeNext"},{"arguments":[{"column":22,"kind":"Argument","line":16,"name":null,"value":{"column":22,"kind":"NameExpression","line":16,"name":"x"}},{"column":25,"kind":"Argument","line":16,"name":"Y","value":{"column":28,"kind":"LiteralExpression","line":16,"type":"Integer","value":2}}],"column":5,"id":11,"kind":"RaiseEventStatement","line":16,"name":"Moved"},{"arguments":[],"column":5,"id":12,"kind":"RaiseEventStatement","line":17,"name":"Ping"},{"column":5,"duration":{"column":11,"kind":"LiteralExpression","line":18,"type":"Integer","value":250},"id":13,"kind":"SleepStatement","line":18},{"captures":["px","py"],"column":5,"event":"Click","id":14,"kind":"WaitForStatement","line":19,"object":"Owl"},{"captures":[],"column":5,"event":"Done","id":15,"kind":"WaitForStatement","line":20,"object":"Owl"},{"column":5,"id":16,"kind":"UnloadStatement","line":21,"target":{"column":12,"kind":"NameExpression","line":21,"name":"c"}},{"column":5,"id":17,"kind":"DoEventsStatement","line":22},{"column":5,"id":18,"kind":"ExitStatement","line":23,"target":"Sub"},{"column":1,"kind":"Label","line":24,"name":"Handler"},{"column":5,"id":19,"kind":"ResumeStatement","label":null,"line":25},{"column":1,"kind":"Label","line":26,"name":"Again"},{"column":5,"id":20,"kind":"ResumeStatement","label":"Again","line":27},{"column":5,"id":21,"kind":"EndStatement","line":28}],"column":1,"kind":"SubProcedure","line":4,"name":"Main","parameters":[]},{"access":"Private","body":[{"column":5,"id":22,"kind":"ExitStatement","line":32,"target":"Function"}],"column":1,"kind":"FunctionProcedure","line":31,"name":"Q","parameters":[],"returnType":"Long"}],"version":{"column":1,"kind":"VersionDirective","line":1,"major":1,"minor":0}}
            """);

        Tree("S02-call-forms", "The parentheses rule: without Call the callee is the designator without a final parenthesized group and (x) is a ParenthesizedExpression argument; with Call the group is the argument list; F and F() have no arguments; keywords as member names", ["CS §16.1", "CS §16.5", "CS §15.5", "CS §7.4"],
            Src("""
            Version 1.0

            Public Sub Main()
                Owl.Play ("Wave")
                Call Owl.Play("Wave")
                Swap (X), Y
                Call Swap(X, (Y))
                Owl.Speak ("Hi") & "!"
                Hello
                Hello()
                Call Hello
                Say "a", 1
                Owl.Play "Wave", Loops:=2
                Grid(1).Fill
                Owl.Wait
            End Sub
            """),
            """
            {"column":1,"kind":"Script","line":1,"members":[{"access":"Public","body":[{"arguments":[{"column":14,"kind":"Argument","line":4,"name":null,"value":{"column":14,"expression":{"column":15,"kind":"LiteralExpression","line":4,"type":"String","value":"Wave"},"kind":"ParenthesizedExpression","line":4}}],"call":false,"callee":{"column":5,"kind":"MemberAccess","line":4,"member":"Play","target":{"column":5,"kind":"NameExpression","line":4,"name":"Owl"}},"column":5,"id":0,"kind":"CallStatement","line":4},{"arguments":[{"column":19,"kind":"Argument","line":5,"name":null,"value":{"column":19,"kind":"LiteralExpression","line":5,"type":"String","value":"Wave"}}],"call":true,"callee":{"column":10,"kind":"MemberAccess","line":5,"member":"Play","target":{"column":10,"kind":"NameExpression","line":5,"name":"Owl"}},"column":5,"id":1,"kind":"CallStatement","line":5},{"arguments":[{"column":10,"kind":"Argument","line":6,"name":null,"value":{"column":10,"expression":{"column":11,"kind":"NameExpression","line":6,"name":"X"},"kind":"ParenthesizedExpression","line":6}},{"column":15,"kind":"Argument","line":6,"name":null,"value":{"column":15,"kind":"NameExpression","line":6,"name":"Y"}}],"call":false,"callee":{"column":5,"kind":"NameExpression","line":6,"name":"Swap"},"column":5,"id":2,"kind":"CallStatement","line":6},{"arguments":[{"column":15,"kind":"Argument","line":7,"name":null,"value":{"column":15,"kind":"NameExpression","line":7,"name":"X"}},{"column":18,"kind":"Argument","line":7,"name":null,"value":{"column":18,"expression":{"column":19,"kind":"NameExpression","line":7,"name":"Y"},"kind":"ParenthesizedExpression","line":7}}],"call":true,"callee":{"column":10,"kind":"NameExpression","line":7,"name":"Swap"},"column":5,"id":3,"kind":"CallStatement","line":7},{"arguments":[{"column":15,"kind":"Argument","line":8,"name":null,"value":{"column":15,"kind":"BinaryExpression","left":{"column":15,"expression":{"column":16,"kind":"LiteralExpression","line":8,"type":"String","value":"Hi"},"kind":"ParenthesizedExpression","line":8},"line":8,"operator":"&","right":{"column":24,"kind":"LiteralExpression","line":8,"type":"String","value":"!"}}}],"call":false,"callee":{"column":5,"kind":"MemberAccess","line":8,"member":"Speak","target":{"column":5,"kind":"NameExpression","line":8,"name":"Owl"}},"column":5,"id":4,"kind":"CallStatement","line":8},{"arguments":[],"call":false,"callee":{"column":5,"kind":"NameExpression","line":9,"name":"Hello"},"column":5,"id":5,"kind":"CallStatement","line":9},{"arguments":[],"call":false,"callee":{"column":5,"kind":"NameExpression","line":10,"name":"Hello"},"column":5,"id":6,"kind":"CallStatement","line":10},{"arguments":[],"call":true,"callee":{"column":10,"kind":"NameExpression","line":11,"name":"Hello"},"column":5,"id":7,"kind":"CallStatement","line":11},{"arguments":[{"column":9,"kind":"Argument","line":12,"name":null,"value":{"column":9,"kind":"LiteralExpression","line":12,"type":"String","value":"a"}},{"column":14,"kind":"Argument","line":12,"name":null,"value":{"column":14,"kind":"LiteralExpression","line":12,"type":"Integer","value":1}}],"call":false,"callee":{"column":5,"kind":"NameExpression","line":12,"name":"Say"},"column":5,"id":8,"kind":"CallStatement","line":12},{"arguments":[{"column":14,"kind":"Argument","line":13,"name":null,"value":{"column":14,"kind":"LiteralExpression","line":13,"type":"String","value":"Wave"}},{"column":22,"kind":"Argument","line":13,"name":"Loops","value":{"column":29,"kind":"LiteralExpression","line":13,"type":"Integer","value":2}}],"call":false,"callee":{"column":5,"kind":"MemberAccess","line":13,"member":"Play","target":{"column":5,"kind":"NameExpression","line":13,"name":"Owl"}},"column":5,"id":9,"kind":"CallStatement","line":13},{"arguments":[],"call":false,"callee":{"column":5,"kind":"MemberAccess","line":14,"member":"Fill","target":{"arguments":[{"column":10,"kind":"Argument","line":14,"name":null,"value":{"column":10,"kind":"LiteralExpression","line":14,"type":"Integer","value":1}}],"column":5,"kind":"InvocationExpression","line":14,"target":{"column":5,"kind":"NameExpression","line":14,"name":"Grid"}}},"column":5,"id":10,"kind":"CallStatement","line":14},{"arguments":[],"call":false,"callee":{"column":5,"kind":"MemberAccess","line":15,"member":"Wait","target":{"column":5,"kind":"NameExpression","line":15,"name":"Owl"}},"column":5,"id":11,"kind":"CallStatement","line":15}],"column":1,"kind":"SubProcedure","line":3,"name":"Main","parameters":[]}],"version":{"column":1,"kind":"VersionDirective","line":1,"major":1,"minor":0}}
            """);

        Tree("S02-named-arguments", "Named arguments are Argument nodes with their name, in source order (not reordered to the parameter order), at the position of the name", ["CS §16.1", "CS §16.5", "CS §15.3", "CS §7.3"],
            Src("""
            Version 1.0

            Public Sub Main()
                x = Sum(B:=2, A:=1)
                Call Three(1, C:=3)
                Three C:=3, A:=1
                RaiseEvent Moved(Y:=2, X:=1)
            End Sub
            """),
            """
            {"column":1,"kind":"Script","line":1,"members":[{"access":"Public","body":[{"column":5,"id":0,"kind":"AssignmentStatement","let":false,"line":4,"target":{"column":5,"kind":"NameExpression","line":4,"name":"x"},"value":{"arguments":[{"column":13,"kind":"Argument","line":4,"name":"B","value":{"column":16,"kind":"LiteralExpression","line":4,"type":"Integer","value":2}},{"column":19,"kind":"Argument","line":4,"name":"A","value":{"column":22,"kind":"LiteralExpression","line":4,"type":"Integer","value":1}}],"column":9,"kind":"InvocationExpression","line":4,"target":{"column":9,"kind":"NameExpression","line":4,"name":"Sum"}}},{"arguments":[{"column":16,"kind":"Argument","line":5,"name":null,"value":{"column":16,"kind":"LiteralExpression","line":5,"type":"Integer","value":1}},{"column":19,"kind":"Argument","line":5,"name":"C","value":{"column":22,"kind":"LiteralExpression","line":5,"type":"Integer","value":3}}],"call":true,"callee":{"column":10,"kind":"NameExpression","line":5,"name":"Three"},"column":5,"id":1,"kind":"CallStatement","line":5},{"arguments":[{"column":11,"kind":"Argument","line":6,"name":"C","value":{"column":14,"kind":"LiteralExpression","line":6,"type":"Integer","value":3}},{"column":17,"kind":"Argument","line":6,"name":"A","value":{"column":20,"kind":"LiteralExpression","line":6,"type":"Integer","value":1}}],"call":false,"callee":{"column":5,"kind":"NameExpression","line":6,"name":"Three"},"column":5,"id":2,"kind":"CallStatement","line":6},{"arguments":[{"column":22,"kind":"Argument","line":7,"name":"Y","value":{"column":25,"kind":"LiteralExpression","line":7,"type":"Integer","value":2}},{"column":28,"kind":"Argument","line":7,"name":"X","value":{"column":31,"kind":"LiteralExpression","line":7,"type":"Integer","value":1}}],"column":5,"id":3,"kind":"RaiseEventStatement","line":7,"name":"Moved"}],"column":1,"kind":"SubProcedure","line":3,"name":"Main","parameters":[]}],"version":{"column":1,"kind":"VersionDirective","line":1,"major":1,"minor":0}}
            """);

        Tree("S02-single-line-if", "Single-line If: then and else statement lists (else null when absent), statements before the If on its line, ids for the If and then for each statement inside it", ["CS §16.1", "CS §16.5", "CS §15.3", "CS §15.5", "decision G.1"],
            Src("""
            Version 1.0

            Public Sub Main()
                If a Then b = 1
                If a > 1 Then b = 1: c = 2 Else b = 3: Exit Sub
                x = 0: If x Then Call Hello Else Hello
                If Not a Then Exit Sub
            End Sub
            """),
            """
            {"column":1,"kind":"Script","line":1,"members":[{"access":"Public","body":[{"column":5,"condition":{"column":8,"kind":"NameExpression","line":4,"name":"a"},"else":null,"id":0,"kind":"SingleLineIf","line":4,"then":[{"column":15,"id":1,"kind":"AssignmentStatement","let":false,"line":4,"target":{"column":15,"kind":"NameExpression","line":4,"name":"b"},"value":{"column":19,"kind":"LiteralExpression","line":4,"type":"Integer","value":1}}]},{"column":5,"condition":{"column":8,"kind":"BinaryExpression","left":{"column":8,"kind":"NameExpression","line":5,"name":"a"},"line":5,"operator":">","right":{"column":12,"kind":"LiteralExpression","line":5,"type":"Integer","value":1}},"else":[{"column":37,"id":5,"kind":"AssignmentStatement","let":false,"line":5,"target":{"column":37,"kind":"NameExpression","line":5,"name":"b"},"value":{"column":41,"kind":"LiteralExpression","line":5,"type":"Integer","value":3}},{"column":44,"id":6,"kind":"ExitStatement","line":5,"target":"Sub"}],"id":2,"kind":"SingleLineIf","line":5,"then":[{"column":19,"id":3,"kind":"AssignmentStatement","let":false,"line":5,"target":{"column":19,"kind":"NameExpression","line":5,"name":"b"},"value":{"column":23,"kind":"LiteralExpression","line":5,"type":"Integer","value":1}},{"column":26,"id":4,"kind":"AssignmentStatement","let":false,"line":5,"target":{"column":26,"kind":"NameExpression","line":5,"name":"c"},"value":{"column":30,"kind":"LiteralExpression","line":5,"type":"Integer","value":2}}]},{"column":5,"id":7,"kind":"AssignmentStatement","let":false,"line":6,"target":{"column":5,"kind":"NameExpression","line":6,"name":"x"},"value":{"column":9,"kind":"LiteralExpression","line":6,"type":"Integer","value":0}},{"column":12,"condition":{"column":15,"kind":"NameExpression","line":6,"name":"x"},"else":[{"arguments":[],"call":false,"callee":{"column":38,"kind":"NameExpression","line":6,"name":"Hello"},"column":38,"id":10,"kind":"CallStatement","line":6}],"id":8,"kind":"SingleLineIf","line":6,"then":[{"arguments":[],"call":true,"callee":{"column":27,"kind":"NameExpression","line":6,"name":"Hello"},"column":22,"id":9,"kind":"CallStatement","line":6}]},{"column":5,"condition":{"column":8,"kind":"UnaryExpression","line":7,"operand":{"column":12,"kind":"NameExpression","line":7,"name":"a"},"operator":"Not"},"else":null,"id":11,"kind":"SingleLineIf","line":7,"then":[{"column":19,"id":12,"kind":"ExitStatement","line":7,"target":"Sub"}]}],"column":1,"kind":"SubProcedure","line":3,"name":"Main","parameters":[]}],"version":{"column":1,"kind":"VersionDirective","line":1,"major":1,"minor":0}}
            """);

        Tree("S02-if-block", "Block If with ElseIf and Else clauses (each with its own id), a nested If, an empty clause and a label in a body", ["CS §16.1", "CS §16.5", "CS §15.3", "decision G.1"],
            Src("""
            Version 1.0

            Public Sub Main()
                If a = 1 Then
                    b = 1
                ElseIf a = 2 Then
                    If c Then
                        b = 2
                    End If
                ElseIf a = 3 Then
                Else
                    b = 3
            L1:
                End If
                If a Then
                End If
            End Sub
            """),
            """
            {"column":1,"kind":"Script","line":1,"members":[{"access":"Public","body":[{"body":[{"column":9,"id":1,"kind":"AssignmentStatement","let":false,"line":5,"target":{"column":9,"kind":"NameExpression","line":5,"name":"b"},"value":{"column":13,"kind":"LiteralExpression","line":5,"type":"Integer","value":1}}],"column":5,"condition":{"column":8,"kind":"BinaryExpression","left":{"column":8,"kind":"NameExpression","line":4,"name":"a"},"line":4,"operator":"=","right":{"column":12,"kind":"LiteralExpression","line":4,"type":"Integer","value":1}},"else":{"body":[{"column":9,"id":7,"kind":"AssignmentStatement","let":false,"line":12,"target":{"column":9,"kind":"NameExpression","line":12,"name":"b"},"value":{"column":13,"kind":"LiteralExpression","line":12,"type":"Integer","value":3}},{"column":1,"kind":"Label","line":13,"name":"L1"}],"column":5,"id":6,"kind":"ElseClause","line":11},"elseIfs":[{"body":[{"body":[{"column":13,"id":4,"kind":"AssignmentStatement","let":false,"line":8,"target":{"column":13,"kind":"NameExpression","line":8,"name":"b"},"value":{"column":17,"kind":"LiteralExpression","line":8,"type":"Integer","value":2}}],"column":9,"condition":{"column":12,"kind":"NameExpression","line":7,"name":"c"},"else":null,"elseIfs":[],"id":3,"kind":"IfBlock","line":7}],"column":5,"condition":{"column":12,"kind":"BinaryExpression","left":{"column":12,"kind":"NameExpression","line":6,"name":"a"},"line":6,"operator":"=","right":{"column":16,"kind":"LiteralExpression","line":6,"type":"Integer","value":2}},"id":2,"kind":"ElseIfClause","line":6},{"body":[],"column":5,"condition":{"column":12,"kind":"BinaryExpression","left":{"column":12,"kind":"NameExpression","line":10,"name":"a"},"line":10,"operator":"=","right":{"column":16,"kind":"LiteralExpression","line":10,"type":"Integer","value":3}},"id":5,"kind":"ElseIfClause","line":10}],"id":0,"kind":"IfBlock","line":4},{"body":[],"column":5,"condition":{"column":8,"kind":"NameExpression","line":15,"name":"a"},"else":null,"elseIfs":[],"id":8,"kind":"IfBlock","line":15}],"column":1,"kind":"SubProcedure","line":3,"name":"Main","parameters":[]}],"version":{"column":1,"kind":"VersionDirective","line":1,"major":1,"minor":0}}
            """);

        Tree("S02-select-case", "Select Case: value, range and Is items with every comparison operator, Case Else, an empty case, a blank line before the first Case", ["CS §16.1", "CS §16.5", "CS §15.3", "CS §15.5", "decision G.1"],
            Src("""
            Version 1.0

            Public Sub Main()
                Select Case x + 1

                Case 1, 3 To 5, Is >= 10
                    y = 1
                Case Is = 0, Is <> 2, Is < -1, Is > 100, Is <= 7
                Case "a" To "z"
                    y = 2
                Case Else
                    y = 3
                End Select
                Select Case s
                Case s
                End Select
            End Sub
            """),
            """
            {"column":1,"kind":"Script","line":1,"members":[{"access":"Public","body":[{"cases":[{"body":[{"column":9,"id":2,"kind":"AssignmentStatement","let":false,"line":7,"target":{"column":9,"kind":"NameExpression","line":7,"name":"y"},"value":{"column":13,"kind":"LiteralExpression","line":7,"type":"Integer","value":1}}],"column":5,"id":1,"items":[{"column":10,"kind":"CaseValue","line":6,"value":{"column":10,"kind":"LiteralExpression","line":6,"type":"Integer","value":1}},{"column":13,"kind":"CaseRange","line":6,"lower":{"column":13,"kind":"LiteralExpression","line":6,"type":"Integer","value":3},"upper":{"column":18,"kind":"LiteralExpression","line":6,"type":"Integer","value":5}},{"column":21,"kind":"CaseIs","line":6,"operator":">=","value":{"column":27,"kind":"LiteralExpression","line":6,"type":"Integer","value":10}}],"kind":"CaseClause","line":6},{"body":[],"column":5,"id":3,"items":[{"column":10,"kind":"CaseIs","line":8,"operator":"=","value":{"column":15,"kind":"LiteralExpression","line":8,"type":"Integer","value":0}},{"column":18,"kind":"CaseIs","line":8,"operator":"<>","value":{"column":24,"kind":"LiteralExpression","line":8,"type":"Integer","value":2}},{"column":27,"kind":"CaseIs","line":8,"operator":"<","value":{"column":32,"kind":"UnaryExpression","line":8,"operand":{"column":33,"kind":"LiteralExpression","line":8,"type":"Integer","value":1},"operator":"-"}},{"column":36,"kind":"CaseIs","line":8,"operator":">","value":{"column":41,"kind":"LiteralExpression","line":8,"type":"Integer","value":100}},{"column":46,"kind":"CaseIs","line":8,"operator":"<=","value":{"column":52,"kind":"LiteralExpression","line":8,"type":"Integer","value":7}}],"kind":"CaseClause","line":8},{"body":[{"column":9,"id":5,"kind":"AssignmentStatement","let":false,"line":10,"target":{"column":9,"kind":"NameExpression","line":10,"name":"y"},"value":{"column":13,"kind":"LiteralExpression","line":10,"type":"Integer","value":2}}],"column":5,"id":4,"items":[{"column":10,"kind":"CaseRange","line":9,"lower":{"column":10,"kind":"LiteralExpression","line":9,"type":"String","value":"a"},"upper":{"column":17,"kind":"LiteralExpression","line":9,"type":"String","value":"z"}}],"kind":"CaseClause","line":9}],"column":5,"else":{"body":[{"column":9,"id":7,"kind":"AssignmentStatement","let":false,"line":12,"target":{"column":9,"kind":"NameExpression","line":12,"name":"y"},"value":{"column":13,"kind":"LiteralExpression","line":12,"type":"Integer","value":3}}],"column":5,"id":6,"kind":"CaseElseClause","line":11},"expression":{"column":17,"kind":"BinaryExpression","left":{"column":17,"kind":"NameExpression","line":4,"name":"x"},"line":4,"operator":"+","right":{"column":21,"kind":"LiteralExpression","line":4,"type":"Integer","value":1}},"id":0,"kind":"SelectBlock","line":4},{"cases":[{"body":[],"column":5,"id":9,"items":[{"column":10,"kind":"CaseValue","line":15,"value":{"column":10,"kind":"NameExpression","line":15,"name":"s"}}],"kind":"CaseClause","line":15}],"column":5,"else":null,"expression":{"column":17,"kind":"NameExpression","line":14,"name":"s"},"id":8,"kind":"SelectBlock","line":14}],"column":1,"kind":"SubProcedure","line":3,"name":"Main","parameters":[]}],"version":{"column":1,"kind":"VersionDirective","line":1,"major":1,"minor":0}}
            """);

        Tree("S02-loops", "For with and without Step and the name after Next; Do with a condition at the top, at the bottom or none; While \u2026 Wend; Exit For and Exit Do", ["CS §16.1", "CS §16.5", "CS §15.3", "decision G.1"],
            Src("""
            Version 1.0

            Public Sub Main()
                For i = 1 To 10 Step -2
                    If i = 3 Then Exit For
                Next i
                For j = a(1) To n
                Next
                Do While x < 3
                    x = x + 1
                Loop
                Do
                    Exit Do
                Loop Until x
                Do Until Done()
                Loop
                Do
                Loop
                While x > 0
                    x = x - 1
                Wend
            End Sub
            """),
            """
            {"column":1,"kind":"Script","line":1,"members":[{"access":"Public","body":[{"body":[{"column":9,"condition":{"column":12,"kind":"BinaryExpression","left":{"column":12,"kind":"NameExpression","line":5,"name":"i"},"line":5,"operator":"=","right":{"column":16,"kind":"LiteralExpression","line":5,"type":"Integer","value":3}},"else":null,"id":1,"kind":"SingleLineIf","line":5,"then":[{"column":23,"id":2,"kind":"ExitStatement","line":5,"target":"For"}]}],"column":5,"end":{"column":18,"kind":"LiteralExpression","line":4,"type":"Integer","value":10},"id":0,"kind":"ForBlock","line":4,"next":"i","start":{"column":13,"kind":"LiteralExpression","line":4,"type":"Integer","value":1},"step":{"column":26,"kind":"UnaryExpression","line":4,"operand":{"column":27,"kind":"LiteralExpression","line":4,"type":"Integer","value":2},"operator":"-"},"variable":"i"},{"body":[],"column":5,"end":{"column":21,"kind":"NameExpression","line":7,"name":"n"},"id":3,"kind":"ForBlock","line":7,"next":null,"start":{"arguments":[{"column":15,"kind":"Argument","line":7,"name":null,"value":{"column":15,"kind":"LiteralExpression","line":7,"type":"Integer","value":1}}],"column":13,"kind":"InvocationExpression","line":7,"target":{"column":13,"kind":"NameExpression","line":7,"name":"a"}},"step":null,"variable":"j"},{"body":[{"column":9,"id":5,"kind":"AssignmentStatement","let":false,"line":10,"target":{"column":9,"kind":"NameExpression","line":10,"name":"x"},"value":{"column":13,"kind":"BinaryExpression","left":{"column":13,"kind":"NameExpression","line":10,"name":"x"},"line":10,"operator":"+","right":{"column":17,"kind":"LiteralExpression","line":10,"type":"Integer","value":1}}}],"column":5,"doCondition":{"column":8,"condition":{"column":14,"kind":"BinaryExpression","left":{"column":14,"kind":"NameExpression","line":9,"name":"x"},"line":9,"operator":"<","right":{"column":18,"kind":"LiteralExpression","line":9,"type":"Integer","value":3}},"kind":"LoopCondition","line":9,"until":false},"id":4,"kind":"DoBlock","line":9,"loopCondition":null},{"body":[{"column":9,"id":7,"kind":"ExitStatement","line":13,"target":"Do"}],"column":5,"doCondition":null,"id":6,"kind":"DoBlock","line":12,"loopCondition":{"column":10,"condition":{"column":16,"kind":"NameExpression","line":14,"name":"x"},"kind":"LoopCondition","line":14,"until":true}},{"body":[],"column":5,"doCondition":{"column":8,"condition":{"arguments":[],"column":14,"kind":"InvocationExpression","line":15,"target":{"column":14,"kind":"NameExpression","line":15,"name":"Done"}},"kind":"LoopCondition","line":15,"until":true},"id":8,"kind":"DoBlock","line":15,"loopCondition":null},{"body":[],"column":5,"doCondition":null,"id":9,"kind":"DoBlock","line":17,"loopCondition":null},{"body":[{"column":9,"id":11,"kind":"AssignmentStatement","let":false,"line":20,"target":{"column":9,"kind":"NameExpression","line":20,"name":"x"},"value":{"column":13,"kind":"BinaryExpression","left":{"column":13,"kind":"NameExpression","line":20,"name":"x"},"line":20,"operator":"-","right":{"column":17,"kind":"LiteralExpression","line":20,"type":"Integer","value":1}}}],"column":5,"condition":{"column":11,"kind":"BinaryExpression","left":{"column":11,"kind":"NameExpression","line":19,"name":"x"},"line":19,"operator":">","right":{"column":15,"kind":"LiteralExpression","line":19,"type":"Integer","value":0}},"id":10,"kind":"WhileBlock","line":19}],"column":1,"kind":"SubProcedure","line":3,"name":"Main","parameters":[]}],"version":{"column":1,"kind":"VersionDirective","line":1,"major":1,"minor":0}}
            """);

        Tree("S02-with-parallel", "With on a designator, .member inside With (target null) and nested With; Parallel and Parallel Any with Branch clauses (each with an id)", ["CS §16.1", "CS §16.5", "CS §15.3", "CS §9.4", "decision G.1"],
            Src("""
            Version 1.0

            Public Sub Main()
                With Shapes(2).Corners(1)
                    .X = .Y + 1
                    With .Inner
                        .Z = Owl.Position.X
                    End With
                End With
                Parallel
                Branch
                    Owl.Play "Wave"
                Branch
                    Wait For Owl.Done
                    Sleep 10
                End Parallel
                Parallel Any
                Branch
                Branch
                    Sleep 1
                End Parallel
            End Sub
            """),
            """
            {"column":1,"kind":"Script","line":1,"members":[{"access":"Public","body":[{"body":[{"column":9,"id":1,"kind":"AssignmentStatement","let":false,"line":5,"target":{"column":9,"kind":"MemberAccess","line":5,"member":"X","target":null},"value":{"column":14,"kind":"BinaryExpression","left":{"column":14,"kind":"MemberAccess","line":5,"member":"Y","target":null},"line":5,"operator":"+","right":{"column":19,"kind":"LiteralExpression","line":5,"type":"Integer","value":1}}},{"body":[{"column":13,"id":3,"kind":"AssignmentStatement","let":false,"line":7,"target":{"column":13,"kind":"MemberAccess","line":7,"member":"Z","target":null},"value":{"column":18,"kind":"MemberAccess","line":7,"member":"X","target":{"column":18,"kind":"MemberAccess","line":7,"member":"Position","target":{"column":18,"kind":"NameExpression","line":7,"name":"Owl"}}}}],"column":9,"expression":{"column":14,"kind":"MemberAccess","line":6,"member":"Inner","target":null},"id":2,"kind":"WithBlock","line":6}],"column":5,"expression":{"arguments":[{"column":28,"kind":"Argument","line":4,"name":null,"value":{"column":28,"kind":"LiteralExpression","line":4,"type":"Integer","value":1}}],"column":10,"kind":"InvocationExpression","line":4,"target":{"column":10,"kind":"MemberAccess","line":4,"member":"Corners","target":{"arguments":[{"column":17,"kind":"Argument","line":4,"name":null,"value":{"column":17,"kind":"LiteralExpression","line":4,"type":"Integer","value":2}}],"column":10,"kind":"InvocationExpression","line":4,"target":{"column":10,"kind":"NameExpression","line":4,"name":"Shapes"}}}},"id":0,"kind":"WithBlock","line":4},{"any":false,"branches":[{"body":[{"arguments":[{"column":18,"kind":"Argument","line":12,"name":null,"value":{"column":18,"kind":"LiteralExpression","line":12,"type":"String","value":"Wave"}}],"call":false,"callee":{"column":9,"kind":"MemberAccess","line":12,"member":"Play","target":{"column":9,"kind":"NameExpression","line":12,"name":"Owl"}},"column":9,"id":6,"kind":"CallStatement","line":12}],"column":5,"id":5,"kind":"BranchClause","line":11},{"body":[{"captures":[],"column":9,"event":"Done","id":8,"kind":"WaitForStatement","line":14,"object":"Owl"},{"column":9,"duration":{"column":15,"kind":"LiteralExpression","line":15,"type":"Integer","value":10},"id":9,"kind":"SleepStatement","line":15}],"column":5,"id":7,"kind":"BranchClause","line":13}],"column":5,"id":4,"kind":"ParallelBlock","line":10},{"any":true,"branches":[{"body":[],"column":5,"id":11,"kind":"BranchClause","line":18},{"body":[{"column":9,"duration":{"column":15,"kind":"LiteralExpression","line":20,"type":"Integer","value":1},"id":13,"kind":"SleepStatement","line":20}],"column":5,"id":12,"kind":"BranchClause","line":19}],"column":5,"id":10,"kind":"ParallelBlock","line":17}],"column":1,"kind":"SubProcedure","line":3,"name":"Main","parameters":[]}],"version":{"column":1,"kind":"VersionDirective","line":1,"major":1,"minor":0}}
            """);

        Tree("S02-precedence", "Operator precedence and associativity as nesting: unary minus and ^ (CS §15.5 rule 11), * / above \\ above Mod above + -, & below + -, Not over a comparison, the logical chain, left-associative comparisons, Is Nothing, parentheses", ["CS §16.1", "CS §16.5", "CS §15.4", "CS §15.5", "CS §6.7"],
            Src("""
            Version 1.0

            Public Sub Main()
                r = -2 ^ 2
                r = 2 ^ -1
                r = 2 ^ 3 ^ 2
                r = a + b * c - d / e
                r = a \ b * c Mod d
                r = a & b + c
                r = Not a = b And c Or d Xor e Eqv f Imp g
                r = a < b = c
                r = a * -b
                r = (a + b) * c
                r = c Is Nothing
                r = - - a
            End Sub
            """),
            """
            {"column":1,"kind":"Script","line":1,"members":[{"access":"Public","body":[{"column":5,"id":0,"kind":"AssignmentStatement","let":false,"line":4,"target":{"column":5,"kind":"NameExpression","line":4,"name":"r"},"value":{"column":9,"kind":"UnaryExpression","line":4,"operand":{"column":10,"kind":"BinaryExpression","left":{"column":10,"kind":"LiteralExpression","line":4,"type":"Integer","value":2},"line":4,"operator":"^","right":{"column":14,"kind":"LiteralExpression","line":4,"type":"Integer","value":2}},"operator":"-"}},{"column":5,"id":1,"kind":"AssignmentStatement","let":false,"line":5,"target":{"column":5,"kind":"NameExpression","line":5,"name":"r"},"value":{"column":9,"kind":"BinaryExpression","left":{"column":9,"kind":"LiteralExpression","line":5,"type":"Integer","value":2},"line":5,"operator":"^","right":{"column":13,"kind":"UnaryExpression","line":5,"operand":{"column":14,"kind":"LiteralExpression","line":5,"type":"Integer","value":1},"operator":"-"}}},{"column":5,"id":2,"kind":"AssignmentStatement","let":false,"line":6,"target":{"column":5,"kind":"NameExpression","line":6,"name":"r"},"value":{"column":9,"kind":"BinaryExpression","left":{"column":9,"kind":"BinaryExpression","left":{"column":9,"kind":"LiteralExpression","line":6,"type":"Integer","value":2},"line":6,"operator":"^","right":{"column":13,"kind":"LiteralExpression","line":6,"type":"Integer","value":3}},"line":6,"operator":"^","right":{"column":17,"kind":"LiteralExpression","line":6,"type":"Integer","value":2}}},{"column":5,"id":3,"kind":"AssignmentStatement","let":false,"line":7,"target":{"column":5,"kind":"NameExpression","line":7,"name":"r"},"value":{"column":9,"kind":"BinaryExpression","left":{"column":9,"kind":"BinaryExpression","left":{"column":9,"kind":"NameExpression","line":7,"name":"a"},"line":7,"operator":"+","right":{"column":13,"kind":"BinaryExpression","left":{"column":13,"kind":"NameExpression","line":7,"name":"b"},"line":7,"operator":"*","right":{"column":17,"kind":"NameExpression","line":7,"name":"c"}}},"line":7,"operator":"-","right":{"column":21,"kind":"BinaryExpression","left":{"column":21,"kind":"NameExpression","line":7,"name":"d"},"line":7,"operator":"/","right":{"column":25,"kind":"NameExpression","line":7,"name":"e"}}}},{"column":5,"id":4,"kind":"AssignmentStatement","let":false,"line":8,"target":{"column":5,"kind":"NameExpression","line":8,"name":"r"},"value":{"column":9,"kind":"BinaryExpression","left":{"column":9,"kind":"BinaryExpression","left":{"column":9,"kind":"NameExpression","line":8,"name":"a"},"line":8,"operator":"\\","right":{"column":13,"kind":"BinaryExpression","left":{"column":13,"kind":"NameExpression","line":8,"name":"b"},"line":8,"operator":"*","right":{"column":17,"kind":"NameExpression","line":8,"name":"c"}}},"line":8,"operator":"Mod","right":{"column":23,"kind":"NameExpression","line":8,"name":"d"}}},{"column":5,"id":5,"kind":"AssignmentStatement","let":false,"line":9,"target":{"column":5,"kind":"NameExpression","line":9,"name":"r"},"value":{"column":9,"kind":"BinaryExpression","left":{"column":9,"kind":"NameExpression","line":9,"name":"a"},"line":9,"operator":"&","right":{"column":13,"kind":"BinaryExpression","left":{"column":13,"kind":"NameExpression","line":9,"name":"b"},"line":9,"operator":"+","right":{"column":17,"kind":"NameExpression","line":9,"name":"c"}}}},{"column":5,"id":6,"kind":"AssignmentStatement","let":false,"line":10,"target":{"column":5,"kind":"NameExpression","line":10,"name":"r"},"value":{"column":9,"kind":"BinaryExpression","left":{"column":9,"kind":"BinaryExpression","left":{"column":9,"kind":"BinaryExpression","left":{"column":9,"kind":"BinaryExpression","left":{"column":9,"kind":"BinaryExpression","left":{"column":9,"kind":"UnaryExpression","line":10,"operand":{"column":13,"kind":"BinaryExpression","left":{"column":13,"kind":"NameExpression","line":10,"name":"a"},"line":10,"operator":"=","right":{"column":17,"kind":"NameExpression","line":10,"name":"b"}},"operator":"Not"},"line":10,"operator":"And","right":{"column":23,"kind":"NameExpression","line":10,"name":"c"}},"line":10,"operator":"Or","right":{"column":28,"kind":"NameExpression","line":10,"name":"d"}},"line":10,"operator":"Xor","right":{"column":34,"kind":"NameExpression","line":10,"name":"e"}},"line":10,"operator":"Eqv","right":{"column":40,"kind":"NameExpression","line":10,"name":"f"}},"line":10,"operator":"Imp","right":{"column":46,"kind":"NameExpression","line":10,"name":"g"}}},{"column":5,"id":7,"kind":"AssignmentStatement","let":false,"line":11,"target":{"column":5,"kind":"NameExpression","line":11,"name":"r"},"value":{"column":9,"kind":"BinaryExpression","left":{"column":9,"kind":"BinaryExpression","left":{"column":9,"kind":"NameExpression","line":11,"name":"a"},"line":11,"operator":"<","right":{"column":13,"kind":"NameExpression","line":11,"name":"b"}},"line":11,"operator":"=","right":{"column":17,"kind":"NameExpression","line":11,"name":"c"}}},{"column":5,"id":8,"kind":"AssignmentStatement","let":false,"line":12,"target":{"column":5,"kind":"NameExpression","line":12,"name":"r"},"value":{"column":9,"kind":"BinaryExpression","left":{"column":9,"kind":"NameExpression","line":12,"name":"a"},"line":12,"operator":"*","right":{"column":13,"kind":"UnaryExpression","line":12,"operand":{"column":14,"kind":"NameExpression","line":12,"name":"b"},"operator":"-"}}},{"column":5,"id":9,"kind":"AssignmentStatement","let":false,"line":13,"target":{"column":5,"kind":"NameExpression","line":13,"name":"r"},"value":{"column":9,"kind":"BinaryExpression","left":{"column":9,"expression":{"column":10,"kind":"BinaryExpression","left":{"column":10,"kind":"NameExpression","line":13,"name":"a"},"line":13,"operator":"+","right":{"column":14,"kind":"NameExpression","line":13,"name":"b"}},"kind":"ParenthesizedExpression","line":13},"line":13,"operator":"*","right":{"column":19,"kind":"NameExpression","line":13,"name":"c"}}},{"column":5,"id":10,"kind":"AssignmentStatement","let":false,"line":14,"target":{"column":5,"kind":"NameExpression","line":14,"name":"r"},"value":{"column":9,"kind":"BinaryExpression","left":{"column":9,"kind":"NameExpression","line":14,"name":"c"},"line":14,"operator":"Is","right":{"column":14,"kind":"LiteralExpression","line":14,"type":"Nothing","value":null}}},{"column":5,"id":11,"kind":"AssignmentStatement","let":false,"line":15,"target":{"column":5,"kind":"NameExpression","line":15,"name":"r"},"value":{"column":9,"kind":"UnaryExpression","line":15,"operand":{"column":11,"kind":"UnaryExpression","line":15,"operand":{"column":13,"kind":"NameExpression","line":15,"name":"a"},"operator":"-"},"operator":"-"}}],"column":1,"kind":"SubProcedure","line":3,"name":"Main","parameters":[]}],"version":{"column":1,"kind":"VersionDirective","line":1,"major":1,"minor":0}}
            """);

        Tree("S02-literals", "Literal nodes: Integer/Long by value, a decimal above 2,147,483,647 is a Double, &H and &O are Long (two's complement), Double as source text, strings with \"\" reduced and non-BMP content, Boolean, Nothing, a sign is a unary minus", ["CS §16.1", "CS §16.5", "CS §4.2"],
            "Version 1.0\u000a\u000aPublic Sub Main()\u000a    v = 32767\u000a    v = 32768\u000a    v = 2147483647\u000a    v = 2147483648\u000a    v = -32768\u000a    v = &HFFFF\u000a    v = &hffffffff\u000a    v = &O17\u000a    v = &H7FFFFFFF\u000a    v = 1.5\u000a    v = .5\u000a    v = 2.\u000a    v = 1E3\u000a    v = 1.5e-3\u000a    v = 0.10\u000a    v = \"say \"\"hi\"\"\"\u000a    v = \"\"\u000a    v = \"\U0001f600é\"\u000a    v = True\u000a    v = false\u000a    v = Nothing\u000aEnd Sub\u000a",
            """
            {"column":1,"kind":"Script","line":1,"members":[{"access":"Public","body":[{"column":5,"id":0,"kind":"AssignmentStatement","let":false,"line":4,"target":{"column":5,"kind":"NameExpression","line":4,"name":"v"},"value":{"column":9,"kind":"LiteralExpression","line":4,"type":"Integer","value":32767}},{"column":5,"id":1,"kind":"AssignmentStatement","let":false,"line":5,"target":{"column":5,"kind":"NameExpression","line":5,"name":"v"},"value":{"column":9,"kind":"LiteralExpression","line":5,"type":"Long","value":32768}},{"column":5,"id":2,"kind":"AssignmentStatement","let":false,"line":6,"target":{"column":5,"kind":"NameExpression","line":6,"name":"v"},"value":{"column":9,"kind":"LiteralExpression","line":6,"type":"Long","value":2147483647}},{"column":5,"id":3,"kind":"AssignmentStatement","let":false,"line":7,"target":{"column":5,"kind":"NameExpression","line":7,"name":"v"},"value":{"column":9,"kind":"LiteralExpression","line":7,"type":"Double","value":"2147483648"}},{"column":5,"id":4,"kind":"AssignmentStatement","let":false,"line":8,"target":{"column":5,"kind":"NameExpression","line":8,"name":"v"},"value":{"column":9,"kind":"UnaryExpression","line":8,"operand":{"column":10,"kind":"LiteralExpression","line":8,"type":"Long","value":32768},"operator":"-"}},{"column":5,"id":5,"kind":"AssignmentStatement","let":false,"line":9,"target":{"column":5,"kind":"NameExpression","line":9,"name":"v"},"value":{"column":9,"kind":"LiteralExpression","line":9,"type":"Long","value":65535}},{"column":5,"id":6,"kind":"AssignmentStatement","let":false,"line":10,"target":{"column":5,"kind":"NameExpression","line":10,"name":"v"},"value":{"column":9,"kind":"LiteralExpression","line":10,"type":"Long","value":-1}},{"column":5,"id":7,"kind":"AssignmentStatement","let":false,"line":11,"target":{"column":5,"kind":"NameExpression","line":11,"name":"v"},"value":{"column":9,"kind":"LiteralExpression","line":11,"type":"Long","value":15}},{"column":5,"id":8,"kind":"AssignmentStatement","let":false,"line":12,"target":{"column":5,"kind":"NameExpression","line":12,"name":"v"},"value":{"column":9,"kind":"LiteralExpression","line":12,"type":"Long","value":2147483647}},{"column":5,"id":9,"kind":"AssignmentStatement","let":false,"line":13,"target":{"column":5,"kind":"NameExpression","line":13,"name":"v"},"value":{"column":9,"kind":"LiteralExpression","line":13,"type":"Double","value":"1.5"}},{"column":5,"id":10,"kind":"AssignmentStatement","let":false,"line":14,"target":{"column":5,"kind":"NameExpression","line":14,"name":"v"},"value":{"column":9,"kind":"LiteralExpression","line":14,"type":"Double","value":".5"}},{"column":5,"id":11,"kind":"AssignmentStatement","let":false,"line":15,"target":{"column":5,"kind":"NameExpression","line":15,"name":"v"},"value":{"column":9,"kind":"LiteralExpression","line":15,"type":"Double","value":"2."}},{"column":5,"id":12,"kind":"AssignmentStatement","let":false,"line":16,"target":{"column":5,"kind":"NameExpression","line":16,"name":"v"},"value":{"column":9,"kind":"LiteralExpression","line":16,"type":"Double","value":"1E3"}},{"column":5,"id":13,"kind":"AssignmentStatement","let":false,"line":17,"target":{"column":5,"kind":"NameExpression","line":17,"name":"v"},"value":{"column":9,"kind":"LiteralExpression","line":17,"type":"Double","value":"1.5e-3"}},{"column":5,"id":14,"kind":"AssignmentStatement","let":false,"line":18,"target":{"column":5,"kind":"NameExpression","line":18,"name":"v"},"value":{"column":9,"kind":"LiteralExpression","line":18,"type":"Double","value":"0.10"}},{"column":5,"id":15,"kind":"AssignmentStatement","let":false,"line":19,"target":{"column":5,"kind":"NameExpression","line":19,"name":"v"},"value":{"column":9,"kind":"LiteralExpression","line":19,"type":"String","value":"say \"hi\""}},{"column":5,"id":16,"kind":"AssignmentStatement","let":false,"line":20,"target":{"column":5,"kind":"NameExpression","line":20,"name":"v"},"value":{"column":9,"kind":"LiteralExpression","line":20,"type":"String","value":""}},{"column":5,"id":17,"kind":"AssignmentStatement","let":false,"line":21,"target":{"column":5,"kind":"NameExpression","line":21,"name":"v"},"value":{"column":9,"kind":"LiteralExpression","line":21,"type":"String","value":"😀é"}},{"column":5,"id":18,"kind":"AssignmentStatement","let":false,"line":22,"target":{"column":5,"kind":"NameExpression","line":22,"name":"v"},"value":{"column":9,"kind":"LiteralExpression","line":22,"type":"Boolean","value":true}},{"column":5,"id":19,"kind":"AssignmentStatement","let":false,"line":23,"target":{"column":5,"kind":"NameExpression","line":23,"name":"v"},"value":{"column":9,"kind":"LiteralExpression","line":23,"type":"Boolean","value":false}},{"column":5,"id":20,"kind":"AssignmentStatement","let":false,"line":24,"target":{"column":5,"kind":"NameExpression","line":24,"name":"v"},"value":{"column":9,"kind":"LiteralExpression","line":24,"type":"Nothing","value":null}}],"column":1,"kind":"SubProcedure","line":3,"name":"Main","parameters":[]}],"version":{"column":1,"kind":"VersionDirective","line":1,"major":1,"minor":0}}
            """);

        Tree("S02-spelling", "Keywords in any case are recorded in canonical spelling (access, types, operators, Exit targets); names, labels, $-function names and member names (also a keyword member) as written", ["CS §16.1", "CS §16.5", "CS §4.3", "CS §16.1"],
            Src("""
            version 1.0
            option explicit
            dim count as long
            private type point
                x as double
            end type

            public sub main()
                dim s as string
                s = left$(s, 1) & Left(s, 2) & String$(3, "a") & ucase(s)
                owl.stop
                if count mod 2 = 0 and not done then exit sub
                on error goto handler
                call MAIN
            handler:
            end sub
            """),
            """
            {"column":1,"kind":"Script","line":1,"members":[{"column":1,"kind":"OptionExplicitStatement","line":2},{"column":1,"id":null,"kind":"DimStatement","line":3,"variables":[{"bounds":null,"column":5,"kind":"Variable","line":3,"name":"count","type":"Long"}],"withEvents":false},{"column":1,"fields":[{"bounds":null,"column":5,"kind":"Field","line":5,"name":"x","type":"Double"}],"kind":"TypeDeclaration","line":4,"name":"point","private":true},{"access":"Public","body":[{"column":5,"id":0,"kind":"DimStatement","line":9,"variables":[{"bounds":null,"column":9,"kind":"Variable","line":9,"name":"s","type":"String"}],"withEvents":false},{"column":5,"id":1,"kind":"AssignmentStatement","let":false,"line":10,"target":{"column":5,"kind":"NameExpression","line":10,"name":"s"},"value":{"column":9,"kind":"BinaryExpression","left":{"column":9,"kind":"BinaryExpression","left":{"column":9,"kind":"BinaryExpression","left":{"arguments":[{"column":15,"kind":"Argument","line":10,"name":null,"value":{"column":15,"kind":"NameExpression","line":10,"name":"s"}},{"column":18,"kind":"Argument","line":10,"name":null,"value":{"column":18,"kind":"LiteralExpression","line":10,"type":"Integer","value":1}}],"column":9,"kind":"InvocationExpression","line":10,"target":{"column":9,"kind":"NameExpression","line":10,"name":"left$"}},"line":10,"operator":"&","right":{"arguments":[{"column":28,"kind":"Argument","line":10,"name":null,"value":{"column":28,"kind":"NameExpression","line":10,"name":"s"}},{"column":31,"kind":"Argument","line":10,"name":null,"value":{"column":31,"kind":"LiteralExpression","line":10,"type":"Integer","value":2}}],"column":23,"kind":"InvocationExpression","line":10,"target":{"column":23,"kind":"NameExpression","line":10,"name":"Left"}}},"line":10,"operator":"&","right":{"arguments":[{"column":44,"kind":"Argument","line":10,"name":null,"value":{"column":44,"kind":"LiteralExpression","line":10,"type":"Integer","value":3}},{"column":47,"kind":"Argument","line":10,"name":null,"value":{"column":47,"kind":"LiteralExpression","line":10,"type":"String","value":"a"}}],"column":36,"kind":"InvocationExpression","line":10,"target":{"column":36,"kind":"NameExpression","line":10,"name":"String$"}}},"line":10,"operator":"&","right":{"arguments":[{"column":60,"kind":"Argument","line":10,"name":null,"value":{"column":60,"kind":"NameExpression","line":10,"name":"s"}}],"column":54,"kind":"InvocationExpression","line":10,"target":{"column":54,"kind":"NameExpression","line":10,"name":"ucase"}}}},{"arguments":[],"call":false,"callee":{"column":5,"kind":"MemberAccess","line":11,"member":"stop","target":{"column":5,"kind":"NameExpression","line":11,"name":"owl"}},"column":5,"id":2,"kind":"CallStatement","line":11},{"column":5,"condition":{"column":8,"kind":"BinaryExpression","left":{"column":8,"kind":"BinaryExpression","left":{"column":8,"kind":"BinaryExpression","left":{"column":8,"kind":"NameExpression","line":12,"name":"count"},"line":12,"operator":"Mod","right":{"column":18,"kind":"LiteralExpression","line":12,"type":"Integer","value":2}},"line":12,"operator":"=","right":{"column":22,"kind":"LiteralExpression","line":12,"type":"Integer","value":0}},"line":12,"operator":"And","right":{"column":28,"kind":"UnaryExpression","line":12,"operand":{"column":32,"kind":"NameExpression","line":12,"name":"done"},"operator":"Not"}},"else":null,"id":3,"kind":"SingleLineIf","line":12,"then":[{"column":42,"id":4,"kind":"ExitStatement","line":12,"target":"Sub"}]},{"column":5,"id":5,"kind":"OnErrorStatement","label":"handler","line":13,"mode":"GoTo"},{"arguments":[],"call":true,"callee":{"column":10,"kind":"NameExpression","line":14,"name":"MAIN"},"column":5,"id":6,"kind":"CallStatement","line":14},{"column":1,"kind":"Label","line":15,"name":"handler"}],"column":1,"kind":"SubProcedure","line":8,"name":"main","parameters":[]}],"version":{"column":1,"kind":"VersionDirective","line":1,"major":1,"minor":0}}
            """);

        Tree("S02-positions", "Node positions: a version line after a comment and blank lines, a tab counts one column, columns in UTF-16 units after non-BMP characters, tokens after continuations keep their physical line and column; comments and Rem leave no node", ["CS §16.1", "CS §16.5", "CS §4.1", "CS §3.1"],
            "' a comment before the version line\u000a\u000a\u000aVersion 1.0\u000aPublic Sub Main()\u000a\u0009x = 1\u000a    s = \"\U0001f600\U0001f600\": t = s & _\u000a        \"end\"\u000a    If x Then _\u000a        y = 2\u000a    u = (1 + _\u000a2) ' comment\u000a    Rem a remark\u000aEnd Sub\u000a",
            """
            {"column":1,"kind":"Script","line":4,"members":[{"access":"Public","body":[{"column":2,"id":0,"kind":"AssignmentStatement","let":false,"line":6,"target":{"column":2,"kind":"NameExpression","line":6,"name":"x"},"value":{"column":6,"kind":"LiteralExpression","line":6,"type":"Integer","value":1}},{"column":5,"id":1,"kind":"AssignmentStatement","let":false,"line":7,"target":{"column":5,"kind":"NameExpression","line":7,"name":"s"},"value":{"column":9,"kind":"LiteralExpression","line":7,"type":"String","value":"😀😀"}},{"column":17,"id":2,"kind":"AssignmentStatement","let":false,"line":7,"target":{"column":17,"kind":"NameExpression","line":7,"name":"t"},"value":{"column":21,"kind":"BinaryExpression","left":{"column":21,"kind":"NameExpression","line":7,"name":"s"},"line":7,"operator":"&","right":{"column":9,"kind":"LiteralExpression","line":8,"type":"String","value":"end"}}},{"column":5,"condition":{"column":8,"kind":"NameExpression","line":9,"name":"x"},"else":null,"id":3,"kind":"SingleLineIf","line":9,"then":[{"column":9,"id":4,"kind":"AssignmentStatement","let":false,"line":10,"target":{"column":9,"kind":"NameExpression","line":10,"name":"y"},"value":{"column":13,"kind":"LiteralExpression","line":10,"type":"Integer","value":2}}]},{"column":5,"id":5,"kind":"AssignmentStatement","let":false,"line":11,"target":{"column":5,"kind":"NameExpression","line":11,"name":"u"},"value":{"column":9,"expression":{"column":10,"kind":"BinaryExpression","left":{"column":10,"kind":"LiteralExpression","line":11,"type":"Integer","value":1},"line":11,"operator":"+","right":{"column":1,"kind":"LiteralExpression","line":12,"type":"Integer","value":2}},"kind":"ParenthesizedExpression","line":11}}],"column":1,"kind":"SubProcedure","line":5,"name":"Main","parameters":[]}],"version":{"column":1,"kind":"VersionDirective","line":4,"major":1,"minor":0}}
            """);
    }
}
