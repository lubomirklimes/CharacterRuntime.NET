using CharacterPlayer.Blazor.Diagnostics;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterRuntime.Tests;
using CharacterRuntime.Tests.Legacy;
using Xunit;

namespace CharacterRuntime.Blazor.Tests;

/// <summary>The browser host without a browser: clock adapter, canvas presenter transfers, placement, hit testing, balloon model, unload
/// and disposal, and equality of the seeded scenario with a plain <see cref="AgentHost"/>.</summary>
public sealed class BlazorHostTests
{
    static (BlazorAgentHost Host, RecordingBridge Bridge, ManualClock Clock) Manual(BlazorAgentHostOptions? options = null)
    {
        var bridge = new RecordingBridge(); var clock = new ManualClock();
        return (new BlazorAgentHost(bridge, clock: clock, options: options), bridge, clock);
    }
    static AgentOptions Visible => new() { InitialVisibility = AgentVisibility.Visible, Idle = new(Enabled: false) };

    [Fact]
    public void TheAnimationFrameClockStartsAtTheFirstFrameAndNeverGoesBack()
    {
        var clock = new AnimationFrameClock();
        Assert.Equal(0, clock.NowMs);
        Assert.Equal(0, clock.OnFrame(5000.5));
        Assert.Equal(16.5, clock.OnFrame(5017));
        Assert.Equal(16.5, clock.LastStepMs);
        Assert.Equal(16.5, clock.OnFrame(5010));          // earlier: ignored
        Assert.Equal(16.5, clock.OnFrame(double.NaN));    // non-finite: ignored
        Assert.Equal(16.5, clock.OnFrame(double.PositiveInfinity));
        Assert.Equal(3, clock.IgnoredFrames);
        Assert.Equal(60_000 - 0.5, clock.OnFrame(65_000)); // a hidden tab's gap is passed on unchanged
        Assert.Equal(3, clock.Frames);
    }

    [Fact]
    public async Task TheAnimationFrameClockDrivesTheHostThroughTheBridge()
    {
        var bridge = new RecordingBridge();
        await using var host = new BlazorAgentHost(bridge);
        Assert.NotNull(host.FrameClock);
        Assert.Same(host.FrameClock, host.Clock);
        var agent = host.Load(RuntimeCharacter.Bytes(), "Runtime.acs", Visible);
        agent.Play("Greet");
        await host.StartAsync();
        Assert.Equal(1, bridge.Initialized);
        Assert.NotNull(bridge.Frames);
        int ticks = 0; host.Ticked += (_, _) => ticks++;
        bridge.Frames!(1000); bridge.Frames(1150); bridge.Frames(1400);
        Assert.Equal(3, ticks);
        Assert.Equal(400, host.Clock.NowMs);
        Assert.Equal(400, agent.Scheduler.ClockMs);
        await host.DisposeAsync();
        Assert.Contains("frames:stop", bridge.Calls);
    }

    [Fact]
    public async Task AManualClockHostRequestsNoAnimationFrames()
    {
        var (host, bridge, _) = Manual();
        await host.StartAsync();
        Assert.Null(host.FrameClock);
        Assert.Null(bridge.Frames);
        host.Dispose();
        Assert.DoesNotContain("frames:stop", bridge.Calls);
    }

    [Fact]
    public void AFrameIsTransferredOnceWhenItChangesWithThePixelsTheRuntimeComposes()
    {
        var (host, bridge, clock) = Manual();
        var agent = host.Load(RuntimeCharacter.Bytes(), "Runtime.acs", Visible);
        var view = host.ViewOf(agent)!;
        agent.Play("Greet");
        host.Tick();
        Assert.Equal(1, bridge.Draws);
        Assert.Equal(agent.ComposeFrame()!.ToArray(), bridge.Canvas[view.CanvasId]);
        Assert.Equal(new CanvasPlacement(0, 0, 24, 20, true, true), view.Placement);
        host.Tick(); host.Tick();                       // nothing changed: no transfer, no placement call
        Assert.Equal(1, bridge.Draws);
        Assert.Equal(1, bridge.Count("place"));
        // Greet's three frames share one layer set: the composed frames are one cached CanvasFrame, so later frames need no transfer.
        clock.Advance(150); host.Tick();
        Assert.Equal(1, bridge.Draws);
        Assert.True(view.Statistics.Unchanged >= 3);
        agent.Scale = 2; host.Tick();
        Assert.Equal(new CanvasPlacement(0, 0, 48, 40, true, true), view.Placement);
        agent.Scale = 1.5; host.Tick();
        Assert.False(view.Placement!.Value.Pixelated);  // non-integral scales are filtered (as in WPF)
        Assert.Equal(1, bridge.Draws);
    }

