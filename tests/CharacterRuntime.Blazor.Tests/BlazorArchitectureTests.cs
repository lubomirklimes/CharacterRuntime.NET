using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace CharacterRuntime.Blazor.Tests;

/// <summary>Browser dependency rules: CharacterRuntime.Blazor → CharacterRuntime.Core only (plus Microsoft's Blazor component package);
/// CharacterPlayer.Blazor → CharacterRuntime.Blazor plus the portable Script, Pack and ScriptPack modules; no editor, WPF or Windows code; no second scheduler, parser or timing logic — the
/// JavaScript module only forwards animation frames, copies pixels, plays audio buffers and calls speechSynthesis.</summary>
public sealed class BlazorArchitectureTests
{
    static string Root([CallerFilePath] string path = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", ".."));
    static string Folder(string project) => Path.Combine(Root(), project.StartsWith("CharacterPlayer.", StringComparison.Ordinal) ? "samples" : "src", project);
    static XDocument Project(string name) => XDocument.Load(Path.Combine(Folder(name), name + ".csproj"));
    static string[] References(XDocument xml) => xml.Descendants("ProjectReference").Select(r => Path.GetFileNameWithoutExtension(r.Attribute("Include")!.Value.Replace('\\', '/'))).Order().ToArray();
    /// <summary>The text without whole-line comments (documentation may name what the code must not use).</summary>
    static string Code(string file) => Regex.Replace(File.ReadAllText(file), @"^\s*(//|@\*).*$", "", RegexOptions.Multiline);
    static string[] Packages(XDocument xml) => xml.Descendants("PackageReference").Select(r => r.Attribute("Include")!.Value + " " + r.Attribute("Version")!.Value).Order().ToArray();
    static IEnumerable<string> Files(string project, params string[] extensions) => Directory.GetFiles(Folder(project), "*.*", SearchOption.AllDirectories)
        .Where(f => extensions.Contains(Path.GetExtension(f)) && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    [Fact]
    public void TheBrowserAdapterReferencesOnlyThePortableRuntime()
    {
        var xml = Project("CharacterRuntime.Blazor");
        Assert.Equal(["CharacterRuntime.Core"], References(xml));
        Assert.Equal(["Microsoft.AspNetCore.Components.Web 10.0.15"], Packages(xml));
        string text = xml.ToString();
        Assert.Contains("<IsAotCompatible>true</IsAotCompatible>", text);
        Assert.Contains("<IsTrimmable>true</IsTrimmable>", text);
        Assert.Contains("<SupportedPlatform Include=\"browser\" />", text);
        Assert.DoesNotContain("UseWPF", text);
        Assert.DoesNotContain("net10.0-windows", text);
        var refs = typeof(BlazorAgentHost).Assembly.GetReferencedAssemblies().Select(r => r.Name!).ToArray();
        Assert.Contains("CharacterRuntime.Core", refs);
        Assert.DoesNotContain(refs, r => r.StartsWith("AgentStudio", StringComparison.Ordinal) || r.StartsWith("CharacterStudio", StringComparison.Ordinal) || r.StartsWith("Presentation", StringComparison.Ordinal)
            || r is "WindowsBase" or "CharacterRuntime.Wpf" || r.StartsWith("System.Windows", StringComparison.Ordinal) || r.StartsWith("System.Drawing", StringComparison.Ordinal));
    }

    [Fact]
    public void TheBrowserPlayerReferencesOnlyTheBrowserAdapterAndThePortableModules()
    {
        var xml = Project("CharacterPlayer.Blazor");
        Assert.Equal(["CharacterRuntime.Blazor", "CharacterRuntime.Pack", "CharacterRuntime.Script", "CharacterRuntime.ScriptPack"], References(xml));
        Assert.Equal(["Microsoft.AspNetCore.Components.WebAssembly 10.0.15", "Microsoft.AspNetCore.Components.WebAssembly.DevServer 10.0.15"], Packages(xml));
        Assert.Equal("Microsoft.NET.Sdk.BlazorWebAssembly", xml.Root!.Attribute("Sdk")!.Value);
        Assert.DoesNotContain("UseWPF", xml.ToString());
    }

    [Fact]
    public void NoEditorWindowsCodeOrSecondRuntimeMachineryInTheBrowserProjects()
    {
        foreach (string project in new[] { "CharacterRuntime.Blazor", "CharacterPlayer.Blazor" })
            foreach (string file in Files(project, ".cs", ".razor"))
            {
                string text = Code(file);
                Assert.False(Regex.IsMatch(text, @"\b(AgentStudio|CharacterStudio)\b|System\.Windows|CharacterRuntime\.Wpf"), file);
                // The scheduler stays the runtime's: no scheduler built or pumped, no compositor, no character parser, no timers.
                Assert.False(text.Contains("AcsScheduler.Create(") || text.Contains("new AnimationScheduler(") || text.Contains(".DrainEvents()")
                    || text.Contains("new Compositor(") || text.Contains("new CharacterResources(") || text.Contains("AcsReader.Read(")
                    || text.Contains("new Timer(") || text.Contains("PeriodicTimer") || text.Contains("Task.Delay(16") || text.Contains("BindingFlags.NonPublic"), file);
                Assert.False(Regex.IsMatch(text, @"\b[A-Za-z]:[\\/]"), file); // no absolute local paths
            }
    }

    [Fact]
    public void TheJavaScriptModuleOnlyForwardsFramesBlitsPlaysAndSpeaks()
    {
        var scripts = Files("CharacterRuntime.Blazor", ".js").Concat(Files("CharacterPlayer.Blazor", ".js")).ToArray();
        Assert.Equal(["characterRuntime.js"], scripts.Select(Path.GetFileName));
        string js = Code(scripts[0]);
        // No timers, no scheduling or queue of its own, no character parsing (no ACS signature, no frame durations), no composition.
        foreach (string forbidden in new[] { "setTimeout", "setInterval", "0xabcdabc3", "ABCDABC3", "duration", "queue", "schedule", "Worker(" })
            Assert.DoesNotContain(forbidden, js, StringComparison.OrdinalIgnoreCase);
        // requestAnimationFrame only re-arms the forwarding loop.
        Assert.Equal(2, Regex.Matches(js, @"requestAnimationFrame\(").Count);
        Assert.Single(Regex.Matches(js, @"frameCallback\(timestamp\)"));
        // Exactly the bridge's exports.
        var exports = Regex.Matches(js, @"export (?:async )?function (\w+)").Select(m => m.Groups[1].Value).Order().ToArray();
        Assert.Equal(new[] { "attachCanvas", "audioClose", "audioDecode", "audioLoadPcm", "audioPlay", "audioRelease", "audioState", "audioStop", "audioStoreEncoded",
            "audioUnlock", "clearCanvas", "detachCanvas", "drawFrame", "memory", "now", "placeCanvas", "releaseAll", "speechCancel", "speechDispose", "speechInitialize",
            "speechSpeak", "speechVoices", "startFrames", "stopFrames" }.Order(), exports);
        // Every import of the C# bridge exists in the module.
        string bridge = File.ReadAllText(Path.Combine(Folder("CharacterRuntime.Blazor"), "JSBrowserBridge.cs"));
        foreach (Match m in Regex.Matches(bridge, @"\[JSImport\(""(\w+)"""))
            Assert.Contains(m.Groups[1].Value, exports);
    }

    [Fact]
    public void ThePlayerLoadsOnlyLocalFilesOrItsOwnUrls()
    {
        string all = string.Join("\n", Files("CharacterPlayer.Blazor", ".cs", ".razor").Select(File.ReadAllText));
        Assert.DoesNotContain("PostAsync", all);
        Assert.DoesNotContain("PutAsync", all);
        Assert.DoesNotContain("https://", all);
        Assert.DoesNotContain("http://", all);
        Assert.Contains("InputFile", all);
    }
}
