using System.Diagnostics;
using System.IO.Compression;
using CharacterRuntime.Pack.Tests.Kit;
using Xunit;

namespace CharacterRuntime.Pack.Tests;

/// <summary>Bounded cost: packages at the entry limit, decompression bombs and repeated reads stay fast. The bounds are generous (an
/// order of magnitude above the measured times) so that only a change of complexity fails them.</summary>
public sealed class PerformanceTests
{
    [Fact]
    public void APackageAtTheEntryLimitOpensAndValidatesQuickly()
    {
        var p = TestPack.Minimal();
        for (int i = 0; i < PackLimits.DefaultEntries - 2; i++)
            p.Resource($"r{i}", "text/plain", System.Text.Encoding.ASCII.GetBytes($"resource {i}"), path: $"res/{i / 100}/r{i}.txt");
        byte[] bytes = p.Build();
        var watch = Stopwatch.StartNew();
        var result = CharacterPack.Open(bytes);
        long open = watch.ElapsedMilliseconds;
        Assert.True(result.Succeeded, result.Error?.ToString());
        using var pack = result.Pack!;
        Assert.Equal(PackLimits.DefaultEntries, pack.Directory.Entries.Length);
        Assert.True(open < 2000, $"open took {open} ms");
        watch.Restart();
        Assert.Equal(PackValidationResult.Valid, pack.Validate(PackValidationLevel.Content).Result);
        Assert.True(watch.ElapsedMilliseconds < 5000, $"content validation took {watch.ElapsedMilliseconds} ms");
        watch.Restart();
        for (int i = 0; i < 2046; i += 7) Assert.True(pack.ReadResource($"r{i}").Succeeded);
        Assert.True(watch.ElapsedMilliseconds < 2000, $"reads took {watch.ElapsedMilliseconds} ms");
        // One entry more is refused before anything is read.
        p.Resource("extra", "text/plain", "x"u8.ToArray());
        Assert.Equal("entry-limit", p.Open().Error?.Code);
    }