    [Fact]
    public void MouthFramesAreTransferredAsComposedAndHidingHidesTheCanvas()
    {
        var (host, bridge, clock) = Manual();
        var agent = host.Load(RuntimeCharacter.Bytes(), "Runtime.acs", Visible with { Speech = new FakeSpeechProvider(), SpeechAudio = () => new RuntimeCharacter.Sink([], new ManualClock()) });
        var view = host.ViewOf(agent)!;
        agent.SpeechEnabled = true;
        agent.Play("RestPose"); host.Tick();
        agent.Speak("mama papa");
        var mouths = new HashSet<MouthShape>();
        for (int i = 0; i < 100; i++)
        {
            clock.Advance(10); host.Tick();
            var f = agent.CurrentFrame;
            if (f.Mouth is { } m) { mouths.Add(m); Assert.Equal(agent.ComposeFrame()!.ToArray(), bridge.Canvas[view.CanvasId]); }
        }
        Assert.NotEmpty(mouths);
        agent.Hide(fast: true); host.Tick();
        Assert.False(view.Placement!.Value.Visible);
        Assert.Null(view.ImageBounds);
    }

    [Fact]
    public void ACanvasThatIsNotInTheDocumentYetIsBoundAndDrawnLater()
    {
        var (host, bridge, _) = Manual();
        var agent = host.Load(RuntimeCharacter.Bytes(), "Runtime.acs", Visible);
        var view = host.ViewOf(agent)!;
        bridge.Missing.Add(view.CanvasId);
        agent.Play("Greet"); host.Tick();
        Assert.False(view.IsAttached); Assert.Equal(0, bridge.Draws);
        bridge.Missing.Clear(); host.Present();
        Assert.True(view.IsAttached); Assert.Equal(1, bridge.Draws);
    }

    [Fact]
    public void HitTestingUsesTheShownPixelsAndTheLogicalPlacement()
    {
        var (host, _, _) = Manual();
        var agent = host.Load(RuntimeCharacter.Bytes(), "Runtime.acs", Visible with { InitialPosition = new(100, 50) });
        agent.Play("Greet"); host.Tick();
        Assert.Same(agent, host.AgentAt(101, 51));      // the body image (8 x 6 at 0,0, opaque)
        Assert.Null(host.AgentAt(100 + 20, 50 + 15));   // transparent part of the 24 x 20 frame
        Assert.Null(host.AgentAt(99, 49));
        agent.Scale = 2; host.Tick();
        Assert.Same(agent, host.AgentAt(100 + 15, 50 + 11)); // (7.5, 5.5) in frame pixels
    }

    [Fact]
    public void UnloadAndDisposeReleaseEveryBrowserObject()
    {
        var (host, bridge, _) = Manual();
        var a = host.Load(RuntimeCharacter.Bytes(), "Runtime.acs", Visible);
        var b = host.Load(RuntimeCharacter.Bytes(), "Runtime.acs", Visible);
        a.Play("Greet"); b.Play("Greet"); host.Tick();
        string idA = host.ViewOf(a)!.CanvasId, idB = host.ViewOf(b)!.CanvasId;
        Assert.True(host.Unload(a));
        Assert.Contains("detach " + idA, bridge.Calls);
        Assert.Single(host.Views);
        Assert.Throws<ObjectDisposedException>(() => a.Play("Greet"));
        host.Dispose();
        Assert.Contains("detach " + idB, bridge.Calls);
        Assert.Contains("audio:close", bridge.Calls);
        Assert.Empty(host.Views);
        Assert.Empty(host.Host.Agents);
        Assert.False(bridge.Disposed);                  // not owned
        host.Dispose();                                 // idempotent
        Assert.Equal(1, bridge.Count("audio:close"));
        Assert.Empty(host.Tick());
    }

    [Fact]
    public async Task AnOwnedBridgeIsDisposedWithTheHost()
    {
        var bridge = new RecordingBridge();
        var host = new BlazorAgentHost(bridge, clock: new ManualClock(), ownsBridge: true);
        await host.DisposeAsync();
        Assert.True(bridge.Disposed);
    }

    [Fact]
    public async Task LoadingFromAStreamIsBoundedAndHonoursTheHostServices()
    {
        var (host, _, _) = Manual();
        var agent = await host.LoadAsync(new MemoryStream(RuntimeCharacter.Bytes()), "Runtime.acs");
        Assert.Same(host.Clock, agent.Clock);
        Assert.Same(host.Speech, agent.SpeechProvider);
        Assert.True(agent.HasSpeechOutput);
        await Assert.ThrowsAsync<InvalidDataException>(() => host.LoadAsync(new MemoryStream(new byte[2048]), "Big.acs", maxBytes: 1024));
        Assert.Throws<InvalidOperationException>(() => host.Add(agent));
    }

