using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using CharacterPlayer.Wpf.Models;
using CharacterPlayer.Wpf.ViewModels;
using CharacterPlayer.Wpf.Views;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterRuntime.Wpf;

namespace CharacterPlayer.Wpf.Tests;

/// <summary>A speech output that records what reaches it (one instance per agent and channel).</summary>
sealed class RecordingSink(bool fail = false) : IAudioSink
{
    public readonly List<double> Played = [];
    public int Stops, Disposals;
    public void Play(WaveAudio clip, double offsetMs) { if (fail) throw new InvalidOperationException("device unavailable"); lock (Played) Played.Add(clip.DurationMs); }
    public void Stop() => Stops++;
    public void Dispose() => Disposals++;
    public static Func<IAudioSink> Factory(List<RecordingSink> all, bool fail = false) => () => { var s = new RecordingSink(fail); lock (all) all.Add(s); return s; };
}

/// <summary>
/// Speech audio in the player for characters whose historical Style has TTS off (no TTS block): the player sets <c>SpeechEnabled</c>
/// instead of following the character's Style, so such characters are not silent. These tests use the production initialization (MainViewModel's
/// loading options over WpfAgentHost; the real Speak command and button) and the synthetic runtime character, whose Style has TTS off.
/// </summary>
[Collection(PlayerWindowCollection.Name)]
public sealed class SpeechOutputTests
{
    static void Click(Button b) => ((IInvokeProvider)new ButtonAutomationPeer(b).GetPattern(PatternInterface.Invoke)!).Invoke();
    static string File(byte[] bytes, string name = "Runtime.acs")
    {
        string dir = Path.Combine(Path.GetTempPath(), "CharacterPlayerTests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, name); System.IO.File.WriteAllBytes(path, bytes); return path;
    }
    static void Run(ManualClock clock, WpfAgentHost wpf, Func<bool> done, double max = 30_000)
    {
        double end = clock.NowMs + max; wpf.Tick();
        while (!done() && clock.NowMs < end) { clock.Advance(10); wpf.Tick(); }
        Assert.True(done(), "condition not reached");
    }

    [Fact]
    public Task ProductionInitializationGivesEveryCharacterAudibleSpeech() => Sta.Run(async () =>
    {
        // Production options: no audio override (WpfAgentHost's WindowsAudioSink), default settings.
        var clock = new ManualClock();
        using var wpf = new WpfAgentHost(new FakeSpeechProvider { ProduceAudio = true }, clock);
        using var player = new MainViewModel(wpf, new PlayerOptions { Seed = 1 }, store: null, settings: new PlayerSettings { IdleOnOpen = false });
        string file = File(CharacterRuntime.Tests.RuntimeCharacter.Bytes());
        var replaced = (await player.OpenAsync(file, replace: true))!;       // Open
        var added = (await player.OpenAsync(file))!;                          // Add / Recent files / command line use the same method
        var desktop = (await player.OpenAsync(file, presentation: AgentPresentation.Desktop))!;
        foreach (var c in new[] { replaced, added, desktop })
        {
            Assert.False(c.Agent.Info.HasTts);                               // historical Style: TTS off (like Večerníček)
            Assert.True(c.Agent.HasSpeechOutput);
            Assert.True(c.Agent.SpeechEnabled);                              // session setting, not the file
            Assert.Null(c.Agent.SpeechAudioProblem);
            Assert.Equal("On", c.SpeechMode);
        }
        // The real Speak command reaches the Windows speech output.
        player.Selected = added; Run(clock, wpf, () => added.Agent.Visibility == AgentVisibility.Visible);
        player.Actions.SpeechText = "Hello from the production path";
        player.Actions.SpeakCommand.Execute(null);
        var speak = added.Agent.ActiveRequest ?? added.Agent.QueuedRequests.Single();
        Run(clock, wpf, () => speak.IsTerminal);
        Assert.Equal(RequestStatus.Completed, speak.Status);
        Assert.True(speak.SpeechHasAudio);
        Assert.StartsWith("Speech audio sent to the output", added.Agent.SpeechAudioStatus);
        Assert.DoesNotContain(player.Events.All, e => e.Category == EventCategory.Error);
        // The file is unchanged.
        Assert.Equal(CharacterRuntime.Tests.RuntimeCharacter.Bytes(), System.IO.File.ReadAllBytes(file));
    });

    [Fact]
    public Task DemonstrationCharactersUseThePlayersLoadingOptions() => Sta.Run(async () =>
    {
        var clock = new ManualClock();
        using var wpf = new WpfAgentHost(new FakeSpeechProvider(), clock);
        using var player = new MainViewModel(wpf, new PlayerOptions { Seed = 1 }, null, new PlayerSettings { IdleOnOpen = false });
        var options = player.AgentOptionsFor(5, new AgentOptions { InitialPosition = new(10, 20) });
        Assert.True(options.SpeechOptions.Enabled);
        Assert.NotNull(options.Audio); Assert.NotNull(options.SpeechAudio); Assert.NotNull(options.Speech);
        Assert.Equal(new AgentPoint(10, 20), options.InitialPosition);
        await Task.CompletedTask;
    });

    [Fact]
    public Task TheRealSpeakButtonSendsSynthesizedAudioToTheSpeechSink() => Sta.Run(async () =>
    {
        var clock = new ManualClock(); var sinks = new List<RecordingSink>();
        var wpf = new WpfAgentHost(new FakeSpeechProvider { ProduceAudio = true }, clock);
        var window = new MainWindow(wpf, new PlayerOptions { Seed = 2, Audio = RecordingSink.Factory(sinks) }, null, new PlayerSettings { IdleOnOpen = false })
        { ShowActivated = false, Left = 10, Top = 10, WindowStartupLocation = WindowStartupLocation.Manual };
        string file = File(CharacterRuntime.Tests.RuntimeCharacter.Bytes());
        try
        {
            window.Show(); await Sta.Idle();
            var c = (await window.Model.OpenAsync(file))!;
            Run(clock, wpf, () => c.Agent.Visibility == AgentVisibility.Visible);
            window.Model.Actions.SpeechText = "Pressed in the window";
            await Sta.Idle(); Click(window.ActionsPanel.SpeakButton); await Sta.Idle();
            var speak = c.Agent.ActiveRequest ?? c.Agent.QueuedRequests.Single();
            Run(clock, wpf, () => speak.IsTerminal);
            Assert.Contains(sinks, s => s.Played.Count == 1 && s.Played[0] > 500);   // the speech voice got the synthesized clip
            Assert.Contains("audio", window.Model.Requests.Find(c.Agent, speak.Id)!.Detail);
            // Think stays silent.
            int played = sinks.Sum(s => s.Played.Count);
            Click(window.ActionsPanel.ThinkButton); await Sta.Idle();
            Run(clock, wpf, () => c.Agent.ActiveRequest == null && c.Agent.QueuedRequests.Count == 0);
            Assert.Equal(played, sinks.Sum(s => s.Played.Count));
            window.Close();
            Assert.All(sinks, s => Assert.True(s.Disposals > 0));                    // shutdown releases every audio output
        }
        finally { window.Close(); wpf.Dispose(); }
    });

    [Fact]
    public Task SpeechWithoutAudioIsReportedNeverSilentlySuccessful() => Sta.Run(async () =>
    {
        var clock = new ManualClock(); var sinks = new List<RecordingSink>();
        using var wpf = new WpfAgentHost(new FakeSpeechProvider { ProduceAudio = true }, clock);
        using var player = new MainViewModel(wpf, new PlayerOptions { Seed = 3, Audio = RecordingSink.Factory(sinks) }, null,
            new PlayerSettings { IdleOnOpen = false, SpeechAudioOnOpen = false });          // follow the character's (off) TTS setting
        var c = (await player.OpenAsync(File(CharacterRuntime.Tests.RuntimeCharacter.Bytes())))!;
        Run(clock, wpf, () => c.Agent.Visibility == AgentVisibility.Visible);
        Assert.Null(c.Agent.SpeechEnabled);
        Assert.Equal("Character's TTS setting (off)", c.SpeechMode);
        Assert.Contains("Style has TTS off", c.Agent.SpeechAudioProblem);
        Assert.Contains("Style has TTS off", c.LiveAudio);                                // stated before Speak is pressed
        var speak = player.Actions.Speak("nobody hears this")!;
        Assert.Contains("Style has TTS off", player.Status);                               // stated when Speak is pressed
        Run(clock, wpf, () => speak.IsTerminal);
        Assert.False(speak.SpeechHasAudio);
        Assert.Empty(sinks.SelectMany(s => s.Played));
        Assert.Contains(player.Events.All, e => e.Event is RuntimeErrorEvent { Source: "speech-audio" } r && r.Message.Contains("Style has TTS off"));
        Assert.Contains("without audio", player.Requests.Find(c.Agent, speak.Id)!.Detail);
        Assert.StartsWith("No speech audio for #", c.Agent.SpeechAudioStatus);
        // Switching the selector on makes the next Speak audible.
        c.SpeechMode = c.SpeechModes[0];
        var audible = player.Actions.Speak("now with audio")!;
        Run(clock, wpf, () => audible.IsTerminal);
        Assert.True(audible.SpeechHasAudio); Assert.NotEmpty(sinks.SelectMany(s => s.Played));
        // An explicit Off is a choice: stated in the status, no error event.
        c.SpeechMode = c.SpeechModes[1];
        int errors = player.Events.All.Count(e => e.Category == EventCategory.Error);
        var off = player.Actions.Speak("off on purpose")!;
        Assert.Contains("SpeechEnabled = false", player.Status);
        Run(clock, wpf, () => off.IsTerminal);
        Assert.Equal(errors, player.Events.All.Count(e => e.Category == EventCategory.Error));
    });

    [Fact]
    public Task SpeechOutputErrorsAreReported() => Sta.Run(async () =>
    {
        var clock = new ManualClock(); var sinks = new List<RecordingSink>();
        using var wpf = new WpfAgentHost(new FakeSpeechProvider { ProduceAudio = true }, clock);
        using var player = new MainViewModel(wpf, new PlayerOptions { Seed = 4, Audio = RecordingSink.Factory(sinks, fail: true) }, null, new PlayerSettings { IdleOnOpen = false });
        var c = (await player.OpenAsync(File(CharacterRuntime.Tests.RuntimeCharacter.Bytes())))!;
        Run(clock, wpf, () => c.Agent.Visibility == AgentVisibility.Visible);
        var speak = player.Actions.Speak("the device fails")!;
        Run(clock, wpf, () => speak.IsTerminal);
        Assert.Contains(player.Events.All, e => e.Event is RuntimeErrorEvent { Source: "speech-audio" } r && r.Message.Contains("device unavailable"));
        Assert.Contains("Speech audio failed", c.LiveAudio);
    });

    [Fact]
    public Task SpeechProgressIsVisibleFromSynthesisToTheEnd() => Sta.Run(async () =>
    {
        var clock = new ManualClock(); var sinks = new List<RecordingSink>();
        var synthesis = new TaskCompletionSource();
        using var wpf = new WpfAgentHost(new FakeSpeechProvider { ProduceAudio = true, Latency = synthesis.Task }, clock);
        using var player = new MainViewModel(wpf, new PlayerOptions { Seed = 5, Audio = RecordingSink.Factory(sinks) }, null, new PlayerSettings { IdleOnOpen = false, ShowOnOpen = false });
        var c = (await player.OpenAsync(File(CharacterRuntime.Tests.RuntimeCharacter.Bytes())))!;
        c.Agent.Show(fast: true);
        var busy = player.Actions.Play("Greet", false)!;
        var speak = player.Actions.Speak("slow provider")!;
        Assert.Equal(SpeechProgress.Synthesizing, speak.SpeechProgress);
        Run(clock, wpf, () => busy.IsTerminal);
        Assert.Equal(SpeechProgress.Synthesizing, speak.SpeechProgress);
        Assert.Contains("synthesizing", c.LiveSpeech);
        synthesis.SetResult();
        await Task.Delay(50);
        Run(clock, wpf, () => speak.SpeechProgress == SpeechProgress.Speaking);
        Assert.True(speak.SpeechHasAudio); Assert.True(speak.SpeechDurationMs > 0);
        Assert.Contains("· audio", c.LiveSpeech);
        Run(clock, wpf, () => speak.IsTerminal);
        Assert.Equal(SpeechProgress.Ended, speak.SpeechProgress);
        Assert.Contains("spoken", player.Requests.Find(c.Agent, speak.Id)!.Detail);
    });

    [Fact]
    public Task CancellationSwitchingAndSeveralCharactersKeepSeparateSpeechOutputs() => Sta.Run(async () =>
    {
        var clock = new ManualClock(); var sinks = new List<RecordingSink>();
        using var wpf = new WpfAgentHost(new FakeSpeechProvider { ProduceAudio = true }, clock);
        using var player = new MainViewModel(wpf, new PlayerOptions { Seed = 6, Audio = RecordingSink.Factory(sinks) }, null, new PlayerSettings { IdleOnOpen = false });
        string file = File(CharacterRuntime.Tests.RuntimeCharacter.Bytes());
        var a = (await player.OpenAsync(file))!; var b = (await player.OpenAsync(file))!;
        Run(clock, wpf, () => a.Agent.Visibility == AgentVisibility.Visible && b.Agent.Visibility == AgentVisibility.Visible);
        // Simultaneous speech: each agent has its own speech output.
        player.Selected = a; var sa = player.Actions.Speak("first character speaking")!;
        player.Selected = b; var sb = player.Actions.Speak("second character speaking")!;
        Run(clock, wpf, () => sa.IsTerminal && sb.IsTerminal);
        Assert.True(sinks.Count(s => s.Played.Count > 0) >= 2);
        // Switching presentation during speech keeps the same output and the request.
        player.Selected = a; var long1 = player.Actions.Speak(string.Join(" ", Enumerable.Repeat("word", 30)))!;
        Run(clock, wpf, () => long1.SpeechProgress == SpeechProgress.Speaking);
        var speechSink = sinks.Single(s => s.Played.Count == 2);
        player.SelectedOnDesktop = true; clock.Advance(100); wpf.Tick(); player.SelectedOnDesktop = false;
        Run(clock, wpf, () => long1.IsTerminal);
        Assert.Equal(RequestStatus.Completed, long1.Status);
        Assert.Equal(2, speechSink.Played.Count);                   // not restarted, not recreated
        // Cancellation stops the speech output.
        var long2 = player.Actions.Speak(string.Join(" ", Enumerable.Repeat("word", 30)))!;
        Run(clock, wpf, () => long2.SpeechProgress == SpeechProgress.Speaking);
        int stops = speechSink.Stops;
        player.Actions.StopCommand.Execute(null);
        Run(clock, wpf, () => long2.IsTerminal);
        Assert.Equal(RequestStatus.Cancelled, long2.Status);
        Assert.True(speechSink.Stops > stops);
        // Removing a character releases its outputs and leaves the other speaking.
        player.Remove(a);
        Assert.True(speechSink.Disposals > 0);
        player.Selected = b; var after = player.Actions.Speak("still here")!;
        Run(clock, wpf, () => after.IsTerminal);
        Assert.True(after.SpeechHasAudio);
    });
}
