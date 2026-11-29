namespace CharacterRuntime.Acs;

/// <summary>Detached, top-down, straight-alpha RGBA8 bitmap. Constructor and export copy.</summary>
public sealed class RgbaBitmap
{
    readonly byte[] pixels;
    public int Width { get; }
    public int Height { get; }
    public int ByteLength => pixels.Length;
    public RgbaBitmap(int width, int height, ReadOnlySpan<byte> rgba)
    {
        if (width < 1 || height < 1 || (long)width * height * 4 != rgba.Length)
            throw new ArgumentException("Invalid bitmap dimensions/byte count.");
        Width = width; Height = height; pixels = rgba.ToArray();
    }
    RgbaBitmap(int width, int height, byte[] owned) { Width = width; Height = height; pixels = owned; }
    /// <summary>Wraps a freshly produced buffer without copying it: an <b>ownership transfer</b>. The caller must not keep, modify or
    /// pass on the array afterwards.</summary>
    /// <remarks>Public so that decoders, compositors and other code that produces pixel buffers in other assemblies can hand them over
    /// without a copy. Bitmaps are shared by frame caches, mouth frames and presented frames, so a retained and later modified
    /// buffer would silently change them; use the copying constructor when the buffer is not freshly owned. All other members are
    /// read-only (<see cref="Pixels"/> is a read-only view; <see cref="ToArray"/> and <see cref="CopyTo"/> copy).</remarks>
    public static RgbaBitmap Adopt(int width, int height, byte[] owned)
    {
        if (width < 1 || height < 1 || (long)width * height * 4 != owned.Length)
            throw new ArgumentException("Invalid bitmap dimensions/byte count.");
        return new(width, height, owned);
    }
    /// <summary>Writes the pixels as BGRA8 (straight alpha) into <paramref name="destination"/>, without an intermediate copy.</summary>
    public void CopyToBgra(Span<byte> destination)
    {
        if (destination.Length < pixels.Length) throw new ArgumentException("Destination is smaller than the bitmap.", nameof(destination));
        for (int i = 0; i < pixels.Length; i += 4)
        { destination[i] = pixels[i + 2]; destination[i + 1] = pixels[i + 1]; destination[i + 2] = pixels[i]; destination[i + 3] = pixels[i + 3]; }
    }
    public byte[] ToArray() => (byte[])pixels.Clone();
    public void CopyTo(Span<byte> destination) => pixels.CopyTo(destination);
    /// <summary>Read-only view of the straight-alpha RGBA8 pixels (top-down rows, no padding). No copy is made.</summary>
    public ReadOnlySpan<byte> Pixels => pixels;
}
public record BitmapLayer(RgbaBitmap Bitmap, int X, int Y);
