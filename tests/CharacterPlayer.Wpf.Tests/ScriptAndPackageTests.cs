using System.IO;
using CharacterPlayer.Wpf.Models;
using CharacterPlayer.Wpf.Services;
using CharacterPlayer.Wpf.ViewModels;
using CharacterRuntime.Core;
using CharacterRuntime.Pack;
using CharacterRuntime.Tests.Baseline;

namespace CharacterPlayer.Wpf.Tests;

/// <summary>The Package view and the Script workspace over the public SDK (manual clock driven only through <c>ScriptHost.Advance</c>,
/// fixed seeds, fake speech, silent audio).</summary>
public sealed class ScriptAndPackageTests
{
    /// <summary>A Host character "Host" and a LoadCharacter id "robot"; Main plays, Other waves.</summary>
    const string Standalone = """
        Version 1.0
        Dim Robot As Character
        Dim Who As Character

        Public Sub Main()
            Set Who = HostCharacter("Host")
            Set Robot = LoadCharacter("robot")
            Robot.Show
            Who.Play "Greet"
        End Sub

        Public Sub Other()
            Set Who = HostCharacter("Host")
            Who.Play "Wave"
        End Sub
        """;

    /// <summary>Plays on the Host character "Host" many times (one statement per Play).</summary>
    const string Loop = """
        Version 1.0
        Dim W As Character

        Public Sub Main()
            Dim i As Long
            Set W = HostCharacter("Host")
            For i = 1 To 100
                W.Play "Wave"
            Next i
        End Sub
        """;

    static async Task<(CharacterViewModel Host, ScriptViewModel Script)> WithHost(PlayerHarness h, string text)
    {
        var host = await h.Open();
        var script = h.Player.Script;
        script.New(new ScriptExample("test", text));
        Bind(script, "Host character", "Host", host);
        return (host, script);
    }
    static void Bind(ScriptViewModel script, string kind, string name, CharacterViewModel vm)
        => script.Bindings.Single(b => b.Kind == kind && b.Name == name).Selected = vm;
    static string Package(PlayerHarness h, bool damaged = false) => h.File(TestPackage.Bytes(damaged), "test.charpack");

    [Fact]
    public Task AValidPackageIsListedAndOnlyTheChosenCharacterIsLoaded() => Sta.Run(async () =>
    {
        using var h = new PlayerHarness(showOnOpen: false);
        Assert.Null(await h.Player.OpenAsync(Package(h)));                  // File › Open accepts .charpack
        var p = h.Player.Package;
        Assert.True(p.IsOpen);
        Assert.Equal("Player test", p.Name); Assert.Equal(TestPackage.Id, p.Id); Assert.Equal("1.2.0", p.Version); Assert.Equal("1.0", p.FormatVersion);
        Assert.Equal("en, cs", p.LanguageList);
        Assert.Equal(["guide"], p.Characters.Select(c => c.Id));
        Assert.Equal(3, p.Scripts.Count); Assert.Equal(2, p.Resources.Count);
        Assert.Contains(p.Scripts, s => s.Id == "hosted" && s.Requirements.Contains("helper"));
        Assert.Equal([PackageViewModel.PackageDefault, "en", "cs"], p.ResourceLanguages);
        Assert.Empty(h.Player.Characters);                                   // never auto-loaded
        Assert.Empty(h.Player.Script.Bindings); Assert.Null(h.Player.Script.Instance);   // never auto-run
        p.LoadCharacterCommand.Execute(p.Characters[0]);
        var vm = Assert.Single(h.Player.Characters);
        Assert.Equal(CharacterOrigin.Package, vm.Origin);
        Assert.EndsWith($"({TestPackage.Id}/guide)", vm.DisplayName);
        Assert.Null(h.Player.RemoveBlockReason(vm));
        await p.ValidateAsync();
        Assert.StartsWith("Valid (Deep)", p.Validation);
        Assert.Contains(h.Player.RecentFiles, f => f.EndsWith("test.charpack"));
    });

