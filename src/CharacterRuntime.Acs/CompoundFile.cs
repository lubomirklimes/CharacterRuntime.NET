using System.Buffers.Binary;
using System.Text;

namespace CharacterRuntime.Acs;

/// <summary>One stream that is a direct child of the root storage of a <see cref="CompoundFile"/>.</summary>
/// <param name="Name">Stream name as stored (UTF-16, at most 31 characters).</param>
/// <param name="Length">Stream size in bytes.</param>
/// <param name="EntryIndex">Index of the directory entry (diagnostics).</param>
/// <param name="InMiniStream">True when the stream lives in the root mini stream (size below the mini-stream cutoff).</param>
public sealed record CompoundFileStream(string Name, long Length, int EntryIndex, bool InMiniStream);

/// <summary>Limits of <see cref="CompoundFile"/> (hostile-input bounds; defaults follow the ACS file policy).</summary>
/// <param name="MaxFileBytes">Largest input file.</param>
/// <param name="MaxStreamBytes">Largest single stream that may be read.</param>
/// <param name="MaxDirectoryEntries">Largest number of directory entries.</param>
/// <param name="MaxTotalStreamBytes">Largest sum of the declared sizes of all root streams (aggregate allocation bound).</param>
public sealed record CompoundFileLimits(int MaxFileBytes = AcsReader.MaxFileBytes, int MaxStreamBytes = 64 * 1024 * 1024,
    int MaxDirectoryEntries = 65_536, long MaxTotalStreamBytes = AcsReader.MaxFileBytes);

/// <summary>
/// Bounded, read-only reader of the subset of Microsoft Compound File Binary format ([MS-CFB]) needed to open ACS 1.5 characters:
/// header (versions 3 and 4), DIFAT including chained DIFAT sectors, FAT and mini FAT chains, the root mini stream and the directory, with
/// enumeration and case-insensitive lookup of the streams that are direct children of the root storage. Independent implementation from the
/// published format description (conformance/specifications/ACS15.md §2); no COM, no Windows API, no file-system access.
/// </summary>
/// <remarks>
/// <para>Safety: every sector number is checked against the sector count before use; every chain (DIFAT, FAT, mini FAT, directory, streams)
/// is cycle-checked by length and by sector ownership (a sector may belong to only one structure or stream); stream sizes are checked against
/// the chain length; arithmetic is checked; the input size, single-stream size, directory size and the aggregate of declared stream sizes are
/// bounded by <see cref="CompoundFileLimits"/>. All failures are <see cref="AcsFormatException"/> with code <c>container</c> (structure) or
/// <c>limit</c> (policy), with deterministic messages.</para>
/// <para>Ownership: only entries reached through the root storage's child tree are root streams; entries of nested storages are never
/// returned. Two root streams whose names compare equal under the CFB rule (case-insensitive) make the file ambiguous and are refused.</para>
/// <para>The reader does not decide what the file contains: callers check stream names and signatures (an arbitrary OLE document opens
/// fine but has no ACS streams).</para>
/// </remarks>
public sealed class CompoundFile
{
    const uint MaxRegSect = 0xFFFFFFFA, DifSect = 0xFFFFFFFC, FatSect = 0xFFFFFFFD, EndOfChain = 0xFFFFFFFE, FreeSect = 0xFFFFFFFF, NoStream = 0xFFFFFFFF;
    static ReadOnlySpan<byte> Signature => [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];

    readonly byte[] bytes;
    readonly CompoundFileLimits limits;
    readonly int sectorSize, miniSectorSize, sectorCount;
    readonly uint miniCutoff;
    readonly uint[] fat, miniFat;
    readonly byte[] miniStream;
    readonly Dictionary<string, (CompoundFileStream Stream, uint Start)> streams;

    /// <summary>CFB major version (3: 512-byte sectors, 4: 4,096-byte sectors).</summary>
    public int MajorVersion { get; }
    /// <summary>CFB minor version as stored (0x3E in the observed files).</summary>
    public int MinorVersion { get; }
    public int SectorSize => sectorSize;
    public int MiniSectorSize => miniSectorSize;
    public long MiniStreamCutoff => miniCutoff;
    /// <summary>Number of DIFAT sectors outside the header.</summary>
    public int DifatSectors { get; }
    /// <summary>CLSID of the root storage (reported metadata; not an identification requirement).</summary>
    public Guid RootClsid { get; }
    /// <summary>Root streams in directory order (entry index).</summary>
    public IReadOnlyList<CompoundFileStream> Streams { get; }
    /// <summary>Number of storages below the root (their contents are never exposed).</summary>
    public int NestedStorages { get; }

