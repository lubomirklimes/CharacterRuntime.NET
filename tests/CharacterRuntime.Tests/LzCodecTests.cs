using System.Diagnostics;
using CharacterRuntime.Acs;
using Xunit;

namespace CharacterRuntime.Tests;

/// <summary>Independent conformance tests of the ACS LZ codec. Streams are built and parsed with the test kit in
/// LzTestKit.cs, written from the documented bit layout; expected outputs come from token semantics, not from any decoder.
/// The token layout is specified in conformance/specifications/ACS.md and was verified against Microsoft Agent 6.1; a small set of
/// golden vectors is embedded in LzGoldenVectors.cs.</summary>
public class LzCodecTests
{
    const int Size = 19200;                 // 160 × 120, the size of the native fixture images
    const int MaxDistance = 1_053_247;

    // ------------------------------------------------------------------------------------------------------------- helpers

    static void AssertBytes(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual, string what)
    {
        if (expected.SequenceEqual(actual)) return;
        int at = expected.CommonPrefixLength(actual);
        Assert.Fail($"{what}: lengths {expected.Length}/{actual.Length}, first difference at {at}" +
            (at < expected.Length && at < actual.Length ? $" (expected {expected[at]}, actual {actual[at]})" : ""));
    }

    static List<LzToken> Literals(LzRng rng, int count)
    {
        var list = new List<LzToken>(count);
        for (int i = 0; i < count; i++) list.Add(LzToken.Lit(rng.Next(1, 249)));
        return list;
    }

    /// <summary><paramref name="at"/> random literals, one match, then literals up to <paramref name="size"/>.</summary>
    static List<LzToken> MatchVector(LzRng rng, int at, LzToken match, int size = Size)
    {
        var tokens = Literals(rng, at);
        tokens.Add(match);
        int rest = size - at - match.B;
        if (rest > 0) tokens.AddRange(Literals(rng, rest));
        return tokens;
    }

    /// <summary>Builds the stream (end marker, 1-padding, 5 × FF), checks the kit against itself (parser reads back the written
    /// tokens) and requires the decoder to produce the model output in both modes, and without an end marker (6 × FF) in image mode.</summary>
    static (byte[] Stream, byte[] Expected, LzParsed Parsed) AssertDecodes(IReadOnlyList<LzToken> tokens, int size)
    {
        var (expected, written, error) = LzKit.Model(tokens, size);
        Assert.Null(error);
        Assert.Equal(size, written);
        var stream = LzKit.Build(tokens);
        var parsed = LzKit.Parse(stream);
        Assert.Null(parsed.Error);
        Assert.True(parsed.EndMarker);
        Assert.True(parsed.TrailingFf >= 6, "the kit's own streams must meet the native 6-FF rule");
        Assert.Equal(tokens.Count, parsed.Tokens.Count);
        for (int i = 0; i < tokens.Count; i++)
            if (tokens[i].Kind != parsed.Tokens[i].Kind || tokens[i].A != parsed.Tokens[i].A || tokens[i].B != parsed.Tokens[i].B)
                Assert.Fail($"kit parser disagrees with kit writer at token {i}: {tokens[i]} / {parsed.Tokens[i]}");
        AssertBytes(expected, ImageCompression.Decode(stream, size), "image mode");
        AssertBytes(expected, ImageCompression.Decode(stream, size, default, requireCompleteStream: true), "complete-stream mode");
        AssertBytes(expected, ImageCompression.Decode(LzKit.Build(tokens, LzTail.None, guard: 6), size), "no end marker, 6 FF");
        return (stream, expected, parsed);
    }

    static void AssertRefused(byte[] stream, int size)
    {
        var lenient = Assert.Throws<AcsFormatException>(() => ImageCompression.Decode(stream, size));
        Assert.Equal("compression", lenient.Code);
        Assert.True(lenient.IsUndecodableImage);
        var strict = Assert.Throws<AcsFormatException>(() => ImageCompression.Decode(stream, size, default, requireCompleteStream: true));
        Assert.Equal("compression", strict.Code);
    }

    /// <summary>Decodes arbitrary bytes: the only acceptable outcomes are a buffer of the requested size or AcsFormatException.</summary>
    static byte[]? DecodeOrRefuse(byte[] stream, int size, bool strict)
    {
        try
        {
            var output = ImageCompression.Decode(stream, size, default, strict);
            Assert.Equal(size, output.Length);
            return output;
        }
        catch (AcsFormatException) { return null; }
    }

    static Task Bounded(Action action, int seconds) => Task.Run(action).WaitAsync(TimeSpan.FromSeconds(seconds));

    // ----------------------------------------------------------------------------------------------- 1. the kit itself

    [Fact]
    public void Kit_HandComputedStreams_AreBitExactAndDecode()
    {
        // 'A' = 0x41: bits (LSB first from byte 1) 0 | 1000 0010, then 24 ones, 1-padding, five FF.
        var one = LzKit.Build([LzToken.Lit(0x41)]);
        Assert.Equal("0082FEFFFFFFFFFFFFFFFF", Convert.ToHexString(one));
        Assert.Equal("A"u8.ToArray(), ImageCompression.Decode(one, 1, default, true));
        // 'A', then class 1 match distance 1 length 2 = 1 0 000000 0 (9 bits), end marker.
        var run = LzKit.Build([LzToken.Lit(0x41), LzToken.Match(1, 2)]);
        Assert.Equal("008202FCFFFFFFFFFFFFFFFF", Convert.ToHexString(run));
        Assert.Equal("AAA"u8.ToArray(), ImageCompression.Decode(run, 3, default, true));
        // Empty stream: header, end marker, guard.
        var empty = LzKit.Build([]);
        Assert.Equal("00FFFFFFFFFFFFFFFF", Convert.ToHexString(empty));
        Assert.Empty(ImageCompression.Decode(empty, 0, default, true));
    }

    [Fact]
    public void Kit_TokenSizes_MatchTheNativeTokenTable()
    {
        Assert.Equal(8 + 1, LzKit.MatchBits(1, 2));
        Assert.Equal(8 + 1, LzKit.MatchBits(64, 2));
        Assert.Equal(12 + 1, LzKit.MatchBits(65, 2));
        Assert.Equal(12 + 1, LzKit.MatchBits(576, 2));
        Assert.Equal(16 + 1, LzKit.MatchBits(577, 2));
        Assert.Equal(16 + 1, LzKit.MatchBits(4672, 2));
        Assert.Equal(24 + 1, LzKit.MatchBits(4673, 3));
        Assert.Equal(24 + 3, LzKit.MatchBits(4673, 4));
        Assert.Equal(24 + 23, LzKit.MatchBits(MaxDistance, 4097));
        Assert.Equal(8 + 23, LzKit.MatchBits(1, 4096));
        // The writer produces exactly that many bits.
        foreach (var (distance, length) in new[] { (1, 2), (64, 4096), (65, 3), (576, 17), (577, 2), (4672, 4096), (4673, 3), (MaxDistance, 4097) })
        {
            var writer = new LzBitWriter();
            LzKit.Write(writer, LzToken.Match(distance, length));
            Assert.Equal(LzKit.MatchBits(distance, length), writer.BitLength - 8);
        }
    }

