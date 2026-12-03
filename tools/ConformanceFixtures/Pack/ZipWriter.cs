using System.Buffers.Binary;
using System.Text;

namespace CharacterRuntime.Conformance.Fixtures.Pack;

/// <summary>
/// A deterministic writer of synthetic ZIP archives for the CharacterPack fixtures (CharacterPack.md §10). It is deliberately
/// independent of every pack reader and of <c>System.IO.Compression</c>: the bytes it writes are a function of the entry list only,
/// so the committed archives never change with the platform's compressor. Every field can be overridden, which is how the invalid
/// variants of §10.1 are produced.
/// </summary>
sealed class ZipEntry
{
    public required string Name { get; init; }
    public byte[] Data { get; init; } = [];
    /// <summary>0 = stored, 8 = deflate (the compressed bytes come from <see cref="Deflate"/> unless <see cref="Compressed"/> is given).</summary>
    public ushort Method { get; init; }
    public DeflateStyle Style { get; init; } = DeflateStyle.Fixed;
    /// <summary>Exact compressed bytes to store (overrides the encoder): truncated, trailing or malformed streams.</summary>
    public byte[]? Compressed { get; init; }
    /// <summary>Data descriptor after the data (flag bit 3): 0 = none, 12 or 16 bytes, 24 = a ZIP64 descriptor.</summary>
    public int Descriptor { get; init; }
    /// <summary>Under flag bit 3: write the local CRC and sizes as 0 (true) or equal to the central record (false).</summary>
    public bool LocalZeroUnderDescriptor { get; init; } = true;
    public ushort VersionNeeded { get; init; } = 20;
    public ushort VersionMadeBy { get; init; } = 20;             // host 0 (MS-DOS), version 2.0
    public ushort ExtraFlags { get; init; }
    public uint ExternalAttributes { get; init; }
    public byte[] CentralExtra { get; init; } = [];
    public byte[] LocalExtra { get; init; } = [];
    public uint? CrcOverride { get; init; }                      // central and local
    public uint? UncompressedSizeOverride { get; init; }         // central and local (and descriptor)
    public string? LocalName { get; init; }                      // a different name in the local header
    public ushort? LocalMethod { get; init; }
    public ushort? LocalFlags { get; init; }
    public uint? LocalCrc { get; init; }
    public uint? LocalUncompressedSize { get; init; }
    public uint? DescriptorCrc { get; init; }
    /// <summary>Bytes written between this entry's range and the next (a gap: hidden data).</summary>
    public byte[] Gap { get; init; } = [];
    /// <summary>Point the central record at another local header offset (by entry index) instead of its own.</summary>
    public int? CentralOffsetOf { get; init; }
    /// <summary>Write no local header and data for this entry (its central record points elsewhere).</summary>
    public bool CentralOnly { get; init; }
}

enum DeflateStyle { Fixed, TwoBlocks, StoredBlocks, Matches }

/// <summary>The offsets of every structure in a written archive (for mutations).</summary>
sealed record ZipLayout(long[] Local, long[] DataStart, long[] Central, long CentralStart, long EndRecord, long Length);

