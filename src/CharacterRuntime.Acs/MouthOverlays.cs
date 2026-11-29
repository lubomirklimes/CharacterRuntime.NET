using System.Buffers.Binary;

namespace CharacterRuntime.Acs;

/// <summary>One 14-byte mouth overlay record (conformance/specifications/ACS.md §5).</summary>
/// <param name="ImageIndex">Bytes +2…+5: one little-endian 32-bit image index (Microsoft Agent 6.1 reads it as one u32). A record whose index is not below the image count is not
/// drawn (<see cref="MouthEligibility"/>, diagnostic <see cref="MouthEligibility.ImageOutOfRangeCode"/>).</param>
public sealed record MouthOverlayRecord(byte Type,byte ReplaceFlag,uint ImageIndex,short X,short Y,short UnknownX,short UnknownY)
{
    /// <summary>The low 16 bits of <see cref="ImageIndex"/>. Equal to <see cref="ImageIndex"/> for every record the 16-bit rule
    /// (<see cref="MouthEligibility.Check(IReadOnlyList{MouthOverlayRecord},MouthShape,int)"/>) lets through; kept for callers that only
    /// handle such records.</summary>
    public ushort Image => (ushort)ImageIndex;
}

public static class MouthOverlayRecords
{
    public static IReadOnlyList<MouthOverlayRecord> Read(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length%14!=0||bytes.Length>255*14)throw new AcsFormatException("mouth-record","Invalid mouth record length.");
        var records=new List<MouthOverlayRecord>();
        for(int i=0;i<bytes.Length;i+=14)
        {
            var b=bytes.Slice(i,14);records.Add(new(b[0],b[1],BinaryPrimitives.ReadUInt32LittleEndian(b[2..]),
                BinaryPrimitives.ReadInt16LittleEndian(b[6..]),BinaryPrimitives.ReadInt16LittleEndian(b[8..]),BinaryPrimitives.ReadInt16LittleEndian(b[10..]),BinaryPrimitives.ReadInt16LittleEndian(b[12..])));
        }
        return records.AsReadOnly();
    }
    /// <summary>Writes <paramref name="record"/> as 14 bytes: the image index is one little-endian u32 at +2 (bytes +4/+5 are 0 for
    /// indices below 65,536).</summary>
    public static void Write(MouthOverlayRecord record,Span<byte> destination)
    {
        ArgumentNullException.ThrowIfNull(record);
        if(destination.Length<14)throw new ArgumentException("A mouth record needs 14 bytes.",nameof(destination));
        destination[0]=record.Type;destination[1]=record.ReplaceFlag;BinaryPrimitives.WriteUInt32LittleEndian(destination[2..],record.ImageIndex);
        BinaryPrimitives.WriteInt16LittleEndian(destination[6..],record.X);BinaryPrimitives.WriteInt16LittleEndian(destination[8..],record.Y);
        BinaryPrimitives.WriteInt16LittleEndian(destination[10..],record.UnknownX);BinaryPrimitives.WriteInt16LittleEndian(destination[12..],record.UnknownY);
    }
}