    // ----------------------------------------------------------------------------------- 2. golden data (native fixtures)

    [Fact]
    public void Golden_MixedTransitions_DecodesToTheNativelyVerifiedOutput()
    {
        var vector = LzGoldenVectors.All.Single(v => v.Name == "mixed-transitions");
        var stream = Convert.FromBase64String(vector.StreamBase64);
        Assert.Equal(vector.ExpectedSha256, LzKit.Sha256(ImageCompression.Decode(stream, vector.Size)));
        Assert.Equal(vector.ExpectedSha256, LzKit.Sha256(ImageCompression.Decode(stream, vector.Size, default, true)));
        // The kit agrees with the golden stream in both directions: parser + model give the same output, writer gives the same bytes.
        var parsed = LzKit.Parse(stream);
        Assert.Null(parsed.Error);
        Assert.True(parsed.EndMarker);
        Assert.Equal(vector.Size, parsed.DecodedLength);
        Assert.Equal(vector.ExpectedSha256, LzKit.Sha256(LzKit.Replay(parsed)));
        var rebuilt = LzKit.Build(parsed.Tokens.Select(t => t.IsMatch ? LzToken.Match(t.A, t.B) : LzToken.Lit(t.A)));
        AssertBytes(stream, rebuilt, "kit writer against the golden stream");
        for (int @class = 1; @class <= 4; @class++)
            Assert.Contains(parsed.Tokens, t => t.IsMatch && LzKit.ClassOf(t.Distance) == @class);
    }

    [Fact]
    public void Golden_K14_IsRefused_AndTheKitStopsWhereTheNativeDecoderStops()
    {
        var vector = LzGoldenVectors.All.Single(v => v.Name == "k14-16385");
        var stream = Convert.FromBase64String(vector.StreamBase64);
        AssertRefused(stream, vector.Size);
        var parsed = LzKit.Parse(stream);
        Assert.Equal("k>11", parsed.Error);
        Assert.Equal(vector.ModelWritten, parsed.DecodedLength);
        var prefix = new byte[vector.Size];
        LzKit.Replay(parsed).CopyTo(prefix, 0);
        Assert.Equal(vector.ExpectedSha256, LzKit.Sha256(prefix));       // decoded prefix, rest untouched (zero)
        // The kit's forced-k writer reproduces the golden bits of the illegal token.
        var writer = new LzBitWriter();
        foreach (var token in parsed.Tokens) LzKit.Write(writer, LzToken.Lit(token.A));
        LzKit.Write(writer, LzToken.MatchK(1, 16385, 14));
        int whole = (int)(writer.BitLength / 8);
        writer.Align(0);
        AssertBytes(stream.AsSpan(0, whole), writer.ToArray().AsSpan(0, whole), "kit k = 14 token against the golden stream");
    }

    [Fact]
    public void Golden_Truncated_IsRefused()
    {
        var vector = LzGoldenVectors.All.Single(v => v.Name == "bad-truncated");
        var stream = Convert.FromBase64String(vector.StreamBase64);
        Assert.Equal(4000, stream.Length);
        AssertRefused(stream, vector.Size);
        Assert.Equal("truncated", LzKit.Parse(stream).Error);
    }

    // ------------------------------------------------------------------------------------ 2. decoder conformance (rebuilt)

    public static TheoryData<int> ClassBoundaryDistances => [1, 2, 63, 64, 65, 66, 575, 576, 577, 578, 4671, 4672, 4673, 4674, 8000, 18000];

    [Theory, MemberData(nameof(ClassBoundaryDistances))]
    public void Decode_DistanceClassBoundaries(int distance)
    {
        var rng = new LzRng(704 + (ulong)distance);
        int at = Math.Max(distance, 40) + 17;
        var (_, _, parsed) = AssertDecodes(MatchVector(rng, at, LzToken.Match(distance, 6)), Size);
        var match = parsed.Tokens.Single(t => t.IsMatch);
        int head = distance <= 64 ? 8 : distance <= 576 ? 12 : distance <= 4672 ? 16 : 24;
        Assert.Equal(head + 5, match.Bits);      // length 6: value 5 near, value 4 far, both k = 2 (2k + 1 = 5 bits)
        // The smallest position at which the distance is legal: the copy starts at byte 0.
        AssertDecodes(MatchVector(rng, distance, LzToken.Match(distance, 6), distance + 40), distance + 40);
    }

    [Theory]
    [InlineData(MaxDistance, 50, 2000)]
    [InlineData(MaxDistance - 1, 50, 2000)]
    [InlineData(MaxDistance, 0, 4097)]
    [InlineData(MaxDistance, 1, 3)]
    public void Decode_MaximumFarDistance(int distance, int extra, int length)
    {
        var rng = new LzRng(1_053_247 + (ulong)length);
        int size = distance + extra + length + 64;
        var (stream, expected, parsed) = AssertDecodes(MatchVector(rng, distance + extra, LzToken.Match(distance, length), size), size);
        var match = parsed.Tokens.Single(t => t.IsMatch);
        Assert.Equal(distance, match.Distance);
        AssertBytes(expected.AsSpan(extra, length), expected.AsSpan(distance + extra, length), "model sanity");
        Assert.True(stream.Length > distance);
    }

    [Theory]
    [InlineData(7, 2, 300)]
    [InlineData(200, 2, 300)]
    [InlineData(2000, 2, 3000)]
    [InlineData(5000, 3, 6000)]      // far class: bias 2, minimum 3
    [InlineData(4673, 3, 4673)]
    public void Decode_MinimumLengths(int distance, int length, int at)
    {
        var (_, _, parsed) = AssertDecodes(MatchVector(new LzRng(11), at, LzToken.Match(distance, length)), Size);
        var match = parsed.Tokens.Single(t => t.IsMatch);
        Assert.Equal(0, match.K);
        Assert.Equal(length, LzKit.MinLength(distance));
    }

    [Theory]
    [InlineData(1, 4096)]
    [InlineData(64, 4096)]
    [InlineData(65, 4096)]
    [InlineData(576, 4096)]
    [InlineData(577, 4096)]
    [InlineData(4672, 4096)]
    [InlineData(4673, 4097)]
    [InlineData(4673, 4096)]
    [InlineData(5000, 4097)]
    [InlineData(18000, 4097)]
    public void Decode_MaximumLengths(int distance, int length)
    {
        int size = distance + 4097 + 300;
        var (_, _, parsed) = AssertDecodes(MatchVector(new LzRng(12), distance + 100, LzToken.Match(distance, length), size), size);
        Assert.Equal(11, parsed.Tokens.Single(t => t.IsMatch).K);
    }

    public static TheoryData<int, int, int> KBoundaries()
    {
        var data = new TheoryData<int, int, int>();
        foreach (int distance in new[] { 40, 300, 4600, 5000 })
        {
            int bias = distance >= 4673 ? 2 : 1;
            for (int k = 0; k <= 11; k++)
            {
                data.Add(distance, (1 << k) + bias, k);                    // first length of k
                if (k >= 1) data.Add(distance, (2 << k) - 1 + bias, k);    // last length of k
                if (k >= 3) data.Add(distance, (1 << k) + (1 << (k - 1)) + 1 + bias, k);   // a middle value with mixed bits
            }
        }
        return data;
    }

