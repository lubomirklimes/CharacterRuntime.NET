using System.Text;
using static CharacterRuntime.Conformance.Canonical;
using Map = System.Collections.Generic.SortedDictionary<string, object?>;

namespace CharacterRuntime.Conformance.Fixtures.Pack;

/// <summary>
/// Archives that different compliant ZIP readers interpret differently (CP §10.1): a second end-of-central-directory reading, the
/// Unicode Path extra field (0x7075) and file types in the external attributes under any made-by host. Every expectation follows from
/// the CP §10.1 rows alone; the comments name the row and, for the rejected inputs, the other reader that sees a different archive.
/// </summary>
public static partial class PackSuite
{
    static readonly byte[] EndSignature = [0x50, 0x4B, 0x05, 0x06];

    /// <summary>An end-of-central-directory record of an empty archive whose central directory is at <paramref name="offset"/> (its own
    /// position), with the given comment length.</summary>
    static byte[] EmptyEndRecord(long offset, int commentLength)
        => [.. EndSignature, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, .. Le32((uint)offset), (byte)commentLength, (byte)(commentLength >> 8)];

    static (byte[] Bytes, ZipLayout Layout) SmallWithComment(byte[] comment) => ZipWriter.Write([
        ManifestEntry(SmallManifest()),
        Z("characters/guide.acs", Char("state-case"), 0, descriptor: 16),
        Z("docs/readme.txt", SmallText, 8, descriptor: 12)], commentBytes: comment);

    static void Ambiguity()
    {
        EndRecords();
        UnicodePaths();
        FileTypes();
    }

