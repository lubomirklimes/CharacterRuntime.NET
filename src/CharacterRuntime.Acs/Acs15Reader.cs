using System.Buffers.Binary;
using System.Text;

namespace CharacterRuntime.Acs;

/// <summary>The legacy version word of an ACS 1.5 character (<c>u32</c>: high word major, low word minor).</summary>
public readonly record struct Acs15Version(uint Word)
{
    public ushort Major => (ushort)(Word >> 16);
    public ushort Minor => (ushort)Word;
    public override string ToString() => $"{Major}.{Minor}";
}

/// <summary>The TTS block of an ACS 1.5 header (38 bytes: engine GUID, mode GUID, speed, pitch). <see cref="DecodedOffset"/> is an
/// offset into the decoded <c>char.acf</c> payload, not into the file.</summary>
public sealed record Acs15Tts(Guid Engine, Guid Mode, int Speed, short Pitch, int DecodedOffset);

/// <summary>The balloon block of an ACS 1.5 header. <see cref="Tail"/> is the version-dependent tail (4 bytes in 1.31, 3 bytes in 1.30;
/// meaning unknown), kept verbatim.</summary>
public sealed record Acs15Balloon(byte Lines, byte CharactersPerLine, uint Foreground, uint Background, uint Border, string FontName,
    int FontHeight, ushort FontWeight, byte[] Tail, int DecodedOffset);

/// <summary>One entry of the <c>char.acf</c> animation list: the animation name, the stream that holds it, the explicit return name
/// (empty when none) and the checksum word that is duplicated in the animation stream (algorithm unknown).</summary>
public sealed record Acs15AnimationEntry(string Name, string StreamName, string ReturnName, uint Checksum, int DecodedOffset);

public sealed record Acs15State(string Name, string[] Animations);

/// <summary>Envelope of a compressed stream: <c>char.acf</c> (signature, decoded, encoded) or an animation stream (version word,
/// checksum, flag byte, decoded, encoded).</summary>
public sealed record Acs15Envelope(int StreamLength, uint VersionWord, uint Checksum, byte Flag, uint DecodedSize, uint EncodedSize, int PayloadOffset);

/// <summary>The faithful raw model of an ACS 1.5 <c>char.acf</c> header. Offsets are positions in the decoded payload.</summary>
public sealed record Acs15Header(Acs15Version Version, Acs15AnimationEntry[] Animations, Guid Id, string Name, string Description,
    string ExtraDescription, ushort Width, ushort Height, byte TransparentIndex, uint Style, Acs15Tts? Tts, Acs15Balloon? Balloon,
    uint[] Palette, Acs15State[] States, Acs15Envelope Envelope, int IdentityOffset, int FrameOffset, int PaletteOffset, int StatesOffset);

/// <summary>A sound record of an animation stream (a RIFF file, kept byte-exact).</summary>
public sealed record Acs15Sound(int DecodedOffset, int DataOffset, int Length);

/// <summary>An image record: <see cref="PixelLength"/> bottom-up, row-padded palette indices of a full character frame, a flag byte
/// (0 in the corpus) and the uncompressed Windows RGNDATA region.</summary>
public sealed record Acs15Image(int DecodedOffset, int PixelOffset, int PixelLength, byte Flag, int RegionOffset, int RegionLength);

/// <summary>A mouth overlay record. <see cref="PixelLength"/> 0 is an empty record (nothing follows); otherwise the overlay carries its own
/// bottom-up, row-padded bitmap of <see cref="Width"/> × <see cref="Height"/> at (<see cref="X"/>, <see cref="Y"/>), top-left in frame
/// coordinates. <see cref="Flag"/> is 0 in the corpus.</summary>
public sealed record Acs15Mouth(int DecodedOffset, byte Shape, uint PixelLength, byte Flag, short X, short Y, short Width, short Height, int PixelOffset)
{
    public bool IsEmpty => PixelLength == 0;
}

/// <summary>A frame record: one image index (0xFFFF = blank frame), sound index (−1 none), duration, two unknown words that are zero in
/// the corpus, packed branches (low word target frame, high word probability) and mouth overlays.</summary>
public sealed record Acs15Frame(int DecodedOffset, ushort Image, short Sound, ushort Duration, ushort Word6, ushort Word8, uint[] Branches, Acs15Mouth[] Mouths)
{
    public const ushort NoImage = 0xFFFF;
}

