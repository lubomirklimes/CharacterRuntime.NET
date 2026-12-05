# CharacterRuntime

A .NET runtime for animated characters in the Microsoft Agent ACS format: ACS 2.1 and ACS 1.5 files, animation requests,
frame composition, sounds, speech balloons and lip-sync, with CharacterScript programs and CharacterPack packages.

| Package | Use it for |
| --- | --- |
| `CharacterRuntime.Acs` | Reading ACS files: images, LZ data, mouth records and audio. |
| `CharacterRuntime.Core` | The portable runtime (Windows, Linux, browser WebAssembly). Includes `CharacterRuntime.Acs`. |
| `CharacterRuntime.Wpf` | Showing characters in WPF windows or on the Windows desktop, with Windows audio and SAPI 5 speech. Includes `Core`. |
| `CharacterRuntime.Blazor` | Showing characters in Blazor WebAssembly, with Web Audio and browser speech. Includes `Core`. |
| `CharacterRuntime.Script` | Validating, running and debugging CharacterScript, a small typed BASIC for scripting characters, deterministically on the runtime's clock. |
| `CharacterRuntime.Pack` | Opening and validating CharacterPack files (`.charpack`): characters, resources and scripts in one package. |
| `CharacterRuntime.ScriptPack` | Running a package's scripts with its own characters and resources. Includes `Script` and `Pack`. |

```
dotnet add package CharacterRuntime.Wpf
```

```csharp
var wpf = new CharacterRuntime.Wpf.WpfAgentHost();
window.Content = wpf.Stage;
var agent = await wpf.LoadAsync("Genie.acs");
await agent.ShowAsync();
```

Running a script (`CharacterRuntime.Script`):

```csharp
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterRuntime.Script;

var clock = new ManualClock();
var agents = new AgentHost(clock);
var genie = agents.Create(new AcsCharacterSource(AcsDocument.Open("Genie.acs")));
using var scripts = new ScriptHost(agents, clock);   // the script host owns the clock: advance it, not the agent host
var bindings = new ScriptBindings();
bindings.Characters["Genie"] = genie;
var tree = CharacterScript.Parse("""
    Version 1.0
    Public Sub Main()
        Dim G As Character
        Set G = HostCharacter("Genie")
        G.Show
        G.Speak "Hello!"
    End Sub
    """).Tree!;
var instance = scripts.CreateInstance(tree, bindings).Instance!;
instance.Run();
while (!instance.IsIdle) scripts.Advance(scripts.ProcessedTime + 16);   // once per frame in an application
```

Running a package's script (`CharacterRuntime.ScriptPack`):

```csharp
using var pack = CharacterPack.Open("Demo.charpack").Pack!;
var report = pack.Validate(PackValidationLevel.Deep, new ScriptPackChecker());
var clock = new ManualClock();
using var scripts = new ScriptHost(new AgentHost(clock), clock);
var instance = PackScripts.LoadScript(pack, pack.Manifest.DefaultScript!).CreateInstance(scripts).Instance!;
instance.Run();
while (!instance.IsIdle) scripts.Advance(scripts.ProcessedTime + 16);
```

- Source code and sample players: [CharacterRuntime.NET](https://github.com/lubomirklimes/CharacterRuntime.NET)
- Specification and conformance suite: [CharacterRuntime.Conformance](https://github.com/lubomirklimes/CharacterRuntime.Conformance)

Licensed under the MIT License.
