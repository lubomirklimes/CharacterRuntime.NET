using System.Buffers.Binary;
using System.Text;

namespace CharacterRuntime.Acs;

public sealed class AcsFormatException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
    /// <summary>True for image codes that describe a damaged or unsupported image block rather than a project/budget failure.
    /// CharacterRuntime draws nothing for such a block (the image and the layers in front of it are not drawn). This is CharacterRuntime's own
    /// rule, not a reproduction of a verified native one: Double Agent draws nothing for flag-0/zero-size records but draws the
    /// partially decoded buffer of a corrupt LZ stream, and the Microsoft Agent behavior is unverified.</summary>
    public bool IsUndecodableImage => Code is "compression" or "image-bounds" or "image-length" or "unsupported-image" or "palette";
}
public record Locator(uint Offset, uint Size);
public record NamedLocator(string Name, Locator Block);
public record Asset(Locator Block, uint Checksum);
public record LocalizedName(ushort Language, string Name, string Description, string ExtraDescription);
public record Layer(uint Image, short X, short Y);
public record Frame(Layer[] Layers, short Sound, ushort DurationTicks, short ExitFrame, uint[] Branches, byte[] MouthOverlayBytes);
public record Animation(string Name, string StoredName, byte ReturnType, string ReturnName, Frame[] Frames, int UninterpretedTrailingBytes)
{
    public byte[] TrailingBytes { get; init; } = [];
    public Locator? SourceBlock { get; init; }
}
public record RetainedBlock(string Kind, uint Offset, byte[] Bytes);
/// <summary>The inspection model of one ACS character.</summary>
/// <remarks>Ownership contract: the record and everything reachable from it (arrays of names, palette,
/// animations, frames, layers, branches, mouth bytes, assets, retained blocks, the state dictionary) are <b>read-only by contract</b>.
/// The arrays are exposed without copying for performance and source compatibility. Every producer creates fresh arrays
/// (for example <see cref="AcsReader"/> per read), and every runtime object that keeps data beyond a
/// call takes its own copy or snapshot: <c>AnimationScheduler</c>/<c>BranchTimeline</c> (durations, exits, branches),
/// <c>StateCatalog</c> (state lists) and <see cref="AcsDocument"/> (locators, palette, key index). A caller that needs to change data
/// creates a new record (for example with <c>with</c>) instead of writing into these arrays.</remarks>
public record Character(ushort Major, ushort Minor, Guid Id, ushort Width, ushort Height, byte TransparentIndex,
    uint Style, uint UnknownHeader, LocalizedName[] Names, uint[] Palette, Dictionary<string,string[]> States,
    Animation[] Animations, Asset[] Images, Asset[] Sounds, Locator[] Sections, string[] Warnings)
{
    public RetainedBlock[] RetainedBlocks { get; init; } = [];
}