    [Fact]
    public Task AnInvalidPackageAndAnUnavailableEntryAreReportedSeparately() => Sta.Run(async () =>
    {
        using var h = new PlayerHarness(showOnOpen: false);
        var p = h.Player.Package;
        await h.Player.OpenAsync(h.File([1, 2, 3, 4], "broken.charpack"));
        Assert.False(p.IsOpen); Assert.Null(p.Pack);
        Assert.NotNull(p.OpenError);
        Assert.Contains(p.Diagnostics, d => d.From == "open" && d.Severity == "error");
        // A package whose character entry fails its integrity check: the package opens; only that entry is unavailable.
        await h.Player.OpenAsync(Package(h, damaged: true));
        Assert.True(p.IsOpen); Assert.Null(p.OpenError);
        Assert.Null(h.Player.LoadPackageCharacter("guide"));
        Assert.Empty(h.Player.Characters);
        var entry = Assert.Single(p.Diagnostics, d => d.From == "entry");
        Assert.Equal(PackCodes.Integrity, entry.Code);
        Assert.True(h.Player.Script.OpenFromPackage(p.Pack!, "main"));      // the rest of the package stays usable
    });

    [Fact]
    public Task APackageScriptRunsToCompletionWithTheSelectedResourceLanguage() => Sta.Run(async () =>
    {
        using var h = new PlayerHarness(showOnOpen: false);
        await h.Player.OpenAsync(Package(h));
        var p = h.Player.Package; var s = h.Player.Script;
        p.OpenScriptCommand.Execute(p.Scripts.First(r => r.Id == "main" && r.Language == "en"));
        Assert.Equal(TestPackage.Main, s.Text);
        Assert.Equal("Valid", s.State);
        Assert.Equal("package script (en)", s.OriginText);
        Assert.Contains(s.Bindings, b => b.Kind == "Character" && b.Name == "guide" && !b.IsBindable);
        Assert.Contains(s.Bindings, b => b.Kind == "Resource" && b.Name == "greeting" && b.Note == "from the package");
        Assert.True(s.RunCommand.CanExecute(null));
        Assert.True(s.Run());
        Assert.Equal("Running", s.State);
        h.RunUntil(() => s.State == "Completed");
        Assert.Contains(s.Events, e => e.Type == "script-raised" && e.Detail.Contains("\"Hello\""));
        var guide = Assert.Single(h.Player.Characters, c => c.Origin == CharacterOrigin.Script);
        Assert.Equal("Owned by the running script — use End", h.Player.RemoveBlockReason(guide));
        h.Player.Remove(guide);
        Assert.Contains(guide, h.Player.Characters);                        // manual Remove of a Script character is refused
        s.End();
        Assert.Equal("Ended", s.State);
        Assert.DoesNotContain(guide, h.Player.Characters); Assert.DoesNotContain(guide.Agent, h.Wpf.Host.Agents); Assert.Empty(h.Wpf.Stage.Views);
        // Czech: the unmodified package script is read again for the new language and its resources follow (the SDK's fallback).
        p.ResourceLanguage = "cs";
        Assert.Equal("package script (cs)", s.OriginText);
        Assert.True(s.Run());
        h.RunUntil(() => s.State == "Completed");
        Assert.Contains(s.Events, e => e.Type == "script-raised" && e.Detail.Contains("\"Ahoj\""));
        // An edited copy runs with the package's environment and is labelled as such.
        s.Text = TestPackage.Main.Replace("G.Play \"Wave\"", "G.Play \"Greet\"");
        Assert.Equal("edited copy", s.OriginText);
        Assert.Equal("changed — applies to next Run", s.Edited);
        Assert.True(s.Run());
        h.RunUntil(() => s.State == "Completed");
        Assert.Contains(h.Player.Events.All, e => e.Event is AnimationStartedEvent { AnimationName: "Greet" });
    });

