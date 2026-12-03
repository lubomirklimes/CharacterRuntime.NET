using System.Runtime.CompilerServices;
using CharacterRuntime.Script.Syntax;
using Xunit;

namespace CharacterRuntime.Script.Tests.Syntax;

/// <summary>Helpers shared by the syntax and binding tests.</summary>
internal static class SyntaxTestSupport
{
    static string Directory([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

    /// <summary>The approved examples, read from the conformance submodule (conformance/examples/script/*.charscript).</summary>
    public static string ExamplesDirectory => Path.Combine(Directory(), "..", "..", "..", "conformance", "examples", "script");

    public static IEnumerable<object[]> ExampleNames() =>
        System.IO.Directory.GetFiles(ExamplesDirectory, "*.charscript").Order(StringComparer.Ordinal).Select(p => new object[] { Path.GetFileName(p) });

    public static string Example(string name) => File.ReadAllText(Path.Combine(ExamplesDirectory, name));

    /// <summary>Parses a script; the text gets a version line unless it starts with one.</summary>
    public static ScriptParseResult Parse(string body, bool addVersion = true, ScriptLimits? limits = null)
        => CharacterScript.Parse(addVersion && !body.TrimStart().StartsWith("Version", StringComparison.OrdinalIgnoreCase) ? "Version 1.0\n" + body : body, limits);

    /// <summary>A tree that must parse without diagnostics.</summary>
    public static ScriptSyntaxTree Tree(string body)
    {
        var result = Parse(body);
        Assert.True(result.Diagnostics.Count == 0, string.Join("\n", result.Diagnostics));
        return result.Tree!;
    }

    /// <summary>The codes of the parse diagnostics.</summary>
    public static string[] ParseCodes(string body, bool addVersion = true, ScriptLimits? limits = null)
        => [.. Parse(body, addVersion, limits).Diagnostics.Select(d => d.Code)];

    /// <summary>The canonical form of the first statement of <c>Main</c> in <c>Public Sub Main() … End Sub</c>.</summary>
    public static SortedDictionary<string, object?> FirstStatement(string statements)
    {
        var tree = Tree("Public Sub Main()\n" + statements + "\nEnd Sub\n");
        var proc = (ProcedureDeclaration)tree.Root.Members[0];
        return ScriptCanonicalForm.Of(proc.Body[0]);
    }

    public static string Json(object? value) => ScriptCanonicalForm.Serialize(value);
}