    /// <summary>True when <paramref name="data"/> starts with the 8-byte compound-file signature.</summary>
    public static bool HasSignature(ReadOnlySpan<byte> data) => data.Length >= 8 && data[..8].SequenceEqual(Signature);

    /// <summary>Parses a compound file held in memory. The array is not copied and must not be modified while the reader is used.</summary>
    public static CompoundFile Open(byte[] data, CompoundFileLimits? limits = null) => new(data ?? throw new ArgumentNullException(nameof(data)), limits ?? new());

    CompoundFile(byte[] data, CompoundFileLimits limits)
    {
        bytes = data; this.limits = limits;
        if (data.Length > limits.MaxFileBytes) throw Limit("Compound file exceeds the file size policy.");
        if (data.Length < 512) throw Error("Truncated compound-file header.");
        if (!HasSignature(data)) throw Error("Missing compound-file signature.");
        var h = data.AsSpan(0, 512);
        MinorVersion = U16(h, 24); MajorVersion = U16(h, 26);
        if (U16(h, 28) != 0xFFFE) throw Error("Unsupported byte order mark.");
        int sectorShift = U16(h, 30), miniShift = U16(h, 32);
        if (MajorVersion == 3 ? sectorShift != 9 : MajorVersion == 4 ? sectorShift != 12 : true)
            throw Error($"Unsupported compound-file version {MajorVersion} with sector shift {sectorShift}.");
        if (miniShift != 6) throw Error($"Unsupported mini sector shift {miniShift}.");
        sectorSize = 1 << sectorShift; miniSectorSize = 1 << miniShift;
        uint directorySectors = U32(h, 40), fatSectors = U32(h, 44), firstDirectory = U32(h, 48);
        miniCutoff = U32(h, 56);
        uint firstMiniFat = U32(h, 60), miniFatSectors = U32(h, 64), firstDifat = U32(h, 68), difatSectors = U32(h, 72);
        if (MajorVersion == 3 && directorySectors != 0) throw Error("Version 3 compound files must not declare a directory sector count.");
        if (miniCutoff != 4096) throw Error($"Unsupported mini-stream cutoff {miniCutoff}.");
        if (data.Length < sectorSize) throw Error("Truncated compound-file header sector.");
        long body = data.Length - sectorSize;
        // A partial final sector is accepted (its missing bytes are never part of a stream that fits the file).
        long count = (body + sectorSize - 1) / sectorSize;
        if (count > MaxRegSect) throw Limit("Too many sectors.");
        sectorCount = (int)count;
        var owner = new int[sectorCount]; // 0 = free, otherwise 1 + owner id
        const int OwnerFat = -1, OwnerDifat = -2, OwnerDirectory = -3, OwnerMiniFat = -4, OwnerMiniStream = -5;
        void Own(uint sector, int id, string what)
        {
            if (sector >= (uint)sectorCount) throw Error($"{what} references sector {sector} outside the file ({sectorCount} sectors).");
            if (owner[sector] == (id == 0 ? int.MinValue : id)) throw Error($"{what} chain is cyclic (sector {sector} repeats).");
            if (owner[sector] != 0) throw Error($"{what} sector {sector} is already used by another structure.");
            owner[sector] = id == 0 ? int.MinValue : id;
        }

        // DIFAT: 109 header entries, then chained DIFAT sectors (last entry of each points to the next).
        if (fatSectors > (uint)sectorCount) throw Error("FAT sector count exceeds the file.");
        if (difatSectors > (uint)sectorCount) throw Error("DIFAT sector count exceeds the file.");
        var fatList = new List<uint>((int)fatSectors);
        for (int i = 0; i < 109 && fatList.Count < fatSectors; i++) fatList.Add(U32(h, 76 + 4 * i));
        for (int i = fatList.Count; i < 109; i++) if (U32(h, 76 + 4 * i) != FreeSect) throw Error("Unused header DIFAT entries must be free.");
        uint difat = firstDifat; int perDifat = sectorSize / 4 - 1;
        int difatSeen = 0;
        while (fatList.Count < fatSectors)
        {
            if (difat == EndOfChain || difat == FreeSect) throw Error("DIFAT chain ends before every FAT sector is listed.");
            if (++difatSeen > difatSectors) throw Error("DIFAT chain is longer than declared (or cyclic).");
            Own(difat, OwnerDifat, "DIFAT");
            var s = Sector(difat);
            for (int i = 0; i < perDifat && fatList.Count < fatSectors; i++) fatList.Add(U32(s, 4 * i));
            difat = U32(s, 4 * perDifat);
        }
        if (difatSeen != difatSectors) throw Error("DIFAT sector count does not match the chain.");
        if (difatSectors == 0 && firstDifat != EndOfChain && firstDifat != FreeSect) throw Error("DIFAT start without DIFAT sectors.");
        DifatSectors = difatSeen;

        // FAT
        int entriesPerSector = sectorSize / 4;
        long fatEntries = (long)fatList.Count * entriesPerSector;
        if (fatEntries < sectorCount) throw Error("FAT does not cover every sector of the file.");
        fat = new uint[sectorCount];
        for (int i = 0; i < fatList.Count; i++)
        {
            uint sector = fatList[i];
            Own(sector, OwnerFat, "FAT");
            var s = Sector(sector);
            for (int j = 0; j < entriesPerSector; j++)
            {
                long at = (long)i * entriesPerSector + j;
                uint value = U32(s, 4 * j);
                if (at < sectorCount) fat[at] = value;
                else if (value != FreeSect) throw Error($"FAT entry {at} beyond the last sector is not free.");
            }
        }
        foreach (uint sector in fatList) if (fat[sector] != FatSect) throw Error($"FAT sector {sector} is not marked as FAT in the FAT.");
        for (int i = 0; i < sectorCount; i++)
            if (owner[i] == OwnerDifat && fat[i] != DifSect) throw Error($"DIFAT sector {i} is not marked as DIFAT in the FAT.");

        // Directory
        var directoryChain = Chain(firstDirectory, OwnerDirectory, "Directory", owner, Own);
        if (directoryChain.Count == 0) throw Error("Empty directory chain.");
        if (MajorVersion == 4 && directorySectors != 0 && directorySectors != directoryChain.Count) throw Error("Directory sector count does not match the chain.");
        long entryCount = (long)directoryChain.Count * (sectorSize / 128);
        if (entryCount > limits.MaxDirectoryEntries) throw Limit("Directory exceeds the entry policy.");
        var directory = new byte[(int)entryCount * 128];
        for (int i = 0; i < directoryChain.Count; i++) Sector(directoryChain[i]).CopyTo(directory.AsSpan(i * sectorSize));
        int entryTotal = (int)entryCount;
        Entry EntryAt(uint i) => ReadEntry(directory.AsSpan((int)i * 128, 128), (int)i);
        var root = EntryAt(0);
        if (root.Type != 5) throw Error("Directory entry 0 is not the root storage.");
        RootClsid = root.Clsid;

        // Mini FAT and mini stream (root stream data)
        var miniFatChain = Chain(firstMiniFat, OwnerMiniFat, "Mini FAT", owner, Own);
        if (miniFatChain.Count != miniFatSectors) throw Error("Mini FAT sector count does not match the chain.");
        miniFat = new uint[miniFatChain.Count * entriesPerSector];
        for (int i = 0; i < miniFatChain.Count; i++)
        {
            var s = Sector(miniFatChain[i]);
            for (int j = 0; j < entriesPerSector; j++) miniFat[i * entriesPerSector + j] = U32(s, 4 * j);
        }
        if (root.Size == 0) miniStream = [];
        else { var chain = Chain(root.Start, OwnerMiniStream, "Mini stream", owner, Own); CheckFits(chain, root.Size, "Mini stream"); miniStream = ReadChain(chain, (int)root.Size); }
        long miniSectors = (root.Size + miniSectorSize - 1) / miniSectorSize;
        var miniOwner = new int[Math.Min(miniFat.Length, (int)Math.Min(miniSectors, int.MaxValue))];

        // Root children: in-order walk of the root's child tree (siblings only; storages are counted, never entered).
        var list = new List<CompoundFileStream>();
        streams = new(StringComparer.OrdinalIgnoreCase);
        var visited = new bool[entryTotal];
        var pending = new Stack<uint>();
        if (root.Child != NoStream) pending.Push(root.Child);
        visited[0] = true;
        int storages = 0; long declared = 0;
        int streamId = 1;
        while (pending.Count > 0)
        {
            uint id = pending.Pop();
            if (id >= (uint)entryTotal) throw Error($"Directory reference {id} outside the directory.");
            if (visited[id]) throw Error($"Directory entry {id} is referenced twice (cyclic or shared tree).");
            visited[id] = true;
            var e = EntryAt(id);
            if (e.Type is not (1 or 2)) throw Error($"Directory entry {id} in the root tree is not a stream or storage.");
            if (e.Left != NoStream) pending.Push(e.Left);
            if (e.Right != NoStream) pending.Push(e.Right);
            if (e.Type == 1) { storages++; continue; } // a nested storage: counted, never entered
            declared += e.Size;
            if (declared > limits.MaxTotalStreamBytes) throw Limit("Declared stream sizes exceed the aggregate policy.");
            bool mini = e.Size > 0 && e.Size < miniCutoff;
            int sid = ++streamId;
            if (mini) MiniChain(e.Start, e.Size, sid, miniOwner, e.Name);
            else if (e.Size == 0) { } // nothing is read for an empty stream; its start sector is not interpreted
            else CheckFits(Chain(e.Start, sid, $"Stream '{e.Name}'", owner, Own), e.Size, $"Stream '{e.Name}'");
            var stream = new CompoundFileStream(e.Name, e.Size, (int)id, mini);
            if (!streams.TryAdd(Normalize(e.Name), (stream, e.Start))) throw Error($"Ambiguous root stream name '{e.Name}'.");
            list.Add(stream);
        }
        list.Sort((a, b) => a.EntryIndex.CompareTo(b.EntryIndex));
        Streams = list.AsReadOnly(); NestedStorages = storages;
    }

