using CharacterPlayer.Blazor.Services;
using CharacterRuntime.Pack;
using Xunit;

namespace CharacterPlayer.Blazor.Tests;

/// <summary>The Package view: open (structure level), refusal, explicit validation, loading packed characters, a single unavailable entry,
/// package scripts and the Resource language, and closing with a dependent script instance.</summary>
public sealed class PackageTests
{
    [Fact]
    public async Task AValidPackageOpensWithItsManifestAndLoadsACharacterOnRequest()
    {
        await using var h = await PlayerHarness.StartAsync();
        var opened = h.Runtime.OpenPackage(TestPackages.Build(), "player.charpack");
        Assert.True(opened.Succeeded, opened.Error?.ToString());
        Assert.Equal("Opened (structure checked)", h.Runtime.Package.Status);
        Assert.Equal("Player test", h.Runtime.Package.Name);
        Assert.Empty(h.Session.Characters);                         // nothing is loaded or run on open
        Assert.Null(h.Script.Instance);

        var report = h.Runtime.Package.Validate(PackValidationLevel.Deep);
        Assert.Equal(PackValidationResult.Valid, report!.Result);
        Assert.Equal("Valid (Deep)", h.Runtime.Package.Status);

        var item = h.Runtime.LoadPackageCharacter("guide");
        Assert.NotNull(item);
        Assert.Equal(CharacterOrigin.Package, item!.Origin);
        Assert.Equal("Guide (org.example.player/guide)", item.DisplayName);
        Assert.Contains(h.Runtime.Host.Views, v => ReferenceEquals(v.Agent, item.Agent));
        Assert.True(item.Agent.SpeechEnabled);
    }

    [Fact]
    public async Task AnInvalidPackageIsRefusedWithItsErrorAndNoPack()
    {
        await using var h = await PlayerHarness.StartAsync();
        var opened = h.Runtime.OpenPackage("not a zip archive"u8.ToArray(), "broken.charpack");
        Assert.False(opened.Succeeded);
        Assert.Null(h.Runtime.Package.Pack);
        Assert.Equal("Refused", h.Runtime.Package.Status);
        var row = Assert.Single(h.Runtime.Package.Diagnostics);
        Assert.Equal("open", row.Source);
        Assert.True(row.Diagnostic.IsError);
        Assert.Null(h.Runtime.LoadPackageCharacter("guide"));
    }

    [Fact]
    public async Task AnUnavailableCharacterIsThatEntrysDiagnosticNotAPackageError()
    {
        await using var h = await PlayerHarness.StartAsync();
        var bytes = TestPackages.Build(tamper: (path, data) => path.EndsWith(".acs", StringComparison.Ordinal) ? [.. data.Take(data.Length - 1), (byte)(data[^1] ^ 0xFF)] : data);
        Assert.True(h.Runtime.OpenPackage(bytes, "tampered.charpack").Succeeded);
        Assert.Null(h.Runtime.LoadPackageCharacter("guide"));
        Assert.Empty(h.Session.Characters);
        var row = Assert.Single(h.Runtime.Package.Diagnostics);
        Assert.Equal("character guide", row.Source);
        Assert.NotNull(h.Runtime.Package.Pack);                       // the package itself stays open
        Assert.True(h.Script.OpenFromPackage("helper"));               // and its other entries usable
    }

