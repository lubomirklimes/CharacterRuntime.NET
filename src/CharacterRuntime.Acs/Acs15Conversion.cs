using System.Buffers.Binary;

namespace CharacterRuntime.Acs;

/// <summary>
/// The conventions that map ACS 1.5 content to the ACS 2.x-shaped record model and to ACS 2.1 output, in one place. They are
/// CharacterRuntime conversion conventions, <b>not</b> verified Microsoft Agent behavior.
/// Every value they synthesize, default or transform is described by <see cref="Describe"/> so callers can put it in their report.
/// </summary>
public static class Acs15Conversion
{
    /// <summary>LANGID given to the single unlabelled ACS 1.5 name (ACS 1.5 stores none).</summary>
    public const ushort DefaultLanguage = 0x0409;
    /// <summary>Header word written for a synthesized ACS 2.1 character (the ACS 2.x constant, 815/815 corpus files).</summary>
    public const uint Acs21UnknownHeader = 2;
    /// <summary>Style bit set only in the three version-1.30 corpus files (meaning unknown); removed when converting to ACS 2.1.</summary>
    public const uint LegacyStyleBit = 0x1000;
    /// <summary>Anchor coordinates of a synthesized ACS 2.1 mouth record (the semantics of the ACS 2.x anchor words are unknown).</summary>
    public const short MouthAnchor = 0;

    /// <summary>The ACS 2.1 Style of a converted character: the stored Style without <see cref="LegacyStyleBit"/>; every other bit (named
    /// and unknown) is kept.</summary>
    public static uint ConvertedStyle(uint legacyStyle) => legacyStyle & ~LegacyStyleBit;

    /// <summary>The ACS 2.1 TTS block of a legacy TTS block: engine, mode, speed and pitch unchanged and the optional voice part absent
    /// (<c>hasExtra = 0</c>; attested in 1/728 ACS 2.x blocks).</summary>
    public static byte[] TtsBlock(Acs15Tts tts) => CharacterMetadataCodec.Write(new TtsMetadata(tts.Engine, tts.Mode, tts.Speed, tts.Pitch, null));

    /// <summary>The ACS 2.1 balloon block of a legacy balloon block: fields unchanged; the 4-byte 1.31 tail is kept, the 3-byte 1.30 tail is
    /// extended with one zero byte at its end (conversion assumption: the position of the missing byte is unknown).</summary>
    public static byte[] BalloonBlock(Acs15Balloon balloon)
    {
        Span<byte> tail = stackalloc byte[4]; tail.Clear();
        balloon.Tail.AsSpan(0, Math.Min(4, balloon.Tail.Length)).CopyTo(tail);
        return CharacterMetadataCodec.Write(new BalloonMetadata(balloon.Lines, balloon.CharactersPerLine, balloon.Foreground, balloon.Background,
            balloon.Border, balloon.FontName, balloon.FontHeight, balloon.FontWeight, BinaryPrimitives.ReadUInt16LittleEndian(tail), BinaryPrimitives.ReadUInt16LittleEndian(tail[2..])));
    }

    /// <summary>Return type of a converted animation: 0 (named return) when the list entry names a return animation, otherwise 2 (none).
    /// Implicit <c>&lt;name&gt;Return</c> links are never inferred.</summary>
    public static byte ReturnType(Acs15AnimationEntry entry) => entry.ReturnName.Length > 0 ? (byte)0 : (byte)2;

    /// <summary>Exit frame of every converted frame: −1 (ACS 1.5 has no exit information).</summary>
    public const short ExitFrame = -1;

    /// <summary>An ACS 2.x 14-byte mouth record: shape, Replace flag 0, image index, two reserved bytes 0, position, and the anchor
    /// (<see cref="MouthAnchor"/>, never inferred from the bounding box). The legacy overlay flag is not interpreted (its meaning is
    /// unknown; 0 in the whole corpus): it is kept in provenance and a non-zero value is reported.</summary>
    public static void WriteMouthRecord(Span<byte> destination, Acs15Mouth mouth, ushort image)
    {
        destination[0] = mouth.Shape; destination[1] = 0;
        BinaryPrimitives.WriteUInt16LittleEndian(destination[2..], image);
        destination[4] = 0; destination[5] = 0;
        BinaryPrimitives.WriteInt16LittleEndian(destination[6..], mouth.X); BinaryPrimitives.WriteInt16LittleEndian(destination[8..], mouth.Y);
        BinaryPrimitives.WriteInt16LittleEndian(destination[10..], MouthAnchor); BinaryPrimitives.WriteInt16LittleEndian(destination[12..], MouthAnchor);
    }

    /// <summary>The conventions applied to <paramref name="header"/>, one sentence each (for import and loading reports).</summary>
    public static IReadOnlyList<string> Describe(Acs15Header header)
    {
        var notes = new List<string>
        {
            $"Legacy version {header.Version} is preserved in provenance; compiled output is ACS 2.1.",
            $"No LANGID is stored in ACS 1.5; the single name uses the default 0x{DefaultLanguage:X4} (English, United States).",
            $"The ACS 2.1 header word is synthesized as {Acs21UnknownHeader}.",
            "Explicit return names become named returns (type 0); animations without one have no return (type 2); implicit <name>Return links are not inferred.",
            "Every frame gets ExitFrame -1 (ACS 1.5 stores no exit information).",
            "Frame durations are copied unchanged; the 1/100 s unit is assumed from ACS 2.x, not verified for ACS 1.5.",
            "Each frame image becomes one image layer at (0,0); image index 0xFFFF becomes a frame without layers.",
            "Mouth overlays keep their position and size; their bitmaps become images and synthesized ACS 2.1 mouth records use Replace 0 and anchor (0,0).",
            "Empty mouth records (size 0) are not converted; they are listed in provenance.",
            "Sound bytes are preserved exactly, including records the runtime cannot decode.",
        };
        if ((header.Style & LegacyStyleBit) != 0) notes.Add($"Style bit 0x{LegacyStyleBit:X} (unknown, version-1.30 marker) is removed from the converted Style 0x{ConvertedStyle(header.Style):X}; the original 0x{header.Style:X} is kept in provenance.");
        if (header.Tts != null) notes.Add("TTS is converted to the ACS 2.1 layout without the optional voice part (hasExtra = 0).");
        if (header.Balloon != null) notes.Add(header.Balloon.Tail.Length == 4 ? "The 4-byte version-1.31 balloon tail is kept unchanged."
            : "The 3-byte version-1.30 balloon tail is extended with one zero byte at its end (assumption: the position of the missing byte is unknown).");
        return notes.AsReadOnly();
    }
}
