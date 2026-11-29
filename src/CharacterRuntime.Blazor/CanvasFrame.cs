using CharacterRuntime.Acs;

namespace CharacterRuntime.Blazor;

/// <summary>
/// A frame ready for a canvas: the composed straight-alpha RGBA8 pixels, which are exactly the layout of a canvas <c>ImageData</c>, so the
/// conversion keeps the runtime's immutable bitmap without copying it (the WPF counterpart converts to a frozen BGRA <c>BitmapSource</c>).
/// The bytes cross to JavaScript once per changed frame (<see cref="IBrowserBridge.DrawFrame"/>).
/// </summary>
public sealed class CanvasFrame
{
    CanvasFrame(RgbaBitmap bitmap) => Bitmap = bitmap;
    /// <summary>The presenter conversion (<see cref="CharacterRuntime.Core.FramePresenter{TFrame}"/>): wraps the composed bitmap.</summary>
    public static CanvasFrame From(RgbaBitmap bitmap) => new(bitmap ?? throw new ArgumentNullException(nameof(bitmap)));
    public RgbaBitmap Bitmap { get; }
    public int Width => Bitmap.Width;
    public int Height => Bitmap.Height;
    /// <summary>Bytes accounted by presentation budgets (width × height × 4).</summary>
    public long ByteLength => Bitmap.ByteLength;
    /// <summary>The pixels in canvas order (RGBA, top-down rows, no padding). No copy is made.</summary>
    public ReadOnlySpan<byte> Pixels => Bitmap.Pixels;
    /// <summary>Whether the pixel at (<paramref name="x"/>, <paramref name="y"/>) (frame pixels) is visible (alpha &gt; 0).</summary>
    public bool IsOpaqueAt(int x, int y) => (uint)x < (uint)Width && (uint)y < (uint)Height && Pixels[(y * Width + x) * 4 + 3] > 0;
}
