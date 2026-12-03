using System.IO;

namespace CharacterPlayer.Wpf.Services;

/// <summary>A script the Script tab's New menu offers: a title and its text.</summary>
public sealed record ScriptExample(string Title, string Text)
{
    public override string ToString() => Title;
}

/// <summary>The New menu of the Script tab: a small valid template and a few conformance examples, embedded from
/// <c>conformance/examples/script</c> (linked in the project, so they are always the published examples).</summary>
public static class ScriptExamples
{
    const string Prefix = "CharacterPlayer.Wpf.Scripts.";

    /// <summary>The template of a new script: binds a loaded character as host character "Host" and greets.</summary>
    public static ScriptExample Template { get; } = new("New script", """
        Version 1.0

        Dim Who As Character

        Public Sub Main()
            Set Who = HostCharacter("Host")
            Who.Show
            Who.Speak "Hello from CharacterScript!"
        End Sub

        """);

    public static IReadOnlyList<ScriptExample> Bundled { get; } = Load();

    static IReadOnlyList<ScriptExample> Load()
    {
        var assembly = typeof(ScriptExamples).Assembly;
        return [.. assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal).Select(n =>
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(n)!);
            return new ScriptExample(n[Prefix.Length..^".charscript".Length], reader.ReadToEnd());
        })];
    }
}