/// <summary>The record layout of one decoded animation stream. All offsets index the decoded payload (<see cref="DecodedSize"/> bytes);
/// the pixel, region and sound bytes themselves are not part of the layout (see <see cref="Acs15Reader.LoadAnimation"/>).</summary>
public sealed record Acs15AnimationLayout(string Name, string StreamName, Acs15Envelope Envelope, int DecodedSize, Acs15Sound[] Sounds,
    Acs15Image[] Images, Acs15Frame[] Frames)
{
    /// <summary>True when the stream's checksum word differs from the <c>char.acf</c> list value (reported, never repaired).</summary>
    public bool ChecksumMismatch { get; init; }
}

/// <summary>Why an animation stream cannot be loaded. <see cref="Category"/> is one of <c>missing-stream</c>, <c>envelope</c>,
/// <c>compression</c> or <c>structure</c>; <see cref="Kind"/> refines it (for example <c>invalid-back-reference</c>,
/// <c>early-end-marker</c>, <c>malformed-content</c>).</summary>
public sealed record Acs15AnimationError(string Name, string StreamName, string Category, string Kind, string Message);

/// <summary>An opened ACS 1.5 compound file: container facts, the raw header and lazy per-animation stream access.</summary>
public sealed class Acs15File
{
    internal Acs15File(byte[] bytes, CompoundFile container, Acs15Header header, string[] unlisted)
    { this.bytes = bytes; Container = container; Header = header; UnlistedStreams = unlisted; }
    readonly byte[] bytes;
    public CompoundFile Container { get; }
    public Acs15Header Header { get; }
    /// <summary>Root streams that are neither <c>char.acf</c> nor named by the animation list (reported).</summary>
    public string[] UnlistedStreams { get; }
    /// <summary>Size of the compound file in bytes.</summary>
    public int FileBytes => bytes.Length;
    internal byte[] Bytes => bytes;
}

/// <summary>Loaded content of one animation stream: its layout and its decoded payload (owned by the caller).</summary>
public sealed record Acs15AnimationContent(Acs15AnimationLayout Layout, byte[] Decoded)
{
    public ReadOnlySpan<byte> Pixels(Acs15Image image) => Decoded.AsSpan(image.PixelOffset, image.PixelLength);
    public ReadOnlySpan<byte> Region(Acs15Image image) => Decoded.AsSpan(image.RegionOffset, image.RegionLength);
    public ReadOnlySpan<byte> Sound(Acs15Sound sound) => Decoded.AsSpan(sound.DataOffset, sound.Length);
    public ReadOnlySpan<byte> Pixels(Acs15Mouth mouth) => Decoded.AsSpan(mouth.PixelOffset, (int)mouth.PixelLength);
}

/// <summary>
/// Read-only reader of ACS 1.5 characters (decoded versions 1.30 and 1.31): compound-file container (<see cref="CompoundFile"/>), stream
/// envelopes, LZ expansion through the existing <see cref="ImageCompression"/> decoder and a strict field parser that requires every
/// decoded stream to be consumed exactly. Independent implementation from conformance/specifications/ACS15.md.
/// </summary>
/// <remarks>Header failures refuse the file (<see cref="AcsFormatException"/> codes <c>container</c>, <c>unsupported-format</c>,
/// <c>legacy-envelope</c>, <c>legacy-compression</c>, <c>legacy-structure</c>, <c>legacy-version</c>, <c>limit</c>). Animation streams are
/// isolated: <see cref="TryLoadAnimation"/> reports a damaged stream as an <see cref="Acs15AnimationError"/> without affecting the others.
/// Nothing is repaired, guessed or written. Writing ACS 1.5 is not supported.</remarks>
public static class Acs15Reader
{
    public const uint HeaderSignature = 0xABCDABC1;
    public const string HeaderStream = "char.acf";
    const int MaxString = 65536;

    /// <summary>True when the bytes start with the compound-file signature (an ACS 1.5 candidate; other OLE documents also match).</summary>
    public static bool IsCandidate(ReadOnlySpan<byte> bytes) => CompoundFile.HasSignature(bytes);

