using System.Diagnostics;
using System.Windows.Media;

namespace CharacterPlayer.Wpf.Services;

/// <summary>
/// The real-time source of the player: once per WPF render frame (<see cref="CompositionTarget.Rendering"/>) it calls <see cref="Frame"/>
/// with the real milliseconds elapsed since the previous frame. Real time only supplies the target; logical time moves in
/// <c>ScriptHost.Advance</c>. Rendering handlers run in subscription order, so a loop created before the <c>WpfAgentHost</c> (whose
/// RenderTick subscribes in its constructor) runs first in each frame: the script host advances, then the host presents at that time.
/// </summary>
public sealed class FrameLoop : IDisposable
{
    readonly Stopwatch watch = Stopwatch.StartNew();
    TimeSpan last;
    bool disposed;

    public FrameLoop() => CompositionTarget.Rendering += OnRendering;
    /// <summary>The frame handler (elapsed real milliseconds); null skips frames.</summary>
    public Action<double>? Frame { get; set; }

    void OnRendering(object? sender, EventArgs e)
    {
        var now = watch.Elapsed;
        double elapsed = (now - last).TotalMilliseconds;
        last = now;
        Frame?.Invoke(elapsed);
    }
    public void Dispose() { if (disposed) return; disposed = true; CompositionTarget.Rendering -= OnRendering; Frame = null; }
}
