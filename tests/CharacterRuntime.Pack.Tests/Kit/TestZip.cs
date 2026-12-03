using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace CharacterRuntime.Pack.Tests.Kit;

/// <summary>A deterministic, test-only ZIP writer able to produce every legal layout of the CharacterPack profile and the illegal ones the
/// profile refuses (CharacterPack.md §10.1). It writes local headers, data, optional data descriptors, the central directory and the end
/// record; <see cref="TestZipLayout"/> gives the offsets of every structure so that a test can patch single fields afterwards.</summary>
internal sealed class TestZip
{
    internal sealed class Item
    {
        public Item(string name, byte[] data, bool deflate = true) { Name = name; Data = data; Deflate = deflate; }
        public string Name { get; set; }
        /// <summary>Raw name bytes (overrides <see cref="Name"/>), for non-ASCII names.</summary>
        public byte[]? NameBytes { get; set; }
        public byte[] Data { get; set; }
        public bool Deflate { get; set; }
        /// <summary>Raw compressed bytes (method 8) instead of compressing <see cref="Data"/>; CRC and sizes still describe <see cref="Data"/>.</summary>
        public byte[]? Compressed { get; set; }
        /// <summary>0 (none), 12, 16 or 24 (ZIP64 form): a data descriptor after the data, with flag bit 3.</summary>
        public int Descriptor { get; set; }
        /// <summary>With a descriptor: write 0 for the local CRC-32 and sizes (the streaming form).</summary>
        public bool ZeroLocalFields { get; set; } = true;
        public ushort ExtraFlags { get; set; }
        public ushort VersionNeeded { get; set; } = 20;
        public ushort VersionMadeBy { get; set; } = 20;
        public uint ExternalAttributes { get; set; }
        public byte[] LocalExtra { get; set; } = [];
        public byte[] CentralExtra { get; set; } = [];
        public byte[] CentralComment { get; set; } = [];
        /// <summary>Bytes written after this entry's range (a gap or hidden data).</summary>
        public byte[] After { get; set; } = [];
        public byte[] RawName => NameBytes ?? Encoding.ASCII.GetBytes(Name);
    }

    public List<Item> Items { get; } = [];
    public byte[] Prefix { get; set; } = [];
    public byte[] Comment { get; set; } = [];
    public byte[] Trailing { get; set; } = [];
    /// <summary>Bytes between the central directory and the end record (for example a ZIP64 locator).</summary>
    public byte[] BeforeEnd { get; set; } = [];

    public TestZip Add(string name, byte[] data, bool deflate = true, Action<Item>? configure = null)
    {
        var item = new Item(name, data, deflate);
        configure?.Invoke(item);
        Items.Add(item);
        return this;
    }

    public static byte[] Deflate(byte[] data, CompressionLevel level = CompressionLevel.Optimal)
    {
        var output = new MemoryStream();
        using (var z = new DeflateStream(output, level, leaveOpen: true)) z.Write(data);
        var bytes = output.ToArray();
        // .NET writes nothing for empty input; a complete stream is one empty final fixed block.
        return bytes.Length == 0 ? [0x03, 0x00] : bytes;
    }

