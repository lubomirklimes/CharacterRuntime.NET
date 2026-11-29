using System.Windows.Media;

namespace CharacterRuntime.Wpf;

/// <summary>Drives a runtime host from the WPF render loop (<see cref="CompositionTarget.Rendering"/>, once per displayed frame) until disposed.</summary>
public sealed class RenderTick : IDisposable
{
    readonly Action tick;
    bool disposed;
    public RenderTick(Action tick)
    {
        this.tick = tick ?? throw new ArgumentNullException(nameof(tick));
        CompositionTarget.Rendering += OnRendering;
    }
    void OnRendering(object? sender, EventArgs e) => tick();
    public void Dispose() { if (disposed) return; disposed = true; CompositionTarget.Rendering -= OnRendering; }
}
