using System.IO.Compression;
using System.Text.Json.Nodes;
using CharacterRuntime.Pack.Tests.Kit;
using Xunit;

namespace CharacterRuntime.Pack.Tests;

/// <summary>Packages written by System.IO.Compression.ZipArchive (seekable output: sizes in the local headers; non-seekable output: data
/// descriptors) satisfy the profile of CharacterPack.md §10.1.</summary>
public sealed class InteropTests
{
    static byte[] Write(TestPack p, bool seekable, CompressionLevel level)
    {
        var target = new MemoryStream();
        Stream output = seekable ? target : new ReadTests.ForwardOnlyWriter(target);
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, byte[] data)
            {
                var entry = zip.CreateEntry(name, level);
                using var s = entry.Open();
                s.Write(data);
            }
            Add(PackPaths.Manifest, p.ManifestJson());
            foreach (var (path, data, _) in p.Files) Add(path, data);
        }
        return target.ToArray();
    }

    /// <summary>Two outputs of ordinary tools that the profile refuses (Stage 14D.1 interoperability run): bsdtar writing a ZIP to
    /// standard output pads it with zero bytes to its 10,240-byte block size (trailing data after the end record, §10.1), and Python
    /// 3.9's <c>ZipFile.writestr("dir/", b"")</c> deflates directory entries (a 2-byte stream, so the compressed size is not 0, §10.1
    /// row 5). Both are profile violations, not reader defects.</summary>
    [Fact]
    public void BlockPaddedAndDeflatedDirectoryArchivesAreRefused()
    {
        byte[] valid = Write(TestPack.Minimal(), seekable: true, CompressionLevel.Optimal);
        Assert.True(CharacterPack.Open(valid).Succeeded);
        byte[] padded = [.. valid, .. new byte[10_240 - valid.Length % 10_240]];
        Assert.Equal(PackCodes.ArchiveStructure, CharacterPack.Open(padded).Error!.Code);

        var p = TestPack.Minimal();
        p.Zip = zip => zip.Items.Insert(1, new TestZip.Item("characters/", [], deflate: true) { Compressed = [0x03, 0x00] });
        var refused = p.Open();
        Assert.Equal((PackCodes.InvalidPath, "characters/"), (refused.Error!.Code, refused.Error.Path));
    }

    [Fact]
    public void TheUtf8FlagOnAsciiNamesIsAccepted()
    {
        var target = new MemoryStream();
        var p = TestPack.Valid();
        using (var zip = new ZipArchive(target, ZipArchiveMode.Create, leaveOpen: true, System.Text.Encoding.UTF8))
            foreach (var (path, data) in p.Files.Select(f => (f.Path, f.Data)).Prepend((PackPaths.Manifest, p.ManifestJson())))
            {
                using var s = zip.CreateEntry(path).Open();
                s.Write(data);
            }
        byte[] bytes = target.ToArray();
        Assert.Equal(0x0800, BitConverter.ToUInt16(bytes, 6) & 0x0800);   // the first local header has general-purpose flag bit 11
        using var pack = CharacterPack.Open(bytes).Pack!;
        Assert.Equal(PackValidationResult.Valid, pack.Validate(PackValidationLevel.Deep, FakeChecker.V10).Result);
    }

    public static TheoryData<bool, CompressionLevel> Modes => new()
    {
        { true, CompressionLevel.Optimal }, { false, CompressionLevel.Optimal }, { true, CompressionLevel.NoCompression }, { false, CompressionLevel.SmallestSize },
    };

    [Theory]
    [MemberData(nameof(Modes))]
    public void ZipArchiveOutputOpensAndValidates(bool seekable, CompressionLevel level)
    {
        var p = TestPack.Valid();
        p.Resource("empty", "text/plain", []);
        byte[] bytes = Write(p, seekable, level);
        var result = CharacterPack.Open(bytes);
        Assert.True(result.Succeeded, result.Error?.ToString());
        using var pack = result.Pack!;
        Assert.Equal(PackValidationResult.Valid, pack.Validate(PackValidationLevel.Deep, FakeChecker.V10).Result);
        Assert.True(pack.ReadResource("empty").Succeeded);
    }
}