    [Fact]
    public async Task APackageScriptOpensInTheSelectedLanguageAndResolvesItsLocalizedResource()
    {
        await using var h = await PlayerHarness.StartAsync();
        h.Runtime.OpenPackage(TestPackages.Build(), "player.charpack");
        h.Runtime.Package.Language = "cs";
        Assert.True(h.Script.OpenFromPackage("greeting"));
        Assert.Contains("\"cs:\"", h.Script.Text, StringComparison.Ordinal);
        Assert.True(h.Script.IsPackageScript);
        Assert.False(h.Script.IsEditedCopy);
        var check = h.Script.Validate();
        Assert.True(check.IsValid, string.Join("; ", check.Diagnostics));
        Assert.Contains(h.Script.Rows, r => r.Kind == ScriptBindingKind.Character && r.Name == "guide" && !r.Selectable);
        Assert.Contains(h.Script.Rows, r => r.Kind == ScriptBindingKind.Resource && r.Name == "greeting");
        Assert.True(h.Script.Run(), h.Script.Message);
        Assert.True(h.FramesUntil(() => h.Script.Status == "Completed"), h.Script.Status);
        Assert.Contains(h.Script.Events, e => e.Type == "script-raised" && e.Detail.Contains("cs:Ahoj", StringComparison.Ordinal));
        // the script's own character: listed as a script character, presented by the host
        var guide = Assert.Single(h.Session.Characters, c => c.Origin == CharacterOrigin.Script);
        Assert.Contains(h.Runtime.Host.Views, v => ReferenceEquals(v.Agent, guide.Agent));

        // the language selector switches an unmodified buffer to the other variant
        h.Runtime.Package.Language = "en";
        h.Script.LanguageChanged();
        Assert.Contains("\"en:\"", h.Script.Text, StringComparison.Ordinal);
        Assert.True(h.Script.Validate().IsValid);
        Assert.True(h.Script.Run());
        Assert.True(h.FramesUntil(() => h.Script.Status == "Completed"));
        Assert.Contains(h.Script.Events, e => e.Type == "script-raised" && e.Detail.Contains("en:Hello", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnEditedPackageScriptRunsAsAnEditedCopyWithThePackagesResolver()
    {
        await using var h = await PlayerHarness.StartAsync();
        h.Runtime.OpenPackage(TestPackages.Build(), "player.charpack");
        Assert.True(h.Script.OpenFromPackage("greeting"));
        h.Script.Text = h.Script.Text.Replace("G.Play \"Wave\"", "G.Play \"Greet\"", StringComparison.Ordinal);
        Assert.True(h.Script.IsEditedCopy);
        Assert.EndsWith("-edited.charscript", h.Script.FileName, StringComparison.Ordinal);
        Assert.True(h.Script.Validate().IsValid);
        Assert.True(h.Script.Run(), h.Script.Message);
        Assert.Equal("edited copy", h.Script.RunLabel);
        Assert.True(h.FramesUntil(() => h.Script.Status == "Completed"), h.Script.Status);
        Assert.Contains(h.Script.Events, e => e.Type == "script-raised" && e.Detail.Contains("Hello", StringComparison.Ordinal));
        // an unknown animation of the package character is a validation error against the package's descriptions
        h.Script.Text = h.Script.Text.Replace("G.Play \"Greet\"", "G.Play \"Missing\"", StringComparison.Ordinal);
        Assert.False(h.Script.Validate().IsValid);
        Assert.False(h.Script.CanRun);
    }

    [Fact]
    public async Task UnsatisfiedHostRequirementsDisableRunWithTheReason()
    {
        await using var h = await PlayerHarness.StartAsync();
        h.Runtime.OpenPackage(TestPackages.Build(hostObjectScript: true), "player.charpack");
        Assert.True(h.Script.OpenFromPackage("helper"));
        h.Script.Validate();
        Assert.Equal("Unsatisfied host requirements: host character \"helper\"", h.Script.BlockReason);
        Assert.False(h.Script.CanRun);
        Assert.False(h.Script.Run());
        Assert.Null(h.Script.Instance);

        // bound: the manifest's requirement is satisfied and the SDK creates the instance
        var helper = await h.OpenCharacterAsync();
        h.Script.Rows.Single(r => r.Kind == ScriptBindingKind.HostCharacter).Character = helper;
        h.Script.BindingChanged();
        Assert.Null(h.Script.BlockReason);
        Assert.True(h.Script.Run(), h.Script.Message);
        Assert.True(h.FramesUntil(() => h.Script.Status == "Completed"), h.Script.Status);

        // a host object requirement: the player binds none
        Assert.True(h.Script.OpenFromPackage("quiz"));
        h.Script.Validate();
        Assert.StartsWith("Host objects are not supported by this player: Quiz (IQuiz)", h.Script.BlockReason, StringComparison.Ordinal);
        Assert.False(h.Script.CanRun);
    }

    [Fact]
    public async Task ClosingThePackageEndsItsDependentInstanceAndKeepsLoadedCharacters()
    {
        await using var h = await PlayerHarness.StartAsync();
        h.Runtime.OpenPackage(TestPackages.Build(), "player.charpack");
        var loaded = h.Runtime.LoadPackageCharacter("guide")!;
        Assert.True(h.Script.OpenFromPackage("greeting"));
        h.Script.Validate();
        Assert.True(h.Script.Run());
        h.Frames(3);
        Assert.True(h.Script.IsAlive);
        var scriptCharacter = Assert.Single(h.Session.Characters, c => c.Origin == CharacterOrigin.Script);

        h.Runtime.ClosePackage();
        Assert.Null(h.Script.Instance);
        Assert.True(h.Script.ShownInstance!.IsDisposed);
        Assert.Null(h.Runtime.Package.Pack);
        Assert.DoesNotContain(scriptCharacter, h.Session.Characters);                   // the script's character was unloaded with it
        Assert.DoesNotContain(h.Runtime.Host.Host.Agents, a => ReferenceEquals(a, scriptCharacter.Agent));
        Assert.Contains(loaded, h.Session.Characters);                                   // the manually loaded one owns its bytes
        Assert.Contains(h.Runtime.Host.Host.Agents, a => ReferenceEquals(a, loaded.Agent));
        Assert.Contains(h.Session.Rows, r => r.Text.Contains("package closed", StringComparison.Ordinal));
        h.Frames(10);                                                                    // still animates after close
        Assert.False(h.Script.IsPackageScript);                                          // the buffer is a standalone text now

        // replacing the package ends a dependent instance the same way
        h.Runtime.OpenPackage(TestPackages.Build(), "player.charpack");
        Assert.True(h.Script.OpenFromPackage("greeting"));
        h.Script.Validate();
        Assert.True(h.Script.Run());
        var first = h.Script.Instance!;
        h.Runtime.OpenPackage(TestPackages.Build(), "again.charpack");
        Assert.True(first.IsDisposed);
    }
}