    public TestZipLayout Build()
    {
        var s = new MemoryStream();
        var w = new BinaryWriter(s);
        w.Write(Prefix);
        var local = new List<int>();
        var central = new List<int>();
        var compressedSizes = new List<int>();
        foreach (var item in Items)
        {
            byte[] stored = item.Deflate ? item.Compressed ?? Deflate(item.Data) : item.Data;
            compressedSizes.Add(stored.Length);
            uint crc = Crc32.Compute(item.Data);
            ushort flags = (ushort)(item.ExtraFlags | (item.Descriptor != 0 ? 8 : 0));
            bool zero = item.Descriptor != 0 && item.ZeroLocalFields;
            local.Add((int)s.Position);
            w.Write(0x04034b50u); w.Write(item.VersionNeeded); w.Write(flags); w.Write((ushort)(item.Deflate ? 8 : 0));
            w.Write((ushort)0); w.Write((ushort)0x21);
            w.Write(zero ? 0u : crc); w.Write(zero ? 0u : (uint)stored.Length); w.Write(zero ? 0u : (uint)item.Data.Length);
            w.Write((ushort)item.RawName.Length); w.Write((ushort)item.LocalExtra.Length); w.Write(item.RawName); w.Write(item.LocalExtra);
            w.Write(stored);
            switch (item.Descriptor)
            {
                case 16: w.Write(0x08074b50u); w.Write(crc); w.Write((uint)stored.Length); w.Write((uint)item.Data.Length); break;
                case 12: w.Write(crc); w.Write((uint)stored.Length); w.Write((uint)item.Data.Length); break;
                case 24: w.Write(0x08074b50u); w.Write(crc); w.Write((ulong)stored.Length); w.Write((ulong)item.Data.Length); break;
            }
            w.Write(item.After);
        }
        int centralStart = (int)s.Position;
        for (int i = 0; i < Items.Count; i++)
        {
            var item = Items[i];
            central.Add((int)s.Position);
            ushort flags = (ushort)(item.ExtraFlags | (item.Descriptor != 0 ? 8 : 0));
            w.Write(0x02014b50u); w.Write(item.VersionMadeBy); w.Write(item.VersionNeeded); w.Write(flags); w.Write((ushort)(item.Deflate ? 8 : 0));
            w.Write((ushort)0); w.Write((ushort)0x21);
            w.Write(Crc32.Compute(item.Data)); w.Write((uint)compressedSizes[i]); w.Write((uint)item.Data.Length);
            w.Write((ushort)item.RawName.Length); w.Write((ushort)item.CentralExtra.Length); w.Write((ushort)item.CentralComment.Length);
            w.Write((ushort)0); w.Write((ushort)0); w.Write(item.ExternalAttributes); w.Write((uint)local[i]);
            w.Write(item.RawName); w.Write(item.CentralExtra); w.Write(item.CentralComment);
        }
        int centralSize = (int)s.Position - centralStart;
        w.Write(BeforeEnd);
        int end = (int)s.Position;
        w.Write(0x06054b50u); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)Items.Count); w.Write((ushort)Items.Count);
        w.Write((uint)centralSize); w.Write((uint)centralStart); w.Write((ushort)Comment.Length); w.Write(Comment);
        w.Write(Trailing);
        w.Flush();
        return new TestZipLayout(s.ToArray(), local.ToArray(), central.ToArray(), centralStart, end);
    }
}

/// <summary>The bytes of a <see cref="TestZip"/> and where its structures are.</summary>
internal sealed class TestZipLayout(byte[] bytes, int[] local, int[] central, int centralStart, int end)
{
    public byte[] Bytes { get; } = bytes;
    public int[] Local { get; } = local;
    public int[] Central { get; } = central;
    public int CentralStart { get; } = centralStart;
    public int End { get; } = end;
    public TestZipLayout U16(int offset, int value) { BinaryPrimitives.WriteUInt16LittleEndian(Bytes.AsSpan(offset), (ushort)value); return this; }
    public TestZipLayout U32(int offset, uint value) { BinaryPrimitives.WriteUInt32LittleEndian(Bytes.AsSpan(offset), value); return this; }
    public ushort ReadU16(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(Bytes.AsSpan(offset));
    public uint ReadU32(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(offset));
    // Field offsets inside the records.
    public const int CentralMadeBy = 4, CentralNeeded = 6, CentralFlags = 8, CentralMethod = 10, CentralCrc = 16, CentralCompressed = 20,
        CentralUncompressed = 24, CentralDiskStart = 34, CentralExternal = 38, CentralLocalOffset = 42, CentralName = 46;
    public const int LocalFlags = 6, LocalMethod = 8, LocalCrc = 14, LocalCompressed = 18, LocalUncompressed = 22, LocalName = 30;
    public const int EndDisk = 4, EndCentralDisk = 6, EndOnDisk = 8, EndTotal = 10, EndCentralSize = 12, EndCentralOffset = 16;
}