    [Theory, MemberData(nameof(KBoundaries))]
    public void Decode_LengthEncoding_EveryKBoundary(int distance, int length, int k)
    {
        var rng = new LzRng((ulong)(distance * 8192 + length));
        var (_, expected, parsed) = AssertDecodes(MatchVector(rng, distance + 100, LzToken.Match(distance, length)), Size);
        var match = parsed.Tokens.Single(t => t.IsMatch);
        Assert.Equal(k, match.K);
        Assert.Equal(length, match.Length);
        Assert.Equal(LzKit.MatchBits(distance, length), match.Bits);
        AssertBytes(expected.AsSpan(100, length), expected.AsSpan(distance + 100, length), "model sanity");
    }

    [Theory]
    [InlineData(1, 4096, 500)]
    [InlineData(1, 2, 1)]
    [InlineData(2, 1001, 500)]
    [InlineData(3, 17, 500)]
    [InlineData(64, 4096, 500)]
    [InlineData(577, 4096, 1000)]
    [InlineData(4672, 4096, 4672)]
    [InlineData(4673, 4097, 4673)]
    [InlineData(4674, 4097, 4700)]
    public void Decode_OverlappingCopies_AreByteByByte(int distance, int length, int at)
    {
        var (_, expected, _) = AssertDecodes(MatchVector(new LzRng(13 + (ulong)distance), at, LzToken.Match(distance, length)), Size);
        var decoded = ImageCompression.Decode(LzKit.Build(MatchVector(new LzRng(13 + (ulong)distance), at, LzToken.Match(distance, length))), Size);
        for (int i = at; i < at + length; i++)
            if (decoded[i] != decoded[i - distance]) Assert.Fail($"byte {i} is not the byte {distance} before it");
        AssertBytes(expected, decoded, "overlap");
    }

    [Fact]
    public void Decode_LongRunSplitIntoMaximumMatches_Fills16MiB()
    {
        // One literal, then distance-1 matches of 4,096: the largest buffer the policy allows, from a 16 KiB stream.
        var tokens = new List<LzToken> { LzToken.Lit(0x5A) };
        int size = ImageCompression.MaxDecodedBytes, position = 1;
        while (position < size) { int n = Math.Min(4096, size - position); tokens.Add(n >= 2 ? LzToken.Match(1, n) : LzToken.Lit(0x5A)); position += n; }
        var stream = LzKit.Build(tokens);
        Assert.True(stream.Length < 20_000);
        var output = ImageCompression.Decode(stream, size, default, true);
        Assert.Equal(size, output.Length);
        Assert.False(output.AsSpan().ContainsAnyExcept((byte)0x5A));
    }

    [Fact]
    public void Decode_LongestTokenAtAll8BitAlignments()
    {
        var offsets = new HashSet<long>();
        for (int j = 0; j < 8; j++)
        {
            // Far class, k = 11: 1 + 3 + 20 + 11 + 1 + 11 = 47 bits. Each literal is 9 bits, so j extra literals shift it by j bits.
            var (_, _, parsed) = AssertDecodes(MatchVector(new LzRng(77 + (ulong)j), 5000 + j, LzToken.Match(4923, 4096)), Size);
            var match = parsed.Tokens.Single(t => t.IsMatch);
            Assert.Equal(47, match.Bits);
            Assert.Equal(11, match.K);
            offsets.Add(match.BitOffset & 7);
            // The same for the far maximum 4,097 and for the class 3 maximum.
            AssertDecodes(MatchVector(new LzRng(78 + (ulong)j), 5000 + j, LzToken.Match(4673, 4097)), Size);
            AssertDecodes(MatchVector(new LzRng(79 + (ulong)j), 5000 + j, LzToken.Match(4672, 4096)), Size);
        }
        Assert.Equal(8, offsets.Count);
    }

    [Fact]
    public void Decode_LiteralMatchTransitions_AllClassesBackToBack()
    {
        // Fixed sequence: every ordered pair of {literal, class 1, class 2, class 3, far} occurs back to back.
        var rng = new LzRng(81);
        var tokens = Literals(rng, 5000);
        LzToken Make(int kind) => kind switch
        {
            0 => LzToken.Lit(rng.Next(1, 249)),
            1 => LzToken.Match(rng.Next(1, 64), rng.Next(2, 9)),
            2 => LzToken.Match(rng.Next(65, 576), rng.Next(2, 40)),
            3 => LzToken.Match(rng.Next(577, 4672), rng.Next(2, 70)),
            _ => LzToken.Match(rng.Next(4673, 4999), rng.Next(3, 30))
        };
        for (int a = 0; a < 5; a++) for (int b = 0; b < 5; b++) { tokens.Add(Make(a)); tokens.Add(Make(b)); }
        int size = LzKit.Model(tokens, 1 << 20).Written;
        AssertDecodes(tokens, size);

        // Seeded random mixtures (the shape of the native 'mixed-transitions' vector).
        for (ulong seed = 1; seed <= 6; seed++)
        {
            rng = new LzRng(seed * 1000);
            tokens = Literals(rng, 700);
            int position = 700;
            while (position < Size - 80)
            {
                double r = rng.NextDouble();
                var token = r < 0.3 ? Make(0) : r < 0.5 ? Make(1)
                    : r < 0.7 && position >= 576 ? Make(2)
                    : r < 0.85 && position >= 4672 ? Make(3)
                    : position >= 4999 ? Make(4) : Make(0);
                tokens.Add(token);
                position += token.Kind == LzKind.Literal ? 1 : token.B;
            }
            tokens.AddRange(Literals(rng, Size - position));
            AssertDecodes(tokens, Size);
        }
    }

    [Fact]
    public void Decode_EndMarkerAndPadding_AtEveryAlignment()
    {
        for (int count = 0; count <= 16; count++)
        {
            var tokens = Literals(new LzRng(90 + (ulong)count), count);
            var expected = LzKit.Model(tokens, count).Output;
            foreach (int guard in new[] { 5, 6, 7, 40 })
            {
                var stream = LzKit.Build(tokens, LzTail.Marker, guard);
                var parsed = LzKit.Parse(stream);
                Assert.Null(parsed.Error);
                Assert.Equal((8 - (count * 9 + 24) % 8) % 8, parsed.PaddingBits);
                Assert.Equal(guard, parsed.GuardBytes);
                AssertBytes(expected, ImageCompression.Decode(stream, count, default, true), $"{count} literals, guard {guard}");
                AssertBytes(expected, ImageCompression.Decode(stream, count), $"{count} literals, guard {guard}, image mode");
            }
        }
    }

