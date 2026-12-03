using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterRuntime.Tests.Baseline;
using Xunit;

namespace CharacterRuntime.Tests;

/// <summary>
/// Architecture rules, checked from the project files, the compiled runtime assemblies and the sources:
/// CharacterRuntime.Core → CharacterRuntime.Acs; CharacterRuntime.Wpf → CharacterRuntime.Core; CharacterRuntime.Blazor → CharacterRuntime.Core;
/// the conformance runner → CharacterRuntime.Acs, CharacterRuntime.Core; CharacterPlayer.Wpf → CharacterRuntime.Wpf and
/// CharacterPlayer.Blazor → CharacterRuntime.Blazor, each plus the optional Script, Pack and ScriptPack modules; the optional CharacterRuntime.Script → CharacterRuntime.Core,
/// CharacterRuntime.Pack → CharacterRuntime.Acs, CharacterRuntime.Core and the pack bridge CharacterRuntime.ScriptPack → both (Script and
/// Pack never reference each other, and the BASIC core of Script references no runtime type); no cycles; no edge to an editor project; no production
/// packages except the documented Microsoft ones; no stale projects or namespaces.
/// </summary>
public sealed class ArchitectureTests
{
    static string Root([CallerFilePath] string path = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", ".."));
    /// <summary>Every production project with its folder: libraries in src, reference players in samples, the conformance runner in tools.</summary>
    static readonly Dictionary<string, string> Folders = new()
    {
        ["CharacterRuntime.Acs"] = "src", ["CharacterRuntime.Core"] = "src", ["CharacterRuntime.Wpf"] = "src", ["CharacterRuntime.Blazor"] = "src",
        ["CharacterRuntime.Script"] = "src", ["CharacterRuntime.Pack"] = "src", ["CharacterRuntime.ScriptPack"] = "src",
        ["CharacterPlayer.Wpf"] = "samples", ["CharacterPlayer.Blazor"] = "samples", ["CharacterRuntime.Conformance"] = "tools",
    };
    static readonly string[] Production = [.. Folders.Keys];
    static string ProjectFolder(string project) => Path.Combine(Root(), Folders[project], project);
    static string ProjectFile(string project) => Path.Combine(ProjectFolder(project), project + ".csproj");
    static readonly string[] Editor = ["AgentStudio.", "CharacterStudio."];

    static Dictionary<string, string[]> Graph()
    {
        var graph = new Dictionary<string, string[]>();
        foreach (string csproj in new[] { "src", "samples" }.SelectMany(f => Directory.GetFiles(Path.Combine(Root(), f), "*.csproj", SearchOption.AllDirectories))
            .Append(ProjectFile("CharacterRuntime.Conformance")))
        {
            var xml = XDocument.Load(csproj);
            graph[Path.GetFileNameWithoutExtension(csproj)] = xml.Descendants("ProjectReference")
                .Select(r => Path.GetFileNameWithoutExtension(r.Attribute("Include")!.Value.Replace('\\', '/'))).Order().ToArray();
        }
        return graph;
    }

    [Fact]
    public void ProductionProjectsAreExactlyTheTargetStructure()
    {
        Assert.Equal(Production.Order(), Graph().Keys.Order());
        string solution = File.ReadAllText(Path.Combine(Root(), "CharacterRuntime.slnx"));
        foreach (string project in Production) Assert.Contains($"{Folders[project]}/{project}/{project}.csproj", solution);
        Assert.DoesNotContain("AgentStudio", solution);
        Assert.DoesNotContain("CharacterStudio", solution);
    }

    [Fact]
    public void ProjectReferencesFollowTheDependencyRules()
    {
        var g = Graph();
        Assert.Empty(g["CharacterRuntime.Acs"]);
        Assert.Equal(["CharacterRuntime.Acs"], g["CharacterRuntime.Core"]);
        Assert.Equal(["CharacterRuntime.Core"], g["CharacterRuntime.Wpf"]);
        // The conformance runner is a runtime library (the runtime and the optional modules it runs suites for; no editor library).
        Assert.Equal(["CharacterRuntime.Acs", "CharacterRuntime.Core", "CharacterRuntime.Pack", "CharacterRuntime.Script", "CharacterRuntime.ScriptPack"],
            g["CharacterRuntime.Conformance"]);
        // The reference players: their platform adapter plus the optional script and package modules (no other runtime project).
        Assert.Equal(["CharacterRuntime.Pack", "CharacterRuntime.Script", "CharacterRuntime.ScriptPack", "CharacterRuntime.Wpf"], g["CharacterPlayer.Wpf"]);
        Assert.Equal(["CharacterRuntime.Core"], g["CharacterRuntime.Blazor"]);
        Assert.Equal(["CharacterRuntime.Blazor", "CharacterRuntime.Pack", "CharacterRuntime.Script", "CharacterRuntime.ScriptPack"], g["CharacterPlayer.Blazor"]);
        // The optional modules: Script and Pack are independent of each other; only the pack bridge joins them.
        Assert.Equal(["CharacterRuntime.Core"], g["CharacterRuntime.Script"]);
        Assert.Equal(["CharacterRuntime.Acs", "CharacterRuntime.Core"], g["CharacterRuntime.Pack"]);
        Assert.Equal(["CharacterRuntime.Pack", "CharacterRuntime.Script"], g["CharacterRuntime.ScriptPack"]);
        foreach (string runtime in new[] { "CharacterRuntime.Acs", "CharacterRuntime.Core", "CharacterRuntime.Wpf", "CharacterRuntime.Blazor" })
            Assert.DoesNotContain(Closure(runtime), d => d is "CharacterRuntime.Script" or "CharacterRuntime.Pack" or "CharacterRuntime.ScriptPack");
        // No project reaches an editor project, even transitively; no cycles anywhere.
        IEnumerable<string> Closure(string p) => g[p].Concat(g[p].SelectMany(Closure)).Distinct();
        foreach (string project in g.Keys)
            Assert.DoesNotContain(Closure(project), d => Editor.Any(e => d.StartsWith(e)));
        foreach (string p in g.Keys) Assert.DoesNotContain(p, Closure(p));
    }

    [Fact]
    public void PortableLibrariesAreNotWpfOrWindowsProjectsAndHaveNoPackages()
    {
        foreach (string project in Production)
        {
            string text = File.ReadAllText(ProjectFile(project));
            // The only package of a runtime library is Microsoft's System.Speech in the WPF adapter (the Windows SAPI 5 speech provider;
            // conformance/specifications/Runtime.md §16.4). The portable libraries stay package-free.
            if (project == "CharacterRuntime.Wpf") text = text.Replace("<PackageReference Include=\"System.Speech\" Version=\"10.0.0\"/>", "");
            // The browser adapter needs Microsoft's Blazor component package and the browser player the WebAssembly host
            // packages; nothing else.
            if (project == "CharacterRuntime.Blazor") text = text.Replace("<PackageReference Include=\"Microsoft.AspNetCore.Components.Web\" Version=\"10.0.15\" />", "");
            if (project == "CharacterPlayer.Blazor") text = text.Replace("<PackageReference Include=\"Microsoft.AspNetCore.Components.WebAssembly\" Version=\"10.0.15\" />", "")
                .Replace("<PackageReference Include=\"Microsoft.AspNetCore.Components.WebAssembly.DevServer\" Version=\"10.0.15\" PrivateAssets=\"all\" />", "");
            Assert.DoesNotContain("PackageReference", text);
            Assert.DoesNotContain("COMReference", text);
            bool windows = project is "CharacterRuntime.Wpf" or "CharacterPlayer.Wpf";
            Assert.Equal(windows, text.Contains("<UseWPF>true</UseWPF>"));
            Assert.Equal(windows, text.Contains("net10.0-windows"));
        }
        foreach (string portable in new[] { "CharacterRuntime.Acs", "CharacterRuntime.Core", "CharacterRuntime.Blazor", "CharacterRuntime.Conformance",
                     "CharacterRuntime.Script", "CharacterRuntime.Pack", "CharacterRuntime.ScriptPack" })
        {
            string text = File.ReadAllText(ProjectFile(portable));
            Assert.Contains("<IsAotCompatible>true</IsAotCompatible>", text);
            Assert.Contains("<SupportedPlatform Include=\"browser\" />", text);
        }
    }

    [Fact]
    public void CompiledRuntimeAssembliesReferenceOnlyTheFrameworkAndEachOther()
    {
        var acs = typeof(AcsDocument).Assembly; var core = typeof(Agent<>).Assembly;
        static string[] Refs(Assembly a) => a.GetReferencedAssemblies().Select(r => r.Name!).ToArray();
        Assert.All(Refs(acs), r => Assert.True(r is "System.Runtime" or "System.Collections" or "System.Linq" or "System.Memory" || r.StartsWith("System."), r));
        Assert.All(Refs(core), r => Assert.True(r == "CharacterRuntime.Acs" || r.StartsWith("System."), r));
        Assert.DoesNotContain(Refs(acs).Concat(Refs(core)), r => r.StartsWith("AgentStudio") || r.StartsWith("CharacterStudio") || r.StartsWith("Presentation") || r == "WindowsBase" || r.StartsWith("System.Windows") || r.StartsWith("System.Drawing"));
    }

    [Fact]
    public void FormatAndRuntimeLoadAndPlayWithoutAnyEditorAssembly()
    {
        var source = new AcsCharacterSource(AcsDocument.Open(SyntheticAcs.Character(), "Baseline.acs"));
        for (int a = 0; a < source.Character.Animations.Length; a++) source.DecodeAnimation(a);
        source.ReadSound(1);
        var scheduler = AcsScheduler.Create(source.Character); scheduler.Request("Branchy", 0); scheduler.Update(500);
        Assert.NotEmpty(scheduler.DrainEvents());
        var loaded = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetName().Name ?? "").ToArray();
        Assert.DoesNotContain(loaded, n => Editor.Any(e => n.StartsWith(e)));
        Assert.DoesNotContain(loaded, n => n is "PresentationCore" or "PresentationFramework" or "WindowsBase");
    }

