using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace CharacterRuntime.Pack;

/// <summary>One archive entry that passed every check of CharacterPack.md §10.1.</summary>
internal sealed class ZipEntry
{
    public required string Name { get; init; }
    public required int Index { get; init; }
    public bool IsDirectory { get; init; }
    public ushort Method { get; init; }
    public ushort Flags { get; init; }
    public uint Crc { get; init; }
    public long CompressedSize { get; init; }
    public long UncompressedSize { get; init; }
    public long LocalOffset { get; init; }
    /// <summary>Offset of the first compressed byte (after the local header, name and local extra field).</summary>
    public long DataOffset { get; set; }
    /// <summary>End of the entry's range: its data plus its data descriptor.</summary>
    public long End { get; set; }
    /// <summary>12 or 16 for an entry with a data descriptor (flag bit 3), else 0.</summary>
    public int DescriptorLength { get; set; }
    internal ushort VersionMadeBy { get; init; }
    internal ushort VersionNeeded { get; init; }
    internal uint ExternalAttributes { get; init; }
    internal required byte[] NameBytes { get; init; }
    internal required byte[] Extra { get; init; }
    internal bool HasDescriptor => (Flags & 8) != 0;
    public override string ToString() => Name;
}

/// <summary>The verified central directory of an archive.</summary>
internal sealed class ZipDirectory(ZipEntry[] entries, long centralDirectoryOffset, long centralDirectorySize)
{
    /// <summary>Entries in central-directory order.</summary>
    public ZipEntry[] Entries { get; } = entries;
    public long CentralDirectoryOffset { get; } = centralDirectoryOffset;
    public long CentralDirectorySize { get; } = centralDirectorySize;
    readonly Dictionary<string, ZipEntry> byName = entries.ToDictionary(e => e.Name, StringComparer.Ordinal);
    public ZipEntry? Find(string name) => byName.GetValueOrDefault(name);
}

/// <summary>The restricted ZIP profile of CharacterPack.md §10.1: the end record, the central directory and every local header and data
/// descriptor, checked in the order of the section's table; the first violated check is the result. Nothing is inflated here.</summary>
internal static class ZipReader
{
    const uint EndSignature = 0x06054b50, CentralSignature = 0x02014b50, LocalSignature = 0x04034b50, DescriptorSignature = 0x08074b50,
        Zip64LocatorSignature = 0x07064b50;
    const int EndLength = 22, CentralLength = 46, LocalLength = 30, MaxEndSearch = EndLength + 0xFFFF;
    /// <summary>General-purpose flag bits of encryption: 0 (encrypted), 6 (strong encryption), 13 (encrypted central directory).</summary>
    const ushort EncryptionFlags = 1 | 1 << 6 | 1 << 13;
    const ushort Zip64ExtraId = 0x0001, UnicodePathExtraId = 0x7075;

