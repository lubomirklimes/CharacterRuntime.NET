using System.Text;

namespace CharacterPlayer.Blazor.Services;

/// <summary>Starting points of the Script panel: a small valid template and a few bundled examples (embedded from the conformance
/// examples by the project file; not copies).</summary>
public static class ScriptExamples
{
    /// <summary>The New template: one Entry that greets with the character bound as host character "Assistant".</summary>
    public const string Template = """
        Version 1.0
        ' Bind "Assistant" to a loaded character in Bindings, then Validate and Run.

        Dim Assistant As Character

        Public Sub Main()
            Set Assistant = HostCharacter("Assistant")
            Assistant.Show
            Assistant.Speak "Hello from CharacterScript!"
        End Sub
        """;

    const string Prefix = "Examples/";

    /// <summary>The bundled example file names, in order.</summary>
    public static IReadOnlyList<string> Names { get; } = [.. typeof(ScriptExamples).Assembly.GetManifestResourceNames()
        .Where(n => n.StartsWith(Prefix, StringComparison.Ordinal) && n.EndsWith(".charscript", StringComparison.Ordinal))
        .Select(n => n[Prefix.Length..]).Order(StringComparer.Ordinal)];

    /// <summary>The text of a bundled example, or null.</summary>
    public static string? Read(string name)
    {
        using var stream = typeof(ScriptExamples).Assembly.GetManifestResourceStream(Prefix + name);
        if (stream == null) return null;
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }
}
