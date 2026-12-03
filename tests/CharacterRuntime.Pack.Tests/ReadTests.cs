using System.Text.Json.Nodes;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterRuntime.Pack.Tests.Kit;
using CharacterRuntime.Tests.Legacy;
using Xunit;

namespace CharacterRuntime.Pack.Tests;

/// <summary>Opening from every kind of input, lazy and verified reads (CharacterPack.md §10.2, §12), isolation of failures, close and
/// concurrent use.</summary>
public sealed class ReadTests
{
    static readonly byte[] ValidBytes = TestPack.Valid().Build();

    static void AssertUsable(CharacterPack pack)
    {
        Assert.Equal("org.example.test", pack.Manifest.Id);
        var character = pack.OpenCharacter("robot");
        Assert.True(character.Succeeded, character.Error?.ToString());
        Assert.Equal(CharacterFormat.Acs2, character.Format);
        Assert.Equal(Guid.Parse(TestPack.AcsGuid), character.Source!.Character.Id);
        Assert.Equal("org.example.test/robot", character.Source.Source);
        Assert.Equal(TestPack.Wav, pack.ReadResource("hello", ["en"]).Bytes.ToArray());
        Assert.Equal(TestPack.MainScript, pack.ReadScript("intro", ["en"]).Text);
        Assert.Equal(PackValidationResult.Valid, pack.Validate(PackValidationLevel.Deep, FakeChecker.V10).Result);
    }

    // ------------------------------------------------------------------ inputs

