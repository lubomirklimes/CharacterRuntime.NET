using System.Globalization;
using System.IO.Compression;
using System.Runtime.ExceptionServices;

namespace CharacterRuntime.Pack;

/// <summary>Steps 1 and 2 of an entry read (CharacterPack.md §10.2): inflation bounded on both sides, then size and CRC-32.</summary>
/// <remarks>
/// <para>V-5 (CharacterScript.md §20): <see cref="DeflateStream"/> reports neither the number of input bytes it consumed nor trailing
/// data after the final block, and it returns end of stream without an error for truncated input (verified on .NET 10, zlib-ng). It is
/// therefore driven through <see cref="EntrySliceStream"/>, which supplies exactly the entry's compressed bytes and observes the
/// inflater's input requests. The inflater asks the base stream for input only when it has consumed all input it was given and its
/// final block has not ended; <see cref="EntrySliceStream"/> hands out every byte except the last in bounded slices and the last byte
/// alone. Hence:</para>
/// <list type="bullet">
/// <item>a request after the last byte was handed out means the input ended before the final block ended (truncation);</item>
/// <item>an end of stream while the last byte has not been handed out means the final block ended before the last compressed byte
/// (trailing data inside the entry): a stream that ends within the last byte needs that byte and requests it;</item>
/// <item>the output buffer is exactly the declared size; one further one-byte read decides whether the inflater would produce more
/// (it is stopped there: nothing beyond the declared size is kept).</item>
/// </list>
/// <para>Malformed data is <see cref="InvalidDataException"/> from the inflater. Every failure is <c>decompression</c>.</para>
/// </remarks>
internal static class EntryInflater
{
    /// <summary>Largest slice of compressed input handed to the inflater at once.</summary>
    internal const int SliceBytes = 64 * 1024;

    public static byte[]? Read(PackInput input, ZipEntry entry, out PackDiagnostic? error)
    {
        string? problem = Inflate(input, entry, out byte[] output);
        if (problem == null && Crc32.Compute(output) != entry.Crc) problem = "The CRC-32 of the entry differs from the central record.";
        error = problem == null ? null : PackDiagnostic.Create(PackCodes.Decompression, entry.Name, problem);
        return problem == null ? output : null;
    }

    /// <summary>First size of the output buffer of a deflated entry; it grows (doubling, capped at the declared size) only as output
    /// arrives, so a small archive declaring a large size allocates in proportion to what it actually inflates (CharacterPack.md §13).</summary>
    internal const int InitialOutputBytes = 64 * 1024;

    /// <summary>Null on success, otherwise why the data is refused.</summary>
    static string? Inflate(PackInput input, ZipEntry entry, out byte[] output)
    {
        long declared = entry.UncompressedSize;
        if (entry.Method == 0)
        {
            // Stored: the bytes exist in the archive (the size was checked against the archive by the ZIP profile).
            output = new byte[declared];
            input.Read(entry.DataOffset, output);
            return null;
        }
        output = new byte[(int)Math.Min(declared, InitialOutputBytes)];
        var slice = new EntrySliceStream(input, entry.DataOffset, entry.CompressedSize);
        int produced = 0;
        bool more;
        try
        {
            using var inflater = new DeflateStream(slice, CompressionMode.Decompress);
            while (produced < declared)
            {
                if (produced == output.Length) Array.Resize(ref output, (int)Math.Min(declared, (long)output.Length * 2));
                int n = inflater.Read(output, produced, output.Length - produced);
                if (n == 0) break;
                produced += n;
            }
            Span<byte> probe = stackalloc byte[1];
            more = produced == declared && inflater.Read(probe) > 0;
        }
        catch (EntrySliceStream.InputException ex) { ExceptionDispatchInfo.Throw(ex.InnerException!); throw; }
        catch (Exception ex) when (ex is InvalidDataException or IOException) { return $"The DEFLATE data is malformed ({ex.Message})."; }
        if (more) return "Inflation would exceed the declared uncompressed size.";
        if (slice.RequestedAfterEnd) return "The DEFLATE stream is truncated: the input ends before the final block ends.";
        if (slice.Remaining > 0)
            return "The final DEFLATE block ends before the last compressed byte (trailing data inside the entry).";
        if (produced != declared) return "The inflated size is smaller than the declared uncompressed size.";
        return null;
    }
}

/// <summary>Exactly the compressed bytes of one entry as a forward-only stream for <see cref="DeflateStream"/>: every byte but the last
/// in slices of at most <see cref="EntryInflater.SliceBytes"/>, then the last byte alone; it records whether input was requested after
/// the last byte (see <see cref="EntryInflater"/>).</summary>
internal sealed class EntrySliceStream(PackInput input, long offset, long length) : Stream
{
    long position;
    /// <summary>Wraps a failure of the underlying input so that it is never mistaken for a DEFLATE error.</summary>
    internal sealed class InputException(Exception inner) : Exception(inner.Message, inner);
    public bool RequestedAfterEnd { get; private set; }
    public long Remaining => length - position;
    public override int Read(byte[] buffer, int offset1, int count) => Read(buffer.AsSpan(offset1, count));
    public override int Read(Span<byte> buffer)
    {
        if (buffer.Length == 0) return 0;
        if (position >= length) { RequestedAfterEnd = true; return 0; }
        long beforeLast = length - 1 - position;
        int take = beforeLast > 0 ? (int)Math.Min(Math.Min(beforeLast, EntryInflater.SliceBytes), buffer.Length) : 1;
        try { input.Read(offset + position, buffer[..take]); }
        catch (Exception ex) { throw new InputException(ex); }
        position += take;
        return take;
    }
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => position; set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset1, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset1, int count) => throw new NotSupportedException();
}
