using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using CharacterPlayer.Wpf.Models;
using CharacterPlayer.Wpf.ViewModels;
using CharacterPlayer.Wpf.Views;
using CharacterRuntime.Core;

namespace CharacterPlayer.Wpf.Tests;

/// <summary>An unloaded character is released: nothing in the player window (bindings, lists, log, code panel) keeps its agent alive.</summary>
[Collection(PlayerWindowCollection.Name)]
public sealed class RetentionTests
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    static async Task<WeakReference> OpenPlayRemove(MainWindow window, ManualClock clock, string file)
    {
        var vm = (await window.Model.OpenAsync(file))!;
        window.Model.Actions.Play("Greet", false); window.Model.Actions.Speak("hello there");
        for (int i = 0; i < 200; i++) { clock.Advance(20); window.Model.Wpf.Tick(); }
        await Sta.Idle();
        var weak = new WeakReference(vm.Agent);
        window.Model.Remove(vm);
        return weak;
    }

    [Fact]
    public Task AnUnloadedCharacterIsCollected() => Sta.Run(async () =>
    {
        var clock = new ManualClock();
        var wpf = new CharacterRuntime.Wpf.WpfAgentHost(new FakeSpeechProvider(), clock);
        string dir = Path.Combine(Path.GetTempPath(), "CharacterPlayerTests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, "Runtime.acs"); File.WriteAllBytes(file, CharacterRuntime.Tests.RuntimeCharacter.Bytes());
        var window = new MainWindow(wpf, new PlayerOptions { Seed = 1, Audio = () => new SilentSink() }, null, new PlayerSettings { IdleOnOpen = false })
        { ShowActivated = false, Left = 10, Top = 10, WindowStartupLocation = WindowStartupLocation.Manual };
        try
        {
            window.Show(); await Sta.Idle();
            var weak = await OpenPlayRemove(window, clock, file);
            for (int i = 0; i < 3; i++) { clock.Advance(20); wpf.Tick(); await Sta.Idle(); }
            for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
            Assert.False(weak.IsAlive, "the unloaded agent is still referenced");
        }
        finally { window.Close(); Directory.Delete(dir, true); }
    });
}