    [Fact]
    public Task UnsatisfiedRequirementsAndHostObjectsDisableRunAndABoundHostCharacterCannotBeRemoved() => Sta.Run(async () =>
    {
        using var h = new PlayerHarness(showOnOpen: false);
        var helper = await h.Open();
        await h.Player.OpenAsync(Package(h));
        var s = h.Player.Script;
        Assert.True(s.OpenFromPackage(h.Player.Package.Pack!, "hosted"));
        Assert.False(s.RunCommand.CanExecute(null));
        Assert.Contains("Unsatisfied host requirements: host character \"helper\"", s.RunToolTip);
        Assert.False(s.Run());
        Bind(s, "Host character", "helper", helper);
        Assert.Equal("Valid", s.State); Assert.Equal("", s.RunBlocked);
        Assert.True(s.Run());
        h.Run(100);
        Assert.Equal("Running", s.State);
        Assert.Equal("helper", s.HostBindingOf(helper.Agent));
        Assert.Equal("Bound to the script as host character \"helper\" — End the script first", h.Player.RemoveBlockReason(helper));
        h.Player.Selected = helper;
        Assert.False(h.Player.RemoveCommand.CanExecute(null));
        Assert.Contains("End the script first", h.Player.RemoveToolTip);
        s.End();
        Assert.True(h.Player.RemoveCommand.CanExecute(null));
        Assert.Contains(helper, h.Player.Characters);                        // a Host character is never unloaded by the script
        // Host objects: none are provided by the player.
        s.New(new ScriptExample("objects", "Version 1.0\nDim Editor As CodeEditor\nPublic Sub Main()\n    Set Editor = HostObject(\"editor\")\nEnd Sub\n"));
        Assert.Contains("host objects", s.RunBlocked);
        Assert.False(s.RunCommand.CanExecute(null));
    });

    [Fact]
    public Task AStandaloneScriptBindsCharactersAndRunsTheSelectedEntry() => Sta.Run(async () =>
    {
        using var h = new PlayerHarness(showOnOpen: false);
        var host = await h.Open();
        var other = await h.Open(h.File(SyntheticAcs.Character(), "Baseline.acs"));
        string path = h.File(System.Text.Encoding.UTF8.GetBytes(Standalone), "standalone.charscript");
        Assert.Null(await h.Player.OpenAsync(path));
        var s = h.Player.Script;
        Assert.Equal(Standalone, s.Text);
        Assert.Equal(["Main", "Other"], s.Entries); Assert.Equal("Main", s.SelectedEntry);
        Assert.Equal("Invalid", s.State);                                    // nothing bound yet
        Assert.Contains(s.Diagnostics, d => d.Severity == "error");
        Assert.False(s.RunCommand.CanExecute(null));
        Assert.Equal(2, s.Bindings.Single(b => b.Name == "robot").Choices.Count);
        Bind(s, "Character", "robot", other);
        Bind(s, "Host character", "Host", host);
        Assert.Equal("Valid", s.State);
        Assert.True(s.Run());
        h.RunUntil(() => s.State == "Completed");
        // The script loaded its OWN agent from the chosen character's source: a Script character next to the player's own.
        var robot = Assert.Single(h.Player.Characters, c => c.Origin == CharacterOrigin.Script);
        Assert.NotSame(other.Agent, robot.Agent);
        Assert.Same(other.Agent.Source, robot.Agent.Source);
        Assert.Equal("robot (script)", robot.DisplayName);
        Assert.Contains(h.Player.Events.All, e => e.Event is AnimationStartedEvent { AnimationName: "Greet" } && e.AgentId == host.Agent.Id);
        // Entry selection: Other runs in a new instance (the previous one is Ended, so its Script character goes).
        s.SelectedEntry = "Other";
        Assert.True(s.Run());
        Assert.DoesNotContain(robot, h.Player.Characters);
        h.RunUntil(() => s.State == "Completed");
        Assert.Contains(s.Events, e => e.Type == "script-started" && e.Detail.EndsWith("Other"));
        Assert.Contains(h.Player.Events.All, e => e.Event is AnimationStartedEvent { AnimationName: "Wave" } && e.AgentId == host.Agent.Id);
        // Resources are not available outside a package.
        s.Text = Standalone.Replace("Robot.Show", "Robot.Show\n    Dim t As String\n    t = LoadResString(\"x\")");
        s.Validate();
        Assert.Equal("not available outside a package", s.Bindings.Single(b => b.Kind == "Resource").Note);
    });

