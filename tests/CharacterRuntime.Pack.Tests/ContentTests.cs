using System.Text;
using CharacterRuntime.Pack.Tests.Kit;
using Xunit;
using Mp3 = CharacterRuntime.Pack.ContentChecks.Mp3;

namespace CharacterRuntime.Pack.Tests;

/// <summary>The content checks of CharacterPack.md §8 and the MP3 frame walk and duration estimate of §8.1.</summary>
public sealed class ContentTests
{
    static readonly byte[] Mpeg1 = [0xFF, 0xFB, 0x90, 0x00];          // MPEG-1 Layer III, 128 kbit/s, 44.1 kHz: 417 bytes, 1,152 samples
    static readonly byte[] Mpeg1Padded = [0xFF, 0xFB, 0x92, 0x00];    // the same with the padding bit: 418 bytes
    static readonly byte[] Mpeg1At48k = [0xFF, 0xFB, 0x94, 0x00];      // 48 kHz: 384 bytes
    static readonly byte[] Mpeg2 = [0xFF, 0xF3, 0x90, 0x00];          // MPEG-2 Layer III, 80 kbit/s, 22.05 kHz: 261 bytes, 576 samples
    static readonly byte[] Mpeg25 = [0xFF, 0xE3, 0x90, 0x00];         // MPEG-2.5: not part of the profile
    static readonly byte[] Layer2 = [0xFF, 0xFD, 0x90, 0x00];         // MPEG-1 Layer II

    static byte[] Frame(byte[] header, int length) => [.. header, .. new byte[length - 4]];
    static byte[] Frames(byte[] header, int length, int count) => Enumerable.Range(0, count).SelectMany(_ => Frame(header, length)).ToArray();
    static byte[] Id3v2(int version, int size, byte flags = 0) => [.. "ID3"u8, (byte)version, 0, flags, 0, 0, (byte)(size >> 7), (byte)(size & 0x7F), .. new byte[size]];
    static byte[] Id3v1 => [.. "TAG"u8, .. new byte[125]];

