using CharacterRuntime.Script.Binding;
using CharacterRuntime.Script.Syntax;
using CharacterRuntime.Script.Tests.Syntax;
using Xunit;

namespace CharacterRuntime.Script.Tests.Binding;

/// <summary>Helpers for the binder tests.</summary>
internal static class BindingTestSupport
{
    public const string CodeEditorJson = """
        {
          "interface": "CodeEditor",
          "members": [
            { "name": "HighlightLine", "kind": "sub", "parameters": [ { "name": "Line", "type": "Long" } ] },
            { "name": "ShowHint", "kind": "sub", "optional": true,
              "parameters": [ { "name": "Message", "type": "String" }, { "name": "Seconds", "type": "Integer", "default": 5 } ] },
            { "name": "LineCount", "kind": "function", "parameters": [], "returns": "Long" },
            { "name": "CurrentLine", "kind": "property", "type": "Long", "access": "read" },
            { "name": "ReadOnly", "kind": "property", "type": "Boolean", "access": "readwrite" }
          ],
          "events": [
            { "name": "RunFinished", "parameters": [ { "name": "Success", "type": "Boolean" } ] },
            { "name": "LineChanged", "parameters": [ { "name": "Line", "type": "Long" } ] },
            { "name": "TextChanged", "parameters": [] }
          ]
        }
        """;

    public static ScriptInterfaceDescription CodeEditor
    {
        get
        {
            var description = ScriptInterfaceDescription.FromJson(CodeEditorJson, out var diagnostics);
            Assert.Empty(diagnostics);
            return description!;
        }
    }

    static readonly string[] Animations =
    [
        "Applause", "Blink", "Bow", "Congratulate", "Dance", "Explain", "Greet", "Land", "Laugh", "Listen", "RestPose", "Sad",
        "Surprised", "Think", "Wave", "Count", "Waiting", "Pleased", "Search", "GetAttention", "Read", "Write", "Fly", "Hide", "Show",
    ];

    /// <summary>An environment in which every approved example resolves.</summary>
    public static ScriptEnvironment ExampleEnvironment => new()
    {
        Characters = [.. new[] { "owl", "fox", "robot", "ada", "bit", "tutor", "bear", "bee" }
            .Select(id => new ScriptCharacterDescription(id, Animations, ["Speaking", "Idling", "Moving", "Hearing", "Listening", "Thinking"]))],
        Resources =
        [
            new("intro-audio", "audio/wav"), new("step1-audio", "audio/wav"), new("step2-audio", "audio/wav"), new("step3-audio", "audio/wav"),
            new("welcome-audio", "audio/mpeg", "en", 2400), new("welcome-text", "text/plain"),
        ],
        Interfaces = [CodeEditor],
        HostCharacters = ["guide"],
        HostObjects = [new("editor", "CodeEditor")],
    };

    /// <summary>All diagnostics of a script (parse and validation) as "code" strings.</summary>
    public static string[] Codes(string body, ScriptEnvironment? environment = null)
    {
        var parsed = SyntaxTestSupport.Parse(body);
        Assert.NotNull(parsed.Tree);
        return [.. CharacterScript.Validate(parsed.Tree!, environment).Select(d => d.Code)];
    }

    /// <summary>The diagnostics of a script with the body of <c>Public Sub Main()</c>.</summary>
    public static string[] MainCodes(string statements, string declarations = "", ScriptEnvironment? environment = null) =>
        Codes(declarations + "\nPublic Sub Main()\n" + statements + "\nEnd Sub\n", environment);

    public static IReadOnlyList<ScriptDiagnostic> Diagnostics(string body, ScriptEnvironment? environment = null)
    {
        var parsed = SyntaxTestSupport.Parse(body);
        Assert.NotNull(parsed.Tree);
        return CharacterScript.Validate(parsed.Tree!, environment);
    }

    /// <summary>Binds a script that must have no diagnostics at all.</summary>
    public static BoundProgram Program(string body, ScriptEnvironment? environment = null)
    {
        var parsed = SyntaxTestSupport.Parse(body);
        Assert.True(parsed.Success, string.Join("\n", parsed.Diagnostics));
        var program = CharacterScript.Bind(parsed.Tree!, environment ?? ExampleEnvironment, out var diagnostics);
        Assert.True(diagnostics.Count == 0, string.Join("\n", diagnostics));
        return program;
    }

    /// <summary>The bound statements of <c>Main</c> in a program with the given statements.</summary>
    public static IReadOnlyList<BoundStatement> MainStatements(string statements, string declarations = "") =>
        Program(declarations + "\nPublic Sub Main()\n" + statements + "\nEnd Sub\n").Entry("Main")!.Body!.Statements;

    /// <summary>The bound expression assigned by the single statement <c>R = expression</c> (R declared with the given type).</summary>
    public static BoundExpression Expression(string expression, string resultType = "Double", string declarations = "")
    {
        var statements = MainStatements($"Dim R As {resultType}\nR = {expression}", declarations);
        return ((BoundAssignment)statements[0]).Value;
    }
}
