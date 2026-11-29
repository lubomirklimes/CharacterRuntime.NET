using System.Buffers.Binary;

namespace CharacterRuntime.Acs;

/// <summary>The fixed 10-byte header of an ACS image record: flag, width, height, compression flag and payload length.</summary>
public readonly record struct ImageRecordHeader(byte Flag, ushort Width, ushort Height, byte Compression, uint DataLength)
{
    /// <summary>Bytes per stored scanline (rows are padded to 4 bytes).</summary>
    public int Stride => (Width + 3) & ~3;
    /// <summary>Length of the padded, bottom-up indexed pixel data the payload expands to.</summary>
    public long PaddedLength => (long)Stride * Height;
}

/// <summary>
/// The low-level layout of an ACS image record, shared by the ACS decoder (<see cref="AcsDocument"/>) and other readers of image
/// records: header fields, payload bounds, the auxiliary suffix and payload expansion (LZ or stored).
/// </summary>
/// <remarks>Format only. Resource limits, the order of checks, error codes and messages, whether a failure is "undecodable" and what
/// happens then (draw nothing, write a placeholder, refuse) stay with each caller. Original record bytes are never modified.</remarks>
public static class ImageRecordFormat
{
    /// <summary>Size of the fixed header that precedes the payload.</summary>
    public const int HeaderLength = 10;

    /// <summary>Reads the header; false when the record is shorter than <see cref="HeaderLength"/>.</summary>
    public static bool TryReadHeader(ReadOnlySpan<byte> record, out ImageRecordHeader header)
    {
        if (record.Length < HeaderLength) { header = default; return false; }
        header = new(record[0], BinaryPrimitives.ReadUInt16LittleEndian(record[1..]), BinaryPrimitives.ReadUInt16LittleEndian(record[3..]),
            record[5], BinaryPrimitives.ReadUInt32LittleEndian(record[6..]));
        return true;
    }
    /// <summary>True when the declared payload lies inside the record.</summary>
    public static bool PayloadFits(ReadOnlySpan<byte> record, ImageRecordHeader header) => header.DataLength <= (uint)(record.Length - HeaderLength);
    /// <summary>The declared payload (call <see cref="PayloadFits"/> first).</summary>
    public static ReadOnlySpan<byte> Payload(ReadOnlySpan<byte> record, ImageRecordHeader header) => record.Slice(HeaderLength, (int)header.DataLength);
    /// <summary>The bytes after the payload: the auxiliary region/mask envelope, empty when absent (call <see cref="PayloadFits"/> first).</summary>
    public static ReadOnlySpan<byte> Suffix(ReadOnlySpan<byte> record, ImageRecordHeader header) => record[(HeaderLength + (int)header.DataLength)..];
    /// <summary>Expands a payload into padded indexed pixels: compression 1 is LZ-decoded to exactly <paramref name="paddedLength"/>
    /// bytes (failures are <see cref="AcsFormatException"/> with code <c>compression</c>); compression 0 is copied as stored (its length is
    /// checked by the caller). Returns null for any other compression flag.</summary>
    public static byte[]? ExpandIndices(ReadOnlySpan<byte> payload, byte compression, int paddedLength) => compression switch
    {
        1 => ImageCompression.Decode(payload.ToArray(), paddedLength),
        0 => payload.ToArray(),
        _ => null,
    };
}