    /// <summary>Opens and validates the container and the header. The array is kept (not copied); callers must not modify it.</summary>
    public static Acs15File Open(byte[] bytes, CompoundFileLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length > AcsReader.MaxFileBytes) throw new AcsFormatException("limit", "File exceeds 256 MiB policy.");
        if (!CompoundFile.HasSignature(bytes)) throw new AcsFormatException("signature", "Not a compound file (ACS 1.5 characters are MS-CFB files).");
        var container = CompoundFile.Open(bytes, limits);
        var header = container.Find(HeaderStream) ?? throw new AcsFormatException("unsupported-format", "Compound file has no char.acf stream; it is not an ACS 1.5 character.");
        byte[] raw = container.Read(header);
        if (raw.Length < 12 || BinaryPrimitives.ReadUInt32LittleEndian(raw) != HeaderSignature)
            throw new AcsFormatException("unsupported-format", "char.acf does not start with the ACS 1.5 signature C1 AB CD AB.");
        uint decoded = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(4)), encoded = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(8));
        if ((ulong)encoded + 12 != (ulong)raw.Length) throw new AcsFormatException("legacy-envelope", $"char.acf encoded size {encoded} does not match its stream ({raw.Length} bytes).");
        if (decoded > ImageCompression.MaxDecodedBytes) throw new AcsFormatException("limit", "char.acf decoded size exceeds the decompressor policy.");
        byte[] data;
        try { data = ImageCompression.Decode(raw[12..], (int)decoded); }
        catch (AcsFormatException ex) { throw new AcsFormatException("legacy-compression", "char.acf: " + ex.Message); }
        var envelope = new Acs15Envelope(raw.Length, HeaderSignature, 0, 0, decoded, encoded, 12);
        Acs15Header parsed;
        try { parsed = ParseHeader(data, envelope); }
        catch (ParseException ex) { throw new AcsFormatException(ex.Code, "char.acf: " + ex.Message); }
        var listed = new HashSet<string>(parsed.Animations.Select(a => a.StreamName), StringComparer.OrdinalIgnoreCase);
        var unlisted = container.Streams.Select(s => s.Name).Where(n => !n.Equals(HeaderStream, StringComparison.OrdinalIgnoreCase) && !listed.Contains(n)).ToArray();
        return new(bytes, container, parsed, unlisted);
    }

    /// <summary>Loads one animation stream; damage is returned as an error, never thrown.</summary>
    public static bool TryLoadAnimation(Acs15File file, int index, out Acs15AnimationContent? content, out Acs15AnimationError? error, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        var entry = file.Header.Animations[index];
        content = null; error = null;
        Acs15AnimationError Fail(string category, string kind, string message) => new(entry.Name, entry.StreamName, category, kind, message);
        var stream = file.Container.Find(entry.StreamName);
        if (stream == null) { error = Fail("missing-stream", "missing-stream", $"Stream '{entry.StreamName}' does not exist."); return false; }
        byte[] raw = file.Container.Read(stream);
        if (raw.Length < 17) { error = Fail("envelope", "truncated-envelope", "Animation stream is shorter than its 17-byte envelope."); return false; }
        var envelope = new Acs15Envelope(raw.Length, BinaryPrimitives.ReadUInt32LittleEndian(raw), BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(4)), raw[8],
            BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(9)), BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(13)), 17);
        if (envelope.VersionWord != file.Header.Version.Word) { error = Fail("envelope", "version-mismatch", $"Stream version word 0x{envelope.VersionWord:X8} differs from char.acf 0x{file.Header.Version.Word:X8}."); return false; }
        if (envelope.Flag != 1) { error = Fail("envelope", "unsupported-flag", $"Stream flag byte {envelope.Flag} is not the only observed value 1."); return false; }
        if ((ulong)envelope.EncodedSize + 17 != (ulong)raw.Length) { error = Fail("envelope", "encoded-size", $"Encoded size {envelope.EncodedSize} does not match the stream ({raw.Length} bytes)."); return false; }
        if (envelope.DecodedSize > ImageCompression.MaxDecodedBytes) { error = Fail("envelope", "decoded-size", "Decoded size exceeds the decompressor policy."); return false; }
        byte[] data;
        try { data = ImageCompression.Decode(raw[17..], (int)envelope.DecodedSize, cancellation); }
        catch (AcsFormatException ex)
        {
            string kind = ex.Message.StartsWith("Invalid back-reference", StringComparison.Ordinal) ? "invalid-back-reference"
                : ex.Message.StartsWith("End marker", StringComparison.Ordinal) ? "early-end-marker"
                : ex.Message.StartsWith("Truncated", StringComparison.Ordinal) ? "truncated-bitstream" : "invalid-bitstream";
            error = Fail("compression", kind, ex.Message); return false;
        }
        try
        {
            var layout = ParseAnimation(data, entry, envelope, file.Header.Width, file.Header.Height, cancellation) with { ChecksumMismatch = envelope.Checksum != entry.Checksum };
            content = new(layout, data); return true;
        }
        catch (ParseException ex) { error = Fail("structure", "malformed-content", ex.Message); return false; }
    }

    /// <summary>Loads one animation stream or throws <see cref="AcsFormatException"/> (code <c>legacy-</c> + category) for a damaged one.</summary>
    public static Acs15AnimationContent LoadAnimation(Acs15File file, int index, CancellationToken cancellation = default)
        => TryLoadAnimation(file, index, out var content, out var error, cancellation) ? content!
            : throw new AcsFormatException("legacy-" + error!.Category, $"Animation '{error.Name}' ({error.StreamName}): {error.Message}");

    sealed class ParseException(string code, string message) : Exception(message) { public string Code { get; } = code; }

    static Acs15Header ParseHeader(byte[] d, Acs15Envelope envelope)
    {
        var r = new Cursor(d);
        var version = new Acs15Version(r.U32("version"));
        if (version.Major != 1 || version.Minor is not (30 or 31))
            throw new ParseException("legacy-version", $"Decoded version {version} is not a supported ACS 1.5 version (1.30, 1.31).");
        int count = r.U16("animation count");
        var animations = new Acs15AnimationEntry[count];
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < count; i++)
        {
            int at = r.Position;
            animations[i] = new(r.String("animation name"), r.String("stream name"), r.String("return name"), r.U32("checksum"), at);
            if (animations[i].Name.Length == 0) throw new ParseException("legacy-structure", $"Animation {i} has an empty name.");
            if (!names.Add(animations[i].Name)) throw new ParseException("legacy-structure", $"Duplicate animation name '{animations[i].Name}'.");
        }
        int identity = r.Position;
        var id = new Guid(r.Take(16, "GUID"));
        string name = r.String("name"), description = r.String("description"), extra = r.String("extra description");
        int frameAt = r.Position;
        ushort width = r.U16("width"), height = r.U16("height");
        if (width is 0 or > 2048 || height is 0 or > 2048) throw new ParseException("legacy-structure", $"Character frame {width}x{height} is outside 1..2048.");
        byte transparent = r.U8("transparent index");
        uint style = r.U32("style");
        Acs15Tts? tts = null; Acs15Balloon? balloon = null;
        if ((style & 0x20) != 0) { int at = r.Position; tts = new(new Guid(r.Take(16, "TTS engine")), new Guid(r.Take(16, "TTS mode")), r.I32("TTS speed"), r.I16("TTS pitch"), at); }
        if ((style & 0x200) != 0)
        {
            int at = r.Position;
            byte lines = r.U8("balloon lines"), perLine = r.U8("balloon characters per line");
            uint fore = r.U32("balloon foreground"), back = r.U32("balloon background"), border = r.U32("balloon border");
            string font = r.String("balloon font"); int fontHeight = r.I32("balloon font height"); ushort weight = r.U16("balloon font weight");
            byte[] tail = r.Take(version.Minor >= 31 ? 4 : 3, "balloon tail").ToArray();
            balloon = new(lines, perLine, fore, back, border, font, fontHeight, weight, tail, at);
        }
        int paletteAt = r.Position;
        uint paletteCount = r.U32("palette count");
        if (paletteCount is 0 or > 256) throw new ParseException("legacy-structure", $"Palette count {paletteCount} is outside 1..256.");
        var palette = new uint[paletteCount];
        for (int i = 0; i < palette.Length; i++) palette[i] = r.U32("palette entry");
        int statesAt = r.Position;
        int stateCount = r.U16("state count");
        var states = new Acs15State[stateCount];
        var stateNames = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < stateCount; i++)
        {
            string state = r.String("state name"); int members = r.U16("state member count");
            var list = new string[members];
            for (int j = 0; j < members; j++) list[j] = r.String("state member");
            if (!stateNames.Add(state)) throw new ParseException("legacy-structure", $"Duplicate state name '{state}'.");
            states[i] = new(state, list);
        }
        if (r.Remaining != 0) throw new ParseException("legacy-structure", $"{r.Remaining} trailing bytes after the states (exact consumption required).");
        return new(version, animations, id, name, description, extra, width, height, transparent, style, tts, balloon, palette, states, envelope, identity, frameAt, paletteAt, statesAt);
    }

    static Acs15AnimationLayout ParseAnimation(byte[] d, Acs15AnimationEntry entry, Acs15Envelope envelope, int width, int height, CancellationToken cancellation)
    {
        var r = new Cursor(d);
        int stride = (width + 3) & ~3; long framePixels = (long)stride * height;
        int soundCount = r.U16("sound count");
        var sounds = new Acs15Sound[soundCount];
        for (int i = 0; i < soundCount; i++)
        {
            int at = r.Position; int length = r.Length("sound size");
            sounds[i] = new(at, r.Position, length); r.Take(length, "sound data");
        }
        int imageCount = r.U16("image count");
        var images = new Acs15Image[imageCount];
        for (int i = 0; i < imageCount; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            int at = r.Position; int length = r.Length("image size");
            if (length != framePixels) throw new ParseException("legacy-structure", $"Image {i} at 0x{at:X} declares {length} pixel bytes; a {width}x{height} frame needs {framePixels}.");
            byte flag = r.U8("image flag");
            if (flag != 0) throw new ParseException("legacy-structure", $"Image {i} at 0x{at:X} has flag {flag}; only 0 is supported.");
            int pixels = r.Position; r.Take(length, "image pixels");
            int regionLength = r.Length("region size"); int region = r.Position; r.Take(regionLength, "region");
            images[i] = new(at, pixels, length, flag, region, regionLength);
        }
        int frameCount = r.U16("frame count");
        var frames = new Acs15Frame[frameCount];
        for (int i = 0; i < frameCount; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            int at = r.Position;
            ushort image = r.U16("frame image"); short sound = r.I16("frame sound"); ushort duration = r.U16("frame duration");
            ushort w6 = r.U16("frame word +6"), w8 = r.U16("frame word +8");
            if (image != Acs15Frame.NoImage && image >= imageCount) throw new ParseException("legacy-structure", $"Frame {i} at 0x{at:X} references image {image} of {imageCount}.");
            if (sound < -1 || sound >= soundCount) throw new ParseException("legacy-structure", $"Frame {i} at 0x{at:X} references sound {sound} of {soundCount}.");
            int branchCount = r.U8("branch count"); var branches = new uint[branchCount];
            for (int b = 0; b < branchCount; b++) branches[b] = r.U32("branch");
            int overlayCount = r.U8("mouth overlay count"); var mouths = new Acs15Mouth[overlayCount];
            for (int m = 0; m < overlayCount; m++)
            {
                int mAt = r.Position; byte shape = r.U8("mouth shape"); uint size = r.U32("mouth size");
                if (size == 0) { mouths[m] = new(mAt, shape, 0, 0, 0, 0, 0, 0, 0); continue; }
                byte flag = r.U8("mouth flag"); short x = r.I16("mouth x"), y = r.I16("mouth y"), w = r.I16("mouth width"), h = r.I16("mouth height");
                if (w < 1 || h < 1 || size != (long)((w + 3) & ~3) * h)
                    throw new ParseException("legacy-structure", $"Frame {i} mouth {m} at 0x{mAt:X}: {size} bytes do not match a {w}x{h} bitmap.");
                int pixels = r.Position; r.Take(checked((int)size), "mouth pixels");
                mouths[m] = new(mAt, shape, size, flag, x, y, w, h, pixels);
            }
            frames[i] = new(at, image, sound, duration, w6, w8, branches, mouths);
        }
        if (r.Remaining != 0) throw new ParseException("legacy-structure", $"{r.Remaining} trailing bytes after the frames (exact consumption required).");
        return new(entry.Name, entry.StreamName, envelope, d.Length, sounds, images, frames);
    }

    sealed class Cursor(byte[] bytes)
    {
        int pos;
        public int Position => pos;
        public int Remaining => bytes.Length - pos;
        public ReadOnlySpan<byte> Take(int count, string what)
        {
            if (count < 0 || count > Remaining) throw new ParseException("legacy-structure", $"Truncated {what} at 0x{pos:X} (need {count}, have {Remaining}).");
            var result = bytes.AsSpan(pos, count); pos += count; return result;
        }
        public byte U8(string what) => Take(1, what)[0];
        public ushort U16(string what) => BinaryPrimitives.ReadUInt16LittleEndian(Take(2, what));
        public short I16(string what) => BinaryPrimitives.ReadInt16LittleEndian(Take(2, what));
        public uint U32(string what) => BinaryPrimitives.ReadUInt32LittleEndian(Take(4, what));
        public int I32(string what) => BinaryPrimitives.ReadInt32LittleEndian(Take(4, what));
        public int Length(string what)
        {
            int at = pos; uint n = U32(what);
            if (n > Remaining) throw new ParseException("legacy-structure", $"{what} {n} at 0x{at:X} exceeds the {Remaining} remaining bytes.");
            return (int)n;
        }
        public string String(string what)
        {
            int at = pos; uint n = U32(what + " length");
            if (n == 0) return "";
            if (n > MaxString) throw new ParseException("legacy-structure", $"{what} at 0x{at:X} declares {n} UTF-16 units (policy {MaxString}).");
            var data = Take(checked((int)n * 2), what);
            try { return new UnicodeEncoding(false, false, true).GetString(data); }
            catch (DecoderFallbackException) { throw new ParseException("unsupported-string", $"{what} at 0x{at:X} contains unpaired UTF-16 code units."); }
        }
    }
}
