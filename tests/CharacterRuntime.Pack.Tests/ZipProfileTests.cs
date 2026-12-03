using System.Buffers.Binary;
using System.Text;
using CharacterRuntime.Pack.Tests.Kit;
using Xunit;
using L = CharacterRuntime.Pack.Tests.Kit.TestZipLayout;

namespace CharacterRuntime.Pack.Tests;

/// <summary>The restricted ZIP profile of CharacterPack.md §10.1: every row, the order of the rows, and the accepted variants.</summary>
public sealed class ZipProfileTests
{
    static PackDiagnostic? Error(byte[] bytes, PackOptions? options = null) => CharacterPack.Open(bytes, options).Error;
    static string? Code(byte[] bytes, PackOptions? options = null) => Error(bytes, options)?.Code;

    /// <summary>The minimal package as a ZIP to change: entry 0 the manifest, entry 1 the character.</summary>
    static TestZip Zip(Action<TestZip>? configure = null)
    {
        var zip = TestPack.Minimal().ToZip();
        configure?.Invoke(zip);
        return zip;
    }

    static L Layout(Action<TestZip>? configure = null) => Zip(configure).Build();

    // ------------------------------------------------------------------ accepted variants

    [Fact]
    public void TheMinimalPackageOpens() => Assert.Null(Error(Layout().Bytes));

    [Theory]
    [InlineData(12, true)]
    [InlineData(16, true)]
    [InlineData(12, false)]
    [InlineData(16, false)]
    public void DataDescriptorsOfBothFormsAreAccepted(int descriptor, bool zeroLocal)
    {
        var bytes = Layout(z => { foreach (var i in z.Items) { i.Descriptor = descriptor; i.ZeroLocalFields = zeroLocal; } }).Bytes;
        using var pack = CharacterPack.Open(bytes).Pack;
        Assert.NotNull(pack);
        Assert.True(pack.OpenCharacter("robot").Succeeded);
    }

    [Fact]
    public void StoredEntriesCommentsExtraFieldsAndDirectoriesAreAccepted()
    {
        var bytes = Layout(z =>
        {
            z.Comment = "a comment PK\x03\x04"u8.ToArray();
            foreach (var i in z.Items) { i.Deflate = false; i.LocalExtra = [0x55, 0x54, 1, 0, 7]; i.CentralExtra = [0x75, 0x78, 0, 0]; i.CentralComment = "c"u8.ToArray(); }
            z.Add("characters/", [], deflate: false, i => { i.VersionMadeBy = 0x0314; i.ExternalAttributes = 0x41ED0010; });
            z.Items[1].VersionMadeBy = 0x0314; z.Items[1].ExternalAttributes = 0x81A40000;
        }).Bytes;
        var result = CharacterPack.Open(bytes);
        Assert.True(result.Succeeded, result.Error?.ToString());
        Assert.True(result.Pack!.OpenCharacter("robot").Succeeded);
    }

    [Fact]
    public void DirectoryEntriesMustHaveBothSizesZero()
    {
        // A deflated empty stream (03 00) has compressed size 2: other tools see the bytes, so a directory entry must not carry any.
        Assert.Equal("invalid-path", Code(Layout(z => z.Add("characters/", [], deflate: true)).Bytes));
        // Thousands of empty stored blocks inflate to nothing and hide 10 KB inside a "directory".
        byte[] filler = [.. Enumerable.Repeat<byte[]>([0x00, 0x00, 0x00, 0xFF, 0xFF], 2000).SelectMany(b => b), 0x03, 0x00];
        var error = Error(Layout(z => z.Add("characters/", [], deflate: true, i => i.Compressed = filler)).Bytes);
        Assert.Equal("invalid-path", error?.Code);
        Assert.Equal("characters/", error?.Path);
        Assert.Null(Error(Layout(z => z.Add("characters/", [], deflate: false)).Bytes));
    }

    [Fact]
    public void TheEndRecordIsFoundBehindTheLongestComment()
    {
        var comment = new byte[65535];
        Array.Fill(comment, (byte)'x');
        Assert.Null(Error(Layout(z => z.Comment = comment).Bytes));
    }

    // ------------------------------------------------------------------ row 1: the end record

    [Fact]
    public void ArchivesTooSmallOrWithoutAnEndRecordAreRefused()
    {
        Assert.Equal("archive-structure", Code([]));
        Assert.Equal("archive-structure", Code(new byte[21]));
        Assert.Equal("archive-structure", Code(new byte[100]));
        var bytes = Layout().Bytes;
        Assert.Equal("archive-structure", Code(bytes[..^1]));
        Assert.Equal("archive-structure", Code(bytes[..^22]));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(22)]
    [InlineData(1000)]
    public void TrailingBytesAfterTheEndRecordAreRefused(int count)
        => Assert.Equal("archive-structure", Code(Layout(z => z.Trailing = new byte[count]).Bytes));

    [Fact]
    public void ACommentLongerThanTheRestOfTheArchiveSaysIsRefused()
    {
        var l = Layout(z => z.Comment = "abc"u8.ToArray());
        l.U16(l.End + 20, 4);
        Assert.Equal("archive-structure", Code(l.Bytes));
    }