    sealed class Failure(PackDiagnostic diagnostic) : Exception(diagnostic.Message) { public PackDiagnostic Diagnostic { get; } = diagnostic; }
    static Failure Fail(string code, string path, string message) => new(PackDiagnostic.Create(code, path, message));
    static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);

    public static ZipDirectory? Read(PackInput input, PackLimits limits, out PackDiagnostic? error)
    {
        try { error = null; return Read(input, limits); }
        catch (Failure failure) { error = failure.Diagnostic; return null; }
    }

    static ZipDirectory Read(PackInput input, PackLimits limits)
    {
        long size = input.Length;
        // Row 1: size; the end record is the highest signature in the last 65,557 bytes, and its comment must end the archive exactly.
        if (size > limits.MaxPackageBytes) throw Fail(PackCodes.SizeLimit, "", $"The archive has {Text(size)} bytes; the limit is {Text(limits.MaxPackageBytes)}.");
        if (size < EndLength) throw Fail(PackCodes.ArchiveStructure, "", "The archive is too small to hold an end-of-central-directory record.");
        int tailLength = (int)Math.Min(size, MaxEndSearch);
        long tailStart = size - tailLength;
        byte[] tail = input.ReadArray(tailStart, tailLength);
        int found = tail.AsSpan().LastIndexOf((ReadOnlySpan<byte>)[0x50, 0x4B, 0x05, 0x06]);
        if (found < 0) throw Fail(PackCodes.ArchiveStructure, "", "No end-of-central-directory record in the last 65,557 bytes.");
        if (found + EndLength > tailLength) throw Fail(PackCodes.ArchiveStructure, "", "The last end-of-central-directory signature is not followed by a complete end record.");
        if (found + EndLength + U16(tail, found + 20) != tailLength)
            throw Fail(PackCodes.ArchiveStructure, "", "The end record's comment does not end the archive exactly (trailing data or a second end record).");
        long end = tailStart + found;
        ushort disk = U16(tail, found + 4), centralDisk = U16(tail, found + 6), onDisk = U16(tail, found + 8), total = U16(tail, found + 10);
        uint centralSize = U32(tail, found + 12), centralOffset = U32(tail, found + 16);

        // Row 2: no ZIP64, single disk, consistent counts, central directory directly before the end record.
        if (onDisk == 0xFFFF || total == 0xFFFF || centralSize == 0xFFFFFFFF || centralOffset == 0xFFFFFFFF)
            throw Fail(PackCodes.UnsupportedArchiveFeature, "", "ZIP64 end-of-central-directory values are not supported.");
        // The locator is looked for unconditionally (DECISIONS §L.5): other readers follow it even when the classic central directory
        // also ends at the end record (a ZIP64 record and locator hidden in the last central record's comment).
        if (end >= 20)
        {
            Span<byte> locator = stackalloc byte[4];
            input.Read(end - 20, locator);
            if (BinaryPrimitives.ReadUInt32LittleEndian(locator) == Zip64LocatorSignature)
                throw Fail(PackCodes.UnsupportedArchiveFeature, "", "A ZIP64 end-of-central-directory locator is present; ZIP64 is not supported.");
        }
        if (disk != 0 || centralDisk != 0) throw Fail(PackCodes.UnsupportedArchiveFeature, "", "Multi-disk archives are not supported.");
        if (onDisk != total) throw Fail(PackCodes.ArchiveStructure, "", "The end record's two entry counts differ.");
        if ((long)centralOffset + centralSize != end) throw Fail(PackCodes.ArchiveStructure, "", "The central directory does not end exactly at the end record.");

        // The central records must fill the central directory exactly.
        var records = new List<Central>(total);
        long position = centralOffset;
        var header = new byte[CentralLength];
        for (int i = 0; i < total; i++)
        {
            if (position + CentralLength > end) throw Fail(PackCodes.ArchiveStructure, "", "The central directory is shorter than its records.");
            input.Read(position, header);
            if (U32(header, 0) != CentralSignature) throw Fail(PackCodes.ArchiveStructure, "", $"Central record {Text(i)} has no central-directory signature.");
            int nameLength = U16(header, 28), extraLength = U16(header, 30), commentLength = U16(header, 32);
            long next = position + CentralLength + nameLength + extraLength + commentLength;
            if (next > end) throw Fail(PackCodes.ArchiveStructure, "", $"Central record {Text(i)} extends past the central directory.");
            byte[] name = input.ReadArray(position + CentralLength, nameLength);
            byte[] extra = input.ReadArray(position + CentralLength + nameLength, extraLength);
            records.Add(new Central(i, U16(header, 4), U16(header, 6), U16(header, 8), U16(header, 10), U32(header, 16), U32(header, 20),
                U32(header, 24), U16(header, 34), U32(header, 38), U32(header, 42), name, extra));
            position = next;
        }
        if (position != end) throw Fail(PackCodes.ArchiveStructure, "", "The central directory size disagrees with its records.");
        // Row 2 (single disk): every entry starts on disk 0.
        foreach (var r in records)
            if (r.DiskStart != 0) throw Fail(PackCodes.UnsupportedArchiveFeature, r.DisplayName, "The entry starts on another disk (multi-disk archives are not supported).");

        // Row 3: entry count (the records above are bounded by the central directory size, at most 65,535 of them).
        if (total > limits.MaxEntries) throw Fail(PackCodes.EntryLimit, "", $"The archive has {Text(total)} entries; the limit is {Text(limits.MaxEntries)}.");

        // Row 4: per central record features.
        foreach (var r in records)
        {
            string path = r.DisplayName;
            if (r.VersionNeeded > 20) throw Fail(PackCodes.UnsupportedArchiveFeature, path, $"Version needed to extract {Text(r.VersionNeeded)} is above 20.");
            if ((r.Flags & EncryptionFlags) != 0) throw Fail(PackCodes.UnsupportedArchiveFeature, path, "The entry is encrypted.");
            if (r.Method is not (0 or 8)) throw Fail(PackCodes.UnsupportedArchiveFeature, path, $"Compression method {Text(r.Method)} is not supported (only 0 stored and 8 deflate).");
            if (r.Method == 0 && r.CompressedSize != r.UncompressedSize) throw Fail(PackCodes.UnsupportedArchiveFeature, path, "A stored entry's compressed and uncompressed sizes differ.");
            if (HasExtra(r.Extra, Zip64ExtraId)) throw Fail(PackCodes.UnsupportedArchiveFeature, path, "The entry has a ZIP64 extra field.");
            if (HasExtra(r.Extra, UnicodePathExtraId)) throw Fail(PackCodes.UnsupportedArchiveFeature, path, "The entry has a Unicode Path extra field (0x7075).");
        }
        // Row 5: names.
        foreach (var r in records)
        {
            if (!r.IsAscii) throw Fail(PackCodes.InvalidPath, r.DisplayName, "The entry name is not ASCII.");
            string name = r.DisplayName;
            bool valid = name.EndsWith('/') ? PackPaths.IsValid(name[..^1]) && r.UncompressedSize == 0 && r.CompressedSize == 0 : PackPaths.IsValid(name);
            if (!valid) throw Fail(PackCodes.InvalidPath, name, name.EndsWith('/') ? "The directory entry is not a valid path followed by '/' with both sizes 0." : "The entry name is not a valid path (CharacterPack.md §6.1).");
        }
        // Row 6: file types in the high 4 bits of the external attributes, whatever the made-by host; the MS-DOS directory attribute.
        foreach (var r in records)
        {
            uint type = r.ExternalAttributes >> 28 & 0xF;
            bool directory = r.DisplayName.EndsWith('/');
            if (type == 0xA) throw Fail(PackCodes.Symlink, r.DisplayName, "The entry is a symbolic link.");
            if (type is not (0 or 8 or 4)) throw Fail(PackCodes.InvalidEntry, r.DisplayName, $"The entry's file type 0x{type << 12:X4} is not a regular file or directory.");
            if (type == 4 && !directory || type == 8 && directory)
                throw Fail(PackCodes.InvalidEntry, r.DisplayName, "The entry's file type disagrees with its name (directories end with '/').");
            if (!directory && (r.ExternalAttributes & 0x10) != 0)
                throw Fail(PackCodes.InvalidEntry, r.DisplayName, "The file entry has the MS-DOS directory attribute.");
        }
        // Row 7: duplicates.
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in records) if (!names.Add(r.DisplayName)) throw Fail(PackCodes.DuplicateEntry, r.DisplayName, "Two central records have this name.");
        // Row 8: sizes.
        long sum = 0;
        foreach (var r in records)
        {
            if (r.UncompressedSize > limits.MaxEntryBytes) throw Fail(PackCodes.SizeLimit, r.DisplayName, $"The entry's uncompressed size {Text(r.UncompressedSize)} exceeds the limit {Text(limits.MaxEntryBytes)}.");
            sum += r.UncompressedSize;
            if (sum > limits.MaxTotalBytes) throw Fail(PackCodes.SizeLimit, r.DisplayName, $"The total uncompressed size exceeds the limit {Text(limits.MaxTotalBytes)}.");
        }
        // Row 9: no path is both a file and a directory.
        var directories = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in records)
        {
            string name = r.DisplayName.TrimEnd('/');
            if (r.DisplayName.EndsWith('/')) directories.Add(name);
            for (int slash = name.IndexOf('/'); slash >= 0; slash = name.IndexOf('/', slash + 1)) directories.Add(name[..slash]);
        }
        foreach (var r in records)
            if (!r.DisplayName.EndsWith('/') && directories.Contains(r.DisplayName))
                throw Fail(PackCodes.PathCollision, r.DisplayName, "The name is both a file and a directory.");

        // Row 10: local headers.
        var entries = new ZipEntry[records.Count];
        var local = new byte[LocalLength];
        foreach (var r in records)
        {
            string path = r.DisplayName;
            // The local header (fixed part, name and extra field) lies before the central directory: at an offset in the central
            // directory, the end record or past the archive there is no local header, whatever bytes are found (row 10, not row 12).
            if ((long)r.LocalOffset + LocalLength > centralOffset)
                throw Fail(PackCodes.ArchiveStructure, path, "No local header at the central record's offset (it is not before the central directory).");
            input.Read(r.LocalOffset, local);
            if (U32(local, 0) != LocalSignature) throw Fail(PackCodes.ArchiveStructure, path, "No local header at the central record's offset.");
            ushort flags = U16(local, 6), method = U16(local, 8);
            uint crc = U32(local, 14), compressed = U32(local, 18), uncompressed = U32(local, 22);
            int nameLength = U16(local, 26), extraLength = U16(local, 28);
            if (flags != r.Flags || method != r.Method) throw Fail(PackCodes.ArchiveStructure, path, "The local header's flags or method differ from the central record.");
            long data = r.LocalOffset + LocalLength + nameLength + extraLength;
            if (data > centralOffset)
                throw Fail(PackCodes.ArchiveStructure, path, "The local header's name and extra field run into the central directory.");
            // Data or a descriptor running into the central directory or past the archive is found by rows 11 and 12.
            if (nameLength != r.Name.Length
                || !input.ReadArray(r.LocalOffset + LocalLength, nameLength).AsSpan().SequenceEqual(r.Name))
                throw Fail(PackCodes.ArchiveStructure, path, "The local header's name differs from the central record.");
            bool descriptor = (r.Flags & 8) != 0;
            static bool Agrees(uint local, uint central, bool descriptor) => local == central || descriptor && local == 0;
            if (!Agrees(crc, r.Crc, descriptor) || !Agrees(compressed, r.CompressedSize, descriptor) || !Agrees(uncompressed, r.UncompressedSize, descriptor))
                throw Fail(PackCodes.ArchiveStructure, path, "The local header's CRC-32 or sizes differ from the central record.");
            // DECISIONS §L.1: a ZIP64 extra field in the local header is refused like one in the central record.
            byte[] localExtra = input.ReadArray(r.LocalOffset + LocalLength + nameLength, extraLength);
            if (HasExtra(localExtra, Zip64ExtraId))
                throw Fail(PackCodes.UnsupportedArchiveFeature, path, "The local header has a ZIP64 extra field.");
            if (HasExtra(localExtra, UnicodePathExtraId))
                throw Fail(PackCodes.UnsupportedArchiveFeature, path, "The local header has a Unicode Path extra field (0x7075).");
            entries[r.Index] = new ZipEntry
            {
                Name = path, Index = r.Index, IsDirectory = path.EndsWith('/'), Method = r.Method, Flags = r.Flags, Crc = r.Crc,
                CompressedSize = r.CompressedSize, UncompressedSize = r.UncompressedSize, LocalOffset = r.LocalOffset, DataOffset = data,
                End = data + r.CompressedSize, VersionMadeBy = r.VersionMadeBy, VersionNeeded = r.VersionNeeded,
                ExternalAttributes = r.ExternalAttributes, NameBytes = r.Name, Extra = r.Extra,
            };
        }

        // Row 11: data descriptors: the 16- or 12-byte form whose fields match and whose end is where the next range begins.
        var sorted = entries.OrderBy(e => e.LocalOffset).ThenBy(e => e.Index).ToArray();
        var descriptorBytes = new byte[16];
        for (int k = 0; k < sorted.Length; k++)
        {
            var e = sorted[k];
            if (!e.HasDescriptor) continue;
            long next = k + 1 < sorted.Length ? sorted[k + 1].LocalOffset : centralOffset;
            long dataEnd = e.DataOffset + e.CompressedSize;
            bool Matches(int length)
            {
                if (dataEnd + length != next || dataEnd + length > size) return false;
                var d = descriptorBytes.AsSpan(0, length);
                input.Read(dataEnd, d);
                int fields = length == 16 ? 4 : 0;
                if (length == 16 && BinaryPrimitives.ReadUInt32LittleEndian(d) != DescriptorSignature) return false;
                return BinaryPrimitives.ReadUInt32LittleEndian(d[fields..]) == e.Crc && BinaryPrimitives.ReadUInt32LittleEndian(d[(fields + 4)..]) == e.CompressedSize
                    && BinaryPrimitives.ReadUInt32LittleEndian(d[(fields + 8)..]) == e.UncompressedSize;
            }
            bool sixteen = Matches(16), twelve = Matches(12);
            if (sixteen == twelve)
                throw Fail(PackCodes.ArchiveStructure, e.Name, sixteen ? "The data descriptor is ambiguous." : "No 12- or 16-byte data descriptor matches the central record and ends where the next range begins.");
            e.DescriptorLength = sixteen ? 16 : 12;
            e.End = dataEnd + e.DescriptorLength;
        }

        // Row 12: the entry ranges tile the bytes before the central directory exactly.
        long expected = 0;
        foreach (var e in sorted)
        {
            if (e.LocalOffset < expected) throw Fail(PackCodes.OverlappingEntries, e.Name, "The entry's range overlaps the previous entry.");
            if (e.LocalOffset > expected) throw Fail(PackCodes.ArchiveStructure, e.Name, expected == 0 ? "Data precedes the first local header." : "Unaccounted bytes precede the entry (a gap).");
            expected = e.End;
        }
        if (expected > centralOffset) throw Fail(PackCodes.OverlappingEntries, sorted[^1].Name, "The last entry's range overlaps the central directory.");
        if (expected < centralOffset) throw Fail(PackCodes.ArchiveStructure, "", "Unaccounted bytes precede the central directory.");
        return new ZipDirectory(entries, centralOffset, centralSize);
    }

    /// <summary>Whether an extra field has a block with this id: blocks of a 2-byte id and a 2-byte size from byte 0; a block header that
    /// fits counts even when its data runs past the field.</summary>
    static bool HasExtra(byte[] extra, ushort wanted)
    {
        int p = 0;
        while (p + 4 <= extra.Length)
        {
            ushort id = U16(extra, p), length = U16(extra, p + 2);
            if (id == wanted) return true;
            p += 4 + length;
        }
        return false;
    }

    static ushort U16(byte[] b, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(offset));
    static uint U32(byte[] b, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(offset));

    sealed record Central(int Index, ushort VersionMadeBy, ushort VersionNeeded, ushort Flags, ushort Method, uint Crc, uint CompressedSize,
        uint UncompressedSize, ushort DiskStart, uint ExternalAttributes, uint LocalOffset, byte[] Name, byte[] Extra)
    {
        public bool IsAscii { get; } = Name.All(b => b is >= 0x20 and < 0x7F);
        /// <summary>The name as text: ASCII as is; other bytes decoded as UTF-8 with U+FFFD for invalid sequences (diagnostics only).</summary>
        public string DisplayName { get; } = Encoding.UTF8.GetString(Name);
    }
}