    [Fact]
    public void ABombDeclaringASmallSizeStopsAtThatSize()
    {
        // 256 MiB of zeros compressed to about 250 KB, declared as 1 KiB: the read stops after inflating 1 KiB + 1 byte.
        byte[] compressed = TestZip.Deflate(new byte[256 * 1024 * 1024], CompressionLevel.SmallestSize);
        byte[] declared = new byte[1024];
        var p = TestPack.Minimal();
        p.Resource("bomb", "text/plain", declared);
        p.Zip = z => z.Items[^1].Compressed = compressed;
        using var pack = p.OpenValid();
        var watch = Stopwatch.StartNew();
        var read = pack.ReadResource("bomb");
        Assert.Equal("decompression", read.Error?.Code);
        Assert.True(watch.ElapsedMilliseconds < 1000, $"{watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void ABombDeclaringItsTrueSizeIsRefusedByTheLimitsBeforeInflation()
    {
        byte[] compressed = TestZip.Deflate(new byte[200 * 1024 * 1024], CompressionLevel.SmallestSize);
        var p = TestPack.Minimal();
        p.Resource("bomb", "text/plain", [0]);
        p.Zip = z => z.Items[^1].Compressed = compressed;
        var layout = p.ToZip().Build();
        // Declare the true size (200 MiB) in the central and local headers.
        layout.U32(layout.Central[^1] + TestZipLayout.CentralUncompressed, 200u * 1024 * 1024);
        layout.U32(layout.Local[^1] + TestZipLayout.LocalUncompressed, 200u * 1024 * 1024);
        var watch = Stopwatch.StartNew();
        var result = CharacterPack.Open(layout.Bytes);
        Assert.Equal("size-limit", result.Error?.Code);
        Assert.True(watch.ElapsedMilliseconds < 500, $"{watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void ManyEntriesSummingPastTheTotalLimitAreRefusedBeforeInflation()
    {
        // Nine 128 MiB entries (each within the entry limit) declare more than 1 GiB in total.
        var p = TestPack.Minimal();
        for (int i = 0; i < 9; i++) p.Resource($"b{i}", "text/plain", new byte[1024]);
        var layout = p.ToZip().Build();
        for (int i = 2; i < layout.Central.Length; i++)
        {
            layout.U32(layout.Central[i] + TestZipLayout.CentralUncompressed, (uint)PackLimits.DefaultEntryBytes);
            layout.U32(layout.Local[i] + TestZipLayout.LocalUncompressed, (uint)PackLimits.DefaultEntryBytes);
        }
        var result = CharacterPack.Open(layout.Bytes);
        Assert.Equal("size-limit", result.Error?.Code);
        Assert.Contains("total", result.Error!.Message);
    }

    [Fact]
    public void ALargeLegitimateEntryInflatesInBoundedTime()
    {
        byte[] data = new byte[64 * 1024 * 1024];
        for (int i = 0; i < data.Length; i += 4096) data[i] = (byte)('a' + (i >> 12) % 26);
        var p = TestPack.Minimal();
        p.Resource("big", "text/plain", data);
        using var pack = p.OpenValid();
        var watch = Stopwatch.StartNew();
        var read = pack.ReadResource("big");
        Assert.True(read.Succeeded, read.Error?.ToString());
        Assert.Equal(data.Length, read.Bytes.Length);
        Assert.True(watch.ElapsedMilliseconds < 5000, $"{watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void RepeatedReadsDoNotAccumulate()
    {
        using var pack = TestPack.Valid().OpenValid();
        var watch = Stopwatch.StartNew();
        long before = GC.GetTotalMemory(forceFullCollection: true);
        for (int i = 0; i < 2000; i++) Assert.True(pack.ReadResource("speech").Succeeded);
        long after = GC.GetTotalMemory(forceFullCollection: true);
        Assert.True(watch.ElapsedMilliseconds < 5000, $"{watch.ElapsedMilliseconds} ms");
        Assert.True(after - before < 4 * 1024 * 1024, $"{after - before} bytes retained");
    }

    [Fact]
    public void TheEndRecordSearchIsBounded()
    {
        // An archive of 16 MiB of noise with no end record: only the last 65,557 bytes are searched.
        var noise = new byte[16 * 1024 * 1024];
        new Random(1).NextBytes(noise);
        var watch = Stopwatch.StartNew();
        Assert.Equal("archive-structure", CharacterPack.Open(noise).Error?.Code);
        Assert.True(watch.ElapsedMilliseconds < 500, $"{watch.ElapsedMilliseconds} ms");
    }

    /// <summary>Measures the live heap while the script checker runs, after every character and resource has been checked.</summary>
    sealed class MeasuringChecker : IPackScriptChecker
    {
        public PackVersion SupportedVersion => new(1, 0);
        public long Live { get; private set; }
        public ScriptCheckResult Check(ScriptCheckRequest request)
        {
            Live = GC.GetTotalMemory(forceFullCollection: true);
            return FakeChecker.V10.Check(request);
        }
    }

    [Fact]
    public void ValidationHoldsOneEntryAtATime()
    {
        // CharacterPack.md §13: entries are read into memory one at a time. Six 40 MiB resources compress to a small archive; the
        // validator must not keep their bytes (or the characters' bytes) while it goes on to the next entry and to the scripts.
        const int size = 40 * 1024 * 1024;
        byte[] bytes;
        {
            var text = new byte[size];
            Array.Fill(text, (byte)'a');
            var p = TestPack.Minimal();
            for (int i = 0; i < 6; i++) p.Resource("r" + i, "text/plain", text);
            p.Script("main", "Version 1.0\nPublic Sub Main()\nEnd Sub\n");
            bytes = p.Build();
        }
        Assert.True(bytes.Length < 2 * 1024 * 1024, $"{bytes.Length} bytes");
        using var pack = CharacterPack.Open(bytes).Pack!;
        long before = GC.GetTotalMemory(forceFullCollection: true);
        var checker = new MeasuringChecker();
        var report = pack.Validate(PackValidationLevel.Deep, checker);
        Assert.Equal(PackValidationResult.Valid, report.Result);
        Assert.True(checker.Live - before < 2L * size, $"{checker.Live - before} bytes live while the scripts are checked");
    }

    [Fact]
    public void TheInflaterGrowsItsBufferWithTheOutput()
    {
        // A 2-byte stream (an empty final block) declaring 128 MiB: the output buffer must not be allocated for the declared size.
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 4; i++)
            Assert.Equal("decompression", InflationTests.Inflate([0x03, 0x00], [], declaredSize: 128L * 1024 * 1024)?.Code);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated < 16 * 1024 * 1024, $"{allocated} bytes allocated");
        // Output larger than the initial buffer still inflates exactly, and a declared size above the actual output is still refused.
        byte[] data = Enumerable.Range(0, 300_000).Select(i => (byte)(i * 31 % 253)).ToArray();
        Assert.Null(InflationTests.Inflate(TestZip.Deflate(data), data));
        Assert.Equal("decompression", InflationTests.Inflate(TestZip.Deflate(data), data, declaredSize: data.Length + 1)?.Code);
        Assert.Equal("decompression", InflationTests.Inflate(TestZip.Deflate(data), data, declaredSize: data.Length - 1)?.Code);
    }

    [Fact]
    public void ReadingWhileClosingFailsOnlyWithObjectDisposedException()
    {
        // A memory input closed by one thread while others read must not let ArgumentOutOfRangeException (an empty memory) escape.
        var unexpected = new System.Collections.Concurrent.ConcurrentBag<Exception>();
        byte[] data = new byte[4096];
        for (int round = 0; round < 200; round++)
        {
            var input = PackInput.FromMemory(data);
            using var start = new ManualResetEventSlim();
            var readers = Enumerable.Range(0, 4).Select(_ => new Thread(() =>
            {
                start.Wait();
                Span<byte> buffer = stackalloc byte[16];
                try { for (int i = 0; i < 2000; i++) input.Read(4000, buffer); }
                catch (ObjectDisposedException) { }
                catch (Exception ex) { unexpected.Add(ex); }
            })).ToArray();
            foreach (var t in readers) t.Start();
            start.Set();
            input.Dispose();
            foreach (var t in readers) t.Join();
            Assert.Throws<ObjectDisposedException>(() => input.Read(0, new byte[1]));
        }
        Assert.Empty(unexpected);
    }
}