    // ================================================================== P02 a single end-record reading (§10.1 row 1)
    static void EndRecords()
    {
        string[] rules = ["CP §10.1"];
        var small = Opened(SmallManifest());
        long p = SmallArchive().Layout.EndRecord;          // the same entries give the same end-record offset for every comment

        // A signature that starts inside the end record (k = 20: on the comment length 0x4B50, the comment starting 05 06; k = 21: on
        // the comment length's high byte 0x50, the comment starting 4B 05 06), followed by the rest of an end record of an empty archive.
        // Readers that take the last signature (Python zipfile) see an empty archive; Info-ZIP fails; libarchive falls back to streaming.
        byte[] Straddling(int k, int commentLength, int fakeCommentLength)
        {
            byte[] fake = EmptyEndRecord(p + k, fakeCommentLength);
            var c = new byte[commentLength];
            fake.AsSpan(22 - k).CopyTo(c);                  // the first 22 - k bytes of the fake record are the real record's last bytes
            return c;
        }
        byte[] at20 = Straddling(20, 0x4B50, 0), at21 = Straddling(21, 0x5000, 0), at20Ends = Straddling(20, 0x4B50, 0x4B50 - 20);
        if (SmallWithComment(at20).Bytes.AsSpan((int)p + 20, 4).IndexOf(EndSignature) != 0 || SmallWithComment(at21).Bytes.AsSpan((int)p + 21, 4).IndexOf(EndSignature) != 0)
            throw new InvalidOperationException("Straddling end signature construction");
        Open("P02-eocd-signature-at-comment-length", "The end signature starts at the comment length (0x4B50, comment 05 06 …): a second end record after the first",
            rules, Archive("pack-eocd-signature-at-comment-length", SmallWithComment(at20).Bytes), Error("archive-structure"));
        Open("P02-eocd-signature-at-comment-length-high-byte", "The end signature starts at the comment length's high byte (0x5000, comment 4B 05 06 …)",
            rules, Archive("pack-eocd-signature-at-comment-length-high-byte", SmallWithComment(at21).Bytes), Error("archive-structure"));
        // The overlapping record's own comment also ends the archive: it is the last signature, so it is the end record (as for Python
        // zipfile); its empty central directory at its own offset leaves every entry unaccounted (row 12).
        Open("P02-eocd-overlapping-record-ends-archive", "An end record overlapping the real one whose comment also ends the archive is the end record: entries unaccounted",
            rules, Archive("pack-eocd-overlapping-record-ends-archive", SmallWithComment(at20Ends).Bytes), Error("archive-structure"));
        // A complete end record of an empty archive as the 22-byte comment: it is the last signature and the last 22 bytes, so it is the
        // end record (Python, libarchive: an empty archive); its empty central directory leaves every entry unaccounted (row 12).
        Open("P02-eocd-complete-record-as-comment", "The comment is a complete end record of an empty archive: it is the end record, entries unaccounted",
            rules, Archive("pack-eocd-complete-record-as-comment", SmallWithComment(EmptyEndRecord(p + 22, 0)).Bytes), Error("archive-structure"));

        // An end record inside an unknown central extra field (before the end record, inside the 65,557-byte window): only the last
        // signature is the end record, even when an earlier one's comment length would also end the archive (every reader that scans
        // backwards finds the last one first).
        byte[] InExtra(bool endsArchive)
        {
            ZipEntry Readme(byte[] extra) => new() { Name = "docs/readme.txt", Data = SmallText, Method = 8, Descriptor = 12, CentralExtra = extra };
            ZipEntry[] Entries(byte[] extra) => [ManifestEntry(SmallManifest()), Z("characters/guide.acs", Char("state-case"), 0, descriptor: 16), Readme(extra)];
            var (_, layout) = ZipWriter.Write(Entries([0xFE, 0xCA, 22, 0, .. new byte[22]]), "small");
            long q = layout.Central[2] + 46 + "docs/readme.txt".Length + 4, size = layout.Length;
            var (bytes, check) = ZipWriter.Write(Entries([0xFE, 0xCA, 22, 0, .. EmptyEndRecord(q, endsArchive ? (int)(size - q - 22) : 0)]), "small");
            if (check.Length != size || bytes.AsSpan((int)q, 4).IndexOf(EndSignature) != 0) throw new InvalidOperationException("End record in extra field construction");
            return bytes;
        }
        Open("P02-eocd-record-in-extra-field-ends-archive", "An end signature in a central extra field whose comment length would also end the archive is not the end record",
            rules, Archive("pack-eocd-record-in-extra-field-ends-archive", InExtra(true)), small);
        Open("P02-eocd-record-in-extra-field", "An end signature in a central extra field whose comment length does not end the archive is ignored",
            rules, Archive("pack-eocd-record-in-extra-field", InExtra(false)), small);

        // Valid comments: no end signature begins after the end record's own signature.
        Open("P02-eocd-comment-partial-signatures", "A comment with 50 4B 05 07, 50 4B 06 05, 05 06 and a final 50 4B 05 cut by the end of the archive is accepted",
            rules, Archive("pack-eocd-comment-partial-signatures", SmallWithComment([0x50, 0x4B, 0x05, 0x07, 0x50, 0x4B, 0x06, 0x05, 0x05, 0x06, 0x50, 0x4B, 0x05]).Bytes), small);
        var swapped = new byte[0x4B50]; swapped.AsSpan().Fill((byte)'x'); swapped[0] = 0x06; swapped[1] = 0x05;
        Open("P02-eocd-comment-length-0x4b50", "A comment of length 0x4B50 starting 06 05 (bytes 50 4B 06 05 at the comment length) is accepted",
            rules, Archive("pack-eocd-comment-length-0x4b50", SmallWithComment(swapped).Bytes), small);
        byte[] longest = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("CharacterPack comment. ", 2900)))[..65535];
        Open("P02-eocd-comment-maximum-length", "A comment of 65,535 bytes: the end record is the first candidate of the 65,557-byte window",
            rules, Archive("pack-eocd-comment-maximum-length", SmallWithComment(longest).Bytes), small);
    }

    // ================================================================== P03 the Unicode Path extra field (§10.1 rows 4 and 10)
    static byte[] UnicodePath(string name, byte[] alias, byte version = 1, uint? crc = null)
    {
        byte[] data = [version, .. Le32(crc ?? Crc32.Compute(Encoding.ASCII.GetBytes(name))), .. alias];
        return [0x75, 0x70, (byte)data.Length, (byte)(data.Length >> 8), .. data];
    }

    static void UnicodePaths()
    {
        string[] rules = ["CP §10.1"];
        const string name = "docs/notes.txt";
        var m = GuideManifest().With("resources", Items(Resource("notes", null, "text/plain", name, Notes)));
        string Pack(string archive, byte[] central, byte[] local, params ZipEntry[] before)
            => Archive(archive, ZipWriter.Write([ManifestEntry(m), Z("characters/guide.acs", Char("state-case"), 8), .. before,
                new ZipEntry { Name = name, Data = Notes, Method = 8, CentralExtra = central, LocalExtra = local }]).Bytes);
        byte[] other = UnicodePath(name, Encoding.ASCII.GetBytes("docs/other.txt"));
        // Every entry with a Unicode Path field is refused, wherever it is and whatever it says (libarchive uses the local field even
        // with version 2; Info-ZIP and 7-Zip the central one when its CRC-32 matches).
        foreach (var (suffix, title, central, local) in new (string, string, byte[], byte[])[]
        {
            ("central-and-local", "An alias docs/other.txt in the central and the local extra field (bsdtar lists docs/other.txt)", other, other),
            ("central-only", "An alias in the central extra field only", other, []),
            ("local-only", "An alias in the local extra field only (bsdtar uses it)", [], other),
            ("same-name", "An alias equal to the entry name byte for byte", UnicodePath(name, Encoding.ASCII.GetBytes(name)), UnicodePath(name, Encoding.ASCII.GetBytes(name))),
            ("traversal", "An alias ../../notes.txt", UnicodePath(name, Encoding.ASCII.GetBytes("../../notes.txt")), UnicodePath(name, Encoding.ASCII.GetBytes("../../notes.txt"))),
            ("alias-of-other-entry", "An alias naming another entry (characters/guide.acs)", UnicodePath(name, Encoding.ASCII.GetBytes("characters/guide.acs")), UnicodePath(name, Encoding.ASCII.GetBytes("characters/guide.acs"))),
            ("conflicting-aliases", "Different aliases in the central (docs/a.txt) and local (docs/b.txt) fields", UnicodePath(name, Encoding.ASCII.GetBytes("docs/a.txt")), UnicodePath(name, Encoding.ASCII.GetBytes("docs/b.txt"))),
            ("version-2", "A field of version 2 with a matching CRC-32 (bsdtar still uses it)", UnicodePath(name, Encoding.ASCII.GetBytes("docs/other.txt"), version: 2), UnicodePath(name, Encoding.ASCII.GetBytes("docs/other.txt"), version: 2)),
            ("crc-mismatch", "A field whose CRC-32 does not match the entry name", UnicodePath(name, Encoding.ASCII.GetBytes("docs/other.txt"), crc: 1), UnicodePath(name, Encoding.ASCII.GetBytes("docs/other.txt"), crc: 1)),
            ("invalid-utf8", "An alias that is not UTF-8 (FF FE)", UnicodePath(name, [0xFF, 0xFE]), UnicodePath(name, [0xFF, 0xFE])),
            ("truncated", "A central Unicode Path block header whose data runs past the extra field", [0x75, 0x70, 0x20, 0x00, 0x01], []),
        })
            Open("P03-upath-" + suffix, title + " (unsupported-archive-feature)", rules, Pack("pack-upath-" + suffix, central, local), Error("unsupported-archive-feature"));
        // Row 4 (central records, all of them) comes before row 5 (names): the Unicode Path field of a later record is reported first.
        Open("P03-upath-before-invalid-path", "A central Unicode Path field on the last record and an invalid name on an earlier one: row 4 before row 5",
            rules, Pack("pack-upath-before-invalid-path", other, [], Z("Docs/Bad.txt", Notes)), Error("unsupported-archive-feature"));
        // Not a Unicode Path field: the id inside another block's data, and the Unicode Comment field 0x6375.
        Open("P03-upath-id-inside-other-field", "The bytes 75 70 inside the data of another extra block are not a Unicode Path field", rules,
            Pack("pack-upath-id-inside-other-field", [0xFE, 0xCA, 0x09, 0x00, 0x75, 0x70, 0x05, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00], []), Opened(m));
        byte[] unicodeComment = [0x75, 0x63, 0x06, 0x00, 0x01, .. Le32(Crc32.Compute([])), (byte)'x'];
        Open("P03-upath-unicode-comment-field-ignored", "The Unicode Comment extra field (0x6375) is ignored like other extra fields", rules,
            Pack("pack-upath-unicode-comment", unicodeComment, unicodeComment), Opened(m));
    }

    // ================================================================== P03 file types under every made-by host (§10.1 row 6)
    static void FileTypes()
    {
        string[] rules = ["CP §10.1"];
        var (_, L) = SmallArchive(); var small = Opened(SmallManifest());
        static ushort Host(int host) => (ushort)(host << 8 | 20);
        // docs/readme.txt (a file entry) with the given made-by and external attributes
        void Type(string suffix, string title, uint attributes, ushort madeBy, object? expected)
            => Open("P03-ftype-" + suffix, title, rules, "pack-small", expected, [U16(L.Central[2] + 4, madeBy), U32(L.Central[2] + 38, attributes)]);
        // symbolic links: ditto (macOS) makes a link for every host, Info-ZIP for hosts 2, 3, 5, 16 and 30, libarchive for host 3
        foreach (var (host, system) in new[] { (2, "OpenVMS"), (5, "Atari ST"), (10, "Windows NTFS"), (16, "BeOS"), (19, "OS X"), (30, "unassigned") })
            Type($"symlink-host-{host}", $"A symbolic link (mode 0120777) under made-by host {host} ({system})", 0xA1FF0000, Host(host), Error("symlink"));
        Type("symlink-with-dos-directory-attribute", "Symbolic-link type and the MS-DOS directory attribute: the link is reported first", 0xA1FF0010, Host(0), Error("symlink"));
        Type("fifo-host-0", "A FIFO (mode 010644) under host 0", 0x11A40000, Host(0), Error("invalid-entry"));
        Type("block-device-host-10", "A block device (mode 060644) under host 10", 0x61A40000, Host(10), Error("invalid-entry"));
        Type("socket-host-19", "A socket (mode 0140755) under host 19", 0xC1ED0000, Host(19), Error("invalid-entry"));
        Type("undefined-type-host-0", "The undefined file type 0xE000 under host 0", 0xE1A40000, Host(0), Error("invalid-entry"));
        Type("directory-type-on-file-host-0", "A directory type (mode 040755) on a file entry under host 0", 0x41ED0000, Host(0), Error("invalid-entry"));
        Type("dos-directory-attribute-on-file-host-0", "The MS-DOS directory attribute (0x10) on a file entry under host 0 (bsdtar makes a directory)", 0x00000010, Host(0), Error("invalid-entry"));
        Type("dos-directory-attribute-on-file-host-3", "The MS-DOS directory attribute on a regular file under host 3", 0x81A40010, UnixMadeBy, Error("invalid-entry"));
        // ordinary writers
        Type("windows-attributes", "Read-only and archive attributes under host 0 (Windows writers) are accepted", 0x00000021, Host(0), small);
        Type("ntfs-host-archive-attribute", "The archive attribute under host 10 is accepted", 0x00000020, Host(10), small);
        Type("python-on-windows-file", "Host 0 with a regular-file mode 0100666 (Python zipfile on Windows) is accepted", 0x81B60000, Host(0), small);
        Type("seven-zip-unix-extension", "Host 0 with a regular-file mode and the 0x8000 Unix-extension flag (7-Zip) is accepted", 0x81A48020, Host(0), small);
        Type("ditto-file", "Host 3, mode 0100644 and low word 0x4000 (ditto) is accepted", 0x81A44000, UnixMadeBy, small);
        Type("os-x-host-regular-file", "A regular file under host 19 is accepted", 0x81A40000, Host(19), small);

        // directory entries written by several hosts and writers
        var m = GuideManifest().With("resources", Items(Resource("notes", null, "text/plain", "docs/notes.txt", Notes)));
        ZipEntry Dir(string name, uint attributes, int host) => new() { Name = name, ExternalAttributes = attributes, VersionMadeBy = Host(host) };
        var (hostsBytes, H) = ZipWriter.Write([ManifestEntry(m),
            new ZipEntry { Name = "characters/guide.acs", Data = Char("state-case"), Method = 8, ExternalAttributes = UnixFile, VersionMadeBy = UnixMadeBy },
            Dir("docs/", 0x00000010, 0),                 // Windows writers
            Dir("images/", 0x41ED0010, 3),               // Info-ZIP, Python on Unix
            Dir("data/", 0x00000010, 10),                // NTFS host
            Dir("audio/", 0x41ED0000, 19),               // OS X host, no DOS attribute
            Dir("media/", 0x41FF0010, 0),                // Python on Windows
            Dir("extra/", 0x41ED4000, 3),                // ditto
            new ZipEntry { Name = "docs/notes.txt", Data = Notes, Method = 8, ExternalAttributes = 0x00000020, VersionMadeBy = Host(0) }]);
        string hosts = Archive("pack-ftype-hosts", hostsBytes);
        Open("P03-ftype-directories-several-hosts", "Directory entries and files from hosts 0, 3, 10 and 19 with their writers' attributes are accepted", rules, hosts, Opened(m));
        Open("P03-ftype-regular-type-on-directory-host-0", "A regular-file type (mode 0100644) on a directory entry under host 0", rules, hosts, Error("invalid-entry"),
            [U32(H.Central[2] + 38, 0x81A40000)]);
    }
}
