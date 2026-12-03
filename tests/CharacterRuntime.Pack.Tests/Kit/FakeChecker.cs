using System.Text.RegularExpressions;

namespace CharacterRuntime.Pack.Tests.Kit;

/// <summary>A script checker for the port tests (CharacterPack.md §12.2). It understands a tiny line language instead of CharacterScript:
/// <c>Version 1.0</c>; <c>Public Sub Name(ByVal A As Long, Optional B As String)</c>; calls <c>LoadCharacter("id")</c>,
/// <c>LoadResource("id")</c>, <c>LoadResString("id")</c>, <c>HostCharacter("name")</c>, <c>HostObject("name", Interface)</c>; and
/// <c>Error code</c> / <c>Warning code</c> lines that report a diagnostic. At the deep level it resolves ids against the environment
/// (<c>character-unresolved</c>, <c>resource-unresolved</c>) and reports <c>unchecked-member</c> for a host object whose interface has
/// no description.</summary>
internal sealed partial class FakeChecker(PackVersion supported) : IPackScriptChecker
{
    public PackVersion SupportedVersion { get; } = supported;
    public List<ScriptCheckRequest> Requests { get; } = [];
    public static FakeChecker V10 => new(new PackVersion(1, 0));

    public ScriptCheckResult Check(ScriptCheckRequest request)
    {
        lock (Requests) Requests.Add(request);
        var diagnostics = new List<ScriptCheckDiagnostic>();
        PackVersion? version = null;
        var subs = new List<ScriptCheckProcedure>();
        List<string> characters = [], resources = [], strings = [], hostCharacters = [];
        var hostObjects = new List<PackHostObject>();
        string[] lines = request.Text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            int number = i + 1;
            if (VersionLine().Match(line) is { Success: true } v) version = PackVersion.Parse(v.Groups[1].Value);
            if (SubLine().Match(line) is { Success: true } sub)
                subs.Add(new ScriptCheckProcedure(sub.Groups[1].Value, sub.Groups[2].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(Parameter).ToArray()));
            foreach (Match call in Call().Matches(line))
            {
                string name = call.Groups[2].Value;
                switch (call.Groups[1].Value)
                {
                    case "LoadCharacter": characters.Add(name); break;
                    case "LoadResource": resources.Add(name); break;
                    case "LoadResString": strings.Add(name); break;
                    case "HostCharacter": hostCharacters.Add(name); break;
                    case "HostObject": hostObjects.Add(new PackHostObject(name, call.Groups[3].Value)); break;
                }
                if (request.Environment is { } env)
                {
                    bool unresolved = call.Groups[1].Value switch
                    {
                        "LoadCharacter" => env.Characters.All(c => c.Id != name),
                        "LoadResource" or "LoadResString" => env.Resources.All(r => r.Id != name),
                        _ => false,
                    };
                    if (unresolved)
                        diagnostics.Add(new(call.Groups[1].Value == "LoadCharacter" ? "character-unresolved" : "resource-unresolved", PackSeverity.Error, number, call.Index + 1, $"{name} is not in the package."));
                    if (call.Groups[1].Value == "HostObject" && !env.InterfaceDescriptions.Any(d => d.Contains($"\"interface\": \"{call.Groups[3].Value}\"", StringComparison.Ordinal)))
                        diagnostics.Add(new("unchecked-member", PackSeverity.Warning, number, call.Index + 1, "No interface description."));
                }
            }
            if (Report().Match(line) is { Success: true } r)
                diagnostics.Add(new(r.Groups[2].Value, r.Groups[1].Value == "Error" ? PackSeverity.Error : PackSeverity.Warning, number, 1, "reported"));
        }
        var facts = new ScriptCheckFacts
        {
            Version = version, PublicSubs = subs, LoadCharacterIds = characters, LoadResourceIds = resources, LoadResStringIds = strings,
            HostCharacters = hostCharacters, HostObjects = hostObjects,
        };
        return new ScriptCheckResult(diagnostics, request.Text.Contains("NoFacts", StringComparison.Ordinal) ? null : facts);
    }

    static ScriptCheckParameter Parameter(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        bool optional = words.Remove("Optional");
        bool byRef = !words.Remove("ByVal");
        words.Remove("ByRef");
        string name = words[0];
        bool array = name.EndsWith("()", StringComparison.Ordinal);
        return new ScriptCheckParameter(array ? name[..^2] : name, words.Count > 2 ? words[2] : "Variant", byRef, optional, array);
    }

    [GeneratedRegex(@"^Version (\d+\.\d+)$")] private static partial Regex VersionLine();
    [GeneratedRegex(@"^Public Sub (\w+)\((.*)\)$")] private static partial Regex SubLine();
    [GeneratedRegex(@"(LoadCharacter|LoadResource|LoadResString|HostCharacter|HostObject)\(""([^""]*)""(?:, (\w+))?\)")] private static partial Regex Call();
    [GeneratedRegex(@"^(Error|Warning) ([\w-]+)$")] private static partial Regex Report();
}
