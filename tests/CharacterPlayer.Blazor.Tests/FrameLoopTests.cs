using CharacterPlayer.Blazor.Services;
using CharacterRuntime.Core;
using Xunit;

namespace CharacterPlayer.Blazor.Tests;

/// <summary>The frame loop and lifetime: the script host is the only thing that moves the clock, the host requests no frames of its own,
/// runtime events of the advance reach browser speech and the log, the per-frame budget keeps a long script from blocking a frame, manual
/// playback is unchanged, and disposal stops frames before ending the script and disposing the script host and the host.</summary>
public sealed class FrameLoopTests
{
    [Fact]
    public async Task OnlyTheScriptHostMovesTheClockAndTheHostRequestsNoFramesOfItsOwn()
    {
        await using var h = new PlayerHarness();
        Assert.Null(h.Runtime.Host.FrameClock);                                    // a manual-clock host
        await h.Runtime.StartAsync();
        Assert.Equal(1, h.Bridge.Count("frames:start"));                            // started once, by the player
        Assert.Same(h.Runtime.Clock, h.Runtime.Host.Clock);
        Assert.Same(h.Runtime.Clock, h.Runtime.Scripts.Clock);
        int ticks = 0; h.Runtime.Host.Ticked += (_, _) => ticks++;
        h.Frames(10, stepMs: 20);
        Assert.Equal(10, ticks);                                                    // one present per frame
        Assert.Equal(180, h.Runtime.Scripts.ProcessedTime);                         // the first frame is time 0
        Assert.Equal(h.Runtime.Scripts.ProcessedTime, h.Runtime.Clock.NowMs);
        Assert.Equal(h.Runtime.Target, h.Runtime.Scripts.ProcessedTime);
        Assert.Equal(10, h.Runtime.RealTime.Frames);
    }

    [Fact]
    public async Task ManualPlaybackIsUnchanged()
    {
        await using var h = await PlayerHarness.StartAsync();
        var item = await h.OpenCharacterAsync();
        Assert.Equal(CharacterOrigin.File, item.Origin);
        Assert.Equal(item.Agent.Name, item.DisplayName);
        h.Session.Play("Greet", interrupt: false);
        var greet = h.Session.Requests.Last();
        Assert.True(h.FramesUntil(() => greet.IsTerminal && item.Agent.Visibility == AgentVisibility.Visible));
        Assert.Equal(RequestStatus.Completed, greet.Status);
        Assert.Contains(h.Session.Rows, r => r.Kind == "RequestCompleted" || r.Text.Contains("Greet", StringComparison.Ordinal));
        Assert.True(h.Bridge.Draws > 0);
        Assert.Equal(h.Runtime.Scripts.ProcessedTime, h.Runtime.Clock.NowMs);
        h.Session.Remove(item);
        Assert.Empty(h.Session.Characters);
    }

    [Fact]
    public async Task ALongRunningScriptReturnsFromEachFrameWithinTheBudget()
    {
        await using var h = await PlayerHarness.StartAsync();
        // About 60,000 work units per logical millisecond: far more than one frame's budget for a 16 ms frame.
        h.Load("""
            Version 1.0
            Dim N As Long
            Public Sub Main()
                Dim i As Long
                Do While True
                    For i = 1 To 30000
                        N = N + 1
                    Next
                    Sleep 1
                Loop
            End Sub
            """);
        Assert.True(h.Script.Validate().IsValid, string.Join("; ", h.Script.Diagnostics));
        Assert.True(h.Script.Run());
        double previous = h.Runtime.Scripts.ProcessedTime;
        for (int i = 0; i < 5; i++)
        {
            var result = h.Runtime.Frame(16)!;
            Assert.False(result.ReachedTarget, $"frame {i}: {h.Script.Status} {h.Script.Completion}");   // the budget ended the frame's advance
            Assert.True(h.Runtime.Scripts.ProcessedTime < h.Runtime.Target);                         // the target is kept: the next frame continues
            Assert.True(h.Runtime.Scripts.ProcessedTime >= previous);
            previous = h.Runtime.Scripts.ProcessedTime;
        }
        Assert.True(h.Runtime.PartialAdvances >= 5);
        Assert.Equal("Running", h.Script.Status);
        Assert.Equal(h.Runtime.Scripts.ProcessedTime, h.Runtime.Clock.NowMs);
        h.Script.Stop();
        Assert.True(h.Runtime.Frame(16)!.ReachedTarget);                                              // caught up at once
        Assert.Equal(h.Runtime.Target, h.Runtime.Scripts.ProcessedTime);
    }

