using static CharacterRuntime.Conformance.Canonical;
using Map = System.Collections.Generic.SortedDictionary<string, object?>;

namespace CharacterRuntime.Conformance.Fixtures.Script;

/// <summary>
/// S17 <c>script-semantic</c> designs (Conformance.md §13.7, CS §16.7). As for the run designs, the full result (every symbol with every
/// member) is the C# runner's, accepted only when it satisfies the key assertions written here by hand from CS §5, §7, §11 and §16.7
/// (selector <c>r.path</c>, a path into the result with list indexes).
/// </summary>
public static partial class ScriptScenarios
{
    static Map Q(string op, long line, long column) => Obj(("op", op), ("line", line), ("column", column));
    static Map Members(string type) => Obj(("op", "members"), ("type", type));
    static Map Sym(string name, string kind, string? type, string? container, long? line, long? column) =>
        Obj(("name", name), ("kind", kind), ("type", type), ("container", container), ("line", line), ("column", column));

    /// <summary>The semantic designs: input (source, environment, builtins, queries) and key assertions.</summary>
    public static IReadOnlyList<Scenario> Semantics()
    {
        var list = new List<Scenario>();

        // CR LF line ends; a supplementary character before a reference on line 18 (two UTF-16 code units)
        string scopes = string.Join("\r\n",
            "Version 1.0",
            "Option Explicit",
            "Const Greeting As String = \"Hi\"",
            "Private Type Point",
            "    X As Long",
            "    Y As Long",
            "End Type",
            "Dim Owl As Character",
            "Dim Total As Long",
            "Dim Corners(1 To 4) As Point",
            "Event Done(ByVal Score As Long)",
            "Public Sub Main()",
            "    Dim Count As Long",
            "    Static Seen As Boolean",
            "    Const Limit As Integer = 3",
            "    On Error GoTo Failed",
            "    Set Owl = LoadCharacter(\"owl\")",
            "    total = Twice(Count) + Len(\"\U0001F600\") + Limit",
            "    Corners(2).X = Len(Greeting)",
            "    RaiseEvent Done(total)",
            "    Exit Sub",
            "Failed:",
            "    Owl.Play \"Sad\"",
            "End Sub",
            "Private Function Twice(ByVal V As Long) As Long",
            "    Twice = V * 2",
            "End Function",
            "");
        list.Add(new("S17-semantic-scopes", "Scopes, visible symbols and resolution ignoring case, with CR LF and UTF-16 columns", ["CS §16.7", "CS §5.1", "CS §4.1"],
            Obj(("source", scopes), ("queries", List(
                Q("scope", 13, 5), Q("scope", 9, 1), Q("scope", 26, 5), Q("visible", 18, 5),
                Q("symbol", 18, 5), Q("symbol", 18, 13), Q("symbol", 19, 16), Q("symbol", 19, 20), Q("symbol", 19, 24), Q("symbol", 16, 19),
                Q("symbol", 23, 9), Q("symbol", 3, 7), Q("symbol", 20, 16), Q("symbol", 10, 24), Q("symbol", 17, 15), Q("symbol", 18, 40),
                Q("symbol", 13, 9), Q("symbol", 26, 5), Q("symbol", 18, 11), Q("symbol", 18, 10)))),
            [
                Eq("r.complete", true),
                Eq("r.queries.0", Obj(("procedure", "Main"))), Eq("r.queries.1", Obj(("procedure", null))), Eq("r.queries.2", Obj(("procedure", "Twice"))),
                Eq("r.queries.3", List(
                    Obj(("name", "Count"), ("kind", "local")), Obj(("name", "Seen"), ("kind", "static")), Obj(("name", "Limit"), ("kind", "constant")),
                    Obj(("name", "Failed"), ("kind", "label")), Obj(("name", "Greeting"), ("kind", "constant")), Obj(("name", "Point"), ("kind", "record")),
                    Obj(("name", "Owl"), ("kind", "module-variable")), Obj(("name", "Total"), ("kind", "module-variable")),
                    Obj(("name", "Corners"), ("kind", "module-variable")), Obj(("name", "Done"), ("kind", "event")), Obj(("name", "Main"), ("kind", "sub")),
                    Obj(("name", "Twice"), ("kind", "function")))),
                Eq("r.queries.4.name", "Total"), Eq("r.queries.4.kind", "module-variable"), Eq("r.queries.4.line", 9L), Eq("r.queries.4.column", 5L),
                Eq("r.queries.5.name", "Twice"), Eq("r.queries.5.kind", "function"), Eq("r.queries.5.type", "Long"), Eq("r.queries.5.access", "Private"),
                Eq("r.queries.5.parameters", List(Obj(("name", "V"), ("type", "Long"), ("passing", "ByVal"), ("optional", false), ("default", null)))),
                Eq("r.queries.6.name", "X"), Eq("r.queries.6.kind", "field"), Eq("r.queries.6.container", "Point"), Eq("r.queries.6.line", 5L),
                Eq("r.queries.7.name", "Len"), Eq("r.queries.7.kind", "builtin-function"), Eq("r.queries.7.line", null),
                Eq("r.queries.8.name", "Greeting"), Eq("r.queries.8.value", List("String", "Hi")),
                Eq("r.queries.9.name", "Failed"), Eq("r.queries.9.kind", "label"), Eq("r.queries.9.container", "Main"), Eq("r.queries.9.line", 22L),
                Eq("r.queries.10.name", "Play"), Eq("r.queries.10.kind", "method"), Eq("r.queries.10.container", "Character"), Eq("r.queries.10.request", true),
                Eq("r.queries.11.name", "Greeting"), Eq("r.queries.11.kind", "constant"), Eq("r.queries.11.type", "String"),
                Eq("r.queries.12.name", "Done"), Eq("r.queries.12.kind", "event"),
                Eq("r.queries.13.name", "Point"), Eq("r.queries.13.kind", "record"), Eq("r.queries.13.line", 4L),
                Eq("r.queries.14.name", "LoadCharacter"), Eq("r.queries.14.type", "Character"),
                Eq("r.queries.15.name", "Limit"), Eq("r.queries.15.container", "Main"), Eq("r.queries.15.value", List("Integer", 3L)),
                Eq("r.queries.16.name", "Count"), Eq("r.queries.16.kind", "local"), Eq("r.queries.16.container", "Main"), Eq("r.queries.16.line", 13L),
                Eq("r.queries.17.name", "Twice"), Eq("r.queries.18", null), Eq("r.queries.19.name", "Total"),
                Eq("r.symbols.0", Obj(("name", "Greeting"), ("kind", "constant"), ("type", "String"), ("container", null), ("line", 3L), ("column", 7L),
                    ("access", null), ("entry", null), ("handler", null), ("parameters", null), ("value", List("String", "Hi")), ("withEvents", null),
                    ("bounds", null), ("writable", null), ("request", null))),
                Eq("r.symbols.5.name", "Total"), Eq("r.symbols.6.name", "Corners"), Eq("r.symbols.6.bounds", List(List(1L, 4L))), Eq("r.symbols.6.type", "Point()"),
                Eq("r.symbols.7.name", "Done"), Eq("r.symbols.8.name", "Main"), Eq("r.symbols.8.entry", true), Eq("count:r.symbols", 15L),
            ]));

        string members = Src("""
            Version 1.0
            Private Type Point
                X As Long
                Y As Long
            End Type
            Dim Owl As Character
            Dim Ed As Editor
            Event Moved(ByVal X As Long, ByVal Y As Long)
            Public Sub Main()
                Dim P As Point
                Set Owl = LoadCharacter("owl")
                Set Ed = HostObject("ed")
                Owl.MoveTo 10, 20
                P.X = Sum(1, 2)
                Ed.Hint "x", 3
                RaiseEvent Moved(P.X, P.Y)
                Call Report(P)
            End Sub
            Private Function Sum(ByVal A As Long, Optional ByVal B As Long = 5) As Long
                Sum = A + B
            End Function
            Private Sub Report(Where As Point)
                Owl.Speak CStr(Where.X)
            End Sub
            """);
        var editor = Obj(("interface", "Editor"), ("members", List(
                Obj(("name", "Hint"), ("kind", "sub"), ("parameters", List(Obj(("name", "Message"), ("type", "String")), Obj(("name", "Seconds"), ("type", "Integer"), ("default", 5L))))),
                Obj(("name", "LineCount"), ("kind", "function"), ("parameters", List()), ("returns", "Long")),
                Obj(("name", "Busy"), ("kind", "property"), ("type", "Boolean"), ("access", "read")))),
            ("events", List(Obj(("name", "Changed"), ("parameters", List(Obj(("name", "Line"), ("type", "Long"))))))));
        list.Add(new("S17-semantic-signatures", "Signatures inside argument lists and the members of records, characters, resources, Err and interfaces", ["CS §16.7", "CS §8.3", "CS §10.2"],
            Obj(("source", members), ("environment", Obj(("interfaces", List(editor)), ("hostObjects", List(Obj(("name", "ed"), ("interface", "Editor")))))),
                ("queries", List(Q("signature", 13, 20), Q("signature", 14, 18), Q("signature", 14, 15), Q("signature", 15, 13), Q("signature", 16, 22),
                    Q("signature", 16, 27), Q("signature", 17, 17), Q("signature", 23, 22), Q("signature", 13, 9),
                    Members("Point"), Members("Character"), Members("Editor"), Members("Resource"), Members("Err"), Members("Unknown"),
                    Q("symbol", 23, 26), Q("symbol", 22, 20), Q("symbol", 12, 14), Q("symbol", 13, 9), Q("symbol", 15, 8)))),
            [
                Eq("r.complete", true),
                Eq("r.queries.0.argument", 1L), Eq("r.queries.0.callee.name", "MoveTo"), Eq("r.queries.0.callee.container", "Character"),
                Eq("r.queries.0.callee.parameters", List(Obj(("name", "X"), ("type", "Double"), ("passing", null), ("optional", false), ("default", null)),
                    Obj(("name", "Y"), ("type", "Double"), ("passing", null), ("optional", false), ("default", null)),
                    Obj(("name", "Speed"), ("type", "Double"), ("passing", null), ("optional", true), ("default", null)))),
                Eq("r.queries.1.argument", 1L), Eq("r.queries.1.callee.name", "Sum"),
                Eq("r.queries.1.callee.parameters.1", Obj(("name", "B"), ("type", "Long"), ("passing", "ByVal"), ("optional", true), ("default", List("Long", 5L)))),
                Eq("r.queries.2.argument", 0L), Eq("r.queries.3.callee.name", "Hint"), Eq("r.queries.3.callee.container", "Editor"), Eq("r.queries.3.argument", 0L),
                Eq("r.queries.3.callee.parameters.1.default", List("Integer", 5L)),
                Eq("r.queries.4.callee.name", "Moved"), Eq("r.queries.4.callee.kind", "event"), Eq("r.queries.4.argument", 0L), Eq("r.queries.5.argument", 1L),
                Eq("r.queries.6.callee.name", "Report"), Eq("r.queries.6.callee.kind", "sub"), Eq("r.queries.6.argument", 0L),
                Eq("r.queries.6.callee.parameters.0.passing", "ByRef"), Eq("r.queries.6.callee.parameters.0.type", "Point"),
                Eq("r.queries.7.callee.name", "CStr"), Eq("r.queries.7.callee.kind", "builtin-function"), Eq("r.queries.8", null),
                Eq("r.queries.9.0.name", "X"), Eq("r.queries.9.0.kind", "field"), Eq("r.queries.9.1.name", "Y"),
                Eq("r.queries.10.0.name", "Show"), Eq("r.queries.10.0.request", true), Eq("r.queries.10.9.name", "Stop"), Eq("r.queries.10.9.request", false),
                Eq("r.queries.10.13.name", "Left"), Eq("r.queries.10.13.kind", "property"), Eq("r.queries.10.13.writable", true),
                Eq("r.queries.10.23.name", "Click"), Eq("r.queries.10.23.kind", "event"), Eq("r.queries.10.24.name", "DoubleClick"),
                Eq("r.queries.11.0.name", "Hint"), Eq("r.queries.11.0.kind", "method"), Eq("r.queries.11.1.name", "LineCount"), Eq("r.queries.11.1.kind", "function"),
                Eq("r.queries.11.1.type", "Long"), Eq("r.queries.11.2.name", "Busy"), Eq("r.queries.11.2.writable", false), Eq("r.queries.11.3.name", "Changed"),
                Eq("r.queries.12.0.name", "Name"), Eq("r.queries.12.1.name", "MediaType"),
                Eq("r.queries.13.0.name", "Number"), Eq("r.queries.13.4.name", "Raise"), Eq("r.queries.14", null),
                Eq("r.queries.15.name", "X"), Eq("r.queries.15.container", "Point"),
                Eq("r.queries.16.name", "Where"), Eq("r.queries.16.kind", "parameter"), Eq("r.queries.16.container", "Report"), Eq("r.queries.16.type", "Point"),
                Eq("r.queries.17.name", "HostObject"), Eq("r.queries.18.name", "MoveTo"), Eq("r.queries.19.name", "Hint"),
            ]));

        string incomplete = Src("""
            Version 1.0
            Dim Owl As Character
            Public Sub Main()
                Dim Count As Long
                Count = 1
                Owl.
                Count = Count +
            End Sub
            Private Sub Helper(ByVal N As Long)
                Helper N
            End Sub
            """);
        list.Add(new("S17-semantic-incomplete", "Source with parse errors gives an incomplete model of the lines that parsed", ["CS §16.7", "CS §16.3"],
            Obj(("source", incomplete), ("queries", List(Q("symbol", 5, 5), Q("symbol", 10, 12), Q("scope", 6, 5), Q("visible", 5, 5), Q("symbol", 6, 5)))),
            [
                Eq("r.complete", false), Eq("r.queries.0.name", "Count"), Eq("r.queries.0.kind", "local"), Eq("r.queries.1.name", "N"),
                Eq("r.queries.1.kind", "parameter"), Eq("r.queries.2", Obj(("procedure", "Main"))), Eq("r.queries.4", null),
            ]));

        string invalid = Src("""
            Version 1.0
            Dim Total As Long
            Dim Total As Integer
            Public Sub Main()
                Dim Total As Long
                Dim Count As Long
                Count = Missing + Total
            End Sub
            """);
        list.Add(new("S17-semantic-invalid", "Rejected declarations are not symbols and unresolved names have none", ["CS §16.7", "CS §5.1"],
            Obj(("source", invalid), ("queries", List(Q("symbol", 7, 13), Q("symbol", 7, 23), Q("symbol", 3, 5), Q("symbol", 5, 9), Q("visible", 7, 5)))),
            [
                Eq("r.complete", true), Eq("r.queries.0", null), Eq("r.queries.1.name", "Total"), Eq("r.queries.1.line", 2L), Eq("r.queries.1.type", "Long"),
                Eq("r.queries.2", null), Eq("r.queries.3", null),
                Eq("r.queries.4", List(Obj(("name", "Count"), ("kind", "local")), Obj(("name", "Total"), ("kind", "module-variable")), Obj(("name", "Main"), ("kind", "sub")))),
                Eq("r.symbols", List(
                    Sym2("Total", "module-variable", "Long", null, 2, 5, withEvents: false),
                    Sym2("Main", "sub", null, null, 4, 12, access: "Public", entry: true, parameters: List()),
                    Sym2("Count", "local", "Long", "Main", 6, 9))),
            ]));

        list.Add(new("S17-semantic-builtins", "The built-in names, with their parameters and result types", ["CS §16.7", "CS §11"],
            Obj(("source", Src("Version 1.0\nPublic Sub Main()\nEnd Sub")), ("builtins", true), ("queries", List())),
            [
                Eq("r.builtins.0", Sym2("Len", "builtin-function", "Long", null, null, null, parameters: List(Obj(("name", "s"), ("type", "String"), ("passing", null), ("optional", false), ("default", null))))),
                Eq("r.builtins.4.name", "InStr"), Eq("r.builtins.4.parameters.0.default", List("Long", 1L)), Eq("r.builtins.4.parameters.0.optional", true),
                Eq("r.builtins.47.name", "Randomize"), Eq("r.builtins.47.kind", "builtin-sub"),
                Eq("r.builtins.48.name", "Pi"), Eq("r.builtins.48.type", "Double"), Eq("r.builtins.52.name", "Err"), Eq("r.builtins.52.kind", "builtin-object"),
                Eq("r.builtins.53.name", "Byte"), Eq("r.builtins.61.name", "Resource"), Eq("count:r.builtins", 62L),
            ]));
        return list;
    }

    static Map Sym2(string name, string kind, string? type, string? container, long? line, long? column, string? access = null, bool? entry = null,
        List<object?>? parameters = null, bool? withEvents = null) => Obj(
        ("name", name), ("kind", kind), ("type", type), ("container", container), ("line", line), ("column", column), ("access", access),
        ("entry", entry), ("handler", null), ("parameters", parameters), ("value", null), ("withEvents", withEvents), ("bounds", null),
        ("writable", null), ("request", null));
}
