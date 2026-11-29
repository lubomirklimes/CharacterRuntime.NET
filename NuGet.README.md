# CharacterRuntime

A .NET runtime for animated characters in the Microsoft Agent ACS format: ACS 2.1 and ACS 1.5 files, animation requests,
frame composition, sounds, speech balloons and lip-sync.

| Package | Use it for |
| --- | --- |
| `CharacterRuntime.Acs` | Reading ACS files: images, LZ data, mouth records and audio. |
| `CharacterRuntime.Core` | The portable runtime (Windows, Linux, browser WebAssembly). Includes `CharacterRuntime.Acs`. |
| `CharacterRuntime.Wpf` | Showing characters in WPF windows or on the Windows desktop, with Windows audio and SAPI 5 speech. |
| `CharacterRuntime.Blazor` | Showing characters in Blazor WebAssembly, with Web Audio and browser speech. |

```csharp
var wpf = new CharacterRuntime.Wpf.WpfAgentHost();
window.Content = wpf.Stage;
var agent = await wpf.LoadAsync("Genie.acs");
await agent.ShowAsync();
```

- Source code: [CharacterRuntime.NET](https://github.com/lubomirklimes/CharacterRuntime.NET)
- Specification and conformance suite: [CharacterRuntime.Conformance](https://github.com/lubomirklimes/CharacterRuntime.Conformance)

Licensed under the MIT License.
