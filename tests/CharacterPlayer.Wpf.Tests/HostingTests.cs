using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Xml.Linq;
using CharacterPlayer.Wpf.Examples;
using CharacterPlayer.Wpf.Models;
using CharacterPlayer.Wpf.Services;
using CharacterPlayer.Wpf.ViewModels;
using CharacterPlayer.Wpf.Views;
using CharacterRuntime.Core;
using CharacterRuntime.Wpf;

namespace CharacterPlayer.Wpf.Tests;

/// <summary>Desktop hosting (CharacterRuntime.Wpf), presentation switching, the window, settings, the compiled code examples and the
/// player's architecture rules.</summary>
[Collection(PlayerWindowCollection.Name)]
public sealed class HostingTests
{
    static string Root([CallerFilePath] string path = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", ".."));
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [Fact]
    public void DesktopLayoutIsOneLinearSpaceOverMonitorsWithDifferentScales()
    {
        // Simulated: primary 2400 × 1350 px at 125 %, a 100 % monitor to its left (negative coordinates), a 150 % monitor above-right.
        var layout = DesktopLayout.FromPhysical([
            (new Int32Rect(0, 0, 2400, 1350), new Int32Rect(0, 0, 2400, 1290), 1.25, true),
            (new Int32Rect(-1920, 0, 1920, 1080), new Int32Rect(-1920, 0, 1920, 1040), 1.0, false),
            (new Int32Rect(2400, -600, 3840, 2160), new Int32Rect(2400, -600, 3840, 2100), 1.5, false)]);
        Assert.Equal(1.25, layout.PrimaryScale);
        Assert.Equal(new Rect(0, 0, 1920, 1080), layout.Primary.Bounds);
        Assert.Equal(new Rect(-1536, 0, 1536, 864), layout.Monitors[1].Bounds);
        Assert.Equal(new Rect(-1536, -480, 1536 + 1920 + 3072, 1728), layout.VirtualBounds);
        Assert.Same(layout.Monitors[1], layout.MonitorAt(new(-10, 100)));
        Assert.Same(layout.Monitors[2], layout.MonitorAt(new(2500, -100)));
        Assert.Same(layout.Monitors[2], layout.MonitorAt(new(7000, 100)));     // outside every monitor: the nearest one
        Assert.Equal(new Int32Rect(-125, 12, 63, 26), layout.ToPhysical(new Rect(-100, 10, 50, 20)));
        Assert.Equal(new Point(-100, 10), layout.FromPhysical(new Point(-125, 12.5)));
        // Content of a window on the 100 % monitor is scaled by 1.25 (same physical size); on the 150 % monitor by 1.25 / 1.5.
        Assert.Equal(1.25, layout.ContentScale(1.0));
        Assert.Equal(1.25 / 1.5, layout.ContentScale(1.5), 6);
        Assert.Equal(1, layout.ContentScale(1.25));
    }

    [Fact]
    public Task DesktopWindowsAreTransparentToolWindowsThatFollowTheCharacter() => Sta.Run(async () =>
    {
        using var h = new PlayerHarness(showOnOpen: false);
        var work = h.Wpf.Desktop.Layout.Primary.WorkArea;
        var vm = await h.Open(presentation: AgentPresentation.Desktop);
        Assert.True(vm.IsOnDesktop);
        var window = Assert.Single(h.Wpf.Desktop.Windows);
        Assert.True(window.AllowsTransparency && window.Topmost && !window.ShowInTaskbar && !window.ShowActivated);
        long ex = (long)GetWindowLongPtr(window.Handle, -20);
        Assert.True((ex & 0x80) != 0, "WS_EX_TOOLWINDOW (not in Alt+Tab)");
        Assert.True((ex & 0x08000000) != 0, "WS_EX_NOACTIVATE (never takes the focus)");
        h.Tick();
        Assert.False(window.IsVisible);                       // hidden character: no window on screen
        Assert.True(window.Shown.IsEmpty);
        vm.Agent.Show(fast: true); h.Actions.Play("Greet", false); h.Run(50); await Sta.Idle();   // a fast Show has no frame until an animation plays
        Assert.True(window.IsVisible);
        var p = vm.Agent.Position;
        Assert.True(window.Shown.Contains(new Point(p.X + 1, p.Y + 1)));
        Assert.InRange(p.X, work.Left, work.Right); Assert.InRange(p.Y, work.Top, work.Bottom);
        // The window follows a move; a balloon enlarges it.
        vm.Agent.SetPosition(p.X - 200, p.Y - 100); h.Tick();
        Assert.True(window.Shown.Contains(new Point(p.X - 199, p.Y - 99)));
        var before = window.Shown;
        vm.BalloonEnabled = true; h.Actions.Think("A thought on the desktop");
        h.RunUntil(() => vm.Agent.Balloon.Visible);
        h.Tick(); h.Tick();
        Assert.True(window.Shown.Height > before.Height);
        // Unload closes the window.
        h.Player.RemoveCommand.Execute(null);
        Assert.Empty(h.Wpf.Desktop.Windows);
        Assert.False(window.IsVisible);
    });

    [Fact]
    public Task SwitchingPresentationKeepsTheSameAgentRequestsAndSpeech() => Sta.Run(async () =>
    {
        using var h = new PlayerHarness();
        var host = new Window { Width = 600, Height = 400, Left = 30, Top = 30, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Content = h.Wpf.Stage };
        host.Show(); await Sta.Idle();
        try
        {
            var vm = await h.Open();
            h.RunUntil(() => vm.Agent.Visibility == AgentVisibility.Visible);
            var agent = vm.Agent;
            var loop = h.Actions.Play("Forever", false)!; var next = h.Actions.Speak("still here after the switch")!;
            h.Run(150);
            var screenBefore = h.Wpf.Stage.PointToScreen(new(agent.Position.X, agent.Position.Y));
            h.Player.SelectedOnDesktop = true;
            Assert.True(vm.IsOnDesktop); Assert.Same(agent, h.Wpf.Desktop.Windows.Single().Agent); Assert.Empty(h.Wpf.Stage.Views);
            Assert.Equal(RequestStatus.Running, loop.Status); Assert.Equal(RequestStatus.Queued, next.Status);
            var onDesktop = h.Wpf.Desktop.Layout.ToPhysical(new Point(agent.Position.X, agent.Position.Y));
            Assert.InRange(Math.Abs(onDesktop.X - screenBefore.X) + Math.Abs(onDesktop.Y - screenBefore.Y), 0, 2);
            h.Tick();
            h.Player.SelectedOnDesktop = false;
            Assert.False(vm.IsOnDesktop); Assert.Same(agent, h.Wpf.Stage.Views.Single().Agent); Assert.Empty(h.Wpf.Desktop.Windows);
            var screenAfter = h.Wpf.Stage.PointToScreen(new(agent.Position.X, agent.Position.Y));
            Assert.InRange(Math.Abs(screenAfter.X - screenBefore.X) + Math.Abs(screenAfter.Y - screenBefore.Y), 0, 2);
            loop.Cancel();
            h.RunUntil(() => next.IsTerminal);
            Assert.Equal(RequestStatus.Completed, next.Status);
        }
        finally { host.Close(); }
    });

    [Fact]
    public Task DisposingTheHostClosesEveryDesktopWindowAndUnloadsEveryAgent() => Sta.Run(async () =>
    {
        var clock = new ManualClock();
        var wpf = new WpfAgentHost(new FakeSpeechProvider(), clock);
        var a = wpf.Load(CharacterRuntime.Tests.RuntimeCharacter.Bytes(), "a.acs", new() { Audio = () => new SilentSink(), InitialVisibility = AgentVisibility.Visible }, AgentPresentation.Desktop);
        var b = wpf.Load(CharacterRuntime.Tests.RuntimeCharacter.Bytes(), "b.acs", new() { Audio = () => new SilentSink(), InitialVisibility = AgentVisibility.Visible, InitialPosition = new(300, 300) }, AgentPresentation.Desktop);
        a.Play("Forever"); b.Play("Forever");
        var speaking = b.Speak("speaking during shutdown");
        clock.Advance(20); wpf.Tick(); await Sta.Idle();
        var windows = wpf.Desktop.Windows.ToArray();
        Assert.Equal(2, windows.Length); Assert.All(windows, w => Assert.True(w.IsVisible));
        wpf.Dispose();
        Assert.All(windows, w => Assert.False(w.IsVisible));
        Assert.Empty(wpf.Host.Agents);
        Assert.Equal(RequestEndReason.Disposed, speaking.Reason);
        Assert.Throws<ObjectDisposedException>(() => a.Play("Greet"));
    });

    static void Click(Button button) => ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();

    [Fact]
    public Task TheWindowDrivesTheRuntimeAndCleansUpOnClose() => Sta.Run(async () =>
    {
        var clock = new ManualClock();
        var wpf = new WpfAgentHost(new FakeSpeechProvider(), clock);
        string dir = Path.Combine(Path.GetTempPath(), "CharacterPlayerTests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        var store = new PlayerSettingsStore(Path.Combine(dir, "settings.json"));
        var window = new MainWindow(wpf, new PlayerOptions { Seed = 3, Audio = () => new SilentSink() }, store, new PlayerSettings { IdleOnOpen = false })
        { Left = 20, Top = 20, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
        try
        {
            window.Show(); await Sta.Idle();
            string file = Path.Combine(dir, "Runtime.acs"); File.WriteAllBytes(file, CharacterRuntime.Tests.RuntimeCharacter.Bytes());
            var first = await window.Model.OpenAsync(file);
            var second = await window.Model.OpenAsync(file);
            void Tick(int n = 1) { for (int i = 0; i < n; i++) PlayerHarness.Frame(window.Model, 20); }
            Tick(40); await Sta.Idle();
            Assert.Equal(Visibility.Collapsed, window.StageHint.Visibility);
            Assert.Equal(2, wpf.Stage.Views.Count);
            Assert.Same(first!.Agent, wpf.Stage.AgentAt(new(first.Agent.Position.X + 2, first.Agent.Position.Y + 2)) ?? first.Agent);
            window.Model.Selected = first;
            first.SelectedAnimation = first.Animations.Single(a => a.Name == "Forever"); await Sta.Idle();
            Click(window.PlayButton); await Sta.Idle(); Tick(5);
            Assert.Contains("Forever", first.LiveRequest);
            Assert.Null(second!.Agent.ActiveRequest);
            Click(window.StopAllButton); await Sta.Idle(); Tick(20);
            Assert.Equal("none", first.LiveRequest);
            window.Model.Selected = second; window.Model.SelectedOnDesktop = true; Tick(); await Sta.Idle();
            Assert.Single(wpf.Desktop.Windows);
            Assert.True(window.Model.Code.Library.Count >= 14);
            window.Close();
            Assert.Empty(wpf.Desktop.Windows); Assert.Empty(wpf.Host.Agents);
            var saved = store.Load();
            Assert.Equal(file, Assert.Single(saved.RecentFiles));
            Assert.NotNull(saved.Window);
        }
        finally { window.Close(); wpf.Dispose(); Directory.Delete(dir, true); }
    });

    [Fact]
    public void SettingsRoundTripAndRecentFiles()
    {
        string dir = Path.Combine(Path.GetTempPath(), "CharacterPlayerTests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new PlayerSettingsStore(Path.Combine(dir, "settings.json"));
            Assert.Empty(store.Load().RecentFiles);                     // missing file: defaults
            var s = new PlayerSettings { Presentation = AgentPresentation.Desktop, ShowFrames = true, Window = new(1, 2, 1000, 700, true) };
            for (int i = 0; i < 12; i++) s = s.WithRecent($"C:\\x\\{i}.acs");
            s = s.WithRecent("C:\\x\\3.acs");
            Assert.Null(store.Save(s));
            var back = store.Load();
            Assert.Equal(PlayerSettings.MaxRecentFiles, back.RecentFiles.Count);
            Assert.Equal("C:\\x\\3.acs", back.RecentFiles[0]);
            Assert.Equal(AgentPresentation.Desktop, back.Presentation); Assert.True(back.ShowFrames); Assert.Equal(new WindowPlacement(1, 2, 1000, 700, true), back.Window);
            File.WriteAllText(store.Path, "{ not json");
            Assert.Empty(store.Load().RecentFiles);                     // unreadable file: defaults
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public Task AMissingRecentFileIsReportedAndForgotten() => Sta.Run(async () =>
    {
        string dir = Path.Combine(Path.GetTempPath(), "CharacterPlayerTests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        var store = new PlayerSettingsStore(Path.Combine(dir, "settings.json"));
        string missing = Path.Combine(dir, "gone.acs");
        store.Save(new PlayerSettings { RecentFiles = [missing] });
        using var wpf = new WpfAgentHost(new FakeSpeechProvider(), new ManualClock());
        using var model = new MainViewModel(wpf, new PlayerOptions { Audio = () => new SilentSink() }, store);
        Assert.Single(model.RecentFiles);
        Assert.Null(await model.OpenAsync(missing));
        Assert.Empty(model.RecentFiles); Assert.Empty(store.Load().RecentFiles);
        Directory.Delete(dir, true);
    });

    [Fact]
    public Task TheCodeExamplesAreTheCompiledFileAndRun() => Sta.Run(async () =>
    {
        // The panel shows exactly the compiled source file.
        string source = File.ReadAllText(Path.Combine(Root(), "samples", "CharacterPlayer.Wpf", "Examples", "ApiExamples.cs"));
        var library = CodeExamples.Library;
        Assert.Equal(Regex.Matches(source, @"// #example ").Count, library.Count);
        Assert.Contains(library, e => e.Title == "Two characters and a cross-agent Wait" && e.Code.Contains("second.Wait(question);"));
        Assert.All(library, e => Assert.DoesNotContain("#end", e.Code));
        // Execute the examples against a deterministic host (ticks driven by the test).
        using var h = new PlayerHarness(showOnOpen: false);
        var window = new Window { Width = 500, Height = 400, ShowActivated = false };
        var created = ApiExamples.CreateHost(window); Assert.Same(created.Stage, window.Content); window.Close();
        var genie = await ApiExamples.LoadEmbedded(h.Wpf, h.RuntimeFile);
        var merlin = await ApiExamples.LoadEmbedded(h.Wpf, h.RuntimeFile);
        await h.Drive(ApiExamples.ShowAndHide(genie));
        Assert.Equal(AgentVisibility.Hidden, genie.Visibility);
        await h.Drive(genie.ShowAsync(fast: true));
        Assert.True(await DriveResult(h, ApiExamples.Play(genie, "Greet")));
        Assert.False(await DriveResult(h, ApiExamples.Play(genie, "NoSuchAnimation")));
        Assert.Equal(RequestStatus.Completed, (await DriveResult(h, ApiExamples.PlayState(genie, "Greetings"))).Status);
        await h.Drive(ApiExamples.SpeakAndThink(genie));
        ApiExamples.ChooseVoice(genie, "cs-CZ"); Assert.Equal(FakeSpeechProvider.Czech.Id, genie.VoiceId);
        await h.Drive(ApiExamples.MoveAndGesture(genie)); Assert.Equal(2, genie.Scale); Assert.Equal(new AgentPoint(300, 120), genie.Position);
        await h.Drive(ApiExamples.Handles(genie, "Greet", "Wave"));
        await h.Drive(ApiExamples.InterruptAndStop(genie, "Forever", "Wave"));
        ApiExamples.Events(genie);
        await h.Drive(ApiExamples.Conversation(genie, merlin));
        ApiExamples.SwitchPresentation(h.Wpf, genie); Assert.Equal(AgentPresentation.Desktop, h.Wpf.PresentationOf(genie));
        ApiExamples.SwitchPresentation(h.Wpf, genie); Assert.Equal(AgentPresentation.Embedded, h.Wpf.PresentationOf(genie));
        var desktop = await DriveResult(h, ApiExamples.LoadOnDesktop(h.Wpf, h.RuntimeFile));
        Assert.Equal(AgentPresentation.Desktop, h.Wpf.PresentationOf(desktop));
        Assert.Equal(AgentVisibility.Visible, desktop.Visibility);
        foreach (var agent in new[] { genie, merlin, desktop }) ApiExamples.Unload(h.Wpf, agent);
        Assert.Empty(h.Wpf.Host.Agents);
    });
    static async Task<T> DriveResult<T>(PlayerHarness h, Task<T> task) { await h.Drive(task); return await task; }

    [Fact]
    public void ThePlayerReferencesOnlyTheRuntimeLibraries()
    {
        var xml = XDocument.Load(Path.Combine(Root(), "samples", "CharacterPlayer.Wpf", "CharacterPlayer.Wpf.csproj"));
        Assert.Equal(["CharacterRuntime.Wpf", "CharacterRuntime.Script", "CharacterRuntime.Pack", "CharacterRuntime.ScriptPack"], xml.Descendants("ProjectReference").Select(r => Path.GetFileNameWithoutExtension(r.Attribute("Include")!.Value.Replace('\\', '/'))).ToArray());
        Assert.Empty(xml.Descendants("PackageReference"));
        var refs = typeof(MainViewModel).Assembly.GetReferencedAssemblies().Select(r => r.Name!).ToArray();
        Assert.DoesNotContain(refs, r => r.StartsWith("AgentStudio", StringComparison.Ordinal) || r.StartsWith("CharacterStudio", StringComparison.Ordinal));
        Assert.All(refs.Where(r => r.StartsWith("CharacterRuntime.")), r => Assert.True(r is "CharacterRuntime.Acs" or "CharacterRuntime.Core" or "CharacterRuntime.Wpf" or "CharacterRuntime.Script" or "CharacterRuntime.Pack" or "CharacterRuntime.ScriptPack", r));
        foreach (string file in Directory.GetFiles(Path.Combine(Root(), "samples", "CharacterPlayer.Wpf"), "*.*", SearchOption.AllDirectories)
                     .Where(f => (f.EndsWith(".cs") || f.EndsWith(".xaml")) && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
        {
            string text = File.ReadAllText(file);
            Assert.False(Regex.IsMatch(text, @"\b(AgentStudio|CharacterStudio)\b"), file);
            // No second scheduler, timer-driven playback, compositor or speech engine in the player.
            Assert.False(text.Contains("AcsScheduler.Create(") || text.Contains("new AnimationScheduler(") || text.Contains(".DrainEvents()") || text.Contains("BindingFlags.NonPublic")
                || text.Contains("new Compositor(") || text.Contains("new CharacterResources(") || text.Contains("SpeechSynthesizer") || text.Contains("new RenderTick("), file);
            // Logical time moves only through ScriptHost.Advance: the player never sets the clock or advances the agent host itself, and
            // never unzips a package or parses a script itself.
            Assert.False(Regex.IsMatch(text, @"\.(Advance|Set)\(\s*\d|Clock\.Advance\(|(?<!Script)Host\.Advance\(|ZipArchive|JsonDocument"), file);
        }
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(), a => (a.GetName().Name ?? "").StartsWith("AgentStudio.", StringComparison.Ordinal));
    }
}