    static IEnumerable<string> Sources(params string[] folders) => folders.SelectMany(f => Directory.GetFiles(Path.Combine(Root(), f), "*.cs", SearchOption.AllDirectories))
        .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    [Fact]
    public void NoStaleProjectsOrNamespacesRemain()
    {
        // Neither obsolete project names (AgentRuntime.*, AgentPlayer.*) nor an editor namespace appear in code or project files.
        var stale = new Regex(@"\b(namespace|using)\s+(AgentStudio|CharacterStudio)\b|\b(AgentRuntime|AgentPlayer)\.(Acs|Core|Wpf|Blazor|Conformance|Tests)\b");
        string[] folders = ["src", "samples", "tests", "tools"];
        foreach (string file in Sources(folders).Concat(folders.SelectMany(f => Directory.GetFiles(Path.Combine(Root(), f), "*.csproj", SearchOption.AllDirectories))))
            if (Path.GetFileName(file) != "ArchitectureTests.cs") Assert.False(stale.IsMatch(File.ReadAllText(file)), file);
        // Namespaces follow assemblies: every file of a production project declares its project's namespace (or a child of it).
        foreach (string project in Production)
            foreach (string file in Sources(Path.Combine(Folders[project], project)))
            {
                var ns = Regex.Match(File.ReadAllText(file), @"^namespace ([A-Za-z0-9_.]+)", RegexOptions.Multiline);
                if (ns.Success) Assert.True(ns.Groups[1].Value == project || ns.Groups[1].Value.StartsWith(project + "."), $"{file}: {ns.Groups[1].Value}");
            }
    }