static class ZipWriter
{
    public static (byte[] Bytes, ZipLayout Layout) Write(IReadOnlyList<ZipEntry> entries, string comment = "", byte[]? commentBytes = null,
        byte[]? prefix = null, ushort? diskNumber = null, ushort? entriesOnDisk = null, byte[]? beforeEnd = null)
    {
        var o = new MemoryStream();
        if (prefix != null) o.Write(prefix);
        int n = entries.Count;
        long[] local = new long[n], dataStart = new long[n], central = new long[n];
        var compressed = new byte[n][]; var crc = new uint[n];
        for (int i = 0; i < n; i++)
        {
            var e = entries[i];
            crc[i] = e.CrcOverride ?? Crc32.Compute(e.Data);
            compressed[i] = e.Compressed ?? (e.Method == 8 ? Deflate.Encode(e.Data, e.Style) : e.Data);
            if (e.CentralOnly) continue;
            local[i] = o.Position;
            ushort flags = (ushort)(e.ExtraFlags | (e.Descriptor > 0 ? 8 : 0));
            uint usize = e.UncompressedSizeOverride ?? (uint)e.Data.Length;
            bool zero = e.Descriptor > 0 && e.LocalZeroUnderDescriptor;
            byte[] name = Encoding.UTF8.GetBytes(e.LocalName ?? e.Name);
            U32(o, 0x04034b50); U16(o, e.VersionNeeded); U16(o, e.LocalFlags ?? flags); U16(o, e.LocalMethod ?? e.Method);
            U16(o, 0); U16(o, 0x0021);
            U32(o, e.LocalCrc ?? (zero ? 0 : crc[i])); U32(o, zero ? 0 : (uint)compressed[i].Length); U32(o, e.LocalUncompressedSize ?? (zero ? 0 : usize));
            U16(o, (ushort)name.Length); U16(o, (ushort)e.LocalExtra.Length); o.Write(name); o.Write(e.LocalExtra);
            dataStart[i] = o.Position;
            o.Write(compressed[i]);
            uint dcrc = e.DescriptorCrc ?? crc[i];
            switch (e.Descriptor)
            {
                case 12: U32(o, dcrc); U32(o, (uint)compressed[i].Length); U32(o, usize); break;
                case 16: U32(o, 0x08074b50); U32(o, dcrc); U32(o, (uint)compressed[i].Length); U32(o, usize); break;
                case 24: U32(o, 0x08074b50); U32(o, dcrc); U64(o, (ulong)compressed[i].Length); U64(o, usize); break;
            }
            o.Write(e.Gap);
        }
        long cdStart = o.Position;
        for (int i = 0; i < n; i++)
        {
            var e = entries[i];
            central[i] = o.Position;
            ushort flags = (ushort)(e.ExtraFlags | (e.Descriptor > 0 ? 8 : 0));
            byte[] name = Encoding.UTF8.GetBytes(e.Name);
            U32(o, 0x02014b50); U16(o, e.VersionMadeBy); U16(o, e.VersionNeeded); U16(o, flags); U16(o, e.Method); U16(o, 0); U16(o, 0x0021);
            U32(o, crc[i]); U32(o, (uint)compressed[i].Length); U32(o, e.UncompressedSizeOverride ?? (uint)e.Data.Length);
            U16(o, (ushort)name.Length); U16(o, (ushort)e.CentralExtra.Length); U16(o, 0); U16(o, 0); U16(o, 0); U32(o, e.ExternalAttributes);
            U32(o, (uint)(e.CentralOffsetOf is int j ? (j < 0 ? dataStart[-j - 1] : local[j]) : local[i]));
            o.Write(name); o.Write(e.CentralExtra);
        }
        long cdEnd = o.Position;
        if (beforeEnd != null) o.Write(beforeEnd);
        long end = o.Position;
        byte[] c = commentBytes ?? Encoding.ASCII.GetBytes(comment);
        U32(o, 0x06054b50); U16(o, diskNumber ?? 0); U16(o, 0); U16(o, entriesOnDisk ?? (ushort)n); U16(o, (ushort)n);
        U32(o, (uint)(cdEnd - cdStart)); U32(o, (uint)cdStart); U16(o, (ushort)c.Length); o.Write(c);
        return (o.ToArray(), new ZipLayout(local, dataStart, central, cdStart, end, o.Length));
    }

    static void U16(Stream s, ushort v) { Span<byte> b = stackalloc byte[2]; BinaryPrimitives.WriteUInt16LittleEndian(b, v); s.Write(b); }
    static void U32(Stream s, uint v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(b, v); s.Write(b); }
    static void U64(Stream s, ulong v) { Span<byte> b = stackalloc byte[8]; BinaryPrimitives.WriteUInt64LittleEndian(b, v); s.Write(b); }
}

/// <summary>CRC-32 (ISO-HDLC, reflected polynomial 0xEDB88320) and its inversion: four bytes that, appended to data, give any CRC.</summary>
static class Crc32
{
    static readonly uint[] table = Enumerable.Range(0, 256).Select(n =>
    {
        uint c = (uint)n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; return c;
    }).ToArray();

    public static uint Compute(ReadOnlySpan<byte> data) => ~Update(0xFFFFFFFFu, data);
    static uint Update(uint c, ReadOnlySpan<byte> data) { foreach (byte b in data) c = table[(c ^ b) & 0xFF] ^ (c >> 8); return c; }

    /// <summary>Four bytes to append to <paramref name="data"/> so that the CRC-32 of the whole equals <paramref name="target"/>.</summary>
    public static byte[] Forge(ReadOnlySpan<byte> data, uint target)
    {
        // Run the register backwards from the wanted final register over four unknown bytes (the classic table inversion).
        uint register = Update(0xFFFFFFFFu, data), wanted = ~target;
        var index = new byte[4]; uint r = wanted;
        for (int k = 3; k >= 0; k--)
        {
            int t = Array.FindIndex(table, v => (v >> 24) == (r >> 24));
            index[k] = (byte)t; r = ((r ^ table[t]) << 8) | 0;
        }
        // Forward pass: choose each byte so that the register reaches the required table index.
        var bytes = new byte[4]; uint c = register;
        for (int k = 0; k < 4; k++) { bytes[k] = (byte)((c ^ index[k]) & 0xFF); c = table[(c ^ bytes[k]) & 0xFF] ^ (c >> 8); }
        if (Compute([.. data, .. bytes]) != target) throw new InvalidOperationException("CRC forging failed.");
        return bytes;
    }
}

