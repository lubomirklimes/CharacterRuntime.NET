using System.IO.Compression;
using CharacterRuntime.Pack.Tests.Kit;
using Xunit;

namespace CharacterRuntime.Pack.Tests;

/// <summary>V-5 (CharacterScript.md §20) and CharacterPack.md §10.2 step 1: what <see cref="DeflateStream"/> reports on this runtime, and
/// proof that <see cref="EntryInflater"/> enforces the bounded-inflation profile with it: exact acceptance, every truncation, trailing
/// bytes, size bounds, malformed data, for crafted (stored, fixed, dynamic, multi-block, empty, byte-aligned and mid-byte endings) and
/// compressor-made streams.</summary>
public sealed class InflationTests
{
    // ------------------------------------------------------------------ facts about the platform inflater (evidence for V-5)

    static byte[] RawInflate(byte[] input, out long consumed)
    {
        var source = new MemoryStream(input);
        using var z = new DeflateStream(source, CompressionMode.Decompress);
        var output = new MemoryStream();
        var buffer = new byte[4096]; int n;
        while ((n = z.Read(buffer)) > 0) output.Write(buffer, 0, n);
        consumed = source.Position;
        return output.ToArray();
    }

    [Fact]
    public void PlatformInflaterIgnoresTrailingDataAndReadsAheadOfTheStreamEnd()
    {
        byte[] data = Enumerable.Range(0, 5000).Select(i => (byte)(i * 7 % 251)).ToArray();
        byte[] compressed = TestZip.Deflate(data);
        byte[] trailing = [.. compressed, 1, 2, 3, 4, 5];
        Assert.Equal(data, RawInflate(trailing, out long consumed));
        // No error, and the base stream position does not reveal where the DEFLATE data ended (it buffered everything).
        Assert.Equal(trailing.Length, consumed);
    }

    [Fact]
    public void PlatformInflaterReportsTruncationAsAnOrdinaryEndOfStream()
    {
        byte[] data = Enumerable.Range(0, 5000).Select(i => (byte)(i * 7 % 251)).ToArray();
        byte[] compressed = TestZip.Deflate(data);
        int silent = 0;
        for (int cut = 1; cut < compressed.Length; cut++)
        {
            try { RawInflate(compressed[..cut], out _); silent++; }
            catch (InvalidDataException) { }
        }
        // Most truncations end without any exception: the API alone cannot detect them.
        Assert.True(silent > compressed.Length / 2, $"{silent} of {compressed.Length - 1} truncations were silent.");
        // Losing only the end of the final block even yields the complete output.
        Assert.Equal(data, RawInflate(compressed[..^1], out _));
    }

    [Fact]
    public void PlatformInflaterRefusesMalformedDataWithInvalidDataException()
    {
        Assert.Throws<InvalidDataException>(() => RawInflate([0xFF, 0xFF, 0xFF, 0xFF], out _));
        Assert.Throws<InvalidDataException>(() => RawInflate([0x07, 0x00], out _)); // reserved block type 3
        Assert.Throws<InvalidDataException>(() => RawInflate([0x01, 0x05, 0x00, 0x00, 0x00, 1, 2, 3, 4, 5], out _)); // LEN/NLEN mismatch
    }

    [Fact]
    public void PlatformInflaterRequestsInputOnlyWhenItHasConsumedAllInputGiven()
    {
        // The property the slice method relies on: with one byte per base read, the inflater stops requesting input exactly after the
        // last byte of the DEFLATE data and never touches the bytes that follow.
        foreach (var level in new[] { CompressionLevel.Fastest, CompressionLevel.Optimal, CompressionLevel.SmallestSize, CompressionLevel.NoCompression })
        {
            byte[] data = Enumerable.Range(0, 3000).Select(i => (byte)(i * i % 97)).ToArray();
            byte[] compressed = TestZip.Deflate(data, level);
            var probe = new OneByteStream([.. compressed, 0x03, 0x00, 0x55]);
            using var z = new DeflateStream(probe, CompressionMode.Decompress);
            var buffer = new byte[100_000]; int total = 0, n;
            while ((n = z.Read(buffer, total, buffer.Length - total)) > 0) total += n;
            Assert.Equal(data.Length, total);
            Assert.Equal(compressed.Length, probe.Handed);
            Assert.Equal(0, probe.EmptyReads);
        }
    }