    [Fact]
    public void Decode_Termination_ImageModeAndCompleteStreamMode()
    {
        var tokens = MatchVector(new LzRng(91), 3000, LzToken.Match(2500, 3000));
        var expected = LzKit.Model(tokens, Size).Output;
        // No end marker, 0-padding, 6 FF: drawn by Microsoft Agent 6.1; accepted in image mode, refused when a complete stream is required.
        var none6 = LzKit.Build(tokens, LzTail.None, guard: 6);
        AssertBytes(expected, ImageCompression.Decode(none6, Size), "no marker, 6 FF");
        Assert.Throws<AcsFormatException>(() => ImageCompression.Decode(none6, Size, default, true));
        // No end marker, 5 FF: CharacterRuntime's own documented leniency (Microsoft Agent draws nothing).
        var none5 = LzKit.Build(tokens, LzTail.None, guard: 5);
        Assert.Equal(5, LzKit.Parse(none5, Size).TrailingFf);
        AssertBytes(expected, ImageCompression.Decode(none5, Size), "no marker, 5 FF");
        Assert.Throws<AcsFormatException>(() => ImageCompression.Decode(none5, Size, default, true));
        // End marker, 4 garbage bits, 1-padding, 5 FF: image mode decodes, complete-stream mode refuses the unknown bits.
        var garbage = LzKit.Build(tokens, LzTail.MarkerGarbage);
        Assert.NotNull(LzKit.Parse(garbage).Error);               // "padding", or "trailer" when the marker ended on a byte boundary
        AssertBytes(expected, ImageCompression.Decode(garbage, Size), "marker + garbage");
        Assert.Throws<AcsFormatException>(() => ImageCompression.Decode(garbage, Size, default, true));
        // A non-FF byte between the end marker and the guard is unknown data for a complete stream.
        byte[] extra = [.. LzKit.Build(tokens, LzTail.Marker, guard: 0), 0x7F, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF];
        AssertBytes(expected, ImageCompression.Decode(extra, Size), "marker + unknown byte, image mode");
        Assert.Throws<AcsFormatException>(() => ImageCompression.Decode(extra, Size, default, true));
    }

    // -------------------------------------------------------------------------------------------- 3. rejection and safety

    [Theory]
    [InlineData(4600, 4097, 12, 0, 4700)]     // k12-4097
    [InlineData(4600, 8192, 12, 0, 4700)]     // k12-8192
    [InlineData(4600, 4097, 12, 1, 4700)]     // k12-sep1: the separator Double Agent skips
    [InlineData(5000, 4098, 12, 0, 6000)]     // k12-far-4098
    [InlineData(1, 5000, 12, 0, 500)]         // k12-d1
    [InlineData(4600, 8193, 13, 0, 4700)]     // k13
    [InlineData(1, 16385, 14, 0, 600)]        // k14
    [InlineData(1, 4097, 12, 0, 1)]
    [InlineData(MaxDistance, 4098, 12, 0, MaxDistance)]
    public void Decode_RunPrefixAbove11_IsRefused(int distance, int length, int k, int separator, int at)
    {
        int size = Math.Max(Size, at + length + 10) + (k == 14 ? 4000 : 0);
        var tokens = MatchVector(new LzRng(100 + (ulong)k), at, LzToken.MatchK(distance, length, k, separator), size);
        Assert.Equal($"k={k}", LzKit.Model(tokens, size).Error);
        var stream = LzKit.Build(tokens);
        Assert.Equal("k>11", LzKit.Parse(stream).Error);
        AssertRefused(stream, size);
        AssertRefused(LzKit.Build(tokens, LzTail.None, 6), size);
        // Exactly the bytes the illegal match would have produced do not make it acceptable either.
        AssertRefused(stream, at + length);
    }

