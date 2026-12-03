# CharacterRuntime.NET

A .NET runtime for animated characters in the Microsoft Agent ACS format. It reads character files, schedules animation
requests, composes frames, plays sounds and drives speech balloons and lip-sync, with hosts for WPF and Blazor WebAssembly.

## Platforms and ACS compatibility

- `CharacterRuntime.Acs` and `CharacterRuntime.Core` run on Windows, Linux and browser WebAssembly (trimming and AOT compatible).
- `CharacterRuntime.Wpf` runs on Windows; `CharacterRuntime.Blazor` runs in Blazor WebAssembly.
- Reads ACS 2.1 files and, read-only, ACS 1.5 files (versions 1.30 and 1.31).
- Behavior is specified and tested by [CharacterRuntime.Conformance](https://github.com/lubomirklimes/CharacterRuntime.Conformance),
  included as the `conformance/` submodule.

## Requirements

- .NET SDK 10.0.403 or a later patch (see `global.json`).
- Windows for the WPF library, the WPF player and their tests.

## Build and test

```
git clone --recurse-submodules https://github.com/lubomirklimes/CharacterRuntime.NET.git
dotnet build CharacterRuntime.slnx -c Release
dotnet test CharacterRuntime.slnx -c Release
dotnet run --project tools/ConformanceFixtures -c Release -- conformance --check
dotnet pack CharacterRuntime.slnx -c Release -o artifacts/packages
```

`tests/CharacterRuntime.Conformance.Tests` runs every conformance fixture through the runner in `tools/CharacterRuntime.Conformance`.
`tools/ConformanceFixtures` generates the fixture set; `--check` only compares it with `conformance/`.

## Packages

`dotnet pack` produces seven packages:

| Package | Use it for |
| --- | --- |
| `CharacterRuntime.Acs` | Reading ACS files. |
| `CharacterRuntime.Core` | The portable runtime: agents, requests, composition, sound, balloons, lip-sync. |
| `CharacterRuntime.Script` | CharacterScript: parsing, validating and running scripts on the runtime's logical clock (`ScriptHost`). Optional. |
| `CharacterRuntime.Pack` | Opening and validating CharacterPack files (`.charpack`: characters, resources, scripts). Optional. |
| `CharacterRuntime.ScriptPack` | Running a package's scripts with its characters and resources; deep validation of package scripts. |
| `CharacterRuntime.Wpf` | WPF and Windows desktop display, Windows audio, SAPI 5 speech. |
| `CharacterRuntime.Blazor` | Blazor WebAssembly display, Web Audio, browser speech. |

`CharacterRuntime.Script` and `CharacterRuntime.Pack` are independent of each other and of the display adapters; ACS-only
applications reference neither.

## Releases

Pushing a tag such as `v0.1.0-preview.1` runs the Release workflow: it builds and tests the tagged commit and creates a GitHub
Release with the seven packages, their symbol packages and both players, all versioned from the tag. The Publish NuGet workflow
is started manually for a release tag and pushes that release's packages to NuGet.org.

## Reference players

- `samples/CharacterPlayer.Wpf`: Windows player, `dotnet run --project samples/CharacterPlayer.Wpf -- <file.acs>`.
- `samples/CharacterPlayer.Blazor`: static browser player, `dotnet publish samples/CharacterPlayer.Blazor -c Release`, then serve
  the published `wwwroot` folder with any static HTTP server.

## Example

```csharp
using CharacterRuntime.Core;
using CharacterRuntime.Wpf;

var wpf = new WpfAgentHost();
window.Content = wpf.Stage;
var agent = await wpf.LoadAsync("Genie.acs", new AgentOptions { InitialPosition = new(40, 40) });
await agent.ShowAsync();
await agent.PlayAsync("Greet");
```

A script runs on a `ScriptHost`, which advances the runtime's logical clock:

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

## License

CharacterRuntime.NET is licensed under the [MIT License](LICENSE).