    [Fact]
    public Task AnInvalidScriptShowsItsDiagnosticsAndIsNotRun() => Sta.Run(async () =>
    {
        using var h = new PlayerHarness(showOnOpen: false);
        var s = h.Player.Script;
        s.New(new ScriptExample("broken", "Version 1.0\nPublic Sub Main()\n    If Then\nEnd Sub\n"));
        Assert.Equal("Invalid", s.State);
        var d = s.Diagnostics.First(x => x.Severity == "error");
        Assert.Equal(3, d.Line);
        Assert.False(s.RunCommand.CanExecute(null));
        Assert.False(s.Run());
        Assert.Null(s.Instance);
        var revealed = new List<int>();
        s.RevealRequested += (_, span) => revealed.Add(span.StartLine);
        s.Reveal(d);
        Assert.Equal([3], revealed);
        s.Text += "\n";                                                       // the diagnostic now refers to an older text
        Assert.Equal("Not validated", s.State);
        s.Reveal(d);
        Assert.Equal([3], revealed);
        Assert.Contains("Validate again", h.Player.Status);
        await Task.CompletedTask;
    });

    [Fact]
    public Task PauseFreezesTimeStepResumeStopAndEnd() => Sta.Run(async () =>
    {
        using var h = new PlayerHarness(showOnOpen: false);
        var (host, s) = await WithHost(h, Loop);
        Assert.True(s.Run());
        h.Run(500);
        Assert.Equal("Running", s.State);
        s.Pause();
        Assert.Equal("Pausing…", s.State);                                   // Suspend requested; the instance waits for its request
        h.RunUntil(() => s.Instance!.IsSuspended);
        Assert.Matches("^Paused at line [89]$", s.State);
        Assert.Equal("", s.Line);                                            // the state names the paused line
        // While suspended, logical time is frozen for every character.
        double frozen = h.Clock.NowMs;
        for (int i = 0; i < 20; i++) h.Tick(50);
        Assert.Equal(frozen, h.Clock.NowMs);
        Assert.False(h.Player.ReachedTarget);
        Assert.True(s.StepCommand.CanExecute(null));
        int waves = h.Player.Events.All.Count(e => e.Event is AnimationStartedEvent { AnimationName: "Wave" });
        s.Step();                                                             // runs the Play (it waits for its request), then suspends again
        Assert.Equal("Running", s.State);
        h.RunUntil(() => s.Instance!.IsSuspended);
        Assert.Matches("^Paused at line [89]$", s.State);
        Assert.True(h.Clock.NowMs > frozen);                                  // the stepped Play ran in logical time
        Assert.Equal(waves + 1, h.Player.Events.All.Count(e => e.Event is AnimationStartedEvent { AnimationName: "Wave" }));
        frozen = h.Clock.NowMs;
        s.Resume();
        h.Run(200);
        Assert.Equal("Running", s.State);
        Assert.Equal(frozen + 200, h.Clock.NowMs);
        s.Stop();
        h.Tick();
        Assert.Equal("Cancelled", s.State);
        Assert.True(s.IsAlive);                                               // Stop keeps the instance
        Assert.False(s.StopCommand.CanExecute(null));
        s.End();
        Assert.Equal("Ended", s.State);
        Assert.False(s.EndCommand.CanExecute(null));
        Assert.Null(host.Agent.ActiveRequest is { } r && !r.IsTerminal ? r : null);
    });

    [Fact]
    public Task ManualControlStaysEnabledAndTheSdkDecidesItsEffect() => Sta.Run(async () =>
    {
        using var h = new PlayerHarness(showOnOpen: false);
        var (host, s) = await WithHost(h, Loop);
        Assert.True(s.Run());
        h.RunUntil(() => host.Agent.ActiveRequest is { Name: "Wave" });
        h.Player.Selected = host;
        Assert.True(h.Actions.StopCommand.CanExecute(null));
        Assert.True(h.Actions.PlayCommand.CanExecute("Greet"));
        Assert.True(h.Player.ToggleDesktopCommand.CanExecute(null));
        h.Actions.StopCommand.Execute(null);                                 // the script's running request is cancelled by the user
        h.RunUntil(() => s.State == "Failed");
        Assert.Contains("error 1020", s.Result);
        Assert.Contains(s.Events, e => e.Type == "script-error" && e.Detail.StartsWith("error 1020"));
    });

