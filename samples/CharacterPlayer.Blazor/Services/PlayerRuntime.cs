using System.Diagnostics;
using CharacterRuntime.Blazor;
using CharacterRuntime.Core;
using CharacterRuntime.Pack;
using CharacterRuntime.Script;

namespace CharacterPlayer.Blazor.Services;

/// <summary>
/// The player's runtime objects and their one frame loop, without any browser dependency beyond <see cref="IBrowserBridge"/> (tests use a
/// recording bridge): a <see cref="BlazorAgentHost"/> on a <see cref="ManualClock"/> (so it requests no animation frames of its own), one
/// <see cref="ScriptHost"/> over its agent host and that clock — the only thing that ever moves the clock, with or without a script —, the
/// character list (<see cref="PlayerSession"/>), the Package (<see cref="PackageSession"/>) and the Script panel (<see cref="ScriptSession"/>).
/// </summary>
/// <remarks>
/// Per display frame (<see cref="OnAnimationFrame"/>): a separate <see cref="AnimationFrameClock"/> turns the frame timestamp into the real
/// elapsed time Δ; unless an instance is suspended the logical target grows by Δ; <c>scriptHost.Advance(target)</c> runs with a bounded
/// budget (a target the budget did not reach is kept, the next frame continues); the runtime events it returns go to the browser speech and
/// the event log; then <c>host.Tick()</c> runs at the unchanged time: it delivers work already due, presents every view once and raises
/// <c>Ticked</c>. Disposal: frames stop, the script instance ends, the script host is disposed, the package is closed, then the host.
/// </remarks>
public sealed class PlayerRuntime : IAsyncDisposable
{
    /// <summary>Work units (about one per statement, CharacterScript.md §17) one frame's <c>scriptHost.Advance</c> may run; the SDK default
    /// is 1,000,000. Measured with a tight script loop on desktop .NET (Release JIT): about 0.45 µs per unit, so 100,000 units took
    /// ~45 ms per frame — far too long for a browser frame, where the WebAssembly interpreter is several times slower. 5,000 units take
    /// ~2 ms on desktop; ordinary scripts use a few dozen units per frame, and a long computation continues exactly where it stopped in the
    /// next frame (logical time waits for it; the Performance panel shows the advance time and the partial advances).</summary>
    public const int FrameAdvanceBudget = 5_000;

    readonly Stopwatch advanceWatch = new();
    double target;
    bool framesStarted, disposed;

    /// <param name="bridge">The browser services (<see cref="JSBrowserBridge"/> in a browser).</param>
    /// <param name="speech">The speech provider (null: the browser's speech synthesis).</param>
    /// <param name="ownsBridge">Dispose the bridge with the host.</param>
    public PlayerRuntime(IBrowserBridge bridge, ISpeechProvider? speech = null, bool ownsBridge = false)
    {
        Clock = new ManualClock();
        Host = new BlazorAgentHost(bridge, speech, Clock, ownsBridge: ownsBridge);
        Scripts = new ScriptHost(Host.Host, Clock) { AdvanceBudget = FrameAdvanceBudget };
        Session = new PlayerSession(Host);
        Package = new PackageSession();
        Script = new ScriptSession(Scripts, Session, Package);
        target = Scripts.ProcessedTime;
        // Characters a script loads get the player's normal options (Web Audio sinks, the speech provider, a seed); the script host makes
        // them start hidden at (0, 0) under their id.
        Scripts.CharacterOptions = _ => Host.Options(Session.CharacterOptions());
        Scripts.CharacterLoaded += OnCharacterLoaded;
        Scripts.CharacterUnloaded += OnCharacterUnloaded;
        Package.Closing = (pack, reason) => Script.EndIfFrom(pack, reason);
        Session.RemoveGuard = RemoveBlockedReason;
    }

    public ManualClock Clock { get; }
    public BlazorAgentHost Host { get; }
    public ScriptHost Scripts { get; }
    public PlayerSession Session { get; }
    public PackageSession Package { get; }
    public ScriptSession Script { get; }
    /// <summary>The real-time source only: frame timestamps → elapsed time (it is not the host's clock).</summary>
    public AnimationFrameClock RealTime { get; } = new();
    /// <summary>The logical time the frames asked for (≥ <see cref="ScriptHost.ProcessedTime"/>; larger while the budget catches up).</summary>
    public double Target => target;
    public bool IsDisposed => disposed;
    /// <summary>Advances that stopped at the budget before the target.</summary>
    public long PartialAdvances { get; private set; }
    public double LastAdvanceMs { get; private set; }
    public double MaxAdvanceMs { get; private set; }