// Independently written, bounded implementation of the layout documented by Vivify.
// Optional TTS/balloon/icon payloads are bounded and retained opaque; no decoded fidelity claim.
public static class AcsReader
{
    public const int MaxFileBytes = 256 * 1024 * 1024;
    /// <summary>True when <paramref name="head"/> starts with the ACS 2.x signature C3 AB CD AB (format detection only; nothing is parsed).</summary>
    public static bool HasSignature(ReadOnlySpan<byte> head) => head.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(head) == 0xabcdabc3;
    const int MaxRecords = 100_000;
    public static Character ReadFile(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > MaxFileBytes) throw Error("limit", "File exceeds 256 MiB policy.");
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        return Read(bytes);
    }
    public static Character Read(byte[] bytes)
    {
        if (bytes.Length > MaxFileBytes) throw Error("limit", "File exceeds 256 MiB policy.");
        var budget=new ReadBudget();
        var r = new Cursor(bytes, 0, bytes.Length,budget);
        uint signature = r.U32();
        if (signature is 0xabcdabc1 or 0xe011cfd0) throw Error("unsupported-version", "Legacy ACS/structured storage candidate; not supported.");
        if (signature == 0xabcdabc4) throw Error("unsupported-format", "ACF is not ACS.");
        if (signature != 0xabcdabc3) throw Error("signature", "Expected ACS signature C3 AB CD AB.");
        var sections = Enumerable.Range(0, 4).Select(_ => new Locator(r.U32(), r.U32())).ToArray();
        foreach (var loc in sections) Validate(bytes, loc);
        var retained = new List<RetainedBlock>();
        byte[] Retain(ReadOnlySpan<byte> data)
        {
            budget.Retained+=data.Length;
            if(budget.Retained>MaxFileBytes)throw Error("limit","Aggregate opaque retention exceeds 256 MiB policy (possibly overlapping blocks).");
            return data.ToArray();
        }
        void Keep(string kind, int start, int end) { if(end>start) retained.Add(new(kind,(uint)start,Retain(bytes.AsSpan(start,end-start)))); }
        r = Section(bytes, sections[0],budget);
        ushort minor = r.U16(), major = r.U16();
        if (major != 2) throw Error("unsupported-version", $"Header version fields {major}.{minor} are unrecognized; possible encoded/header variant, not confirmed as a historical ACS version.");
        var namesLoc = new Locator(r.U32(), r.U32());
        Validate(bytes, namesLoc);
        Guid guid = new(r.Take(16));
        ushort width = r.U16(), height = r.U16();
        byte transparent = r.U8();
        uint style = r.U32(), unknown = r.U32();
        if ((style & 0x20) != 0)
        {
            int start=r.Position;
            r.Skip(38);
            if (r.U8() != 0) { r.U16(); r.String(); r.Skip(4); r.String(); }
            Keep("tts",start,r.Position);
        }
        if ((style & 0x200) != 0) { int start=r.Position; r.Skip(14); r.String(); r.Skip(10); Keep("balloon",start,r.Position); }
        int paletteCount = r.Count(4, 256);
        var palette = Enumerable.Range(0, paletteCount).Select(_ => r.U32()).ToArray();
        int iconStart=r.Position;
        if (r.U8() != 0) { r.Skip(r.U32()); r.Skip(r.U32()); }
        Keep("icon",iconStart,r.Position);
        var states = new Dictionary<string,string[]>(StringComparer.Ordinal);
        int stateCount = r.U16();
        for (int i = 0; i < stateCount; i++)
        {
            string name = r.String(); int count = r.U16();
            var gestures = Enumerable.Range(0, count).Select(_ => r.String()).ToArray();
            if (!states.TryAdd(name, gestures)) throw Error("duplicate-state", "Duplicate state name.");
        }
        Keep("header-tail",r.Position,r.Position+r.Remaining);
        var names = new List<LocalizedName>();
        if (namesLoc.Size != 0)
        {
            var n = Section(bytes, namesLoc,budget); int count = n.U16();
            for (int i = 0; i < count; i++) names.Add(new(n.U16(), n.String(), n.String(), n.String()));
            Keep("names-tail",n.Position,n.Position+n.Remaining);
        }
        var images = Assets(bytes, sections[2],budget);
        var sounds = Assets(bytes, sections[3],budget);
        var a = Section(bytes, sections[1],budget);
        int animationCount = a.Count(12);
        var entries = new List<NamedLocator>();
        for (int i = 0; i < animationCount; i++)
        {
            string name = a.String(); var loc = new Locator(a.U32(), a.U32()); Validate(bytes, loc);
            entries.Add(new(name, loc));
        }
        Keep("animation-index-tail",a.Position,a.Position+a.Remaining);
        foreach(var (loc,kind,assets) in new[]{(sections[2],"image-index-tail",images),(sections[3],"sound-index-tail",sounds)})
            if(loc.Size>0) Keep(kind,checked((int)loc.Offset+4+assets.Length*12),checked((int)(loc.Offset+loc.Size)));
        int frameBudget = MaxRecords, layerBudget = 1_000_000;
        var warnings = new HashSet<string>(StringComparer.Ordinal);
        var animations = new List<Animation>();
        foreach (var entry in entries)
        {
            var f = Section(bytes, entry.Block,budget);
            string stored = f.String(); byte returnType = f.U8(); string returnName = f.String();
            int count = f.U16(); frameBudget -= count;
            if (frameBudget < 0) throw Error("limit", "Total frame budget exceeded.");
            var frames = new Frame[count];
            for (int j = 0; j < count; j++)
            {
                int layersCount = f.U16(); layerBudget -= layersCount;
                if (layerBudget < 0) throw Error("limit", "Total layer budget exceeded.");
                var layers = new Layer[layersCount];
                for (int k = 0; k < layersCount; k++) layers[k] = new(f.U32(), f.I16(), f.I16());
                short sound = f.I16(); ushort duration = f.U16(); short exit = f.I16();
                int branchCount = f.U8(); var branches = new uint[branchCount];
                for (int k = 0; k < branchCount; k++) branches[k] = f.U32();
                int overlays = f.U8(); byte[] mouth = f.Take(overlays * 14).ToArray();
                if (sound < -1) warnings.Add($"Unrecognized negative sound sentinel {sound}; preserved verbatim, playback semantics unknown.");
                if (layers.Any(l => l.Image >= images.Length) || sound >= sounds.Length)
                    throw Error("asset-reference", $"Animation '{entry.Name}', frame {j}: image max {layers.Select(l => (long)l.Image).DefaultIfEmpty(-1).Max()} of {images.Length}, sound {sound} of {sounds.Length}.");
                frames[j] = new(layers, sound, duration, exit, branches, mouth);
            }
            animations.Add(new(entry.Name, stored, returnType, returnName, frames, f.Remaining) { TrailingBytes=Retain(f.Take(f.Remaining)), SourceBlock=entry.Block });
        }
        // Capture only gaps outside all known blocks, never a hidden copy of the whole ACS.
        var coverage=sections.Concat(new[]{namesLoc}).Concat(entries.Select(e=>e.Block)).Concat(images.Concat(sounds).Select(x=>x.Block))
            .Where(x=>x.Size>0).OrderBy(x=>x.Offset).ToArray();
        int covered=36;
        foreach(var block in coverage) { if(block.Offset>covered) Keep("file-gap",covered,(int)block.Offset); covered=Math.Max(covered,checked((int)(block.Offset+block.Size))); }
        Keep("file-trailer",covered,bytes.Length);
        return new(major, minor, guid, width, height, transparent, style, unknown, names.ToArray(), palette,
            states, animations.ToArray(), images, sounds, sections, warnings.Order(StringComparer.Ordinal).ToArray()) { RetainedBlocks=retained.ToArray() };
    }
    static Asset[] Assets(byte[] bytes, Locator loc,ReadBudget budget)
    {
        if (loc.Size == 0) return [];
        var r = Section(bytes, loc,budget); int count = r.Count(12);
        var result = new Asset[count];
        for (int i = 0; i < count; i++)
        {
            var block = new Locator(r.U32(), r.U32()); Validate(bytes, block);
            result[i] = new(block, r.U32());
        }
        return result;
    }
    static void Validate(byte[] bytes, Locator loc)
    {
        if (loc.Offset > bytes.Length || loc.Size > (ulong)bytes.Length - loc.Offset || (loc.Size > 0 && loc.Offset < 36))
            throw Error("bounds", $"Invalid block {loc.Offset}+{loc.Size} in {bytes.Length} bytes.");
    }
    static Cursor Section(byte[] bytes, Locator loc,ReadBudget budget) { Validate(bytes, loc); return new(bytes, (int)loc.Offset, (int)(loc.Offset + loc.Size),budget); }
    static AcsFormatException Error(string code, string message) => new(code, message);
    sealed class ReadBudget { public long Retained;public long StringUnits; }
    sealed class Cursor(byte[] bytes, int start, int end,ReadBudget budget)
    {
        int pos = start;
        public int Position => pos;
        public int Remaining => end - pos;
        public ReadOnlySpan<byte> Take(int count)
        {
            if (count < 0 || count > Remaining) throw Error("bounds", $"Truncated block at {pos}, need {count}, remaining {Remaining}.");
            var result = bytes.AsSpan(pos, count); pos += count; return result;
        }
        public void Skip(uint count) { if (count > int.MaxValue) throw Error("limit", "Skip exceeds limit."); Take((int)count); }
        public byte U8() => Take(1)[0];
        public ushort U16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));
        public short I16() => BinaryPrimitives.ReadInt16LittleEndian(Take(2));
        public uint U32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
        public int Count(int minimumBytes, int maximum = MaxRecords)
        {
            uint count = U32();
            if (count > maximum || count > Remaining / minimumBytes) throw Error("limit", "Invalid/excessive record count.");
            return (int)count;
        }
        public string String()
        {
            uint length = U32(); if (length == 0) return "";
            if (length > 65536) throw Error("limit", "String exceeds 65536 UTF-16 units.");
            budget.StringUnits+=length;
            if(budget.StringUnits>16*1024*1024)throw Error("limit","Aggregate parsed strings exceed 16 million UTF-16 units.");
            string value;
            try { value = new UnicodeEncoding(false,false,true).GetString(Take((int)length * 2)); }
            catch(DecoderFallbackException) { throw Error("unsupported-string","Unpaired UTF-16 code units cannot be losslessly represented by the editable JSON schema."); }
            if (U16() != 0) throw Error("string-terminator", "Expected UTF-16 NUL terminator.");
            return value;
        }
    }
}
