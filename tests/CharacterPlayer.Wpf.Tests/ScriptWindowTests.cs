using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using CharacterPlayer.Wpf.Models;
using CharacterPlayer.Wpf.ViewModels;
using CharacterPlayer.Wpf.Views;
using CharacterRuntime.Core;
using CharacterRuntime.Wpf;

namespace CharacterPlayer.Wpf.Tests;

/// <summary>The Package and Script tabs in the real window, driven frame by frame through the player's own frame path.</summary>
[Collection(PlayerWindowCollection.Name)]
public sealed class ScriptWindowTests
{
    static void Click(Button button) => ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();

    [Fact]
    public Task ThePackageAndScriptTabsRunAPackageScriptInTheWindow() => Sta.Run(async () =>
    {
        var clock = new ManualClock();
        var wpf = new WpfAgentHost(new FakeSpeechProvider(), clock);
        string dir = Path.Combine(Path.GetTempPath(), "CharacterPlayerTests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        string pack = Path.Combine(dir, "test.charpack"); File.WriteAllBytes(pack, TestPackage.Bytes());
        var window = new MainWindow(wpf, new PlayerOptions { Seed = 4, Audio = () => new SilentSink() }, null, new PlayerSettings { IdleOnOpen = false, ShowOnOpen = false })
        { Left = 20, Top = 20, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
        try
        {
            window.Show(); await Sta.Idle();
            Assert.Null(await window.Model.OpenAsync(pack));
            await Sta.Idle();
            Assert.Same(window.PackageTab, window.BottomTabs.SelectedItem);
            var package = window.Model.Package;
            package.OpenScriptCommand.Execute(package.Scripts.First(s => s.Id == "main"));
            await Sta.Idle();
            Assert.Same(window.ScriptTab, window.BottomTabs.SelectedItem);
            Assert.Equal(TestPackage.Main, window.ScriptView.Editor.Text);
            Assert.Equal("Valid", window.ScriptView.StateText.Text);
            Assert.True(window.ScriptView.RunButton.IsEnabled);
            Assert.False(window.ScriptView.StepButton.IsEnabled);
            Click(window.ScriptView.RunButton); await Sta.Idle();
            for (int i = 0; i < 60; i++) PlayerHarness.Frame(window.Model, 20);
            await Sta.Idle();
            Assert.Equal("Completed", window.ScriptView.StateText.Text);
            Assert.Equal(clock.NowMs, window.Model.ScriptHost.ProcessedTime);
            var guide = window.Model.Characters.Single(c => c.Origin == CharacterOrigin.Script);
            Assert.Contains(wpf.Stage.Views, v => ReferenceEquals(v.Agent, guide.Agent));
            window.Model.Selected = guide; await Sta.Idle();
            Assert.False(window.RemoveButton.IsEnabled);
            Assert.Equal("Owned by the running script — use End", window.RemoveButton.ToolTip);
            Assert.NotEmpty(window.ScriptView.ScriptEventList.Items);
            // Editing during a run applies to the next Run.
            window.ScriptView.Editor.Text += "\n";
            Assert.Equal("changed — applies to next Run", window.Model.Script.Edited);
            Click(window.ScriptView.EndButton); await Sta.Idle();
            Assert.Equal("Ended", window.ScriptView.StateText.Text);
            Assert.Empty(wpf.Stage.Views);
            window.Close();
            Assert.Empty(wpf.Host.Agents);
            Assert.False(package.IsOpen);
        }
        finally { window.Close(); wpf.Dispose(); Directory.Delete(dir, true); }
    });
}