    /// <summary>The root stream named <paramref name="name"/> (compared case-insensitively, as CFB does), or null.</summary>
    public CompoundFileStream? Find(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return streams.TryGetValue(Normalize(name), out var s) ? s.Stream : null;
    }

    /// <summary>Copies the content of a root stream (bounded by the stream policy; chains were validated when the file was opened).</summary>
    public byte[] Read(CompoundFileStream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!streams.TryGetValue(Normalize(stream.Name), out var known) || !ReferenceEquals(known.Stream, stream)) throw new ArgumentException("Stream does not belong to this file.", nameof(stream));
        int length = (int)stream.Length;
        if (length == 0) return [];
        var result = new byte[length];
        if (stream.InMiniStream)
        {
            uint s = known.Start; int at = 0;
            while (at < length)
            {
                int n = Math.Min(miniSectorSize, length - at);
                miniStream.AsSpan((int)s * miniSectorSize, n).CopyTo(result.AsSpan(at));
                at += n; s = miniFat[s];
            }
        }
        else
        {
            uint s = known.Start; int at = 0;
            while (at < length)
            {
                int n = Math.Min(sectorSize, length - at);
                bytes.AsSpan(checked((int)((s + 1L) * sectorSize)), n).CopyTo(result.AsSpan(at));
                at += n; s = fat[s];
            }
        }
        return result;
    }

    /// <summary>Reads the root stream <paramref name="name"/>, or returns null when it does not exist.</summary>
    public byte[]? ReadStream(string name) => Find(name) is { } s ? Read(s) : null;

    static string Normalize(string name) => name.ToUpperInvariant();

    ReadOnlySpan<byte> Sector(uint sector)
    {
        long start = (sector + 1L) * sectorSize;
        if (sector >= (uint)sectorCount || start >= bytes.Length) throw Error($"Sector {sector} is outside the file.");
        int length = (int)Math.Min(sectorSize, bytes.Length - start);
        if (length < sectorSize) throw Error($"Sector {sector} is truncated.");
        return bytes.AsSpan((int)start, sectorSize);
    }

    delegate void OwnSector(uint sector, int id, string what);
    List<uint> Chain(uint start, int id, string what, int[] owner, OwnSector own)
    {
        var chain = new List<uint>();
        uint s = start;
        while (s != EndOfChain)
        {
            if (s > MaxRegSect || s >= (uint)sectorCount) throw Error($"{what} chain references invalid sector 0x{s:X8}.");
            if (chain.Count >= sectorCount) throw Error($"{what} chain is cyclic.");
            own(s, id, what);
            chain.Add(s);
            s = fat[s];
        }
        return chain;
    }

    void CheckFits(List<uint> chain, long size, string what)
    {
        if ((long)chain.Count * sectorSize < size || (long)(chain.Count - 1) * sectorSize >= size)
            throw Error($"{what} size {size} does not match its {chain.Count}-sector chain.");
        long last = size - (long)(chain.Count - 1) * sectorSize;
        if ((chain[^1] + 1L) * sectorSize + last > bytes.Length) throw Error($"{what} extends past the end of the file.");
        for (int i = 0; i < chain.Count - 1; i++) if ((chain[i] + 2L) * sectorSize > bytes.Length) throw Error($"{what} sector {chain[i]} is truncated.");
    }

    void MiniChain(uint start, long size, int id, int[] owner, string name)
    {
        if (size == 0) return;
        long needed = (size + miniSectorSize - 1) / miniSectorSize, remaining = size;
        uint s = start; long n = 0;
        while (s != EndOfChain)
        {
            if (s >= (uint)miniFat.Length || s >= (uint)owner.Length) throw Error($"Stream '{name}' mini chain references invalid mini sector 0x{s:X8}.");
            if (++n > needed) throw Error($"Stream '{name}' mini chain is longer than its size (or cyclic).");
            if (owner[s] != 0) throw Error($"Stream '{name}' mini sector {s} is already used by another stream.");
            owner[s] = id;
            int used = (int)Math.Min(miniSectorSize, remaining);
            if ((long)s * miniSectorSize + used > miniStream.Length) throw Error($"Stream '{name}' extends past the mini stream.");
            remaining -= used;
            s = miniFat[s];
        }
        if (n != needed) throw Error($"Stream '{name}' size {size} does not match its {n}-sector mini chain.");
    }

    byte[] ReadChain(List<uint> chain, int length)
    {
        var result = new byte[length]; int at = 0;
        foreach (uint s in chain)
        {
            int n = Math.Min(sectorSize, length - at);
            bytes.AsSpan(checked((int)((s + 1L) * sectorSize)), n).CopyTo(result.AsSpan(at)); at += n;
        }
        return result;
    }

    readonly record struct Entry(string Name, byte Type, uint Left, uint Right, uint Child, Guid Clsid, uint Start, long Size);
    Entry ReadEntry(ReadOnlySpan<byte> e, int index)
    {
        byte type = e[66];
        if (type == 0) return new("", 0, NoStream, NoStream, NoStream, Guid.Empty, 0, 0);
        if (type is not (1 or 2 or 5)) throw Error($"Directory entry {index} has unsupported type {type}.");
        int nameBytes = U16(e, 64);
        if (nameBytes < 2 || nameBytes > 64 || (nameBytes & 1) != 0) throw Error($"Directory entry {index} has an invalid name length {nameBytes}.");
        if (U16(e, nameBytes - 2) != 0) throw Error($"Directory entry {index} name is not terminated.");
        string name;
        try { name = new UnicodeEncoding(false, false, true).GetString(e[..(nameBytes - 2)]); }
        catch (DecoderFallbackException) { throw Error($"Directory entry {index} name is not valid UTF-16."); }
        if (name.Length == 0 && type != 5) throw Error($"Directory entry {index} has an empty name.");
        uint left = U32(e, 68), right = U32(e, 72), child = U32(e, 76);
        var clsid = new Guid(e.Slice(80, 16));
        uint start = U32(e, 116);
        ulong size = BinaryPrimitives.ReadUInt64LittleEndian(e[120..]);
        if (MajorVersion == 3) size &= 0xFFFFFFFF; // version 3 readers ignore the high 32 bits ([MS-CFB] 2.6.3)
        if (size > (ulong)limits.MaxStreamBytes) throw Limit(type == 5 ? "Root mini stream exceeds the stream policy." : $"Stream '{name}' exceeds the stream policy.");
        return new(name, type, left, right, child, clsid, start, (long)size);
    }

    static ushort U16(ReadOnlySpan<byte> s, int at) => BinaryPrimitives.ReadUInt16LittleEndian(s[at..]);
    static uint U32(ReadOnlySpan<byte> s, int at) => BinaryPrimitives.ReadUInt32LittleEndian(s[at..]);
    static AcsFormatException Error(string message) => new("container", message);
    static AcsFormatException Limit(string message) => new("limit", message);
}