    [Fact]
    public Task RepeatedRunReplacesTheInstanceAndStaleEventsDoNotMoveTheCurrentLine() => Sta.Run(async () =>
    {
        using var h = new PlayerHarness(showOnOpen: false);
        var (_, s) = await WithHost(h, Loop);
        Assert.True(s.Run());
        h.Run(300);
        var first = s.Instance!;
        Assert.True(s.Run());                                                // End + new instance: the old one's events arrive with the next frame
        Assert.True(first.IsDisposed);
        Assert.NotSame(first, s.Instance);
        h.Tick();
        Assert.Equal("Running", s.State);
        Assert.Contains(s.Events, e => e.Type == "script-ended" && (e.Detail.EndsWith(" ended") || e.Detail.EndsWith(" cancelled")));   // the first run's
        Assert.Matches("^line [6-9]$", s.Line);
        Assert.Single(h.Player.ScriptHost.Instances);
    });

    [Fact]
    public Task ClosingThePackageEndsItsInstanceButKeepsLoadedCharacters() => Sta.Run(async () =>
    {
        using var h = new PlayerHarness(showOnOpen: false);
        await h.Player.OpenAsync(Package(h));
        var p = h.Player.Package; var s = h.Player.Script;
        var loaded = h.Player.LoadPackageCharacter("guide")!;
        Assert.True(s.OpenFromPackage(p.Pack!, "hosted"));
        Bind(s, "Host character", "helper", loaded);
        Assert.True(s.Run());
        h.Run(100);
        Assert.Same(p.Pack, s.InstancePackage);
        var pack = p.Pack!;
        // Opening another package replaces this one: the dependent instance is Ended first.
        await h.Player.OpenAsync(Package(h));
        Assert.False(s.IsAlive); Assert.Equal("Ended", s.State);
        Assert.Contains(h.Player.Events.All, e => e.Text.Contains("was Ended before the package closed"));
        Assert.Throws<ObjectDisposedException>(() => pack.ReadScript("main"));
        Assert.Contains(loaded, h.Player.Characters);                        // it owns its bytes
        h.Player.Selected = loaded; h.Actions.Play("Wave", false); h.Run(500);
        Assert.Contains(h.Player.Events.All, e => e.Event is AnimationStartedEvent { AnimationName: "Wave" } && e.AgentId == loaded.Agent.Id);
        Assert.EndsWith("(package closed)", s.Title);
    });

    [Fact]
    public Task DisposingThePlayerEndsTheScriptDisposesTheScriptHostAndClosesThePackage() => Sta.Run(async () =>
    {
        var h = new PlayerHarness(showOnOpen: false);
        await h.Player.OpenAsync(Package(h));
        var s = h.Player.Script; var pack = h.Player.Package.Pack!;
        Assert.True(s.OpenFromPackage(pack, "main"));
        Assert.True(s.Run());
        h.RunUntil(() => h.Player.Characters.Any(c => c.Origin == CharacterOrigin.Script));
        var scriptAgent = h.Player.Characters.Single(c => c.Origin == CharacterOrigin.Script).Agent;
        var scriptHost = h.Player.ScriptHost;
        h.Player.Dispose();
        Assert.True(s.Instance!.IsDisposed);
        Assert.DoesNotContain(scriptAgent, h.Wpf.Host.Agents);
        Assert.Throws<ObjectDisposedException>(() => scriptHost.Advance(scriptHost.ProcessedTime));
        Assert.Throws<ObjectDisposedException>(() => pack.ReadScript("main"));
        Assert.Empty(h.Player.Characters);
        h.Player.Frame(10);                                                  // a late frame after disposal does nothing
        h.Dispose();
    });

