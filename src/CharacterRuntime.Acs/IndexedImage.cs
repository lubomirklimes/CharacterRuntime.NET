namespace CharacterRuntime.Acs;

/// <summary>
/// A decoded ACS image in its primary representation: palette indices, one byte per pixel, rows stored bottom-up with each row padded
/// to a multiple of four bytes (the ACS/DIB storage order). Immutable by contract; it holds no palette, so the same pixels are valid for
/// any palette revision and are composed to RGBA only when a frame is drawn.
/// </summary>
/// <remarks>Ownership: <see cref="Adopt"/> takes a freshly produced buffer (ownership transfer, no copy); <see cref="Share"/> wraps
/// storage that another immutable owner keeps resident, so <see cref="IsShared"/> tells a cache that
/// retaining it costs no extra memory. Nothing exposes the buffer for writing.</remarks>
public sealed class IndexedImage
{
    readonly ReadOnlyMemory<byte> indices;
    public int Width { get; }
    public int Height { get; }
    /// <summary>Bytes per stored row: <c>(Width + 3) &amp; ~3</c>.</summary>
    public int Stride { get; }
    /// <summary>True when the pixels belong to another resident owner (see <see cref="Share"/>).</summary>
    public bool IsShared { get; }
    /// <summary>Bytes of index storage.</summary>
    public int ByteLength => indices.Length;
    /// <summary>Bottom-up, row-padded palette indices. Read-only view; no copy is made.</summary>
    public ReadOnlySpan<byte> Indices => indices.Span;

    IndexedImage(int width, int height, ReadOnlyMemory<byte> indices, bool shared)
    {
        if (width < 1 || height < 1) throw new ArgumentException("Invalid image dimensions.");
        int stride = (width + 3) & ~3;
        if ((long)stride * height != indices.Length) throw new ArgumentException("Indexed scanline byte count mismatch.");
        Width = width; Height = height; Stride = stride; this.indices = indices; IsShared = shared;
    }
    /// <summary>Wraps a freshly produced padded buffer without copying it: an ownership transfer; the caller must drop the array.</summary>
    public static IndexedImage Adopt(int width, int height, byte[] padded) => new(width, height, padded, false);
    /// <summary>Wraps immutable storage kept resident by another owner without copying it.</summary>
    public static IndexedImage Share(int width, int height, ReadOnlyMemory<byte> padded) => new(width, height, padded, true);
    /// <summary>The palette index at visible (top-down) coordinates.</summary>
    public byte At(int x, int y) => indices.Span[(Height - 1 - y) * Stride + x];
}
