using CharacterRuntime.Acs;

namespace CharacterRuntime.Core;

public static class Compositor
{
    /// <summary>Paint order for ACS frame layers: the last listed image first and layer 0 last, so layer 0 is in front (Double Agent
    /// CAgentFile::GetFrameBits, confirmed by executing Double Agent 1.2.0.56). Microsoft Agent's documentation does not state the order.</summary>
    public static IEnumerable<T> NativeFrameOrder<T>(IReadOnlyList<T> layers) { for (int i = layers.Count - 1; i >= 0; i--) yield return layers[i]; }
    /// <summary>Composes one ACS frame from its layers in record order (layer 0 first; null = an image that cannot be decoded): native
    /// paint order (layer 0 in front), and drawing stops at the first undecodable layer from the back, so it and the layers in front of it
    /// are not drawn. The one definition used by every composition path.</summary>
    public static RgbaBitmap ComposeFrame(int width, int height, IReadOnlyList<BitmapLayer?> layers, int maxBytes = 16 * 1024 * 1024)
        => Compose(width, height, NativeFrameOrder(layers).TakeWhile(l => l != null).Select(l => l!), maxBytes);
    /// <summary>The whole-animation (sequential preview) rule for a frame without image layers: it shows the previously composed frame;
    /// an image-less frame before any composed frame is composed as an empty canvas. One definition for every composition path.
    /// Request playback presents such frames blank instead (<c>Agent.TryPresent</c>); which of the two Microsoft Agent does for
    /// whole-animation rendering is unverified.</summary>
    public static bool HoldsPreviousFrame(int layerCount, RgbaBitmap? previous) => layerCount == 0 && previous != null;
    /// <summary>The same frame rule as <see cref="ComposeFrame"/> over indexed images: native paint order, drawing stops at the first
    /// undecodable (null) layer from the back. Pixel-identical to composing the RGBA expansion of the same images, because a decoded ACS
    /// pixel is either the color key (RGBA 0,0,0,0, skipped) or an opaque palette color (copied).</summary>
    public static RgbaBitmap ComposeIndexedFrame(int width, int height, IReadOnlyList<IndexedLayer?> layers, ReadOnlySpan<uint> palette, byte transparent, int maxBytes = 16 * 1024 * 1024)
        => ComposeIndexed(width, height, NativeFrameOrder(layers).TakeWhile(l => l != null).Select(l => l!).ToArray(), palette, transparent, maxBytes);
    /// <summary>The mouth rule of <see cref="MouthCompositor.ComposeFrame"/> over indexed images: frame layers in native order, Replace
    /// Body omits layer 0, the overlay is drawn last, drawing stops at the first undecodable (null) entry.</summary>
    public static RgbaBitmap ComposeIndexedMouthFrame(int width, int height, IReadOnlyList<IndexedLayer?> frameLayers, IndexedLayer? overlay, bool replaceBody, ReadOnlySpan<uint> palette, byte transparent, int maxBytes = 16 * 1024 * 1024)
    {
        if (frameLayers.Count == 0) throw new ArgumentException("A mouth overlay needs at least one frame layer.", nameof(frameLayers));
        var layers = NativeFrameOrder(frameLayers).ToList();
        if (replaceBody) layers.RemoveAt(layers.Count - 1);
        layers.Add(overlay);
        return ComposeIndexed(width, height, layers.TakeWhile(l => l != null).Select(l => l!).ToArray(), palette, transparent, maxBytes);
    }
    /// <summary>Paints indexed layers in the given order (first is drawn first): color-key pixels are skipped, all others are written as
    /// opaque palette colors. Indices were validated against the palette when the image was decoded.</summary>
    public static RgbaBitmap ComposeIndexed(int width, int height, IReadOnlyList<IndexedLayer> layers, ReadOnlySpan<uint> palette, byte transparent, int maxBytes = 16 * 1024 * 1024)
    {
        long bytes = (long)width * height * 4;
        if (width < 1 || height < 1 || bytes > maxBytes) throw new ArgumentException("Canvas exceeds dimension/byte policy.");
        Span<uint> colors = stackalloc uint[256];
        for (int i = 0; i < 256; i++)
        {
            uint c = i < palette.Length ? palette[i] : 0; // out-of-palette indices never reach here (validated at decode)
            colors[i] = (byte)(c >> 16) | (uint)(byte)(c >> 8) << 8 | (uint)(byte)c << 16 | 0xFF000000u; // RGBA bytes, little-endian
        }
        var output = new byte[(int)bytes];
        var target = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(output.AsSpan());
        bool little = BitConverter.IsLittleEndian;
        foreach (var layer in layers)
        {
            var image = layer.Image; var source = image.Indices; int stride = image.Stride;
            int left = Math.Max(0, layer.X), top = Math.Max(0, layer.Y);
            int right = (int)Math.Min(width, (long)layer.X + image.Width), bottom = (int)Math.Min(height, (long)layer.Y + image.Height);
            for (int y = top; y < bottom; y++)
            {
                var row = source.Slice((image.Height - 1 - (y - layer.Y)) * stride, image.Width);
                int d = y * width;
                for (int x = left; x < right; x++)
                {
                    byte index = row[x - layer.X]; if (index == transparent) continue;
                    uint rgba = colors[index];
                    target[d + x] = little ? rgba : System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(rgba);
                }
            }
        }
        return RgbaBitmap.Adopt(width, height, output);
    }
    public static RgbaBitmap Compose(int width, int height, IEnumerable<BitmapLayer> layers, int maxBytes = 16 * 1024 * 1024)
    {
        long bytes = (long)width * height * 4;
        if (width < 1 || height < 1 || bytes > maxBytes) throw new ArgumentException("Canvas exceeds dimension/byte policy.");
        var output = new byte[(int)bytes];
        // Paint order: first listed is drawn first, later ones cover it (color-key alpha is binary).
        // ACS frame layers are passed through NativeFrameOrder first, so ACS layer 0 ends up on top.
        foreach (var layer in layers)
        {
            var image = layer.Bitmap; var source = image.Pixels;
            int left = Math.Max(0, layer.X), top = Math.Max(0, layer.Y);
            int right = (int)Math.Min(width, (long)layer.X + image.Width), bottom = (int)Math.Min(height, (long)layer.Y + image.Height);
            for (int y = top; y < bottom; y++) for (int x = left; x < right; x++)
            {
                int s = ((y - layer.Y) * image.Width + x - layer.X) * 4, d = (y * width + x) * 4;
                int a = source[s + 3]; if (a == 0) continue;
                if (a == 255) { source.Slice(s, 4).CopyTo(output.AsSpan(d, 4)); continue; }
                int da = output[d + 3], alpha = a * 255 + da * (255 - a);
                for (int c = 0; c < 3; c++) output[d+c] = (byte)((source[s+c]*a*255 + output[d+c]*da*(255-a) + alpha/2) / alpha);
                output[d+3] = (byte)((alpha + 127) / 255);
            }
        }
        return RgbaBitmap.Adopt(width, height, output);
    }
}

/// <summary>One indexed image placed at a frame offset (character-canvas pixels).</summary>
public sealed record IndexedLayer(IndexedImage Image, int X, int Y);