    [Fact]
    public void ACommentContainingTheEndSignatureIsRefused()
    {
        var e = Error(Layout(z => z.Comment = [.. "x"u8, 0x50, 0x4B, 0x05, 0x06, .. "yz"u8]).Bytes);
        Assert.Equal("archive-structure", e?.Code);
        Assert.Contains("end record", e!.Message);
    }

    [Fact]
    public void TheLastEndSignatureIsTheEndRecord()
    {
        // A signature on the comment length (0x4B50, the comment starting 05 06) is the last one: a second end record whose own
        // comment length does not end the archive.
        var straddling = new byte[0x4B50]; straddling[0] = 0x05; straddling[1] = 0x06;
        Assert.Equal("archive-structure", Code(Layout(z => z.Comment = straddling).Bytes));
        // The comment is a complete end record of an empty archive at its own offset: it is the end record, and the entries before it
        // are unaccounted bytes.
        var plain = Layout(z => z.Comment = new byte[22]);
        var bytes = plain.Bytes;
        int q = plain.End + 22;
        byte[] fake = [0x50, 0x4B, 0x05, 0x06, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        BinaryPrimitives.WriteUInt32LittleEndian(fake.AsSpan(16), (uint)q);
        fake.CopyTo(bytes, q);
        Assert.Equal("archive-structure", Code(bytes));
        // Partial signatures in the comment, and one cut by the end of the archive, are not end records.
        Assert.Null(Code(Layout(z => z.Comment = [0x50, 0x4B, 0x05, 0x07, 0x05, 0x06, 0x50, 0x4B, 0x05]).Bytes));
    }

    // ------------------------------------------------------------------ row 2: ZIP64, disks, counts, position

    [Theory]
    [InlineData(L.EndOnDisk, 0xFFFF)]
    [InlineData(L.EndTotal, 0xFFFF)]
    public void Zip64CountsAreUnsupported(int field, int value)
    {
        var l = Layout(); l.U16(l.End + field, value);
        Assert.Equal("unsupported-archive-feature", Code(l.Bytes));
    }

    [Theory]
    [InlineData(L.EndCentralSize)]
    [InlineData(L.EndCentralOffset)]
    public void Zip64SizesAndOffsetsAreUnsupported(int field)
    {
        var l = Layout(); l.U32(l.End + field, 0xFFFFFFFF);
        Assert.Equal("unsupported-archive-feature", Code(l.Bytes));
    }

    [Fact]
    public void AZip64LocatorBeforeTheEndRecordIsUnsupported()
    {
        byte[] locator = [0x50, 0x4B, 0x06, 0x07, .. new byte[16]];
        Assert.Equal("unsupported-archive-feature", Code(Layout(z => z.BeforeEnd = locator).Bytes));
        // The same bytes without the locator signature are just bytes between the central directory and the end record.
        Assert.Equal("archive-structure", Code(Layout(z => z.BeforeEnd = new byte[20]).Bytes));
    }

    [Fact]
    public void AZip64LocatorInsideTheLastCentralCommentIsUnsupported()
    {
        // DECISIONS §L.5. The last central record's comment holds a second central directory (only the character), a ZIP64 end record
        // naming it and a locator naming that record. The classic directory still ends exactly at the end record, but ZIP64 readers
        // follow the locator and see another set of entries.
        var plain = Layout();
        int central = plain.End;                                   // where the comment starts: the classic directory ends there
        byte[] alternate = plain.Bytes[plain.Central[1]..plain.End];
        var z64 = new byte[56];
        BinaryPrimitives.WriteUInt32LittleEndian(z64, 0x06064b50);
        BinaryPrimitives.WriteUInt64LittleEndian(z64.AsSpan(4), 44);
        BinaryPrimitives.WriteUInt16LittleEndian(z64.AsSpan(12), 45);
        BinaryPrimitives.WriteUInt16LittleEndian(z64.AsSpan(14), 45);
        BinaryPrimitives.WriteUInt64LittleEndian(z64.AsSpan(24), 1);
        BinaryPrimitives.WriteUInt64LittleEndian(z64.AsSpan(32), 1);
        BinaryPrimitives.WriteUInt64LittleEndian(z64.AsSpan(40), (ulong)alternate.Length);
        BinaryPrimitives.WriteUInt64LittleEndian(z64.AsSpan(48), (ulong)central);
        var locator = new byte[20];
        BinaryPrimitives.WriteUInt32LittleEndian(locator, 0x07064b50);
        BinaryPrimitives.WriteUInt64LittleEndian(locator.AsSpan(8), (ulong)(central + alternate.Length));
        BinaryPrimitives.WriteUInt32LittleEndian(locator.AsSpan(16), 1);
        byte[] comment = [.. alternate, .. z64, .. locator];
        var l = Layout(z => z.Items[1].CentralComment = comment);
        Assert.Equal(central, l.End - comment.Length);
        Assert.Equal(locator, l.Bytes[(l.End - 20)..l.End]);
        var error = Error(l.Bytes);
        Assert.Equal("unsupported-archive-feature", error?.Code);
        Assert.Contains("locator", error!.Message);
        // The same comment without the locator signature is just a comment.
        comment[^20] = 0;
        Assert.Null(Error(Layout(z => z.Items[1].CentralComment = comment).Bytes));
    }

    [Theory]
    [InlineData(L.EndDisk)]
    [InlineData(L.EndCentralDisk)]
    public void MultiDiskArchivesAreUnsupported(int field)
    {
        var l = Layout(); l.U16(l.End + field, 1);
        Assert.Equal("unsupported-archive-feature", Code(l.Bytes));
    }

    [Fact]
    public void DifferentEntryCountsAreRefused()
    {
        var l = Layout(); l.U16(l.End + L.EndOnDisk, 1);
        Assert.Equal("archive-structure", Code(l.Bytes));
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(1, 0)]
    [InlineData(0, -1)]
    [InlineData(0, 1)]
    public void ACentralDirectoryNotEndingAtTheEndRecordIsRefused(int offsetDelta, int sizeDelta)
    {
        var l = Layout();
        l.U32(l.End + L.EndCentralOffset, (uint)(l.CentralStart + offsetDelta));
        l.U32(l.End + L.EndCentralSize, (uint)(l.End - l.CentralStart + sizeDelta));
        Assert.Equal("archive-structure", Code(l.Bytes));
    }

    [Fact]
    public void TheCentralDirectoryMustHoldExactlyItsRecords()
    {
        // Counts claiming more records than the central directory holds, or fewer.
        var l = Layout(); l.U16(l.End + L.EndOnDisk, 3); l.U16(l.End + L.EndTotal, 3);
        Assert.Equal("archive-structure", Code(l.Bytes));
        l = Layout(); l.U16(l.End + L.EndOnDisk, 1); l.U16(l.End + L.EndTotal, 1);
        Assert.Equal("archive-structure", Code(l.Bytes));
        l = Layout(); l.U32(l.Central[1], 0x02014b51);
        Assert.Equal("archive-structure", Code(l.Bytes));
        // A record whose variable fields run past the central directory.
        l = Layout(); l.U16(l.Central[1] + 32, 2000);
        Assert.Equal("archive-structure", Code(l.Bytes));
    }

    // ------------------------------------------------------------------ row 3: entry count

    [Fact]
    public void MoreEntriesThanTheLimitAreRefused()
    {
        var bytes = Layout().Bytes;
        Assert.Equal("entry-limit", Code(bytes, new PackOptions { Limits = new PackLimits { MaxEntries = 1 } }));
        Assert.Null(Code(bytes, new PackOptions { Limits = new PackLimits { MaxEntries = 2 } }));
    }

    [Fact]
    public void AnArchiveLargerThanThePackageLimitIsRefused()
    {
        var bytes = Layout().Bytes;
        Assert.Equal("size-limit", Code(bytes, new PackOptions { Limits = new PackLimits { MaxPackageBytes = bytes.Length - 1 } }));
        Assert.Null(Code(bytes, new PackOptions { Limits = new PackLimits { MaxPackageBytes = bytes.Length } }));
    }

    // ------------------------------------------------------------------ row 4: each record

    [Theory]
    [InlineData(21)]
    [InlineData(45)]
    [InlineData(63)]
    public void VersionsNeededAbove20AreUnsupported(int version)
        => Assert.Equal("unsupported-archive-feature", Code(Layout(z => z.Items[1].VersionNeeded = (ushort)version).Bytes));

    [Theory]
    [InlineData(10)]
    [InlineData(0)]
    public void VersionsNeededUpTo20AreAccepted(int version)
        => Assert.Null(Code(Layout(z => z.Items[1].VersionNeeded = (ushort)version).Bytes));

    [Theory]
    [InlineData(0x0001)]
    [InlineData(0x0040)]
    [InlineData(0x2000)]
    [InlineData(0x0041)]
    public void EncryptedEntriesAreUnsupported(int flags)
        => Assert.Equal("unsupported-archive-feature", Code(Layout(z => z.Items[1].ExtraFlags = (ushort)flags).Bytes));

    [Theory]
    [InlineData(0x0002)]
    [InlineData(0x0004)]
    [InlineData(0x0800)]
    public void OtherFlagsAreAccepted(int flags)
        => Assert.Null(Code(Layout(z => z.Items[1].ExtraFlags = (ushort)flags).Bytes));

    [Theory]
    [InlineData(1)]
    [InlineData(9)]
    [InlineData(12)]
    [InlineData(14)]
    [InlineData(93)]
    [InlineData(99)]
    public void CompressionMethodsOtherThanStoredAndDeflateAreUnsupported(int method)
    {
        var l = Layout();
        l.U16(l.Central[1] + L.CentralMethod, method);
        l.U16(l.Local[1] + L.LocalMethod, method);
        Assert.Equal("unsupported-archive-feature", Code(l.Bytes));
    }

    [Fact]
    public void StoredEntriesWithDifferentSizesAreUnsupported()
    {
        var l = Layout(z => z.Items[1].Deflate = false);
        l.U32(l.Central[1] + L.CentralUncompressed, l.ReadU32(l.Central[1] + L.CentralUncompressed) + 1);
        Assert.Equal("unsupported-archive-feature", Code(l.Bytes));
    }

    [Fact]
    public void EntriesStartingOnAnotherDiskAreUnsupported()
    {
        var l = Layout(); l.U16(l.Central[1] + L.CentralDiskStart, 1);
        Assert.Equal("unsupported-archive-feature", Code(l.Bytes));
    }

    [Fact]
    public void Zip64ExtraFieldsAreUnsupported()
    {
        Assert.Equal("unsupported-archive-feature", Code(Layout(z => z.Items[1].CentralExtra = [0x01, 0x00, 0x08, 0x00, .. new byte[8]]).Bytes));
        Assert.Equal("unsupported-archive-feature", Code(Layout(z => z.Items[1].CentralExtra = [0x55, 0x54, 0x01, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00]).Bytes));
        // An extra field whose data happens to contain 01 00 is not a ZIP64 field.
        Assert.Null(Code(Layout(z => z.Items[1].CentralExtra = [0x55, 0x54, 0x04, 0x00, 0x01, 0x00, 0x01, 0x00]).Bytes));
    }

    static readonly byte[] UnicodePath = [0x75, 0x70, 0x0A, 0x00, 0x01, 0, 0, 0, 0, (byte)'a', (byte)'.', (byte)'a', (byte)'c', (byte)'s'];

    [Fact]
    public void UnicodePathExtraFieldsAreUnsupported()
    {
        var central = Error(Layout(z => z.Items[1].CentralExtra = UnicodePath).Bytes);
        Assert.Equal("unsupported-archive-feature", central?.Code);
        Assert.Equal("characters/robot.acs", central?.Path);
        Assert.Contains("Unicode Path", central!.Message);
        var local = Error(Layout(z => z.Items[1].LocalExtra = UnicodePath).Bytes);
        Assert.Equal("unsupported-archive-feature", local?.Code);
        Assert.Contains("local header", local!.Message);
        // A block header whose data runs past the field still counts; the id inside another block's data and 0x6375 do not.
        Assert.Equal("unsupported-archive-feature", Code(Layout(z => z.Items[1].CentralExtra = [0x75, 0x70, 0x20, 0x00, 0x01]).Bytes));
        Assert.Null(Code(Layout(z => z.Items[1].CentralExtra = [0x55, 0x54, 0x04, 0x00, 0x75, 0x70, 0x00, 0x00]).Bytes));
        Assert.Null(Code(Layout(z => z.Items[1].CentralExtra = [0x75, 0x63, 0x05, 0x00, 0x01, 0, 0, 0, 0]).Bytes));
        // Row 4 comes before row 5: a Unicode Path field on a later record is reported before an invalid name on an earlier one.
        Assert.Equal("unsupported-archive-feature", Code(Layout(z => { z.Items[0].Name = "Bad.json"; z.Items[1].CentralExtra = UnicodePath; }).Bytes));
    }

    // ------------------------------------------------------------------ rows 5–7: names, file types, duplicates

    [Theory]
    [InlineData("Characters/robot.acs")]
    [InlineData("characters/../robot.acs")]
    [InlineData("./robot.acs")]
    [InlineData("/robot.acs")]
    [InlineData("characters//robot.acs")]
    [InlineData("characters\\robot.acs")]
    [InlineData("characters/robot.acs/")]
    [InlineData("con.acs")]
    [InlineData("lpt1")]
    [InlineData("robot .acs")]
    [InlineData("robot.")]
    [InlineData(".robot")]
    [InlineData("a/b/c/d/e/f/g/h/i")]
    public void InvalidNamesAreRefused(string name)
    {
        var e = Error(Layout(z => z.Items[1].Name = name).Bytes);
        Assert.Equal("invalid-path", e?.Code);
    }

    [Fact]
    public void NonAsciiNamesAreRefusedAndReportedReadably()
    {
        var e = Error(Layout(z => z.Items[1].NameBytes = Encoding.UTF8.GetBytes("characters/röbot.acs")).Bytes);
        Assert.Equal("invalid-path", e?.Code);
        Assert.Equal("characters/röbot.acs", e!.Path);
        Assert.Equal("invalid-path", Code(Layout(z => z.Items[1].NameBytes = [0x61, 0xFF, 0x62]).Bytes));
        Assert.Equal("invalid-path", Code(Layout(z => z.Items[1].NameBytes = [0x61, 0x00, 0x62]).Bytes));
    }

    [Fact]
    public void DirectoryEntriesMustBeAValidPathWithSizeZero()
    {
        Assert.Equal("invalid-path", Code(Layout(z => z.Add("characters/", [1], deflate: false)).Bytes));
        Assert.Equal("invalid-path", Code(Layout(z => z.Add("Characters/", [], deflate: false)).Bytes));
        Assert.Equal("invalid-path", Code(Layout(z => z.Add("/", [], deflate: false)).Bytes));
    }

    [Theory]
    [InlineData(0xA1FFu)]
    [InlineData(0xA000u)]
    public void SymbolicLinksAreRefused(uint mode)
        => Assert.Equal("symlink", Code(Layout(z => { z.Items[1].VersionMadeBy = 0x031E; z.Items[1].ExternalAttributes = mode << 16; }).Bytes));

    [Theory]
    [InlineData(0x1000u)]
    [InlineData(0x2000u)]
    [InlineData(0x6000u)]
    [InlineData(0xC000u)]
    public void SpecialFilesAreInvalidEntries(uint mode)
        => Assert.Equal("invalid-entry", Code(Layout(z => { z.Items[1].VersionMadeBy = 0x0314; z.Items[1].ExternalAttributes = mode << 16; }).Bytes));

    [Fact]
    public void UnixTypesMustAgreeWithTheName()
    {
        Assert.Equal("invalid-entry", Code(Layout(z => { z.Items[1].VersionMadeBy = 0x0314; z.Items[1].ExternalAttributes = 0x41ED0000; }).Bytes));
        Assert.Equal("invalid-entry", Code(Layout(z => z.Add("characters/", [], false, i => { i.VersionMadeBy = 0x0314; i.ExternalAttributes = 0x81A40000; })).Bytes));
    }

    [Theory]
    [InlineData(0x0014)]   // MS-DOS
    [InlineData(0x0A14)]   // Windows NTFS
    [InlineData(0x1314)]   // OS X
    [InlineData(0x1E14)]   // unassigned
    public void FileTypesAreReadUnderEveryHost(int madeBy)
    {
        Assert.Equal("symlink", Code(Layout(z => { z.Items[1].VersionMadeBy = (ushort)madeBy; z.Items[1].ExternalAttributes = 0xA1FF0000; }).Bytes));
        Assert.Equal("invalid-entry", Code(Layout(z => { z.Items[1].VersionMadeBy = (ushort)madeBy; z.Items[1].ExternalAttributes = 0x11A40000; }).Bytes));
        Assert.Equal("invalid-entry", Code(Layout(z => { z.Items[1].VersionMadeBy = (ushort)madeBy; z.Items[1].ExternalAttributes = 0x41ED0000; }).Bytes));
    }

    [Fact]
    public void TheMsDosDirectoryAttributeIsOnlyAllowedOnDirectories()
    {
        Assert.Equal("invalid-entry", Code(Layout(z => { z.Items[1].VersionMadeBy = 0x0014; z.Items[1].ExternalAttributes = 0x10; }).Bytes));
        Assert.Equal("invalid-entry", Code(Layout(z => { z.Items[1].VersionMadeBy = 0x0314; z.Items[1].ExternalAttributes = 0x81A40010; }).Bytes));
        // A symbolic link with the directory attribute is reported as a link.
        Assert.Equal("symlink", Code(Layout(z => { z.Items[1].VersionMadeBy = 0x0014; z.Items[1].ExternalAttributes = 0xA1FF0010; }).Bytes));
        Assert.Null(Code(Layout(z => z.Add("characters/", [], false, i => { i.VersionMadeBy = 0x0014; i.ExternalAttributes = 0x10; })).Bytes));
    }

    [Theory]
    [InlineData(0x0014, 0x00000021u)]   // Windows: read-only and archive
    [InlineData(0x0A14, 0x00000020u)]   // NTFS host: archive
    [InlineData(0x0014, 0x81B60000u)]   // Python zipfile on Windows
    [InlineData(0x0014, 0x81A48020u)]   // 7-Zip Unix extension
    [InlineData(0x0314, 0x81A44000u)]   // ditto
    public void WindowsAndOtherWriterAttributesAreAccepted(int madeBy, uint attributes)
        => Assert.Null(Code(Layout(z => { z.Items[1].VersionMadeBy = (ushort)madeBy; z.Items[1].ExternalAttributes = attributes; }).Bytes));

    [Fact]
    public void DuplicateNamesAreRefused()
    {
        var e = Error(Layout(z => z.Add("characters/robot.acs", TestPack.Acs)).Bytes);
        Assert.Equal("duplicate-entry", e?.Code);
        Assert.Equal("characters/robot.acs", e!.Path);
    }

    // ------------------------------------------------------------------ row 8–9: sizes, collisions

    [Fact]
    public void EntryAndTotalSizesAreLimited()
    {
        var bytes = Layout().Bytes;
        long acs = TestPack.Acs.Length;
        Assert.Equal("size-limit", Code(bytes, new PackOptions { Limits = new PackLimits { MaxEntryBytes = acs - 1 } }));
        Assert.Null(Code(bytes, new PackOptions { Limits = new PackLimits { MaxEntryBytes = acs } }));
        long total = acs + TestPack.Minimal().ManifestJson().Length;
        Assert.Equal("size-limit", Code(bytes, new PackOptions { Limits = new PackLimits { MaxTotalBytes = total - 1 } }));
        Assert.Null(Code(bytes, new PackOptions { Limits = new PackLimits { MaxTotalBytes = total } }));
    }

    [Fact]
    public void DeclaredSizesAreCheckedBeforeAnythingIsInflated()
    {
        // A central record declaring 4 GiB − 1 bytes: refused by the size limit without reading the data.
        var l = Layout(z => z.Items[1].Descriptor = 16);
        l.U32(l.Central[1] + L.CentralUncompressed, 0xFFFFFFFE);
        Assert.Equal("size-limit", Code(l.Bytes));
    }

    [Fact]
    public void ANameThatIsBothAFileAndADirectoryIsRefused()
    {
        Assert.Equal("path-collision", Code(Layout(z => z.Add("characters", [1])).Bytes));
        Assert.Equal("path-collision", Code(Layout(z => z.Add("characters/robot.acs/x", [1])).Bytes));
        Assert.Equal("path-collision", Code(Layout(z => { z.Add("res/a", [1]); z.Add("res/a/", [], false); }).Bytes));
    }

    // ------------------------------------------------------------------ row 10: local headers

    [Fact]
    public void LocalHeadersMustAgreeWithTheCentralRecords()
    {
        var l = Layout(); l.U32(l.Local[1], 0x04034b51);
        Assert.Equal("archive-structure", Code(l.Bytes));
        l = Layout(); l.U16(l.Local[1] + L.LocalFlags, 2);
        Assert.Equal("archive-structure", Code(l.Bytes));
        l = Layout(); l.U16(l.Local[1] + L.LocalMethod, 0);
        Assert.Equal("archive-structure", Code(l.Bytes));
        l = Layout(); l.Bytes[l.Local[1] + L.LocalName] ^= 1;
        Assert.Equal("archive-structure", Code(l.Bytes));
        l = Layout(); l.U16(l.Local[1] + 26, l.ReadU16(l.Local[1] + 26) - 1);
        Assert.Equal("archive-structure", Code(l.Bytes));
        foreach (int field in new[] { L.LocalCrc, L.LocalCompressed, L.LocalUncompressed })
        {
            l = Layout(); l.U32(l.Local[1] + field, l.ReadU32(l.Local[1] + field) ^ 1);
            Assert.Equal("archive-structure", Code(l.Bytes));
            l = Layout(); l.U32(l.Local[1] + field, 0);
            Assert.Equal("archive-structure", Code(l.Bytes));
        }
    }

    [Fact]
    public void UnderADescriptorEachLocalFieldIsZeroOrEqual()
    {
        foreach (int field in new[] { L.LocalCrc, L.LocalCompressed, L.LocalUncompressed })
        {
            // One field zero, the others equal: accepted.
            var l = Layout(z => { z.Items[1].Descriptor = 16; z.Items[1].ZeroLocalFields = false; });
            l.U32(l.Local[1] + field, 0);
            Assert.Null(Code(l.Bytes));
            // A field neither zero nor equal: refused.
            l = Layout(z => z.Items[1].Descriptor = 16);
            l.U32(l.Local[1] + field, 7);
            Assert.Equal("archive-structure", Code(l.Bytes));
        }
    }

    [Fact]
    public void LocalHeadersMustLieBeforeTheCentralDirectory()
    {
        // CharacterPack.md §10.1 row 10: at an offset inside the central directory or the end record, or past the archive, there is no
        // local header (archive-structure), whatever bytes are there; row 12 (overlapping-entries) is never reached.
        foreach (var at in new Func<L, long>[] { z => z.CentralStart, z => z.CentralStart + 4, z => z.Central[1], z => z.End,
            z => z.CentralStart - 10, z => z.Bytes.Length - 10, z => z.Bytes.Length, _ => 0xFFFFFF00, _ => 0xFFFFFFFF })
        {
            var m = Layout(); m.U32(m.Central[1] + L.CentralLocalOffset, (uint)at(m));
            Assert.Equal("archive-structure", Code(m.Bytes));
        }
        // A local name and extra field running into the central directory.
        var l = Layout(); l.U16(l.Local[1] + 28, 0xFFFF);
        Assert.Equal("archive-structure", Code(l.Bytes));
    }

    [Fact]
    public void DataRunningIntoTheCentralDirectoryIsFoundByRows11And12()
    {
        // Under flag bit 3, data running past the archive's end or into the central directory: no descriptor ends there (row 11).
        var l = Layout(z => z.Items[1].Descriptor = 16);
        l.U32(l.Central[1] + L.CentralCompressed, (uint)l.Bytes.Length);
        Assert.Equal("archive-structure", Code(l.Bytes));
        l = Layout(z => z.Items[1].Descriptor = 16);
        l.U32(l.Central[1] + L.CentralCompressed, l.ReadU32(l.Central[1] + L.CentralCompressed) + 17);
        Assert.Equal("archive-structure", Code(l.Bytes));
        // Without a descriptor the range overlaps the central directory (row 12).
        l = Layout();
        l.U32(l.Local[1] + L.LocalCompressed, 0x7FFFFF00); l.U32(l.Central[1] + L.CentralCompressed, 0x7FFFFF00);
        Assert.Equal("overlapping-entries", Code(l.Bytes));
    }

    [Fact]
    public void ALocalHeaderInsideACentralRecordCommentIsNotALocalHeader()
    {
        // The character's local header and data are copied into the last central record's comment and its record points there: other
        // tools that do not check the ranges read the entry from inside the central directory.
        var plain = Layout();
        byte[] local = plain.Bytes[plain.Local[1]..plain.CentralStart];
        var l = Layout(z => z.Items[1].CentralComment = local);
        int comment = l.Central[1] + L.CentralName + "characters/robot.acs".Length;
        Assert.Equal(local, l.Bytes[comment..(comment + local.Length)]);
        l.U32(l.Central[1] + L.CentralLocalOffset, (uint)comment);
        var error = Error(l.Bytes);
        Assert.Equal("archive-structure", error?.Code);
        Assert.Equal("characters/robot.acs", error?.Path);
    }

    [Fact]
    public void AZip64ExtraFieldInALocalHeaderIsRefused()
    {
        // DECISIONS §L.1: header ID 1, 16 bytes: the uncompressed and compressed sizes as 64-bit values (ZIP64 readers use them).
        byte[] zip64 = new byte[20];
        BinaryPrimitives.WriteUInt16LittleEndian(zip64, 1);
        BinaryPrimitives.WriteUInt16LittleEndian(zip64.AsSpan(2), 16);
        var error = Error(Layout(z => z.Items[1].LocalExtra = zip64).Bytes);
        Assert.Equal("unsupported-archive-feature", error?.Code);
        Assert.Equal("characters/robot.acs", error?.Path);
        // After another extra field too.
        Assert.Equal("unsupported-archive-feature", Code(Layout(z => z.Items[1].LocalExtra = [0x55, 0x54, 1, 0, 7, .. zip64]).Bytes));
        Assert.Null(Error(Layout(z => z.Items[1].LocalExtra = [0x55, 0x54, 1, 0, 7]).Bytes));
    }

    // ------------------------------------------------------------------ row 11: data descriptors

    [Fact]
    public void ADescriptorMustMatchAndEndWhereTheNextRangeBegins()
    {
        // 24-byte ZIP64 descriptors are neither form.
        Assert.Equal("archive-structure", Code(Layout(z => z.Items[1].Descriptor = 24).Bytes));
        Assert.Equal("archive-structure", Code(Layout(z => z.Items[0].Descriptor = 24).Bytes));
        // A descriptor followed by extra bytes.
        Assert.Equal("archive-structure", Code(Layout(z => { z.Items[1].Descriptor = 12; z.Items[1].After = [0]; }).Bytes));
        Assert.Equal("archive-structure", Code(Layout(z => { z.Items[0].Descriptor = 16; z.Items[0].After = [0, 0, 0, 0]; }).Bytes));
        // Flag 3 without any descriptor.
        Assert.Equal("archive-structure", Code(Layout(z => z.Items[1].ExtraFlags = 8).Bytes));
        foreach (int form in new[] { 12, 16 })
            for (int field = 0; field < 3; field++)
            {
                var l = Layout(z => z.Items[1].Descriptor = form);
                int at = l.CentralStart - form + (form == 16 ? 4 : 0) + field * 4;
                l.U32(at, l.ReadU32(at) ^ 0x100);
                Assert.Equal("archive-structure", Code(l.Bytes));
            }
        var bad = Layout(z => z.Items[1].Descriptor = 16);
        bad.U32(bad.CentralStart - 16, 0x08074b51);
        Assert.Equal("archive-structure", Code(bad.Bytes));
    }

    [Fact]
    public void ADescriptorBeforeAnotherEntryIsMatchedAgainstThatEntrysStart()
    {
        var bytes = Layout(z => { z.Items[0].Descriptor = 12; z.Items[1].Descriptor = 16; }).Bytes;
        Assert.Null(Code(bytes));
    }

    // ------------------------------------------------------------------ row 12: tiling

    [Fact]
    public void BytesBeforeTheFirstEntryAreRefused()
    {
        Assert.Equal("archive-structure", Code(Layout(z => z.Prefix = [0]).Bytes));
        Assert.Equal("archive-structure", Code(Layout(z => z.Prefix = new byte[1000]).Bytes));
    }

    [Fact]
    public void GapsAreArchiveStructureErrors()
    {
        Assert.Equal("archive-structure", Code(Layout(z => z.Items[0].After = [0]).Bytes));
        Assert.Equal("archive-structure", Code(Layout(z => z.Items[1].After = [0]).Bytes));
    }

    [Fact]
    public void OverlapsAreOverlappingEntries()
    {
        // The manifest's sizes are stretched over the character (stored, so both sizes agree): the ranges overlap.
        var l = Layout(z => z.Items[0].Deflate = false);
        uint stretched = (uint)(l.Local[1] - l.Local[0] - 30 - "characterpack.json".Length + 10);
        foreach (int at in new[] { l.Local[0] + L.LocalCompressed, l.Local[0] + L.LocalUncompressed, l.Central[0] + L.CentralCompressed, l.Central[0] + L.CentralUncompressed })
            l.U32(at, stretched);
        Assert.Equal("overlapping-entries", Code(l.Bytes));
        // Two records sharing one local header would need the same name (a duplicate); the last entry over the central directory:
        l = Layout(z => z.Items[1].Deflate = false);
        uint over = l.ReadU32(l.Central[1] + L.CentralCompressed) + 4;
        foreach (int at in new[] { l.Local[1] + L.LocalCompressed, l.Local[1] + L.LocalUncompressed, l.Central[1] + L.CentralCompressed, l.Central[1] + L.CentralUncompressed })
            l.U32(at, over);
        Assert.Equal("overlapping-entries", Code(l.Bytes));
    }

    [Fact]
    public void EntriesMayBeStoredInAnyOrder()
    {
        // The central directory lists the character first, the manifest second, while the data is in the opposite order.
        var l = Layout();
        int first = l.Central[0], second = l.Central[1], end = l.End;
        byte[] a = l.Bytes[first..second], b = l.Bytes[second..end];
        byte[] swapped = [.. l.Bytes[..first], .. b, .. a, .. l.Bytes[end..]];
        Assert.Null(Code(swapped));
    }

    [Fact]
    public void AnEmptyArchiveIsMissingItsManifest()
    {
        var zip = new TestZip();
        Assert.Equal("missing-manifest", Code(zip.Build().Bytes));
    }

    // ------------------------------------------------------------------ order of the rows

    [Fact]
    public void RowsAreCheckedInOrder()
    {
        // Row 4 (record) before row 5 (names): the bad name is in an earlier record than the encrypted one.
        Assert.Equal("unsupported-archive-feature", Code(Layout(z => { z.Items[0].Name = "Bad"; z.Items[1].ExtraFlags = 1; }).Bytes));
        // Names before file types.
        Assert.Equal("invalid-path", Code(Layout(z =>
        { z.Items[0].VersionMadeBy = 0x0314; z.Items[0].ExternalAttributes = 0xA1FF0000; z.Items[1].Name = "Bad"; }).Bytes));
        // File types before duplicates.
        Assert.Equal("symlink", Code(Layout(z =>
        { z.Add("characters/robot.acs", [1]); z.Items[2].VersionMadeBy = 0x0314; z.Items[2].ExternalAttributes = 0xA1FF0000; }).Bytes));
        // Duplicates before sizes.
        Assert.Equal("duplicate-entry", Code(Layout(z => z.Add("characters/robot.acs", [1])).Bytes, new PackOptions { Limits = new PackLimits { MaxEntryBytes = 1 } }));
        // Sizes before collisions.
        Assert.Equal("size-limit", Code(Layout(z => z.Add("characters", [1, 2])).Bytes, new PackOptions { Limits = new PackLimits { MaxEntryBytes = 1 } }));
        // Collisions before local headers.
        var l = Layout(z => z.Add("characters", [1])); l.U32(l.Local[1], 0);
        Assert.Equal("path-collision", Code(l.Bytes));
        // Local headers before descriptors and tiling.
        l = Layout(z => z.Items[0].After = [0]); l.U32(l.Local[1], 0);
        Assert.Contains("No local header", Error(l.Bytes)!.Message);
        // Descriptors before tiling.
        Assert.Contains("descriptor", Error(Layout(z => { z.Items[1].Descriptor = 24; z.Prefix = [0]; }).Bytes)!.Message);
        // Entry limit (row 3) before the record features (row 4).
        var one = new PackOptions { Limits = new PackLimits { MaxEntries = 1 } };
        Assert.Equal("entry-limit", Code(Layout(z => z.Items[1].ExtraFlags = 1).Bytes, one));
        // Disk start (row 2) before the entry limit (row 3) and the record features (row 4).
        l = Layout(z => z.Items[1].ExtraFlags = 1); l.U16(l.Central[1] + L.CentralDiskStart, 1);
        Assert.Contains("disk", Error(l.Bytes, one)!.Message);
        Assert.Equal("unsupported-archive-feature", Code(l.Bytes, one));
        // ZIP64 before disks before counts.
        l = Layout(); l.U16(l.End + L.EndDisk, 1); l.U16(l.End + L.EndTotal, 0xFFFF);
        Assert.Contains("ZIP64", Error(l.Bytes)!.Message);
        l = Layout(); l.U16(l.End + L.EndDisk, 1); l.U16(l.End + L.EndOnDisk, 1);
        Assert.Equal("unsupported-archive-feature", Code(l.Bytes));
        // Package size before everything.
        Assert.Equal("size-limit", Code(new byte[100], new PackOptions { Limits = new PackLimits { MaxPackageBytes = 99 } }));
    }

    [Fact]
    public void StructureErrorsAreTheOnlyDiagnosticOfAFailedOpen()
    {
        var result = CharacterPack.Open(Layout(z => z.Trailing = [1]).Bytes);
        Assert.False(result.Succeeded);
        Assert.Null(result.Pack);
        Assert.Single(result.Diagnostics);
        Assert.Empty(result.Warnings);
        var report = result.Validate(PackValidationLevel.Deep);
        Assert.Equal(PackValidationResult.Invalid, report.Result);
        Assert.Equal("archive-structure", Assert.Single(report.Diagnostics).Code);
    }
}