    sealed class OneByteStream(byte[] data) : Stream
    {
        public int Handed { get; private set; }
        public int EmptyReads { get; private set; }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (Handed == data.Length) { EmptyReads++; return 0; }
            buffer[offset] = data[Handed++]; return 1;
        }
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException(); public override long Position { get => Handed; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    // ------------------------------------------------------------------ the bounded inflater

    /// <summary>Inflates <paramref name="compressed"/> as one deflated entry declaring <paramref name="data"/> (its size and CRC-32).</summary>
    internal static PackDiagnostic? Inflate(byte[] compressed, byte[] data, long? declaredSize = null)
    {
        var entry = new ZipEntry
        {
            Name = "e", Index = 0, NameBytes = "e"u8.ToArray(), Extra = [], Method = 8, Crc = Crc32.Compute(data), CompressedSize = compressed.Length,
            UncompressedSize = declaredSize ?? data.Length, DataOffset = 3, End = 3 + compressed.Length,
        };
        // The entry's bytes sit inside a larger buffer, between unrelated bytes, as in an archive.
        byte[] archive = [0xAA, 0xBB, 0xCC, .. compressed, 0x03, 0x00, 0xFF, 0x50, 0x4B];
        using var input = PackInput.FromMemory(archive);
        var output = EntryInflater.Read(input, entry, out var error);
        if (error == null) Assert.Equal(data, output);
        else Assert.Null(output);
        return error;
    }

    static void AssertProfile(byte[] compressed, byte[] expected, string label)
    {
        Assert.True(Inflate(compressed, expected) == null, $"{label}: the exact stream is refused.");
        for (int cut = 0; cut < compressed.Length; cut++)
        {
            var error = Inflate(compressed[..cut], expected);
            Assert.True(error is { Code: "decompression" }, $"{label}: truncation to {cut} of {compressed.Length} bytes was accepted.");
        }
        byte[][] tails = [[0x00], [0xFF], [0x03, 0x00], [0x03], [0x01, 0x00, 0x00, 0xFF, 0xFF], [.. compressed.Take(4)], [0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]];
        foreach (var tail in tails)
            Assert.True(Inflate([.. compressed, .. tail], expected) is { Code: "decompression" }, $"{label}: {tail.Length} trailing byte(s) accepted.");
        for (int n = 1; n <= 9; n++)
            Assert.True(Inflate([.. compressed, .. Enumerable.Range(0, n).Select(i => (byte)(0x5A + i))], expected) is { Code: "decompression" }, $"{label}: {n} trailing bytes accepted.");
        if (expected.Length > 0)
        {
            Assert.True(Inflate(compressed, expected, expected.Length - 1) is { Code: "decompression" }, $"{label}: output beyond the declared size accepted.");
            Assert.True(Inflate(compressed, expected, 0) is { Code: "decompression" }, $"{label}: output beyond a zero declared size accepted.");
        }
        Assert.True(Inflate(compressed, [.. expected, 0], expected.Length + 1) is { Code: "decompression" }, $"{label}: a short output accepted.");
    }

    static void AssertPlatformDecodes(byte[] compressed, byte[] expected) => Assert.Equal(expected, RawInflate(compressed, out _));

    [Fact]
    public void CraftedSingleBlocksOfEveryTypeAndEmptyStreams()
    {
        var cases = new List<(string, DeflateWriter)>
        {
            ("empty stored", new DeflateWriter().Stored([], final: true)),
            ("empty fixed", new DeflateWriter().FixedLiterals([], final: true)),
            ("empty dynamic", new DeflateWriter().Dynamic([], final: true)),
            ("stored", new DeflateWriter().Stored([1, 2, 3, 4, 5], final: true)),
            ("fixed literals", new DeflateWriter().FixedLiterals("hello, world"u8.ToArray(), final: true)),
            ("fixed high literals", new DeflateWriter().FixedLiterals([200, 201, 255, 144, 143, 0], final: true)),
            ("fixed matches", new DeflateWriter().Fixed([('a', 0, 0), ('b', 0, 0), (0, 10, 2), (0, 3, 1), ('c', 0, 0), (0, 7, 4)], final: true)),
            ("dynamic", new DeflateWriter().Dynamic("the quick brown fox jumps over the lazy dog"u8.ToArray(), final: true)),
            ("dynamic one symbol", new DeflateWriter().Dynamic([7, 7, 7, 7], final: true)),
            ("dynamic all bytes", new DeflateWriter().Dynamic(Enumerable.Range(0, 256).Select(i => (byte)i).ToArray(), final: true)),
        };
        foreach (var (label, writer) in cases)
        {
            byte[] compressed = writer.ToArray();
            AssertPlatformDecodes(compressed, writer.Expected);
            AssertProfile(compressed, writer.Expected, label);
        }
    }

    [Fact]
    public void CraftedMultiBlockStreamsEndingOnAndBetweenByteBoundaries()
    {
        int aligned = 0, midByte = 0;
        // Fixed blocks of n literals end after 3 + 8n + 7 bits (literals below 144); with 9-bit literals the end moves through every bit.
        for (int lows = 0; lows < 8; lows++)
            for (int highs = 0; highs < 8; highs++)
            {
                var data = Enumerable.Repeat((byte)'x', lows).Concat(Enumerable.Repeat((byte)200, highs)).ToArray();
                var writer = new DeflateWriter().Stored([9, 8, 7], final: false).FixedLiterals(data, final: false).Dynamic(data, final: false).FixedLiterals(data, final: true);
                if (writer.BitLength % 8 == 0) aligned++; else midByte++;
                byte[] compressed = writer.ToArray();
                AssertPlatformDecodes(compressed, writer.Expected);
                AssertProfile(compressed, writer.Expected, $"multi-block {lows}/{highs} ({writer.BitLength} bits)");
            }
        Assert.True(aligned > 0 && midByte > 0, $"aligned {aligned}, mid-byte {midByte}");
    }

    [Fact]
    public void RandomCraftedStreams()
    {
        var random = new Random(5); // deterministic test data
        int aligned = 0;
        for (int round = 0; round < 250; round++)
        {
            var writer = new DeflateWriter();
            int blocks = random.Next(1, 5);
            for (int b = 0; b < blocks; b++)
            {
                bool final = b == blocks - 1;
                var data = new byte[random.Next(0, 40)];
                random.NextBytes(data);
                if (random.Next(3) == 0) for (int i = 0; i < data.Length; i++) data[i] = (byte)('a' + data[i] % 4);
                switch (random.Next(4))
                {
                    case 0: writer.Stored(data, final); break;
                    case 1: writer.FixedLiterals(data, final); break;
                    case 2: writer.Dynamic(data, final); break;
                    default:
                        var items = new List<(int, int, int)> { (data.Length > 0 ? data[0] : 1, 0, 0) };
                        for (int i = 0; i < data.Length; i++) items.Add(i % 3 == 0 ? (0, 3 + data[i] % 8, 1) : (data[i], 0, 0));
                        writer.Fixed(items, final);
                        break;
                }
            }
            if (writer.BitLength % 8 == 0) aligned++;
            byte[] compressed = writer.ToArray();
            AssertPlatformDecodes(compressed, writer.Expected);
            AssertProfile(compressed, writer.Expected, $"random {round}");
        }
        Assert.True(aligned > 5, $"only {aligned} byte-aligned endings");
    }

    [Fact]
    public void CompressorStreamsOfEveryLevelAndKindOfData()
    {
        var random = new Random(11);
        List<byte[]> inputs =
        [
            [], [42], new byte[70_000], Enumerable.Range(0, 70_000).Select(i => (byte)(i % 251)).ToArray(),
            System.Text.Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(0, 3000).Select(i => $"line {i} of text; "))),
        ];
        var noise = new byte[100_000]; random.NextBytes(noise); inputs.Add(noise);
        foreach (var data in inputs)
            foreach (var level in new[] { CompressionLevel.Fastest, CompressionLevel.Optimal, CompressionLevel.SmallestSize, CompressionLevel.NoCompression })
            {
                byte[] compressed = TestZip.Deflate(data, level);
                Assert.Null(Inflate(compressed, data));
                // Every truncation of short streams; a spread of truncation points of long ones (the long ones' tails exhaustively).
                IEnumerable<int> cuts = compressed.Length <= 4096 ? Enumerable.Range(0, compressed.Length)
                    : Enumerable.Range(0, 64).Select(i => i * compressed.Length / 64).Concat(Enumerable.Range(compressed.Length - 300, 300));
                foreach (int cut in cuts) Assert.Equal("decompression", Inflate(compressed[..cut], data)?.Code);
                for (int n = 1; n <= 5; n++) Assert.Equal("decompression", Inflate([.. compressed, .. new byte[n]], data)?.Code);
                Assert.Equal("decompression", Inflate([.. compressed, .. TestZip.Deflate([1, 2, 3])], data)?.Code);
            }
    }

    [Fact]
    public void BombsStopAtTheDeclaredSizeWithoutProducingMore()
    {
        byte[] zeros = new byte[64 * 1024 * 1024];
        byte[] compressed = TestZip.Deflate(zeros, CompressionLevel.SmallestSize);
        Assert.True(compressed.Length < 100_000, $"ratio too low: {compressed.Length}");
        // Declared 1 MiB: the inflater is stopped at 1 MiB (the output buffer is exactly the declared size).
        byte[] declared = new byte[1024 * 1024];
        var entry = new ZipEntry
        {
            Name = "bomb", Index = 0, NameBytes = [], Extra = [], Method = 8, Crc = Crc32.Compute(declared), CompressedSize = compressed.Length,
            UncompressedSize = declared.Length, DataOffset = 0, End = compressed.Length,
        };
        var input = new CountingInput(compressed);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Null(EntryInflater.Read(input, entry, out var error));
        Assert.Equal("decompression", error!.Code);
        Assert.Contains("exceed", error.Message);
        // Only the compressed bytes needed for about 1 MiB of output were read, not the whole bomb.
        Assert.True(input.BytesRead < compressed.Length / 8 + EntryInflater.SliceBytes * 2, $"{input.BytesRead} of {compressed.Length} compressed bytes read");
        Assert.True(watch.ElapsedMilliseconds < 5000, $"{watch.ElapsedMilliseconds} ms");
        // The complete bomb with its true size is accepted (the bound is the declared size, not a ratio).
        Assert.Null(Inflate(compressed, zeros));
    }

    [Fact]
    public void StoredEntriesAreCopiedAndChecked()
    {
        byte[] data = [1, 2, 3];
        var entry = new ZipEntry { Name = "s", Index = 0, NameBytes = [], Extra = [], Method = 0, Crc = Crc32.Compute(data), CompressedSize = 3, UncompressedSize = 3, DataOffset = 1, End = 4 };
        using var input = PackInput.FromMemory(new byte[] { 9, 1, 2, 3, 9 });
        Assert.Equal(data, EntryInflater.Read(input, entry, out var error));
        Assert.Null(error);
        using var bad = PackInput.FromMemory(new byte[] { 9, 1, 2, 4, 9 });
        Assert.Null(EntryInflater.Read(bad, entry, out error));
        Assert.Equal("decompression", error!.Code);
        Assert.Contains("CRC-32", error.Message);
    }

    [Fact]
    public void MalformedDataAndWrongCrcAreDecompressionErrors()
    {
        byte[] data = "payload"u8.ToArray();
        Assert.Equal("decompression", Inflate([0x07, 0x00], data)?.Code);
        Assert.Equal("decompression", Inflate([0x01, 0x05, 0x00, 0x00, 0x00, 1, 2, 3, 4, 5], [1, 2, 3, 4, 5])?.Code);
        Assert.Equal("decompression", Inflate([], data)?.Code);
        var good = TestZip.Deflate(data);
        var entry = new ZipEntry { Name = "c", Index = 0, NameBytes = [], Extra = [], Method = 8, Crc = 1, CompressedSize = good.Length, UncompressedSize = data.Length, DataOffset = 0, End = good.Length };
        using var input = PackInput.FromMemory(good);
        Assert.Null(EntryInflater.Read(input, entry, out var error));
        Assert.Contains("CRC-32", error!.Message);
    }

    /// <summary>CharacterPack.md §10.2 exact terms: the code-set and symbol rules of zlib's <c>inflate</c>. Every stream is one final block
    /// that decodes to its expected bytes if the rule is not checked (Apple's <c>Compression</c> framework accepts the incomplete codes,
    /// §2.3). Dynamic blocks: HLIT 0; the lengths given for 'a', 'b' and 256, and the distance code lengths.</summary>
    [Theory]
    [InlineData("05E1810900300CC330DC2AFF7F842519", "aba", true)]      // a 1, b 2, 256 2; distances 1, 1 (complete)
    [InlineData("05E0810900300CC330DC2AFF7F842503", "aba", true)]      // distances: one code of length 1 (allowed incomplete)
    [InlineData("05E0810900300CC330DC2AFF7F849101", "aba", true)]      // distances: no codes
    [InlineData("05E1810900300CC330DC2AFF7F84850C", "aba", true)]      // distances 1, 0
    [InlineData("05E0810900300CC330FCFFB500", "", true)]               // only 256, length 1 (allowed incomplete)
    [InlineData("05E0810900300CC330DCAAFF9F1002", "a", true)]          // a 1, 256 1
    [InlineData("05E1810900300CC330DC6AFF7F842524", "aba", false)]     // literal/length code incomplete: a 2, b 2, 256 2
    [InlineData("05E0810900300CC330FCFFB501", "", false)]              // only 256, length 2 (incomplete)
    [InlineData("05E1810900300CC330DC2AFD7F842405", "aba", false)]     // literal/length code over-subscribed
    [InlineData("05E1810900300CC330DC2AFF7F846D19", "aba", false)]     // distances 2, 2 (incomplete)
    [InlineData("05E0810900300CC330DC2AFF7F842D03", "aba", false)]     // distances: one code of length 2 (incomplete)
    [InlineData("05E2810900300CC330DC2AFF7F8425C9", "aba", false)]     // distances 1, 1, 1 (over-subscribed)
    [InlineData("4B040200", "aaaa", true)]                             // fixed: 'a', then length 3 at distance 1
    [InlineData("030200", "aaa", false)]                               // fixed: a match before any output (distance too far back)
    [InlineData("4B044200", "aaaa", false)]                            // fixed: 'a', then distance 2 (too far back)
    [InlineData("4B1C0300", "a", false)]                               // fixed: literal/length symbol 286
    [InlineData("4B043E00", "aaaa", false)]                            // fixed: distance symbol 30
    public void CodeSetsAndSymbolsFollowZlib(string hex, string expected, bool valid)
    {
        var error = Inflate(Convert.FromHexString(hex), System.Text.Encoding.ASCII.GetBytes(expected));
        Assert.True(valid ? error == null : error is { Code: "decompression" }, error?.ToString() ?? "accepted");
    }

    [Fact]
    public void PaddingBitsAfterTheFinalBlockAreIgnoredAndASyncFlushIsNotAnEnd()
    {
        // 03 00: the end-of-block code ends at bit 9; the 6 high bits of the second byte are padding, whatever their values.
        foreach (byte last in new byte[] { 0x00, 0x04, 0xFC }) Assert.Null(Inflate([0x03, last], []));
        // A stream ending with an empty non-final stored block (a sync flush) has not ended.
        byte[] data = "flushed"u8.ToArray();
        var output = new MemoryStream();
        using (var z = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true)) { z.Write(data); z.Flush(); }
        byte[] flushed = output.ToArray()[..^2];   // .NET's Dispose appends 03 00 (the final block) after the 00 00 FF FF of Flush
        Assert.Equal([0x00, 0x00, 0xFF, 0xFF], flushed[^4..]);
        Assert.Contains("truncated", Inflate(flushed, data)!.Message);
        Assert.Null(Inflate([.. flushed, 0x03, 0x00], data));
    }

    [Fact]
    public void AnEmptyDeflatedEntryNeedsAFinalBlock()
    {
        // .NET's compressor writes nothing for empty input; RFC 1951 needs at least one final block (03 00 is the shortest).
        var dotnet = new MemoryStream();
        using (new DeflateStream(dotnet, CompressionLevel.Optimal, leaveOpen: true)) { }
        Assert.Equal(0, dotnet.Length);
        Assert.Equal("decompression", Inflate([], [])?.Code);
        Assert.Null(Inflate([0x03, 0x00], []));
        Assert.Null(Inflate([0x01, 0x00, 0x00, 0xFF, 0xFF], []));
    }

    [Fact]
    public void InputFailuresAreNotMistakenForDecompressionErrors()
    {
        var input = PackInput.FromMemory(TestZip.Deflate([1, 2, 3]));
        var entry = new ZipEntry { Name = "x", Index = 0, NameBytes = [], Extra = [], Method = 8, Crc = 0, CompressedSize = 5, UncompressedSize = 3, DataOffset = 0, End = 5 };
        input.Dispose();
        Assert.Throws<ObjectDisposedException>(() => EntryInflater.Read(input, entry, out _));
    }

    [Fact]
    public void Crc32MatchesTheStandardCheckValue()
    {
        Assert.Equal(0xCBF43926u, Crc32.Compute("123456789"u8));
        Assert.Equal(0u, Crc32.Compute([]));
        Assert.Equal(Crc32.Compute("123456789"u8), Crc32.Append(Crc32.Compute("1234"u8), "56789"u8));
    }

    sealed class CountingInput(byte[] data) : PackInput
    {
        public long BytesRead { get; private set; }
        public override long Length => data.Length;
        public override void Read(long offset, Span<byte> destination) { BytesRead += destination.Length; data.AsSpan((int)offset, destination.Length).CopyTo(destination); }
        public override void Dispose() { }
    }
}