    [Fact]
    public void TheSeededScenarioThroughTheBrowserHostEqualsAPlainHost()
    {
        foreach (var (bytes, name) in new[] { (RuntimeCharacter.Bytes(), "Runtime.acs"), (Acs15Fixtures.File(Acs15Fixtures.Full131()), "Legacy15.acs") })
        {
            var headless = SeededTrace.RunHeadless(bytes, name, 7);
            var (host, bridge, clock) = Manual();
            var agent = host.Load(bytes, name, SeededTrace.Options(7));
            var browser = SeededTrace.Run(name, 7, agent, clock, () => host.Tick(), _ => host.ViewOf(agent)?.Shown?.Bitmap);
            Assert.Equal(headless.EventDigest, browser.EventDigest);
            Assert.Equal(headless.FrameDigest, browser.FrameDigest);
            Assert.True(browser.ComposedFrames > 0, name);
            Assert.True(bridge.Draws <= browser.ComposedFrames, name); // never more transfers than frame changes
            host.Dispose();
        }
    }

    [Fact]
    public void TheBalloonModelFollowsTheRuntimeBalloon()
    {
        var (host, _, clock) = Manual();
        var agent = host.Load(RuntimeCharacter.Bytes(), "Runtime.acs", Visible with { InitialPosition = new(10, 200) });
        agent.BalloonEnabled = true;
        agent.Think("Hello there"); host.Tick();
        var view = host.ViewOf(agent)!;
        var b = Assert.IsType<BalloonPresentation>(view.Balloon);
        Assert.Equal(BalloonKind.Thought, b.Kind);
        Assert.False(b.Below);
        Assert.Equal(200 - BalloonPresentation.Gap, b.Top);
        Assert.Contains("translate(-50%,-100%)", b.Style);
        clock.Advance(20_000); host.Tick();
        Assert.Null(view.Balloon);
        // Near the top of the stage the balloon goes below the character.
        var state = BalloonState.Hidden with { Visible = true, Text = "Hi", VisibleLines = ["Hi"], Anchor = new(50, 5) };
        var frame = new AgentFrame(0, 0, null, false, true, new(30, 5), 2, 40, 30);
        var below = BalloonPresentation.From(state, frame, 640, 480)!;
        Assert.True(below.Below);
        Assert.Equal(5 + 60 + BalloonPresentation.Gap, below.Top);
        // Kept inside the stage horizontally; the tail still points at the anchor.
        var edge = BalloonPresentation.From(state with { Anchor = new(2, 300), VisibleLines = ["A rather long line of text"] }, frame, 640, 480)!;
        Assert.True(edge.CenterX > 2);
        Assert.Equal(2 - edge.CenterX, edge.TailOffset);
        Assert.Null(BalloonPresentation.From(BalloonState.Hidden, frame, 640, 480));
    }

    [Fact]
    public void BalloonColorsAndFontsAreSafeCss()
    {
        Assert.Equal("#e1ffff", BalloonPresentation.Color(0xFFFFE1)); // COLORREF 0x00BBGGRR
        Assert.Equal("#102030", BalloonPresentation.Color(0x302010));
        Assert.Equal("'Comic Sans MS', Tahoma, sans-serif", BalloonPresentation.Font("Comic Sans MS"));
        Assert.Equal("'Arialcolorred', Tahoma, sans-serif", BalloonPresentation.Font("Arial;color:red'"));
        Assert.Equal("Tahoma, sans-serif", BalloonPresentation.Font("';\""));
    }

    [Fact]
    public void CanvasFramesKeepTheRuntimeBitmapWithoutCopying()
    {
        var pixels = new byte[2 * 1 * 4]; pixels[3] = 255; pixels[4] = 9;
        var bitmap = RgbaBitmap.Adopt(2, 1, pixels);
        var frame = CanvasFrame.From(bitmap);
        Assert.Same(bitmap, frame.Bitmap);
        Assert.Equal(8, frame.ByteLength);
        Assert.True(frame.Pixels == bitmap.Pixels);    // the same memory (straight RGBA = canvas ImageData layout)
        Assert.True(frame.IsOpaqueAt(0, 0));
        Assert.False(frame.IsOpaqueAt(1, 0));
        Assert.False(frame.IsOpaqueAt(2, 0));
        Assert.False(frame.IsOpaqueAt(-1, 0));
        Assert.Throws<ArgumentNullException>(() => CanvasFrame.From(null!));
    }

    [Fact]
    public void TickStatisticsAreBoundedAndReported()
    {
        var (host, _, clock) = Manual();
        var agent = host.Load(RuntimeCharacter.Bytes(), "Runtime.acs", Visible);
        agent.Play("Forever");
        for (int i = 0; i < 700; i++) { clock.Advance(16); host.Tick(); }
        var s = host.Statistics;
        Assert.Equal(700, s.Ticks);
        Assert.Equal(600, s.Window);
        Assert.True(s.PresentMaxMs >= s.PresentP95Ms && s.PresentP95Ms >= s.PresentMedianMs);
        Assert.True(s.Draws >= 1);
    }
}
