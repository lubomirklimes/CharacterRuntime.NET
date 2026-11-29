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

`dotnet pack` produces `CharacterRuntime.Acs`, `CharacterRuntime.Core`, `CharacterRuntime.Wpf` and `CharacterRuntime.Blazor`.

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

## License

CharacterRuntime.NET is licensed under the [MIT License](LICENSE).
