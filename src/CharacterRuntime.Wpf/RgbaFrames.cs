using System.Buffers;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterRuntime.Wpf;

/// <summary>Presents composed runtime frames in WPF: straight-alpha RGBA to frozen BGRA32 <see cref="BitmapSource"/> objects.</summary>
public static class RgbaFrames
{
    /// <summary>Frozen BGRA sources for decoded frames; a repeated (hold) frame reuses its source. One reusable pooled conversion buffer
    /// replaces a per-frame copy (BitmapSource.Create copies the pixels into its own storage).</summary>
    public static BitmapSource[] ToBitmapSources(IReadOnlyList<RgbaBitmap> frames, CancellationToken token = default)
    {
        var cache = new Dictionary<RgbaBitmap, BitmapSource>(ReferenceEqualityComparer.Instance);
        var result = new BitmapSource[frames.Count]; byte[]? buffer = null;
        try
        {
            for (int f = 0; f < frames.Count; f++)
            {
                token.ThrowIfCancellationRequested(); var frame = frames[f];
                if (cache.TryGetValue(frame, out var prior)) { result[f] = prior; continue; }
                if (buffer == null || buffer.Length < frame.ByteLength) { if (buffer != null) ArrayPool<byte>.Shared.Return(buffer); buffer = ArrayPool<byte>.Shared.Rent(frame.ByteLength); }
                frame.CopyToBgra(buffer);
                var source = BitmapSource.Create(frame.Width, frame.Height, 96, 96, PixelFormats.Bgra32, null, buffer, frame.Width * 4);
                source.Freeze(); cache.Add(frame, source); result[f] = source;
            }
        }
        finally { if (buffer != null) ArrayPool<byte>.Shared.Return(buffer); }
        return result;
    }

    /// <summary>The presenter for <see cref="Agent{TFrame}"/>, <see cref="FramePresenter{TFrame}"/> and <see cref="MouthPreparation"/>: one
    /// composed frame to one frozen BGRA32 source (safe on worker threads). The pixel conversion uses a pooled buffer;
    /// <see cref="BitmapSource.Create(int,int,double,double,PixelFormat,BitmapPalette,Array,int)"/> keeps its own copy.</summary>
    public static BitmapSource ToBitmapSource(RgbaBitmap frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(frame.ByteLength);
        try
        {
            frame.CopyToBgra(buffer);
            var source = BitmapSource.Create(frame.Width, frame.Height, 96, 96, PixelFormats.Bgra32, null, buffer, frame.Width * 4);
            source.Freeze(); return source;
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }
}