    [Fact]
    public void OpensAFile()
    {
        string directory = Path.Combine(Path.GetTempPath(), "characterpack-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string path = Path.Combine(directory, "test.characterpack");
            File.WriteAllBytes(path, ValidBytes);
            var result = CharacterPack.Open(path);
            using (var pack = result.Pack!) AssertUsable(pack);
            // Closed: the file can be deleted (Windows would refuse an open handle).
            File.Delete(path);
            Assert.Throws<FileNotFoundException>(() => CharacterPack.Open(path));
            // A failed open releases the file.
            File.WriteAllBytes(path, [1, 2, 3]);
            Assert.Equal("archive-structure", CharacterPack.Open(path).Error?.Code);
            File.Delete(path);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void OpensMemoryAndArraysWithoutCopying()
    {
        using (var pack = CharacterPack.Open(ValidBytes).Pack!) AssertUsable(pack);
        // A slice of a larger buffer.
        byte[] larger = [1, 2, 3, .. ValidBytes, 4, 5];
        using (var pack = CharacterPack.Open(larger.AsMemory(3, ValidBytes.Length)).Pack!) AssertUsable(pack);
    }

    [Fact]
    public void OpensASeekableStreamFromItsPosition()
    {
        var stream = new MemoryStream([9, 9, 9, .. ValidBytes]);
        stream.Position = 3;
        var result = CharacterPack.Open(stream);
        using (var pack = result.Pack!) AssertUsable(pack);
        Assert.False(stream.CanRead);   // disposed with the pack
        var kept = new MemoryStream(ValidBytes);
        using (var pack = CharacterPack.Open(kept, leaveOpen: true).Pack!) AssertUsable(pack);
        Assert.True(kept.CanRead);
    }

    [Fact]
    public void BuffersANonSeekableStream()
    {
        var stream = new ForwardOnlyStream(ValidBytes, chunk: 1000);
        using (var pack = CharacterPack.Open(stream).Pack!) AssertUsable(pack);
        Assert.True(stream.Disposed);
        var kept = new ForwardOnlyStream(ValidBytes, chunk: 7);
        using (var pack = CharacterPack.Open(kept, leaveOpen: true).Pack!) AssertUsable(pack);
        Assert.False(kept.Disposed);
    }

    [Fact]
    public void ANonSeekableStreamIsReadOnlyUpToTheLimit()
    {
        var limits = new PackLimits { MaxPackageBytes = ValidBytes.Length - 1 };
        var stream = new ForwardOnlyStream(ValidBytes, chunk: 4096);
        var result = CharacterPack.Open(stream, new PackOptions { Limits = limits });
        Assert.Equal("size-limit", result.Error?.Code);
        Assert.True(stream.Disposed);
        Assert.True(stream.Consumed <= ValidBytes.Length);
        // An endless stream stops at the limit + 1.
        var endless = new ForwardOnlyStream(null, chunk: 65536);
        Assert.Equal("size-limit", CharacterPack.Open(endless, new PackOptions { Limits = new PackLimits { MaxPackageBytes = 1_000_000 } }, leaveOpen: true).Error?.Code);
        Assert.Equal(1_000_001, endless.Consumed);
        Assert.False(endless.Disposed);
        // Exactly at the limit is fine.
        using var pack = CharacterPack.Open(new ForwardOnlyStream(ValidBytes, 333), new PackOptions { Limits = limits with { MaxPackageBytes = ValidBytes.Length } }).Pack;
        Assert.NotNull(pack);
    }

    [Fact]
    public void AFailedOpenDisposesTheStreamUnlessLeftOpen()
    {
        var stream = new MemoryStream([1, 2, 3]);
        Assert.False(CharacterPack.Open(stream).Succeeded);
        Assert.False(stream.CanRead);
        var kept = new MemoryStream([1, 2, 3]);
        Assert.False(CharacterPack.Open(kept, leaveOpen: true).Succeeded);
        Assert.True(kept.CanRead);
    }

    [Fact]
    public void MisuseThrows()
    {
        Assert.Throws<ArgumentNullException>(() => CharacterPack.Open((string)null!));
        Assert.Throws<ArgumentNullException>(() => CharacterPack.Open((byte[])null!));
        Assert.Throws<ArgumentNullException>(() => CharacterPack.Open((Stream)null!));
        Assert.Throws<ArgumentException>(() => CharacterPack.Open(new ForwardOnlyStream(ValidBytes, 1) { Readable = false }));
        foreach (var limits in new[]
        {
            new PackLimits { MaxPackageBytes = PackLimits.DefaultPackageBytes + 1 }, new PackLimits { MaxEntries = 2049 }, new PackLimits { MaxEntries = 0 },
            new PackLimits { MaxEntryBytes = -1 }, new PackLimits { MaxTotalBytes = PackLimits.DefaultTotalBytes + 1 }, new PackLimits { MaxManifestBytes = 1 },
            new PackLimits { MaxJsonDepth = 17 }, new PackLimits { MaxCharacters = 257 }, new PackLimits { MaxScripts = 1025 }, new PackLimits { MaxResources = 2049 },
        })
            Assert.Throws<ArgumentOutOfRangeException>(() => CharacterPack.Open(ValidBytes, new PackOptions { Limits = limits }));
        using var pack = CharacterPack.Open(ValidBytes).Pack!;
        Assert.Throws<ArgumentNullException>(() => pack.OpenCharacter(null!));
        Assert.Throws<ArgumentNullException>(() => pack.ReadScript(null!));
        Assert.Throws<ArgumentNullException>(() => pack.ReadResource(null!));
        Assert.Throws<ArgumentNullException>(() => pack.SelectResource(null!));
    }

    // ------------------------------------------------------------------ laziness

    [Fact]
    public void OpeningInflatesOnlyTheManifest()
    {
        using var pack = CharacterPack.Open(ValidBytes).Pack!;
        Assert.Equal(1, pack.InflatedEntries);
        pack.ReadResource("photo");
        Assert.Equal(2, pack.InflatedEntries);
        pack.OpenCharacter("robot");
        Assert.Equal(3, pack.InflatedEntries);
        // Every read verifies again (nothing is cached).
        pack.ReadResource("photo");
        Assert.Equal(4, pack.InflatedEntries);
    }

    [Fact]
    public void OpeningNeverTouchesTheDataOfOtherEntries()
    {
        // A stored last entry larger than the end-record search window (65,557 bytes), so that the window holds only that entry's data.
        var p = TestPack.Valid();
        p.Resource("padding", "text/plain", Enumerable.Range(0, 70_000).Select(i => (byte)('a' + i % 26)).ToArray());
        p.Files[^1] = (p.Files[^1].Path, p.Files[^1].Data, false);
        var stream = new RecordingStream(p.Build());
        using var pack = CharacterPack.Open(stream).Pack!;
        var manifest = pack.Directory.Find(PackPaths.Manifest)!;
        var padding = pack.Directory.Find("res/padding.txt")!;
        var touched = stream.Reads.ToArray();
        Assert.Equal(13, pack.Directory.Entries.Length);
        foreach (var entry in pack.Directory.Entries.Where(e => e != manifest && e != padding && e.CompressedSize > 0))
            Assert.DoesNotContain(touched, r => r.Offset < entry.DataOffset + entry.CompressedSize && entry.DataOffset < r.Offset + r.Count);
        // Reading one resource touches its own data only.
        stream.Reads.Clear();
        pack.ReadResource("photo");
        var photo = pack.Directory.Find("res/photo.jpg")!;
        Assert.All(stream.Reads, r => Assert.True(r.Offset >= photo.DataOffset && r.Offset + r.Count <= photo.End, $"read {r.Offset}+{r.Count}"));
    }

    // ------------------------------------------------------------------ verified reads and isolation

    [Fact]
    public void EachReadIsVerifiedAndAFailureAffectsOnlyThatEntry()
    {
        var p = TestPack.Valid();
        var photo = p.Manifest["resources"]!.AsArray().Select(n => n!.AsObject()).Single(o => (string?)o["id"] == "photo");
        photo["sha256"] = TestPack.Sha([1]);
        using var pack = p.OpenValid();
        var bad = pack.ReadResource("photo");
        Assert.False(bad.Succeeded);
        Assert.Equal(("integrity", "res/photo.jpg"), (bad.Error!.Code, bad.Error.Path));
        Assert.True(bad.Bytes.IsEmpty);
        Assert.True(pack.ReadResource("preview").Succeeded);
        Assert.True(pack.OpenCharacter("robot").Succeeded);
        Assert.Equal("integrity", pack.ReadResource("photo").Error?.Code);
        var report = pack.Validate(PackValidationLevel.Content, FakeChecker.V10);
        Assert.Equal(PackValidationResult.Invalid, report.Result);
        Assert.Equal("integrity", Assert.Single(report.Diagnostics).Code);
    }

    [Fact]
    public void CorruptDataIsADecompressionErrorOfThatEntry()
    {
        var p = TestPack.Valid();
        var layout = p.ToZip().Build();
        using var probe = CharacterPack.Open(layout.Bytes).Pack!;
        var photo = probe.Directory.Find("res/photo.jpg")!;
        layout.Bytes[photo.DataOffset + 2] ^= 0x10;
        using var pack = CharacterPack.Open(layout.Bytes).Pack!;
        Assert.Equal("decompression", pack.ReadResource("photo").Error?.Code);
        Assert.True(pack.ReadResource("preview").Succeeded);
    }

    [Fact]
    public void ContentChecksRunOnResourceReads()
    {
        var p = TestPack.Minimal();
        p.Resource("pic", "image/png", TestPack.Jpeg);
        using var pack = p.OpenValid();
        var result = pack.ReadResource("pic");
        Assert.Equal(("content-type-mismatch", "res/pic.png"), (result.Error?.Code, result.Error?.Path));
        Assert.Equal("image/png", result.Type);
    }

    [Fact]
    public void ScriptsKeepTheirBytesAndLoseTheBomInText()
    {
        var p = TestPack.Minimal();
        byte[] bom = [0xEF, 0xBB, 0xBF, .. "Public Sub Main()\nEnd Sub"u8];
        p.Script("bom", "");
        p.Files.RemoveAt(p.Files.Count - 1);
        var e = p.Manifest["scripts"]![0]!.AsObject();
        e["size"] = bom.Length; e["sha256"] = TestPack.Sha(bom);
        p.File("scripts/bom.charscript", bom);
        p.Script("bad", "x");
        p.Files.RemoveAt(p.Files.Count - 1);
        byte[] invalid = [(byte)'a', 0xFF, (byte)'b'];
        var b = p.Manifest["scripts"]![1]!.AsObject();
        b["size"] = invalid.Length; b["sha256"] = TestPack.Sha(invalid);
        p.File("scripts/bad.charscript", invalid);
        using var pack = p.OpenValid();
        var script = pack.ReadScript("bom");
        Assert.Equal("Public Sub Main()\nEnd Sub", script.Text);
        Assert.Equal(bom, script.Bytes.ToArray());
        Assert.Null(script.Language);
        var odd = pack.ReadScript("bad");
        Assert.True(odd.Succeeded);
        Assert.Equal("a�b", odd.Text);
    }

    [Fact]
    public void UnknownIdsAreReportedAsValues()
    {
        using var pack = CharacterPack.Open(ValidBytes).Pack!;
        Assert.Equal("unknown-id", pack.OpenCharacter("nobody").Error?.Code);
        Assert.Equal("unknown-id", pack.ReadScript("nothing").Error?.Code);
        Assert.Equal("unknown-id", pack.ReadResource("none").Error?.Code);
        Assert.False(pack.ReadResource("none").Succeeded);
        Assert.Null(pack.OpenCharacter("nobody").Entry);
    }

    [Fact]
    public void CharactersAreOpenedWithTheExistingReaders()
    {
        var p = TestPack.Minimal();
        byte[] legacy = Acs15Fixtures.File(Acs15Fixtures.Plain131());
        p.Character("old", legacy);
        p.Character("broken", [0xC3, 0xAB, 0xCD, 0xAB, 1, 2, 3]);
        p.Character("text", "not a character"u8.ToArray());
        p.Character("other", TestPack.Acs, "characters/other.acs", e => e["guid"] = "00000000-0000-4000-8000-000000000000");
        using var pack = p.OpenValid();
        var old = pack.OpenCharacter("old");
        Assert.True(old.Succeeded, old.Error?.ToString());
        Assert.Equal(CharacterFormat.Acs15, old.Format);
        var broken = pack.OpenCharacter("broken");
        Assert.Equal("character-invalid", broken.Error?.Code);
        Assert.NotNull(broken.Error!.Detail);
        Assert.Equal(CharacterFormat.Acs2, broken.Format);
        var text = pack.OpenCharacter("text");
        Assert.Equal(("character-invalid", "signature"), (text.Error?.Code, text.Error?.Detail));
        var other = pack.OpenCharacter("other");
        Assert.Equal(("character-mismatch", "characters/other.acs"), (other.Error?.Code, other.Error?.Path));
        Assert.Null(other.Source);
    }

    [Fact]
    public void CharacterDecodeLimitsArePassedToTheReaders()
    {
        var options = new PackOptions { CharacterLimits = new DecodeLimits { MaxImages = 1 } };
        using var pack = TestPack.Minimal().OpenValid(options);
        var result = pack.OpenCharacter("robot");
        Assert.Equal("character-invalid", result.Error?.Code);
        using var unlimited = TestPack.Minimal().OpenValid();
        Assert.True(unlimited.OpenCharacter("robot").Succeeded);
    }

    [Fact]
    public void ScriptSupportIsComparedWithRequires()
    {
        using var pack = CharacterPack.Open(ValidBytes).Pack!;
        Assert.Null(pack.CheckScriptSupport(new PackVersion(1, 0)));
        Assert.Null(pack.CheckScriptSupport(new PackVersion(1, 3)));
        var p = TestPack.Valid();
        p.Manifest["requires"] = new JsonObject { ["characterScript"] = "1.2" };
        using var newer = p.OpenValid();
        var d = newer.CheckScriptSupport(new PackVersion(1, 1));
        Assert.Equal(("script-unsupported", "/requires/characterScript", PackSeverity.Error), (d?.Code, d?.Path, d?.Severity));
        Assert.Null(newer.CheckScriptSupport(new PackVersion(2, 0)));
        using var minimal = TestPack.Minimal().OpenValid();
        Assert.Null(minimal.CheckScriptSupport(new PackVersion(0, 1)));
    }

    // ------------------------------------------------------------------ close and threads

    [Fact]
    public void CloseReleasesTheInputAndKeepsResults()
    {
        var stream = new MemoryStream(ValidBytes);
        var pack = CharacterPack.Open(stream).Pack!;
        var character = pack.OpenCharacter("robot").Source!;
        var resource = pack.ReadResource("photo").Bytes;
        pack.Close();
        Assert.False(stream.CanRead);
        Assert.Throws<ObjectDisposedException>(() => pack.ReadResource("photo"));
        Assert.Throws<ObjectDisposedException>(() => pack.ReadScript("intro"));
        Assert.Throws<ObjectDisposedException>(() => pack.OpenCharacter("robot"));
        Assert.Throws<ObjectDisposedException>(() => pack.Validate(PackValidationLevel.Structure));
        // Metadata and earlier results stay valid.
        Assert.Equal("org.example.test", pack.Manifest.Id);
        Assert.NotNull(pack.SelectResource("photo"));
        Assert.Equal(TestPack.Jpeg, resource.ToArray());
        Assert.NotEmpty(character.Character.Animations);
        character.Content.CheckAnimation(0, null, CancellationToken.None);
        pack.Close();
        pack.Dispose();
    }

    [Fact]
    public void ConcurrentReadsFromEveryInputKind()
    {
        string path = Path.Combine(Path.GetTempPath(), "characterpack-concurrency-" + Guid.NewGuid().ToString("N"));
        File.WriteAllBytes(path, ValidBytes);
        try
        {
            var packs = new[]
            {
                CharacterPack.Open(ValidBytes).Pack!, CharacterPack.Open(path).Pack!, CharacterPack.Open(new MemoryStream(ValidBytes)).Pack!,
                CharacterPack.Open(new ForwardOnlyStream(ValidBytes, 100)).Pack!,
            };
            foreach (var pack in packs)
            {
                var failures = new List<string>();
                var threads = Enumerable.Range(0, 8).Select(t => new Thread(() =>
                {
                    for (int i = 0; i < 20; i++)
                    {
                        string? problem = ((t + i) % 4) switch
                        {
                            0 => pack.ReadResource("speech").Error?.ToString(),
                            1 => pack.OpenCharacter("robot").Error?.ToString(),
                            2 => pack.ReadScript("intro", ["cs"]).Text == null ? "no text" : null,
                            _ => pack.ReadResource("hello", ["cs"]).Bytes.Length == RuntimeCharacterPcm60 ? null : "wrong variant",
                        };
                        if (problem != null) lock (failures) failures.Add(problem);
                    }
                })).ToArray();
                foreach (var thread in threads) thread.Start();
                foreach (var thread in threads) thread.Join();
                Assert.Empty(failures);
                Assert.Equal(1 + 8 * 20, pack.InflatedEntries);
                pack.Dispose();
            }
        }
        finally { File.Delete(path); }
    }

    static readonly int RuntimeCharacterPcm60 = CharacterRuntime.Tests.RuntimeCharacter.Pcm(60).Length;

    [Fact]
    public void ConcurrentCloseNeverCorruptsAReadInFlight()
    {
        for (int round = 0; round < 20; round++)
        {
            var pack = CharacterPack.Open(new MemoryStream(ValidBytes)).Pack!;
            var outcomes = new List<string>();
            var reader = new Thread(() =>
            {
                for (int i = 0; i < 50; i++)
                {
                    try
                    {
                        var r = pack.ReadResource("speech");
                        lock (outcomes) outcomes.Add(r.Succeeded ? "ok" : r.Error!.Code);
                    }
                    catch (ObjectDisposedException) { lock (outcomes) outcomes.Add("closed"); }
                }
            });
            reader.Start();
            pack.Close();
            reader.Join();
            Assert.All(outcomes, o => Assert.Contains(o, new[] { "ok", "closed" }));
        }
    }

    // ------------------------------------------------------------------ test streams

    internal sealed class ForwardOnlyStream(byte[]? data, int chunk) : Stream
    {
        public long Consumed { get; private set; }
        public bool Disposed { get; private set; }
        public bool Readable { get; set; } = true;
        public override int Read(byte[] buffer, int offset, int count)
        {
            ObjectDisposedException.ThrowIf(Disposed, this);
            int n = Math.Min(count, chunk);
            if (data != null) n = (int)Math.Min(n, data.Length - Consumed);
            if (data != null) Array.Copy(data, Consumed, buffer, offset, n); else Array.Fill(buffer, (byte)0x50, offset, n);
            Consumed += n;
            return n;
        }
        public override bool CanRead => Readable && !Disposed;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { Disposed = true; base.Dispose(disposing); }
    }

    /// <summary>A write-only, non-seekable view of a stream (so that ZipArchive writes data descriptors).</summary>
    internal sealed class ForwardOnlyWriter(Stream target) : Stream
    {
        public override void Write(byte[] buffer, int offset, int count) => target.Write(buffer, offset, count);
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => target.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    sealed class RecordingStream(byte[] data) : MemoryStream(data, writable: false)
    {
        public List<(long Offset, int Count)> Reads { get; } = [];
        public override int Read(byte[] buffer, int offset, int count) { long at = Position; int n = base.Read(buffer, offset, count); lock (Reads) Reads.Add((at, n)); return n; }
        public override int Read(Span<byte> buffer) { long at = Position; int n = base.Read(buffer); lock (Reads) Reads.Add((at, n)); return n; }
    }
}