    [Fact]
    public async Task ScriptSpeechStartsTheBrowserSpeechFromTheAdvancesRuntimeEvents()
    {
        await using var h = await PlayerHarness.StartAsync(browserSpeech: true);
        Assert.NotNull(h.Runtime.Host.BrowserSpeech);
        await h.OpenCharacterAsync();
        h.Load("""
            Version 1.0
            Dim A As Character
            Public Sub Main()
                Set A = HostCharacter("Baseline")
                A.Speak "Spoken by the browser"
            End Sub
            """);
        Assert.True(h.Script.Validate().IsValid);
        Assert.True(h.Script.Run());
        Assert.True(h.FramesUntil(() => h.Bridge.Count("speak ") > 0, max: 500));
        Assert.Contains(h.Bridge.Calls, c => c.StartsWith("speak ", StringComparison.Ordinal) && c.Contains("Spoken by the browser", StringComparison.Ordinal));
        Assert.True(h.FramesUntil(() => h.Script.Status == "Completed"), h.Script.Status);
    }

    [Fact]
    public async Task DisposalStopsFramesEndsTheScriptDisposesTheScriptHostAndIgnoresStaleCallbacks()
    {
        var h = await PlayerHarness.StartAsync();
        var pal = await h.OpenCharacterAsync("Pal.acs");
        h.Runtime.OpenPackage(TestPackages.Build(), "player.charpack");
        h.Load("""
            Version 1.0
            Dim P As Character
            Public Sub Main()
                Set P = LoadCharacter("pal")
                P.Show
                P.Play "Forever"
            End Sub
            """);
        h.Script.Validate();
        h.Script.Rows.Single().Character = pal;
        h.Script.BindingChanged();
        Assert.True(h.Script.Run());
        Assert.True(h.FramesUntil(() => h.Session.Characters.Any(c => c.Origin == CharacterOrigin.Script)));
        var instance = h.Script.Instance!;
        var frames = h.Bridge.Frames!;
        var pack = h.Runtime.Package.Pack!;

        await h.DisposeAsync();
        int stop = h.Bridge.Calls.IndexOf("frames:stop");
        Assert.True(stop >= 0);
        Assert.True(stop < h.Bridge.Calls.IndexOf("audio:close"));                  // frames stop before the host is disposed
        Assert.True(instance.IsDisposed);
        Assert.Empty(h.Runtime.Scripts.Instances);
        Assert.Throws<ObjectDisposedException>(() => h.Runtime.Scripts.Advance(h.Runtime.Scripts.ProcessedTime));
        Assert.Throws<ObjectDisposedException>(() => pack.ReadScript("greeting"));
        Assert.Null(h.Runtime.Package.Pack);
        Assert.True(h.Bridge.Disposed || h.Bridge.Calls.Contains("audio:close"));
        Assert.Empty(h.Runtime.Host.Views);

        // a frame callback the browser still delivers (page refresh) is ignored
        double time = h.Runtime.Clock.NowMs;
        frames(99_999);
        Assert.Null(h.Runtime.Frame(16));
        Assert.Equal(time, h.Runtime.Clock.NowMs);
        await h.DisposeAsync();                                                      // twice is harmless
    }

    [Fact]
    public async Task EventsOfAnEndedInstanceAreStale()
    {
        await using var h = await PlayerHarness.StartAsync();
        await h.OpenCharacterAsync();
        h.Load("""
            Version 1.0
            Dim A As Character
            Public Sub Main()
                Set A = HostCharacter("Baseline")
                A.Play "Forever"
            End Sub
            """);
        h.Script.Validate();
        Assert.True(h.Script.Run());
        h.Frames(3);
        var first = h.Script.Instance!;
        Assert.True(h.Script.Run());                                                  // ends the first; its script-ended event arrives next frame
        h.Frames(2);
        Assert.All(h.Script.Events, e => Assert.NotEqual("script-ended", e.Type));
        Assert.True(first.IsDisposed);
    }
}