/// <summary>
/// A raw DEFLATE (RFC 1951) encoder: fixed-Huffman blocks with literals and distance-1 runs (lengths 3–258), or stored blocks. Small
/// and deterministic; compression ratio is irrelevant except for the bomb fixtures, which are long runs.
/// </summary>
static class Deflate
{
    public static byte[] Encode(ReadOnlySpan<byte> data, DeflateStyle style)
    {
        var w = new BitWriter();
        switch (style)
        {
            case DeflateStyle.Fixed: FixedBlock(w, data, final: true); break;
            case DeflateStyle.TwoBlocks:
                int half = data.Length / 2;
                FixedBlock(w, data[..half], final: false); FixedBlock(w, data[half..], final: true); break;
            case DeflateStyle.Matches: MatchBlock(w, data); break;
            case DeflateStyle.StoredBlocks:
                int first = Math.Min(data.Length, Math.Max(1, data.Length / 3));
                StoredBlock(w, data[..first], final: false); StoredBlock(w, data[first..], final: true); break;
        }
        return w.ToArray();
    }

    static void StoredBlock(BitWriter w, ReadOnlySpan<byte> data, bool final)
    {
        w.Bits(final ? 1u : 0u, 1); w.Bits(0, 2); w.Align();
        w.Byte((byte)(data.Length & 0xFF)); w.Byte((byte)(data.Length >> 8));
        w.Byte((byte)(~data.Length & 0xFF)); w.Byte((byte)((~data.Length >> 8) & 0xFF));
        foreach (byte b in data) w.Byte(b);
    }

    static readonly int[] lengthBase = [3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258];
    static readonly int[] lengthExtra = [0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0];

    static void FixedBlock(BitWriter w, ReadOnlySpan<byte> data, bool final)
    {
        w.Bits(final ? 1u : 0u, 1); w.Bits(1, 2);
        int i = 0;
        while (i < data.Length)
        {
            int run = 0;
            if (i > 0) while (i + run < data.Length && run < 258 && data[i + run] == data[i - 1]) run++;
            if (run >= 3)
            {
                int code = Array.FindLastIndex(lengthBase, b => b <= run);
                if (code == 28 && run != 258) code = 27;
                Symbol(w, 257 + code); w.Bits((uint)(run - lengthBase[code]), lengthExtra[code]);
                w.Huffman(0, 5);                         // distance code 0 = distance 1
                i += run; continue;
            }
            Symbol(w, data[i]); i++;
        }
        Symbol(w, 256);
    }

    static readonly int[] distanceBase = [1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073,
        4097, 6145, 8193, 12289, 16385, 24577];

    /// <summary>One final fixed-Huffman block with greedy LZ77 matches at any distance up to 32,768 (RFC 1951 §3.2.5), for large
    /// repetitive entries.</summary>
    static void MatchBlock(BitWriter w, ReadOnlySpan<byte> data)
    {
        w.Bits(1, 1); w.Bits(1, 2);
        int i = 0;
        while (i < data.Length)
        {
            int bestLength = 0, bestDistance = 0;
            for (int d = 1; d <= Math.Min(i, 32768); d++)
            {
                int n = 0;
                while (i + n < data.Length && n < 258 && data[i + n] == data[i + n - d]) n++;
                if (n > bestLength) { bestLength = n; bestDistance = d; if (n == 258) break; }
            }
            if (bestLength < 3) { Symbol(w, data[i]); i++; continue; }
            int code = Array.FindLastIndex(lengthBase, b => b <= bestLength);
            if (code == 28 && bestLength != 258) code = 27;
            Symbol(w, 257 + code); w.Bits((uint)(bestLength - lengthBase[code]), lengthExtra[code]);
            int dc = Array.FindLastIndex(distanceBase, b => b <= bestDistance);
            w.Huffman((uint)dc, 5); w.Bits((uint)(bestDistance - distanceBase[dc]), dc < 4 ? 0 : dc / 2 - 1);
            i += bestLength;
        }
        Symbol(w, 256);
    }

    static void Symbol(BitWriter w, int s)
    {
        if (s < 144) w.Huffman((uint)(0x30 + s), 8);
        else if (s < 256) w.Huffman((uint)(0x190 + s - 144), 9);
        else if (s < 280) w.Huffman((uint)(s - 256), 7);
        else w.Huffman((uint)(0xC0 + s - 280), 8);
    }

    sealed class BitWriter
    {
        readonly List<byte> bytes = []; uint buffer; int count;
        public void Bits(uint value, int n) { for (int k = 0; k < n; k++) Bit((value >> k) & 1); }
        public void Huffman(uint code, int n) { for (int k = n - 1; k >= 0; k--) Bit((code >> k) & 1); }
        void Bit(uint b) { buffer |= b << count; if (++count == 8) { bytes.Add((byte)buffer); buffer = 0; count = 0; } }
        public void Align() { if (count > 0) { bytes.Add((byte)buffer); buffer = 0; count = 0; } }
        public void Byte(byte b) => bytes.Add(b);
        public byte[] ToArray() { Align(); return [.. bytes]; }
    }
}