    [Fact]
    public void Decode_K11Maximum_IsAccepted_NextToTheRefusedK12()
    {
        AssertDecodes(MatchVector(new LzRng(111), 4700, LzToken.Match(4600, 4096)), Size);       // k11-max-4096-ref
        AssertDecodes(MatchVector(new LzRng(112), 6000, LzToken.Match(5000, 4097)), Size);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0x80)]
    [InlineData(0xFF)]
    public void Decode_HeaderByteNotZero_IsRefused(byte header)
    {
        var tokens = MatchVector(new LzRng(120), 3000, LzToken.Match(2500, 3000));
        AssertRefused(LzKit.Build(tokens, LzTail.Marker, 5, header), Size);
        AssertRefused(LzKit.Build([], LzTail.Marker, 5, header), 0);
    }

    [Fact]
    public void Decode_FewerThan5TrailingFf_IsRefused()
    {
        var tokens = MatchVector(new LzRng(121), 3000, LzToken.Match(2500, 3000));
        for (int guard = 0; guard <= 4; guard++)
        {
            var stream = LzKit.Build(tokens, LzTail.None, guard);
            Assert.Equal(guard, LzKit.Parse(stream, Size).TrailingFf);
            AssertRefused(stream, Size);
        }
        // End marker without any guard: only the marker's own FF bytes (fewer than 5) remain at the end.
        var marker = LzKit.Build(tokens, LzTail.Marker, guard: 0);
        Assert.InRange(LzKit.Parse(marker).TrailingFf, 2, 4);
        AssertRefused(marker, Size);
        // A zero byte inside the guard.
        var holed = LzKit.Build(tokens);
        holed[^3] = 0xFE;
        AssertRefused(holed, Size);
    }

    [Fact]
    public void Decode_ShortSources_AreRefused()
    {
        for (int length = 0; length < 8; length++)
        {
            var stream = new byte[length];
            stream.AsSpan().Fill(0xFF);
            if (length > 0) stream[0] = 0;
            AssertRefused(stream, 0);
            AssertRefused(stream, 1);
        }
    }

    [Theory]
    [InlineData(100, 10, 50)]                 // bad-dist-before-start (class 2 at position 50)
    [InlineData(MaxDistance, 10, 3000)]       // bad-far-before-start
    [InlineData(1, 2, 0)]                     // very first token is a match
    [InlineData(64, 2, 63)]
    [InlineData(65, 2, 64)]
    [InlineData(576, 2, 575)]
    [InlineData(577, 2, 576)]
    [InlineData(4672, 2, 4671)]
    [InlineData(4673, 3, 4672)]
    [InlineData(4674, 3, 4673)]
    public void Decode_BackReferenceBeforeStart_IsRefused(int distance, int length, int at)
    {
        var tokens = MatchVector(new LzRng(130 + (ulong)distance), at, LzToken.Match(distance, length));
        var (_, written, error) = LzKit.Model(tokens, Size);
        Assert.Equal("distance before start", error);
        Assert.Equal(at, written);
        var stream = LzKit.Build(tokens);
        Assert.Equal("distance before start", LzKit.Parse(stream).Error);
        AssertRefused(stream, Size);
    }

    [Theory]
    [InlineData(30, 51, 50)]                  // bad-len-past-end
    [InlineData(1, 2, 1)]
    [InlineData(1, 4096, 4095)]
    [InlineData(5000, 4097, 4096)]
    [InlineData(5000, 3, 2)]
    public void Decode_MatchLongerThanTheRoomLeft_IsRefused_ButExactFitIsAccepted(int distance, int length, int room)
    {
        int size = Math.Max(Size, distance + 200);
        var rng = new LzRng(140 + (ulong)length);
        var tokens = Literals(rng, size - room);
        tokens.Add(LzToken.Match(distance, length));
        Assert.Equal("length past end", LzKit.Model(tokens, size).Error);
        AssertRefused(LzKit.Build(tokens), size);
        AssertRefused(LzKit.Build(tokens, LzTail.None, 6), size);
        // One byte of room more than needed is not the stream's size either; exactly the right size is.
        AssertDecodes(tokens, size - room + length);
    }

    [Fact]
    public void Decode_TargetSizeDisagreeingWithTheStream()
    {
        var tokens = Literals(new LzRng(150), 500);
        var stream = LzKit.Build(tokens);
        var expected = LzKit.Model(tokens, 500).Output;
        // Larger than the stream describes: the end marker comes early, refused in both modes.
        AssertRefused(stream, 501);
        AssertRefused(stream, 5000);
        // Smaller: image mode stops when the buffer is full (prefix, as the native decoder fills it); a complete stream is refused.
        AssertBytes(expected.AsSpan(0, 400), ImageCompression.Decode(stream, 400), "prefix");
        Assert.Throws<AcsFormatException>(() => ImageCompression.Decode(stream, 400, default, true));
        // A raw far value 0xFFFFF in the middle is the end marker, not distance 1,053,248.
        var early = Literals(new LzRng(151), 300);
        early.Add(LzToken.Raw(0b1111, 4)); early.Add(LzToken.Raw(0xFFFFF, 20)); early.Add(LzToken.Raw(0, 1));
        early.AddRange(Literals(new LzRng(152), 300));
        AssertRefused(LzKit.Build(early), 610);
        Assert.Throws<ArgumentOutOfRangeException>(() => LzKit.ClassOf(MaxDistance + 1));
    }

    [Fact]
    public void Decode_TargetSizeLimits()
    {
        var stream = LzKit.Build([LzToken.Lit(1)]);
        foreach (int size in new[] { -1, int.MinValue, ImageCompression.MaxDecodedBytes + 1, int.MaxValue })
        {
            var error = Record.Exception(() => ImageCompression.Decode(stream, size));
            Assert.True(error is AcsFormatException or ArgumentException, $"targetSize {size}: {error?.GetType().Name ?? "no exception"}");
            error = Record.Exception(() => ImageCompression.Decode(stream, size, default, true));
            Assert.True(error is AcsFormatException or ArgumentException, $"targetSize {size} (strict): {error?.GetType().Name ?? "no exception"}");
        }
        Assert.Equal(16 * 1024 * 1024, ImageCompression.MaxDecodedBytes);
        Assert.Empty(ImageCompression.Decode(LzKit.Build([]), 0, default, true));
        // The largest size with a stream that is far too short: refused, not a hang or an out-of-range read.
        AssertRefused(stream, ImageCompression.MaxDecodedBytes);
    }

    [Fact]
    public async Task Decode_EveryTruncation_IsRefusedOrExact()
    {
        var rng = new LzRng(160);
        var tokens = Literals(rng, 600);
        tokens.Add(LzToken.Match(577, 300)); tokens.AddRange(Literals(rng, 100)); tokens.Add(LzToken.Match(1, 50));
        tokens.Add(LzToken.Match(64, 2)); tokens.AddRange(Literals(rng, 200));
        var (expected, size, _) = LzKit.Model(tokens, 600 + 300 + 100 + 50 + 2 + 200);
        var stream = LzKit.Build(tokens);
        await Bounded(() =>
        {
            for (int cut = 1; cut <= stream.Length; cut++)
            {
                var shorter = stream[..^cut];
                foreach (bool strict in new[] { false, true })
                {
                    var output = DecodeOrRefuse(shorter, size, strict);
                    if (output != null) AssertBytes(expected, output, $"cut {cut}");
                    if (cut > 8) Assert.True(output == null, $"cut {cut} (strict {strict}) must be refused");
                    // The same cut with a fresh guard: the FF bytes read as an early end marker (or the data is short).
                    byte[] guarded = [.. shorter, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF];
                    output = DecodeOrRefuse(guarded, size, strict);
                    if (output != null) AssertBytes(expected, output, $"cut {cut} + guard");
                    if (cut > 16) Assert.True(output == null, $"cut {cut} + guard (strict {strict}) must be refused");
                }
            }
        }, 60);
    }

    [Fact]
    public async Task Decode_Fuzz_OnlyAcsFormatExceptionAndNoHang()
    {
        await Bounded(() =>
        {
            var rng = new LzRng(170);
            // Random bodies behind a valid header and guard; three densities of one bits (long run prefixes, far matches, end markers).
            for (int i = 0; i < 6000; i++)
            {
                var stream = rng.Bytes(rng.Next(8, 300));
                if (i % 3 == 1) for (int j = 0; j < stream.Length; j++) stream[j] |= (byte)rng.Next64();
                if (i % 3 == 2) for (int j = 0; j < stream.Length; j++) stream[j] &= (byte)rng.Next64();
                if (i % 16 != 0) stream[0] = 0;
                int guard = rng.Next(4, 8);
                for (int j = 1; j <= guard && j < stream.Length; j++) stream[^j] = 0xFF;
                int size = rng.Next(0, 60) == 0 ? rng.Next(0, 2_000_000) : rng.Next(0, 6000);
                DecodeOrRefuse(stream, size, false);
                DecodeOrRefuse(stream, size, true);
            }
            // Single-bit and single-byte damage of a valid stream.
            var tokens = Literals(rng, 800);
            int position = 800;
            while (position < 6000)
            {
                int kind = rng.Next(0, 3);
                var token = kind == 0 ? LzToken.Lit(rng.Next(0, 255)) : kind == 1 ? LzToken.Match(rng.Next(1, 64), rng.Next(2, 20))
                    : kind == 2 ? LzToken.Match(rng.Next(65, 576), rng.Next(2, 300)) : LzToken.Match(rng.Next(577, 800), rng.Next(2, 700));
                tokens.Add(token); position += token.Kind == LzKind.Literal ? 1 : token.B;
            }
            var valid = LzKit.Build(tokens);
            AssertDecodes(tokens, position);
            for (int i = 0; i < 4000; i++)
            {
                var damaged = (byte[])valid.Clone();
                int at = rng.Next(0, damaged.Length - 1);
                if (i % 2 == 0) damaged[at] ^= (byte)(1 << rng.Next(0, 7)); else damaged[at] = (byte)rng.Next64();
                DecodeOrRefuse(damaged, position, false);
                DecodeOrRefuse(damaged, position, true);
                DecodeOrRefuse(damaged, position + rng.Next(-50, 50), i % 4 < 2);
            }
        }, 120);
    }

    // ---------------------------------------------------------------------------------------------------- 4. the encoder

    /// <summary>Encodes, requires an exact round trip in both decoder modes, then reads the output with the independent parser and checks
    /// every token against the format rules and the bit-cost table (points 4a, 4c, 4e, 4f).</summary>
    static (byte[] Encoded, LzParsed Parsed) CheckEncoder(byte[] source)
    {
        var encoded = AcsImageEncoder.Encode(source);
        AssertBytes(source, ImageCompression.Decode(encoded, source.Length, default, requireCompleteStream: true), "round trip (complete stream)");
        AssertBytes(source, ImageCompression.Decode(encoded, source.Length), "round trip (image mode)");

        var parsed = LzKit.Parse(encoded);
        Assert.Null(parsed.Error);
        Assert.True(parsed.EndMarker, "end marker missing");
        Assert.Equal(source.Length, parsed.DecodedLength);
        Assert.True(parsed.TrailingFf >= 6, $"stream ends with {parsed.TrailingFf} FF bytes; Microsoft Agent 6.1 needs 6");
        Assert.Equal(0, encoded[0]);
        AssertBytes(source, LzKit.Replay(parsed), "independent replay of the encoder's tokens");

        long bits = 24;
        int index = 0;
        foreach (var token in parsed.Tokens)
        {
            bits += token.Bits;
            if (token.Kind == LzKind.Literal)
            {
                if (token.Bits != 9) Assert.Fail($"token {index}: literal of {token.Bits} bits");
            }
            else
            {
                int distance = token.Distance, length = token.Length;
                if (distance < 1 || distance > AcsImageEncoder.FarWindow) Assert.Fail($"token {index}: distance {distance}");
                if (token.K > 11) Assert.Fail($"token {index}: k = {token.K}");
                bool far = distance > AcsImageEncoder.NearWindow;
                if (far && (distance < 4673 || length < 3 || length > 4097)) Assert.Fail($"token {index}: far match d {distance} len {length}");
                if (!far && (length < 2 || length > 4096)) Assert.Fail($"token {index}: near match d {distance} len {length}");
                int layout = LzKit.MatchBits(distance, length);
                if (token.Bits != layout) Assert.Fail($"token {index}: {token.Bits} bits in the stream, {layout} by the layout");
                int cost = AcsImageEncoder.Cost(distance, length);
                if (cost != layout) Assert.Fail($"token {index}: Cost({distance},{length}) = {cost}, layout = {layout}");
                if (layout >= 9 * length) Assert.Fail($"token {index}: match d {distance} len {length} costs {layout} bits, literals {9 * length}");
            }
            index++;
        }
        // Size identity: header byte + tokens + end marker + padding + guard; and never larger than the all-literal stream.
        Assert.Equal(1 + (bits + 7) / 8 + parsed.GuardBytes, encoded.Length);
        Assert.Equal((8 - bits % 8) % 8, parsed.PaddingBits);
        Assert.True(encoded.Length <= 1 + (9L * source.Length + 24 + 7) / 8 + parsed.GuardBytes, "larger than the all-literal encoding");
        return (encoded, parsed);
    }

    static readonly int[] CopyDistances =
        [1, 2, 3, 4, 63, 64, 65, 66, 575, 576, 577, 578, 4671, 4672, 4673, 4674, 4675, 6144, 8000, 9346, 65536, 100_000, 250_000];

    /// <summary>Seeded mixture of random bytes, runs, small alphabets, ramps and copies from earlier data at class-boundary distances.</summary>
    static byte[] Mixture(ulong seed, int size)
    {
        var rng = new LzRng(seed);
        var data = new byte[size];
        int position = 0;
        while (position < size)
        {
            int room = size - position, kind = rng.Next(0, 7), count;
            switch (kind)
            {
                case 0:
                    count = Math.Min(room, rng.Next(1, 3000));
                    rng.Fill(data.AsSpan(position, count));
                    break;
                case 1:
                    count = Math.Min(room, rng.Next(0, 3) == 0 ? rng.Next(4000, 13000) : rng.Next(1, 300));
                    data.AsSpan(position, count).Fill((byte)rng.Next64());
                    break;
                case 2:
                {
                    count = Math.Min(room, rng.Next(1, 2000));
                    int symbols = rng.Next(2, 4), first = rng.Next(0, 250);
                    for (int i = 0; i < count; i++) data[position + i] = (byte)(first + rng.Next(0, symbols - 1));
                    break;
                }
                case 3:
                {
                    count = Math.Min(room, rng.Next(1, 600));
                    int start = rng.Next(0, 255), step = rng.Next(1, 3);
                    for (int i = 0; i < count; i++) data[position + i] = (byte)(start + i * step);
                    break;
                }
                default:
                {
                    int distance = kind == 7 ? rng.Next(1, Math.Max(1, position)) : CopyDistances[rng.Next(0, CopyDistances.Length - 1)];
                    if (distance > position) { data[position] = (byte)rng.Next64(); count = 1; break; }
                    count = Math.Min(room, rng.Next(0, 4) == 0 ? rng.Next(4090, 9000) : rng.Next(2, 400));
                    for (int i = 0; i < count; i++) data[position + i] = data[position + i - distance];
                    break;
                }
            }
            position += count;
        }
        return data;
    }

    public static TheoryData<int, int> MixtureCases()
    {
        int[] sizes =
        [
            0, 1, 2, 3, 4, 5, 7, 8, 9, 16, 17, 63, 64, 65, 100, 255, 256, 257, 1000, 4095, 4096, 4097, 4098, 4672, 4673, 4674, 4675, 5000,
            9346, 20_000, 65_536, 100_000, 150_000, 200_000, 250_000, 300_000, 307_200
        ];
        var data = new TheoryData<int, int>();
        for (int i = 0; i < sizes.Length; i++) data.Add(i + 1, sizes[i]);
        var rng = new LzRng(4242);
        for (int i = 0; i < 24; i++) data.Add(100 + i, rng.Next(0, i < 16 ? 40_000 : 300_000));
        return data;
    }

    [Theory, MemberData(nameof(MixtureCases))]
    public void Encode_RandomizedMixtures_RoundTripExactly_WithLegalTokens(int seed, int size)
    {
        var source = Mixture((ulong)seed, size);
        var (encoded, _) = CheckEncoder(source);
        // Determinism: a second call, and a call on a copy of the input, give identical bytes.
        AssertBytes(encoded, AcsImageEncoder.Encode(source), "second call");
        AssertBytes(encoded, AcsImageEncoder.Encode((byte[])source.Clone()), "copy of the input");
    }

    [Fact]
    public void Encode_TinyInputs_Exhaustive()
    {
        var rng = new LzRng(200);
        for (int size = 0; size <= 48; size++)
        {
            CheckEncoder(new byte[size]);
            CheckEncoder(Enumerable.Range(0, size).Select(i => (byte)i).ToArray());
            CheckEncoder(Enumerable.Range(0, size).Select(i => (byte)"ab"[i % 2]).ToArray());
            CheckEncoder(Enumerable.Range(0, size).Select(i => (byte)"abc"[i % 3]).ToArray());
            CheckEncoder(Enumerable.Repeat((byte)0xFF, size).ToArray());
            for (int i = 0; i < 6; i++) CheckEncoder(rng.Bytes(size));
            for (int i = 0; i < 6; i++) CheckEncoder(rng.Bytes(size).Select(b => (byte)(b & 1)).ToArray());
        }
        // All 3-byte inputs over a 3-symbol alphabet and all 6-byte inputs over 2 symbols.
        for (int value = 0; value < 64; value++)
            CheckEncoder(Enumerable.Range(0, 6).Select(i => (byte)((value >> i) & 1)).ToArray());
    }

    [Fact]
    public void Encode_EmptyInput_IsHeaderEndMarkerAndGuard()
    {
        var (encoded, parsed) = CheckEncoder([]);
        Assert.Empty(parsed.Tokens);
        Assert.Equal(8, parsed.EndMarkerBitOffset);
        Assert.True(encoded.Length >= 1 + 3 + 3);
        Assert.All(encoded.Skip(1), b => Assert.Equal(0xFF, b));
    }

    [Fact]
    public void Encode_IsDeterministic_AlsoAcrossThreads()
    {
        var inputs = new[] { Mixture(301, 120_000), Mixture(302, 60_000), new LzRng(303).Bytes(50_000), new byte[70_000], Tile(304, 6144, 150_000) };
        var first = inputs.Select(input => AcsImageEncoder.Encode(input)).ToArray();
        for (int round = 0; round < 2; round++)
            for (int i = 0; i < inputs.Length; i++) AssertBytes(first[i], AcsImageEncoder.Encode(inputs[i]), $"input {i}, round {round}");
        var parallel = new byte[inputs.Length * 4][];
        Parallel.For(0, parallel.Length, i => parallel[i] = AcsImageEncoder.Encode(inputs[i % inputs.Length]));
        for (int i = 0; i < parallel.Length; i++) AssertBytes(first[i % inputs.Length], parallel[i], $"parallel call {i}");
    }

    static byte[] Tile(ulong seed, int tile, int size)
    {
        var data = new byte[size];
        new LzRng(seed).Fill(data.AsSpan(0, Math.Min(tile, size)));
        for (int i = tile; i < size; i++) data[i] = data[i - tile];
        return data;
    }

    public static TheoryData<int, int> TileDistances()
    {
        var data = new TheoryData<int, int>();
        foreach (int distance in new[] { 1, 2, 3, 63, 64, 65, 576, 577, 4671, 4672, 4673, 4674, 8000, 65_536, 100_000 })
            foreach (int length in new[] { 2, 3, 4, 50, 5000 }) data.Add(distance, length);
        foreach (int distance in new[] { 1_000_000, 1_053_246, 1_053_247, 1_053_248, 1_100_000 }) data.Add(distance, 5000);
        data.Add(1_053_247, 3); data.Add(1_053_247, 4); data.Add(1_053_248, 4);
        return data;
    }

    /// <summary>Random data whose only planted redundancy is one repeat of <paramref name="length"/> bytes at <paramref name="distance"/>.</summary>
    [Theory, MemberData(nameof(TileDistances))]
    public void Encode_RepeatAtDistance_RoundTrips_AndUsesTheRepeatWhenReachable(int distance, int length)
    {
        var rng = new LzRng((ulong)distance * 31 + (ulong)length);
        var source = new byte[distance + length + 10];
        rng.Fill(source.AsSpan(0, Math.Max(distance, 1)));
        for (int i = distance; i < distance + length; i++) source[i] = source[i - distance];
        rng.Fill(source.AsSpan(distance + length));
        var (_, parsed) = CheckEncoder(source);
        if (parsed.Tokens.Any(t => t.IsMatch && t.Distance > MaxDistance)) Assert.Fail("distance above 1,053,247");
        if (length < 50 || distance < 4) return;
        int covered = parsed.Tokens.Where(t => t.IsMatch && t.Distance == distance).Sum(t => t.Length);
        if (distance <= MaxDistance)
            Assert.True(covered >= length - 8, $"repeat of {length} at distance {distance}: only {covered} bytes taken from it");
        else
            Assert.Equal(0, covered);
    }

    [Theory]
    [InlineData(8000, 4)]
    [InlineData(100_000, 3)]
    [InlineData(1_000_000, 2)]
    public void Encode_UsesTheFarClass_WhenTheOnlyRedundancyIsFar(int distance, int copies)
    {
        // A random block of 'distance' bytes, repeated: every byte after the first block is available only 'distance' back.
        var source = Tile((ulong)distance, distance, distance * copies);
        var (encoded, parsed) = CheckEncoder(source);
        long literalBytes = 1 + (9L * source.Length + 24 + 7) / 8 + 5;
        var far = parsed.Tokens.Where(t => t.IsMatch && t.Distance >= 4673).ToList();
        Assert.NotEmpty(far);
        long covered = far.Where(t => t.Distance == distance).Sum(t => (long)t.Length);
        long repeated = source.Length - distance;
        Assert.True(covered >= repeated * 0.98, $"far matches at {distance} cover {covered} of {repeated} repeated bytes");
        Assert.All(far, t => Assert.InRange(t.Length, 3, 4097));
        // Much smaller than literals: the first block is incompressible (9/8 per byte), the copies cost almost nothing.
        long bound = 1 + (9L * distance + 7) / 8 + repeated / 4097 * 6 + 2048;
        Assert.True(encoded.Length <= bound, $"{encoded.Length} bytes; first block + far copies would be about {bound}; literals {literalBytes}");
        Assert.True(encoded.Length < literalBytes * 0.6);
    }

    [Fact]
    public void Encode_LongRuns_AreSplitAtTheClassMaximum()
    {
        var (encoded, parsed) = CheckEncoder(new byte[300_000]);
        Assert.Equal(4096, parsed.Tokens.Where(t => t.IsMatch).Max(t => t.Length));
        Assert.True(encoded.Length < 600, $"300,000 zero bytes took {encoded.Length} bytes");
        // Far-only run: period 6,144 over 1 MiB. No match may exceed 4,097 and the far maximum should be reached.
        (encoded, parsed) = CheckEncoder(Tile(400, 6144, 1 << 20));
        var matches = parsed.Tokens.Where(t => t.IsMatch).ToList();
        Assert.True(matches.Max(t => t.Length) <= 4097);
        Assert.Contains(matches, t => t.Distance >= 4673 && t.Length >= 4096);
        Assert.True(encoded.Length < 16_384, $"1 MiB of a 6 KiB tile took {encoded.Length} bytes");
        // Period exactly at the class edge.
        foreach (int period in new[] { 4672, 4673 })
        {
            (_, parsed) = CheckEncoder(Tile(401, period, 40_000));
            Assert.Contains(parsed.Tokens, t => t.IsMatch && t.Distance == period && t.Length == (period > 4672 ? 4097 : 4096));
        }
    }

    [Fact]
    public void Encode_PrefersALongFarMatch_OverAShortNearMatch()
    {
        // At the start of the planted repeat there is a 3-byte near candidate (11 bits) and a 300-byte far candidate (41 bits).
        var rng = new LzRng(450);
        var source = new byte[10_000 + 40 + 300 + 20];
        rng.Fill(source);
        source.AsSpan(0, 3).CopyTo(source.AsSpan(10_000));              // near decoy: the first 3 bytes of the block, 40 bytes earlier
        source[10_003] = (byte)(source[3] ^ 0x55);
        source.AsSpan(0, 300).CopyTo(source.AsSpan(10_040));            // the real repeat, distance 10,040
        var (_, parsed) = CheckEncoder(source);
        int covered = parsed.Tokens.Where(t => t.IsMatch && t.Distance == 10_040).Sum(t => t.Length);
        Assert.True(covered >= 290, $"far repeat of 300 bytes: {covered} bytes taken from distance 10,040");
    }

    [Fact]
    public void Cost_EqualsTheLayout_ForEveryClassAndLengthBoundary()
    {
        Assert.Equal(4672, AcsImageEncoder.NearWindow);
        Assert.Equal(1_053_247, AcsImageEncoder.FarWindow);
        Assert.Equal(9, AcsImageEncoder.Cost(1, 2));
        Assert.Equal(13, AcsImageEncoder.Cost(576, 2));
        Assert.Equal(17, AcsImageEncoder.Cost(4672, 2));
        Assert.Equal(25, AcsImageEncoder.Cost(4673, 3));
        Assert.Equal(27, AcsImageEncoder.Cost(4673, 4));
        Assert.Equal(47, AcsImageEncoder.Cost(1_053_247, 4097));
        Assert.Equal(31, AcsImageEncoder.Cost(1, 4096));
        var rng = new LzRng(500);
        var distances = new List<int> { 1, 2, 63, 64, 65, 66, 575, 576, 577, 578, 4671, 4672, 4673, 4674, 8000, 1_053_246, 1_053_247 };
        for (int i = 0; i < 40; i++) distances.Add(rng.Next(1, 1_053_247));
        foreach (int distance in distances)
        {
            int bias = distance > 4672 ? 2 : 1;
            var lengths = new List<int>();
            for (int k = 0; k <= 11; k++) { lengths.Add((1 << k) + bias); lengths.Add((2 << k) - 1 + bias); }
            for (int i = 0; i < 20; i++) lengths.Add(rng.Next(bias + 1, bias + 4095));
            foreach (int length in lengths) Assert.Equal(LzKit.MatchBits(distance, length), AcsImageEncoder.Cost(distance, length));
            // Outside the encodable range: an argument error, never a number.
            Assert.ThrowsAny<ArgumentException>(() => AcsImageEncoder.Cost(distance, bias));
            Assert.ThrowsAny<ArgumentException>(() => AcsImageEncoder.Cost(distance, bias + 4096));
            Assert.ThrowsAny<ArgumentException>(() => AcsImageEncoder.Cost(distance, 0));
        }
        Assert.ThrowsAny<ArgumentException>(() => AcsImageEncoder.Cost(0, 5));
        Assert.ThrowsAny<ArgumentException>(() => AcsImageEncoder.Cost(-1, 5));
        Assert.ThrowsAny<ArgumentException>(() => AcsImageEncoder.Cost(1_053_248, 5));
    }

    [Fact]
    public void Encode_Budget_TooSmallThrowsCompilerLimit()
    {
        var source = new LzRng(600).Bytes(10_000);
        var encoded = AcsImageEncoder.Encode(source);
        foreach (int budget in new[] { int.MinValue, -1, 0, 1, 8, 9, 100, encoded.Length / 2, encoded.Length - 1 })
        {
            var error = Assert.Throws<AcsFormatException>(() => AcsImageEncoder.Encode(source, budget));
            Assert.Equal("compiler-limit", error.Code);
            Assert.False(error.IsUndecodableImage);
        }
        AssertBytes(encoded, AcsImageEncoder.Encode(source, encoded.Length), "budget equal to the output size");
        AssertBytes(encoded, AcsImageEncoder.Encode(source, encoded.Length + 1), "budget above the output size");
        // Empty input: the 9-byte minimum stream.
        var empty = AcsImageEncoder.Encode([]);
        AssertBytes(empty, AcsImageEncoder.Encode([], empty.Length), "empty input, exact budget");
        Assert.Equal("compiler-limit", Assert.Throws<AcsFormatException>(() => AcsImageEncoder.Encode([], empty.Length - 1)).Code);
        // A compressible input fits a budget far below its size.
        var zeros = new byte[100_000];
        Assert.True(AcsImageEncoder.Encode(zeros, 1000).Length <= 1000);
        // Input above the decoder's 16 MiB policy is a compiler limit as well.
        var huge = Assert.Throws<AcsFormatException>(() => AcsImageEncoder.Encode(new byte[ImageCompression.MaxDecodedBytes + 1]));
        Assert.Equal("compiler-limit", huge.Code);
    }

    [Fact]
    public async Task Encode_And_Decode_HonourCancellation()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var small = new LzRng(700).Bytes(1000);
        Assert.ThrowsAny<OperationCanceledException>(() => AcsImageEncoder.Encode(small, cancellation: cancelled.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => AcsImageEncoder.Encode([], cancellation: cancelled.Token));
        var stream = AcsImageEncoder.Encode(small);
        Assert.ThrowsAny<OperationCanceledException>(() => ImageCompression.Decode(stream, small.Length, cancelled.Token));

        // Cancelled while running: 12 MiB of random bytes cannot be encoded in 30 ms.
        var large = new LzRng(701).Bytes(12 * 1024 * 1024);
        using var timed = new CancellationTokenSource(TimeSpan.FromMilliseconds(30));
        var clock = Stopwatch.StartNew();
        await Bounded(() => Assert.ThrowsAny<OperationCanceledException>(() => AcsImageEncoder.Encode(large, cancellation: timed.Token)), 30);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"cancellation took {clock.Elapsed.TotalSeconds:F1} s");
    }

    public static TheoryData<string> PerformanceInputs => ["random", "tile-6KiB", "zeros", "two-symbols", "tile-4673", "sparse-far"];

    [Theory, MemberData(nameof(PerformanceInputs))]
    public void Encode_1MiB_FinishesWithin5Seconds(string kind)
    {
        const int n = 1 << 20;
        var rng = new LzRng(800);
        byte[] source = kind switch
        {
            "random" => rng.Bytes(n),
            "tile-6KiB" => Tile(801, 6144, n),
            "zeros" => new byte[n],
            "two-symbols" => rng.Bytes(n).Select(b => (byte)(b & 1)).ToArray(),
            "tile-4673" => Tile(802, 4673, n),
            _ => Enumerable.Range(0, n).Select(i => (byte)(i % 5000 < 4990 ? 0 : i / 5000 * 7 + i)).ToArray()
        };
        AcsImageEncoder.Encode(rng.Bytes(20_000));                 // warm-up (JIT)
        AcsImageEncoder.Encode(Tile(803, 6144, 40_000));
        var clock = Stopwatch.StartNew();
        var encoded = AcsImageEncoder.Encode(source);
        clock.Stop();
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"{kind}: {clock.Elapsed.TotalSeconds:F2} s for 1 MiB");
        if (Environment.GetEnvironmentVariable("LZ_TIMING") == "1") Console.WriteLine($"LZTIMING {kind} {clock.Elapsed.TotalMilliseconds:F0} ms {encoded.Length} bytes");
        AssertBytes(source, ImageCompression.Decode(encoded, n, default, true), kind);
    }
}