    [Fact]
    public Task OnlyTheScriptHostMovesTime() => Sta.Run(async () =>
    {
        using var h = new PlayerHarness(showOnOpen: false);
        var (_, s) = await WithHost(h, Loop);
        var host = h.Player.ScriptHost;
        for (int i = 0; i < 30; i++) { h.Tick(16.5); Assert.Equal(host.ProcessedTime, h.Clock.NowMs); }
        Assert.Equal(16.5 * 30, h.Clock.NowMs, 6);
        Assert.True(s.Run());
        for (int i = 0; i < 30; i++) { h.Tick(16.5); Assert.Equal(host.ProcessedTime, h.Clock.NowMs); }
        Assert.Equal(16.5 * 60, h.Clock.NowMs, 6);
        Assert.True(h.Player.ReachedTarget);
        Assert.Equal($"T = {host.ProcessedTime:0} ms", s.Time);
    });

    [Fact]
    public Task ALongLoopingScriptReturnsFromEachFrameWithinTheBudget() => Sta.Run(async () =>
    {
        using var h = new PlayerHarness(showOnOpen: false);
        var s = h.Player.Script;
        s.New(new ScriptExample("busy", "Version 1.0\nDim n As Long\nPublic Sub Main()\n    Do While True\n        n = n + 1\n    Loop\nEnd Sub\n"));
        Assert.True(s.Run());
        double before = h.Clock.NowMs;
        h.Tick(10);                                                          // returns: the advance budget stops the loop within this frame
        Assert.False(h.Player.ReachedTarget);
        Assert.Equal(before, h.Clock.NowMs);                                 // no time passed: the loop runs at one logical time
        Assert.Equal("Running", s.State);
        Assert.Equal(MainViewModel.AdvanceBudget, h.Player.ScriptHost.AdvanceBudget);
        // The per-time limit of the language then fails the execution (error 1050) instead of freezing the player.
        h.RunUntil(() => s.State == "Failed", max: 100);
        Assert.Contains("error 1050", s.Result);
        h.Tick(10);
        Assert.True(h.Player.ReachedTarget);
        await Task.CompletedTask;
    });

    [Fact]
    public Task ClicksOnACharacterReachTheScriptsEventHandlers() => Sta.Run(async () =>
    {
        using var h = new PlayerHarness(showOnOpen: false);
        var (host, s) = await WithHost(h, """
            Version 1.0
            Dim WithEvents Who As Character

            Public Sub Main()
                Set Who = HostCharacter("Host")
            End Sub

            Private Sub Who_Click()
                Who.Play "Wave"
            End Sub

            Private Sub Who_DoubleClick()
                Who.Play "Greet"
            End Sub
            """);
        Assert.True(s.Run());
        h.RunUntil(() => s.State == "Completed · Idle (handlers active)");
        s.ReportClick(host.Agent, 1);
        h.RunUntil(() => s.Events.Any(e => e.Type == "script-started" && e.Detail.Contains("Who_Click")));
        s.ReportClick(host.Agent, 2);
        h.RunUntil(() => s.Events.Any(e => e.Type == "script-started" && e.Detail.Contains("Who_DoubleClick")));
        h.RunUntil(() => s.State == "Completed · Idle (handlers active)");
        s.End();
        s.ReportClick(host.Agent, 1);                                        // no instance: ignored
        h.Tick();
        Assert.Equal("Ended", s.State);
    });

    [Fact]
    public void TheBundledExamplesAreTheConformanceExamples()
    {
        Assert.Equal(["01-introduction", "07-dialogue", "08-parallel", "10-character-events", "18-movement-path"], ScriptExamples.Bundled.Select(e => e.Title));
        string root = Path.GetDirectoryName(typeof(ScriptAndPackageTests).Assembly.Location)!;
        while (!File.Exists(Path.Combine(root, "CharacterRuntime.slnx"))) root = Path.GetDirectoryName(root)!;
        foreach (var e in ScriptExamples.Bundled)
            Assert.Equal(File.ReadAllText(Path.Combine(root, "conformance", "examples", "script", e.Title + ".charscript")), e.Text);
        Assert.True(CharacterRuntime.Script.CharacterScript.Parse(ScriptExamples.Template.Text).Success);
    }
}