    [Fact]
    public void TheBasicCoreReferencesNoRuntimeType()
    {
        // CharacterScript.md §14: lexer, parser, binder, values and interpreter know nothing about characters, ACS or rendering; only
        // the Hosting namespace (the CharacterRuntime adapter and the script host) uses CharacterRuntime.Core.
        var runtime = new Regex(@"\b(using\s+(static\s+)?|global::)CharacterRuntime\.(Core|Acs|Pack|Wpf|Blazor)\b|\bCharacterRuntime\.(Core|Acs|Pack)\.[A-Z]");
        string script = Path.Combine("src", "CharacterRuntime.Script");
        foreach (string folder in new[] { "Syntax", "Binding", "Values", "Execution" })
        {
            string directory = Path.Combine(Root(), script, folder);
            if (!Directory.Exists(directory)) continue;
            foreach (string file in Sources(Path.Combine(script, folder))) Assert.False(runtime.IsMatch(File.ReadAllText(file)), file);
        }
        // Nor does it name a type of the Hosting namespace (the dependency runs from Hosting to the core only), even in comments.
        var hostingTypes = Sources(Path.Combine(script, "Hosting"))
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\b(?:class|struct|record|interface|enum)\s+(?:struct\s+)?([A-Z][A-Za-z0-9_]*)").Select(m => m.Groups[1].Value))
            .Distinct().ToArray();
        Assert.Contains("ScriptHost", hostingTypes);
        var hosting = new Regex(@"\b(" + string.Join("|", hostingTypes) + @")\b");
        foreach (string folder in new[] { "Syntax", "Binding", "Values", "Execution" })
            foreach (string file in Sources(Path.Combine(script, folder)))
                if (hosting.Match(File.ReadAllText(file)) is { Success: true } use) Assert.Fail($"{file} names the Hosting type {use.Value}");
        // Script and Pack never mention each other's namespace.
        foreach (string file in Sources(script)) Assert.DoesNotContain("CharacterRuntime.Pack", File.ReadAllText(file));
        foreach (string file in Sources(Path.Combine("src", "CharacterRuntime.Pack"))) Assert.DoesNotContain("CharacterRuntime.Script", File.ReadAllText(file));
    }

    [Fact]
    public void OneAcsParserAndOneProductionRuntimeHost()
    {
        // The ACS 2 signature is checked (parsed) in exactly one production file.
        var signatureCheck = new Regex(@"[!=]=\s*0xabcdabc3", RegexOptions.IgnoreCase);
        var parsers = Sources("src").Where(f => signatureCheck.IsMatch(File.ReadAllText(f))).Select(f => Path.GetFileName(f)!).ToArray();
        Assert.Equal(["AcsReader.cs"], parsers);
        // The host adapters and the players never build or pump their own request scheduler: they go through Agent.
        foreach (string file in Sources("src/CharacterRuntime.Wpf", "samples/CharacterPlayer.Wpf", "src/CharacterRuntime.Blazor", "samples/CharacterPlayer.Blazor"))
        {
            string text = File.ReadAllText(file);
            Assert.False(text.Contains("AcsScheduler.Create(") || text.Contains("new AnimationScheduler(") || text.Contains(".DrainEvents()"), file);
        }
        // The runtime contains no absolute local paths.
        foreach (string file in Sources("src/CharacterRuntime.Acs", "src/CharacterRuntime.Core", "src/CharacterRuntime.Wpf", "src/CharacterRuntime.Blazor"))
            Assert.False(Regex.IsMatch(File.ReadAllText(file), @"\b[A-Za-z]:[\\/]"), file);
    }
}
