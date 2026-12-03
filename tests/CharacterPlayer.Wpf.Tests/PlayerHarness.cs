using System.IO;
using System.Windows.Threading;
using CharacterPlayer.Wpf.Models;
using CharacterPlayer.Wpf.ViewModels;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterRuntime.Wpf;

namespace CharacterPlayer.Wpf.Tests;

/// <summary>Runs a test body on its own STA thread with a WPF dispatcher (the player's view models, stages and windows are UI objects).</summary>
static class Sta
{
    public static Task Run(Func<Task> work)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            var frame = new DispatcherFrame();
            dispatcher.InvokeAsync(async () =>
            {
                try { await work(); completion.SetResult(); }
                catch (Exception error) { completion.SetException(error); }
                finally { frame.Continue = false; }
            });
            Dispatcher.PushFrame(frame);
            dispatcher.InvokeShutdown();
        }) { IsBackground = true, Name = "Player test dispatcher" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }
    public static async Task Idle() { for (int i = 0; i < 3; i++) await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); }
}

/// <summary>Test classes that create the player window. WPF loads XAML (<c>Application.LoadComponent</c>) through the application's
/// resource package, whose stream bookkeeping is not thread-safe, so windows built on parallel test dispatcher threads can fail with a
/// <see cref="NullReferenceException"/> inside <c>PackagePart</c>. Classes in this collection run one at a time; other tests stay parallel.</summary>
[CollectionDefinition(Name)]
public sealed class PlayerWindowCollection { public const string Name = "Player windows"; }

/// <summary>Effect/speech output that plays nothing and counts what it was given.</summary>
sealed class SilentSink : IAudioSink
{
    public static int Plays, Stops;
    public void Play(WaveAudio clip, double offsetMs) => Interlocked.Increment(ref Plays);
    public void Stop() => Interlocked.Increment(ref Stops);
    public void Dispose() { }
}

/// <summary>The player over a deterministic WPF host: manual clock, fake speech, silent audio, fixed seeds, no settings file.</summary>
sealed class PlayerHarness : IDisposable
{
    public readonly ManualClock Clock = new();
    public readonly WpfAgentHost Wpf;
    public readonly MainViewModel Player;
    public readonly FakeSpeechProvider Speech = new() { ProduceAudio = true };
    readonly List<string> dirs = [];

    public PlayerHarness(bool idle = false, bool showOnOpen = true, PlayerOptions? options = null)
    {
        Wpf = new WpfAgentHost(Speech, Clock);
        Player = new MainViewModel(Wpf, options ?? new PlayerOptions { Seed = 7, Audio = () => new SilentSink() }, store: null,
            settings: new PlayerSettings { IdleOnOpen = idle, ShowOnOpen = showOnOpen });
    }
    public ActionsViewModel Actions => Player.Actions;
    public CharacterAgent Agent => Player.Selected!.Agent;

    public string File(byte[] bytes, string name = "Runtime.acs")
    {
        string dir = Path.Combine(Path.GetTempPath(), "CharacterPlayerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir); string path = Path.Combine(dir, name);
        System.IO.File.WriteAllBytes(path, bytes); dirs.Add(dir); return path;
    }
    public string RuntimeFile => runtimeFile ??= File(CharacterRuntime.Tests.RuntimeCharacter.Bytes());
    string? runtimeFile;
    public async Task<CharacterViewModel> Open(string? path = null, bool replace = false, AgentPresentation? presentation = null)
    {
        var vm = await Player.OpenAsync(path ?? RuntimeFile, replace, presentation);
        Assert.True(vm != null, Player.Status);
        return vm!;
    }
    /// <summary>One rendered frame through the player's own path: <c>Player.Frame(ms)</c> (the script host advances the clock), then the host's
    /// tick (presentation at the unchanged time), in the order the window's frame loop and RenderTick run.</summary>
    public void Tick(double ms = 10) => Frame(Player, ms);
    public static void Frame(MainViewModel player, double ms = 10) { player.Frame(ms); player.Wpf.Tick(); }
    /// <summary>Frames until <paramref name="ms"/> more logical milliseconds have passed (a bounded number of frames).</summary>
    public void Run(double ms, double step = 10)
    {
        double end = Clock.NowMs + ms;
        for (int n = 0; Clock.NowMs < end && n < ms / step * 4 + 100; n++) Tick(Math.Min(step, end - Clock.NowMs));
    }
    public void RunUntil(Func<bool> done, double max = 30_000) => RunUntil(Player, done, max);
    /// <summary>Frames of 10 ms until <paramref name="done"/> (at most <paramref name="max"/> logical ms, or a bounded number of frames
    /// while time is frozen by a suspended script).</summary>
    public static void RunUntil(MainViewModel player, Func<bool> done, double max = 30_000)
    {
        var clock = (ManualClock)player.Wpf.Host.Clock;
        double end = clock.NowMs + max; player.Wpf.Tick();
        for (int n = 0; !done() && clock.NowMs < end && n < max / 10 * 4 + 100; n++) Frame(player);
        Assert.True(done(), "condition not reached");
    }
    /// <summary>Ticks while yielding to the dispatcher (for async code awaiting request completions) until the task ends.</summary>
    public async Task Drive(Task task, double max = 60_000)
    {
        double end = Clock.NowMs + max;
        while (!task.IsCompleted && Clock.NowMs < end) { Tick(); await Dispatcher.Yield(DispatcherPriority.Background); }
        await task;
    }

    public void Dispose()
    {
        Player.Dispose(); Wpf.Dispose();
        foreach (string dir in dirs) try { Directory.Delete(dir, true); } catch (IOException) { }
    }
}