    /// <summary>Starts the host (module, speech) and the animation frames that drive <see cref="OnAnimationFrame"/>.</summary>
    public async Task StartAsync(CancellationToken cancellation = default)
    {
        await Host.StartAsync(cancellation);
        if (disposed) return;
        Host.Bridge.StartAnimationFrames(OnAnimationFrame);
        framesStarted = true;
    }

    /// <summary>One <c>requestAnimationFrame</c> callback (ignored after disposal: a stale callback of a refreshed page).</summary>
    public void OnAnimationFrame(double timestampMs)
    {
        if (disposed) return;
        RealTime.OnFrame(timestampMs);
        Frame(RealTime.LastStepMs);
    }

    /// <summary>One frame of <paramref name="elapsedMs"/> real time: the script host advances (the only clock movement), its runtime
    /// events reach browser speech and the log, its script events the Script panel, then the host ticks at the unchanged time.</summary>
    public ScriptAdvanceResult? Frame(double elapsedMs)
    {
        if (disposed) return null;
        if (!Scripts.IsSuspended && double.IsFinite(elapsedMs) && elapsedMs > 0) target += elapsedMs;
        target = Math.Max(target, Scripts.ProcessedTime);
        advanceWatch.Restart();
        var result = Scripts.Advance(target);
        LastAdvanceMs = advanceWatch.Elapsed.TotalMilliseconds;
        MaxAdvanceMs = Math.Max(MaxAdvanceMs, LastAdvanceMs);
        if (!result.ReachedTarget && !Scripts.IsSuspended && !disposed) PartialAdvances++;
        if (disposed) return result;
        if (result.RuntimeEvents.Count > 0)
        {
            Host.BrowserSpeech?.Process(result.RuntimeEvents);
            Session.Record(result.RuntimeEvents);
        }
        Script.Take(result);
        Host.Tick();
        return result;
    }

    void OnCharacterLoaded(object? sender, ScriptCharacterLoadedEventArgs e)
    {
        if (disposed) return;
        Host.Add(e.Agent);
        Session.AddScriptCharacter(e.Agent, e.Id);
    }

    void OnCharacterUnloaded(object? sender, ScriptCharacterLoadedEventArgs e)
    {
        // The script host already removed the agent from the agent host; this removes its view and list entry.
        Host.Unload(e.Agent);
        Session.RemoveScriptCharacter(e.Agent);
    }

    /// <summary>Manual Remove policy: a script character belongs to its instance; a bound host character stays while the instance lives.</summary>
    string? RemoveBlockedReason(CharacterItem item)
    {
        if (item.Origin == CharacterOrigin.Script) return "Owned by the running script — use End";
        return Script.HostBindingOf(item.Agent) is { } name ? $"Bound to the script as host character \"{name}\" — End the script first" : null;
    }

    /// <summary>Opens a Package from its bytes, replacing the current one (a script instance created from it is ended first).</summary>
    public PackOpenResult OpenPackage(byte[] bytes, string fileName)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var result = Package.Open(bytes, fileName);
        Session.LastAction = result.Pack is { } pack
            ? $"Opened Package {pack.Manifest.Id} {pack.Manifest.Version}: {pack.Characters.Count} characters, {pack.Scripts.Count} scripts, {pack.Resources.Count} resources."
            : $"Package {fileName} refused: {result.Error}";
        Session.Note("Package", Session.LastAction);
        return result;
    }

    /// <summary>Loads a character of the Package (<c>pack.OpenCharacter(id)</c>) as a player character; null with the entry's diagnostic
    /// when it cannot be opened.</summary>
    public CharacterItem? LoadPackageCharacter(string id)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (Package.Pack is not { } pack || Package.OpenCharacter(id) is not { } result) return null;
        if (result.Source is not { } source) { Session.LastAction = $"Character {id} not loaded: {result.Error}"; return null; }
        var entry = result.Entry!;
        return Session.AddFromPackage(source, $"{pack.Manifest.Id}/{id}", entry.Name?.Resolve(Package.Languages), entry.Size);
    }

    /// <summary>Closes the Package (its manually loaded characters stay; a dependent script instance is ended first).</summary>
    public void ClosePackage()
    {
        if (Package.Pack == null && Package.Opened == null) return;
        Package.Close();
        Session.Note("Package", "Closed the package.");
    }

    /// <summary>Stops the frames, ends the script instance, disposes the script host, closes the package, then disposes the host.</summary>
    public async ValueTask DisposeAsync()
    {
        if (disposed) return;
        disposed = true;
        if (framesStarted) try { Host.Bridge.StopAnimationFrames(); } catch (Exception ex) when (ex is not OutOfMemoryException) { }
        Script.End("player closed");
        Scripts.Dispose();
        Scripts.CharacterLoaded -= OnCharacterLoaded;
        Scripts.CharacterUnloaded -= OnCharacterUnloaded;
        Package.Close("player closed");
        await Host.DisposeAsync();
    }
}
