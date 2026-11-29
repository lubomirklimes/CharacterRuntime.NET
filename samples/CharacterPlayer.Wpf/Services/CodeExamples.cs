using System.IO;
using System.Text.RegularExpressions;

namespace CharacterPlayer.Wpf.Services;

/// <summary>One code example: its title and the C# text.</summary>
public sealed record CodeExample(string Title, string Code)
{
    public override string ToString() => Title;
}

/// <summary>
/// The Code panel's examples, read from the embedded copy of Examples/ApiExamples.cs (the same file is compiled into the player, so the
/// text always matches the real API), and short snippets generated for the operation the user just performed.
/// </summary>
public static partial class CodeExamples
{
    [GeneratedRegex(@"^\s*// #example (?<title>.+?)\r?\n(?<code>.*?)^\s*// #end", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Block();

    public static IReadOnlyList<CodeExample> Library { get; } = Load();

    static IReadOnlyList<CodeExample> Load()
    {
        using var stream = typeof(CodeExamples).Assembly.GetManifestResourceStream("CharacterPlayer.Wpf.ApiExamples.cs");
        if (stream == null) return [];
        string text = new StreamReader(stream).ReadToEnd();
        return Block().Matches(text).Select(m => new CodeExample(m.Groups["title"].Value.Trim(), Unindent(m.Groups["code"].Value))).ToArray();
    }
    static string Unindent(string code)
    {
        var lines = code.Replace("\r\n", "\n").TrimEnd().Split('\n');
        int indent = lines.Where(l => l.Trim().Length > 0).Select(l => l.Length - l.TrimStart().Length).DefaultIfEmpty(0).Min();
        return string.Join(Environment.NewLine, lines.Select(l => l.Length >= indent ? l[indent..] : l.TrimStart()));
    }

    /// <summary>A C# literal for <paramref name="text"/>.</summary>
    public static string Literal(string text) => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n") + "\"";
    static string N(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The C# line(s) that perform an operation with the given parameters (the player shows them after each action).</summary>
    public static string Snippet(string operation, string agent = "agent", string? name = null, double x = 0, double y = 0, double? speed = null, bool flag = false)
        => operation switch
        {
            "Play" => flag ? $"var request = {agent}.Play({Literal(name!)}, interrupt: true);   // the running request leaves through its exit branch"
                           : $"RequestResult result = await {agent}.PlayAsync({Literal(name!)});",
            "PlayState" => flag ? $"var request = {agent}.PlayState({Literal(name!)}, interrupt: true);" : $"await {agent}.PlayStateAsync({Literal(name!)});",
            "Show" => $"await {agent}.ShowAsync(fast: {(flag ? "true" : "false")});",
            "Hide" => $"await {agent}.HideAsync(fast: {(flag ? "true" : "false")});",
            "Speak" => flag ? $"var request = {agent}.Speak({Literal(name!)}, new SpeakOptions(Interrupt: true));" : $"await {agent}.SpeakAsync({Literal(name!)});",
            "SpeakRecorded" => $"await {agent}.SpeakAsync(new SpeechContent({Literal(name!)}, WaveAudio.Read(File.ReadAllBytes(path))));",
            "Think" => $"await {agent}.ThinkAsync({Literal(name!)});",
            "MoveTo" => $"await {agent}.MoveToAsync({N(x)}, {N(y)}{(speed is { } s ? ", speed: " + N(s) : "")});",
            "SetPosition" => $"{agent}.SetPosition({N(x)}, {N(y)});   // immediate, not queued",
            "GestureAt" => $"await {agent}.GestureAtAsync({N(x)}, {N(y)});",
            "Scale" => $"{agent}.Scale = {N(x)};",
            "Cancel" => $"request.Cancel();   // queued: removed; running: graceful (exit path)",
            "StopAll" => $"int stopped = {agent}.StopAll();   // everything except Show/Hide, gracefully",
            "Reset" => $"{agent}.Reset();   // every request cancelled immediately",
            "Pause" => $"{agent}.Pause();",
            "Resume" => $"{agent}.Resume();",
            "Wait" => $"var wait = {agent}.Wait(otherRequest);   // holds this queue until otherRequest is terminal",
            "Voice" => name == null ? $"{agent}.VoiceId = null;   // automatic: {agent}.VoiceDecision.Reason" : $"{agent}.VoiceId = {Literal(name)};",
            "Idle" => $"{agent}.IdleEnabled = {(flag ? "true" : "false")};",
            "Desktop" => $"wpf.Present({agent}, AgentPresentation.{(flag ? "Desktop" : "Embedded")});   // same agent, requests kept",
            "Open" => $"var {agent} = await wpf.LoadAsync({Literal(name!)}{(flag ? ", presentation: AgentPresentation.Desktop" : "")});",
            "Unload" => $"wpf.Unload({agent});",
            _ => "",
        };
}