    [Theory]
    [InlineData("image/png", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, true)]
    [InlineData("image/png", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A }, false)]
    [InlineData("image/png", new byte[] { 0x88, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, false)]
    [InlineData("image/png", new byte[0], false)]
    [InlineData("image/jpeg", new byte[] { 0xFF, 0xD8, 0xFF }, true)]
    [InlineData("image/jpeg", new byte[] { 0xFF, 0xD8, 0xFE, 0x00 }, false)]
    [InlineData("image/jpeg", new byte[] { 0xFF, 0xD8 }, false)]
    [InlineData("text/plain", new byte[0], true)]
    [InlineData("text/plain", new byte[] { 0xEF, 0xBB, 0xBF, 0x41 }, true)]
    [InlineData("text/plain", new byte[] { 0x41, 0xFF }, false)]
    [InlineData("text/plain", new byte[] { 0xC0, 0x80 }, false)]
    [InlineData("text/markdown", new byte[] { 0xED, 0xA0, 0x80 }, false)]
    [InlineData("text/markdown", new byte[] { 0xF0, 0x9F, 0x98, 0x80 }, true)]
    [InlineData("application/json", new byte[] { 0x7B, 0x7D }, true)]
    [InlineData("application/json", new byte[] { 0x7B }, false)]
    [InlineData("application/json", new byte[] { 0xEF, 0xBB, 0xBF, 0x7B, 0x7D }, false)]
    [InlineData("application/json", new byte[0], false)]
    public void SignaturesAndEncodings(string type, byte[] bytes, bool valid) => Assert.Equal(valid, ContentChecks.Check(type, bytes) == null);

    [Fact]
    public void WaveDataMustBeReadableByThePortableDecoder()
    {
        Assert.Null(ContentChecks.Check("audio/wav", TestPack.Wav));
        Assert.NotNull(ContentChecks.Check("audio/wav", []));
        Assert.NotNull(ContentChecks.Check("audio/wav", "RIFF\0\0\0\0WAVE"u8));
        Assert.NotNull(ContentChecks.Check("audio/wav", TestPack.Wav.AsSpan(0, 30)));
        byte[] unknownFormat = (byte[])TestPack.Wav.Clone();
        unknownFormat[20] = 0x77;
        Assert.NotNull(ContentChecks.Check("audio/wav", unknownFormat));
    }

    [Fact]
    public void OtherMediaTypesAreMisuse() => Assert.Throws<ArgumentOutOfRangeException>(() => ContentChecks.Check("image/gif", []));

    // ------------------------------------------------------------------ MP3 content check (§8)

    [Fact]
    public void Mp3NeedsTwoMatchingFrameHeaders()
    {
        Assert.Null(Mp3.Check(Frames(Mpeg1, 417, 2)));
        Assert.Null(Mp3.Check([.. Frame(Mpeg1, 417), .. Mpeg1]));              // the second header alone is enough
        Assert.Null(Mp3.Check(Frames(Mpeg2, 261, 2)));
        Assert.Null(Mp3.Check([.. Frame(Mpeg1Padded, 418), .. Frame(Mpeg1, 417)]));
        Assert.NotNull(Mp3.Check(Frame(Mpeg1, 417)));                          // one frame
        Assert.NotNull(Mp3.Check([.. Frame(Mpeg1, 417), .. Mpeg1[..3]]));      // a truncated second header
        Assert.NotNull(Mp3.Check([.. Frame(Mpeg1, 417), .. Frame(Mpeg1At48k, 384)]));   // another sample rate
        Assert.NotNull(Mp3.Check([.. Frame(Mpeg1, 417), .. Frame(Mpeg2, 261)]));        // another version
        Assert.NotNull(Mp3.Check([0, .. Frames(Mpeg1, 417, 2)]));              // not at offset 0
        Assert.NotNull(Mp3.Check(Frames(Mpeg25, 261, 3)));
        Assert.NotNull(Mp3.Check(Frames(Layer2, 417, 3)));
        Assert.NotNull(Mp3.Check([0xFF, 0xFB, 0xF0, 0x00, .. new byte[600]]));  // bitrate index 15
        Assert.NotNull(Mp3.Check([0xFF, 0xFB, 0x00, 0x00, .. new byte[600]]));  // free format
        Assert.NotNull(Mp3.Check([0xFF, 0xFB, 0x9C, 0x00, .. new byte[600]]));  // reserved sample rate
        Assert.NotNull(Mp3.Check(Frames([0xFF, 0xFB, 0x90, 0x02], 417, 3)));    // reserved emphasis 2 (DECISIONS §L.4)
        Assert.Null(Mp3.Check(Frames([0xFF, 0xFB, 0x90, 0x01], 417, 2)));       // emphasis 1 and 3 are valid
        Assert.Null(Mp3.Check(Frames([0xFF, 0xFB, 0x90, 0x03], 417, 2)));
        Assert.NotNull(Mp3.Check([]));
        Assert.NotNull(Mp3.Check("RIFF"u8));
    }

    [Fact]
    public void Mp3MayStartWithOneId3v2Tag()
    {
        Assert.Null(Mp3.Check([.. Id3v2(3, 20), .. Frames(Mpeg1, 417, 2)]));
        Assert.Null(Mp3.Check([.. Id3v2(2, 0), .. Frames(Mpeg1, 417, 2)]));
        Assert.Null(Mp3.Check([.. Id3v2(4, 200), .. Frames(Mpeg1, 417, 2)]));
        // Version 4 with the footer flag: 10 more bytes.
        Assert.Null(Mp3.Check([.. Id3v2(4, 20, 0x10), .. new byte[10], .. Frames(Mpeg1, 417, 2)]));
        Assert.NotNull(Mp3.Check([.. Id3v2(3, 20, 0x10), .. new byte[10], .. Frames(Mpeg1, 417, 2)]));
        // Malformed tags: version, synchsafe bytes, a size past the data.
        Assert.NotNull(Mp3.Check([.. Id3v2(5, 20), .. Frames(Mpeg1, 417, 2)]));
        Assert.NotNull(Mp3.Check([.. Id3v2(1, 20), .. Frames(Mpeg1, 417, 2)]));
        byte[] unsynchsafe = [.. Id3v2(3, 20), .. Frames(Mpeg1, 417, 2)];
        unsynchsafe[9] = 0x80;
        Assert.NotNull(Mp3.Check(unsynchsafe));
        Assert.NotNull(Mp3.Check([.. "ID3"u8, 3, 0, 0, 0, 0, 0x7F, 0x7F]));
        Assert.Equal(-1, Mp3.Id3v2Length([.. "ID3"u8, 3, 0, 0, 0, 0, 1, 0]));
        Assert.Equal(0, Mp3.Id3v2Length(Frames(Mpeg1, 417, 1)));
        // Two tags: the second is not a frame header.
        Assert.NotNull(Mp3.Check([.. Id3v2(3, 20), .. Id3v2(3, 20), .. Frames(Mpeg1, 417, 2)]));
    }

    // ------------------------------------------------------------------ frame walk and estimate (§8.1)

    [Fact]
    public void TheWalkCountsFramesExactly()
    {
        var walk = Mp3.WalkFrames(Frames(Mpeg1, 417, 100), out string? problem);
        Assert.Null(problem);
        Assert.Equal(new Mp3.Walk(100, 1152, 44100), walk);
        Assert.Equal(100L * 1152 * 1000 / 44100, walk!.Value.EstimateMs);
        Assert.Equal(TestPack.Mp3Ms(100), walk.Value.EstimateMs);
        var mpeg2 = Mp3.WalkFrames(Frames(Mpeg2, 261, 50), out _)!.Value;
        Assert.Equal((50, 576, 22050, 1306L), (mpeg2.Frames, mpeg2.SamplesPerFrame, mpeg2.SampleRate, mpeg2.EstimateMs));
        var mixed = Mp3.WalkFrames([.. Frame(Mpeg1, 417), .. Frame(Mpeg1Padded, 418), .. Frame(Mpeg1, 417)], out _)!.Value;
        Assert.Equal(3, mixed.Frames);
        // Bitrates may change between frames (VBR); version and sample rate may not.
        byte[] vbr = [0xFF, 0xFB, 0x50, 0x00];  // 64 kbit/s: 208 bytes
        Assert.Equal(3, Mp3.WalkFrames([.. Frame(Mpeg1, 417), .. Frame(vbr, 208), .. Frame(Mpeg1, 417)], out _)!.Value.Frames);
    }

    [Fact]
    public void TheWalkSkipsTagsAtBothEnds()
    {
        var walk = Mp3.WalkFrames([.. Id3v2(3, 30), .. Frames(Mpeg1, 417, 10), .. Id3v1], out string? problem);
        Assert.Null(problem);
        Assert.Equal(10, walk!.Value.Frames);
        Assert.Equal(20, Mp3.WalkFrames(TestPack.Mp3(20, id3v2: true, id3v1: true), out _)!.Value.Frames);
    }

    [Fact]
    public void TheWalkRefusesAnythingThatIsNotAFrame()
    {
        static void Refused(byte[] data)
        {
            Assert.Null(Mp3.WalkFrames(data, out string? problem));
            Assert.NotNull(problem);
        }
        Refused([.. Frames(Mpeg1, 417, 5), 0]);                                     // a trailing byte
        Refused([.. Frames(Mpeg1, 417, 5), .. Mpeg1]);                              // a truncated last frame
        Refused([.. Frames(Mpeg1, 417, 5), .. Frame(Mpeg1, 417)[..400]]);
        Refused([.. Frames(Mpeg1, 417, 3), .. Frame(Mpeg1At48k, 384), .. Frames(Mpeg1, 417, 2)]);
        Refused([.. Frames(Mpeg1, 417, 3), .. Frame(Mpeg2, 261)]);
        Refused([.. Frames(Mpeg1, 417, 3), .. new byte[417], .. Frame(Mpeg1, 417)]);
        Refused([.. Frames(Mpeg1, 417, 3), .. Id3v1, 0]);                           // ID3v1 not at the very end
        Refused([.. Frames(Mpeg1, 417, 3), .. "TAG"u8, .. new byte[100]]);          // a short "tag"
        Refused(Frame(Mpeg1, 417));                                                 // fails the content check first
    }

    [Theory]
    [InlineData(1000, 1000, false)]
    [InlineData(1000, 1500, false)]
    [InlineData(1000, 1501, true)]
    [InlineData(1000, 500, false)]
    [InlineData(1000, 499, true)]
    [InlineData(20_000, 21_000, false)]
    [InlineData(20_000, 21_001, true)]
    [InlineData(20_000, 18_999, true)]
    [InlineData(600_000, 630_000, false)]
    [InlineData(600_000, 630_001, true)]
    [InlineData(1, 501, false)]
    [InlineData(1, 502, true)]
    [InlineData(10_019, 10_519, false)]
    [InlineData(10_019, 10_520, true)]
    public void TheDurationToleranceIsTheLargerOf500msAndFivePercent(int declared, long estimate, bool mismatch)
        => Assert.Equal(mismatch, Mp3.IsDurationMismatch(estimate, declared));

    // ------------------------------------------------------------------ through the package

    [Fact]
    public void EveryMediaTypeIsCheckedOnRead()
    {
        var p = TestPack.Minimal();
        p.Resource("png", "image/png", TestPack.Jpeg);
        p.Resource("jpg", "image/jpeg", TestPack.Png);
        p.Resource("wav", "audio/wav", TestPack.Png);
        p.Resource("mp3", "audio/mpeg", TestPack.Wav, durationMs: 100);
        p.Resource("txt", "text/plain", [0xFF]);
        p.Resource("md", "text/markdown", [0xC3]);
        p.Resource("json", "application/json", "{"u8.ToArray());
        using var pack = p.OpenValid();
        foreach (var r in pack.Resources)
            Assert.Equal(("content-type-mismatch", r.Path), (pack.ReadResource(r.Id).Error?.Code, pack.ReadResource(r.Id).Error?.Path));
        var report = pack.Validate(PackValidationLevel.Content);
        Assert.Equal(7, report.Diagnostics.Count(d => d.Code == "content-type-mismatch"));
    }

    [Fact]
    public void TheFrameWalkAndDurationAreDeepChecks()
    {
        var p = TestPack.Minimal();
        p.Resource("ok", "audio/mpeg", TestPack.Mp3(40), durationMs: TestPack.Mp3Ms(40));
        p.Resource("long", "audio/mpeg", TestPack.Mp3(40), durationMs: TestPack.Mp3Ms(40) + 501);
        p.Resource("torn", "audio/mpeg", [.. TestPack.Mp3(40), 1, 2, 3], durationMs: TestPack.Mp3Ms(40));
        using var pack = p.OpenValid();
        Assert.All(pack.Resources, r => Assert.True(pack.ReadResource(r.Id).Succeeded));
        Assert.Equal(PackValidationResult.Valid, pack.Validate(PackValidationLevel.Content).Result);
        var deep = pack.Validate(PackValidationLevel.Deep);
        Assert.Equal(PackValidationResult.Invalid, deep.Result);
        Assert.Equal(["audio-duration-mismatch res/long.mp3 Warning", "content-type-mismatch res/torn.mp3 Error"],
            deep.Diagnostics.Select(d => $"{d.Code} {d.Path} {d.Severity}"));
        Assert.Contains(TestPack.Mp3Ms(40).ToString(System.Globalization.CultureInfo.InvariantCulture) + " ms", deep.Diagnostics[0].Message);
    }

    [Fact]
    public void ADurationMismatchAloneLeavesThePackageValid()
    {
        var p = TestPack.Minimal();
        p.Resource("long", "audio/mpeg", TestPack.Mp3(10), durationMs: 600_000);
        using var pack = p.OpenValid();
        var deep = pack.Validate(PackValidationLevel.Deep);
        Assert.Equal(PackValidationResult.Valid, deep.Result);
        Assert.Equal(PackSeverity.Warning, Assert.Single(deep.Diagnostics).Severity);
    }

    [Fact]
    public void TextResourcesKeepTheirBytes()
    {
        var p = TestPack.Minimal();
        byte[] bom = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("ahoj")];
        p.Resource("t", "text/plain", bom);
        using var pack = p.OpenValid();
        Assert.Equal(bom, pack.ReadResource("t").Bytes.ToArray());
    }
}
