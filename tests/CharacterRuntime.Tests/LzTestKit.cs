using System.Security.Cryptography;

namespace CharacterRuntime.Tests;

// Independent ACS LZ test kit: LSB-first bit writer, token model and token parser. Written from the documented bit layout only
// (conformance/specifications/ACS.md and the token table verified against Microsoft Agent 6.1):
//   byte 0 = 0x00, bits LSB-first from byte 1
//   literal            = 0 + 8 bits
//   match              = 1 + class prefix + distance bits + length
//     class 1  prefix 0    6 bits  distance = value + 1      (1 … 64)          length bias 1
//     class 2  prefix 10   9 bits  distance = value + 65     (65 … 576)        length bias 1
//     class 3  prefix 110  12 bits distance = value + 577    (577 … 4,672)     length bias 1
//     class 4  prefix 111  20 bits distance = value + 4,673  (4,673 … 1,053,247; value 0xFFFFF = end marker) length bias 2
//   length             = k one bits, a zero bit, k bits L; length = 2^k + L + bias, k ≤ 11
//   end                = end marker, 1-padding to a byte boundary, 0xFF guard (≥ 6 trailing 0xFF bytes in total)
// Nothing here calls or mirrors CharacterRuntime's encoder or decoder.

internal enum LzKind : byte { Literal, Match, End, Raw }

internal enum LzTail { Marker, MarkerGarbage, None }

/// <summary>Token to write. Literal: A = byte. Match: A = distance, B = length, K/Sep = optional forced run prefix and separator bit
/// (for malformed streams). Raw: A = value, B = bit count.</summary>
internal readonly record struct LzToken(LzKind Kind, int A, int B = 0, int K = -1, int Sep = 0)
{
    public static LzToken Lit(int value) => new(LzKind.Literal, value);
    public static LzToken Match(int distance, int length) => new(LzKind.Match, distance, length);
    public static LzToken MatchK(int distance, int length, int k, int sep = 0) => new(LzKind.Match, distance, length, k, sep);
    public static LzToken Raw(int value, int count) => new(LzKind.Raw, value, count);
    public static readonly LzToken End = new(LzKind.End, 0);
}

/// <summary>Token read back from a stream, with its position and size in bits.</summary>
internal readonly record struct LzParsedToken(LzKind Kind, int A, int B, int K, long BitOffset, int Bits)
{
    public bool IsMatch => Kind == LzKind.Match;
    public int Distance => A;
    public int Length => B;
}

internal sealed class LzParsed
{
    public List<LzParsedToken> Tokens { get; } = [];
    public long DecodedLength;
    public bool EndMarker;
    public long EndMarkerBitOffset = -1;
    public int PaddingBits;          // 1-bits between the end marker and the next byte boundary
    public int GuardBytes;           // whole 0xFF bytes after the padding
    public int TrailingFf;           // 0xFF bytes at the very end of the stream (any origin)
    public string? Error;            // null = well formed
}

internal sealed class LzBitWriter
{
    readonly List<byte> bytes = [0];
    int current, used;

    public int UsedBits => used;
    public long BitLength => bytes.Count * 8L + used;

    public void Put(long value, int count)
    {
        for (int i = 0; i < count; i++)
        {
            current |= (int)((value >> i) & 1) << used;
            if (++used == 8) { bytes.Add((byte)current); current = 0; used = 0; }
        }
    }

    public void Align(int bit) { while (used != 0) Put(bit, 1); }

    public void PutByte(byte value) { if (used != 0) throw new InvalidOperationException("not aligned"); bytes.Add(value); }

    public byte[] ToArray() { if (used != 0) throw new InvalidOperationException("not aligned"); return bytes.ToArray(); }
}

internal static class LzKit
{
    public const int EndValue = 0xFFFFF;
    public const int MaxDistance = 4673 + 0xFFFFE;   // 1,053,247
    public const int MaxK = 11;

    /// <summary>Distance class 1…4 of a distance.</summary>
    public static int ClassOf(int distance) => distance switch
    {
        >= 1 and <= 64 => 1,
        <= 576 and > 64 => 2,
        <= 4672 and > 576 => 3,
        <= MaxDistance and > 4672 => 4,
        _ => throw new ArgumentOutOfRangeException(nameof(distance), distance, "not encodable")
    };

    static (int PrefixOnes, int DistanceBits, int DistanceBias, int LengthBias) Layout(int @class) => @class switch
    {
        1 => (0, 6, 1, 1),
        2 => (1, 9, 65, 1),
        3 => (2, 12, 577, 1),
        _ => (3, 20, 4673, 2)
    };

    public static int LengthBias(int distance) => ClassOf(distance) == 4 ? 2 : 1;
    public static int MinLength(int distance) => LengthBias(distance) + 1;
    public static int MaxLength(int distance) => LengthBias(distance) + 4095;

    static int FloorLog2(int value) { int k = 0; while ((value >> (k + 1)) != 0) k++; return k; }

    /// <summary>Run prefix k of a legal match.</summary>
    public static int KOf(int distance, int length) => FloorLog2(length - LengthBias(distance));

    /// <summary>Bits of a match token, counted from the layout: flag + class prefix + distance bits + k ones + separator + k bits.</summary>
    public static int MatchBits(int distance, int length)
    {
        int @class = ClassOf(distance);
        var (ones, distanceBits, _, bias) = Layout(@class);
        int value = length - bias;
        if (value < 1) throw new ArgumentOutOfRangeException(nameof(length));
        int k = FloorLog2(value);
        int prefix = @class == 4 ? 3 : ones + 1;     // 0 / 10 / 110 / 111
        return 1 + prefix + distanceBits + k + 1 + k;
    }

    public static void Write(LzBitWriter writer, LzToken token)
    {
        switch (token.Kind)
        {
            case LzKind.Literal:
                writer.Put(0, 1); writer.Put(token.A, 8);
                break;
            case LzKind.Match:
            {
                int @class = ClassOf(token.A);
                var (ones, distanceBits, distanceBias, bias) = Layout(@class);
                writer.Put(1, 1);
                for (int i = 0; i < ones; i++) writer.Put(1, 1);
                if (@class != 4) writer.Put(0, 1);
                writer.Put(token.A - distanceBias, distanceBits);
                int value = token.B - bias;
                if (value < 1) throw new ArgumentOutOfRangeException(nameof(token), "length below the class minimum");
                int k = token.K >= 0 ? token.K : FloorLog2(value);
                long low = value - (1L << k);
                if (low < 0 || low >= (1L << k) && !(k == 0 && low == 0)) throw new ArgumentOutOfRangeException(nameof(token), "length does not fit k");
                for (int i = 0; i < k; i++) writer.Put(1, 1);
                writer.Put(token.Sep, 1);
                writer.Put(low, k);
                break;
            }
            case LzKind.End:
                writer.Put(0b1111, 4); writer.Put(EndValue, 20);
                break;
            case LzKind.Raw:
                writer.Put(token.A, token.B);
                break;
        }
    }

    /// <summary>Marker: end marker, 1-padding, guard. MarkerGarbage: end marker, bits 1010, 1-padding, guard.
    /// None: 0-padding (a whole 0x00 byte when already aligned), guard.</summary>
    public static byte[] Build(IEnumerable<LzToken> tokens, LzTail tail = LzTail.Marker, int guard = 5, byte header = 0)
    {
        var writer = new LzBitWriter();
        foreach (var token in tokens) Write(writer, token);
        if (tail is LzTail.Marker or LzTail.MarkerGarbage)
        {
            Write(writer, LzToken.End);
            if (tail == LzTail.MarkerGarbage) writer.Put(0b0101, 4);
            writer.Align(1);
        }
        else
        {
            if (writer.UsedBits == 0) writer.PutByte(0);
            writer.Align(0);
        }
        for (int i = 0; i < guard; i++) writer.PutByte(0xFF);
        var data = writer.ToArray();
        data[0] = header;
        return data;
    }

    /// <summary>Expected output from token semantics alone (no decoder involved). Stops at the first token that cannot be applied.</summary>
    public static (byte[] Output, int Written, string? Error) Model(IEnumerable<LzToken> tokens, int size)
    {
        var output = new byte[size]; int position = 0;
        foreach (var token in tokens)
        {
            if (token.Kind == LzKind.Literal)
            {
                if (position >= size) return (output, position, "literal past end");
                output[position++] = (byte)token.A;
            }
            else if (token.Kind == LzKind.Match)
            {
                if (token.K > MaxK) return (output, position, $"k={token.K}");
                if (token.A > position) return (output, position, "distance before start");
                if (token.B > size - position) return (output, position, "length past end");
                for (int i = 0; i < token.B; i++, position++) output[position] = output[position - token.A];
            }
            else if (token.Kind == LzKind.End) return (output, position, "early end marker");
            else return (output, position, "raw bits");
        }
        return (output, position, null);
    }

    /// <summary>Replays parsed tokens into a buffer (byte-by-byte copies).</summary>
    public static byte[] Replay(LzParsed parsed)
    {
        var output = new byte[parsed.DecodedLength]; int position = 0;
        foreach (var token in parsed.Tokens)
        {
            if (token.Kind == LzKind.Literal) output[position++] = (byte)token.A;
            else for (int i = 0; i < token.B; i++, position++) output[position] = output[position - token.A];
        }
        return output;
    }

    /// <summary>Strict token parser. Reads tokens until the end marker (or until <paramref name="decodedLimit"/> bytes are described),
    /// then checks 1-padding and the 0xFF guard. Never throws for malformed input: the reason is in <see cref="LzParsed.Error"/>.</summary>
    public static LzParsed Parse(byte[] stream, long decodedLimit = long.MaxValue)
    {
        var result = new LzParsed();
        for (int i = stream.Length - 1; i >= 0 && stream[i] == 0xFF; i--) result.TrailingFf++;
        if (stream.Length < 1 || stream[0] != 0) { result.Error = "header"; return result; }
        long bit = 8, total = stream.Length * 8L;
        bool truncated = false;
        int Read(int count)
        {
            if (bit + count > total) { truncated = true; bit = total; return 0; }
            int value = 0;
            for (int i = 0; i < count; i++, bit++) value |= ((stream[bit >> 3] >> (int)(bit & 7)) & 1) << i;
            return value;
        }
        while (result.DecodedLength < decodedLimit)
        {
            long start = bit;
            if (Read(1) == 0)
            {
                int value = Read(8);
                if (truncated) { result.Error = "truncated"; return result; }
                result.Tokens.Add(new(LzKind.Literal, value, 0, 0, start, (int)(bit - start)));
                result.DecodedLength++;
                continue;
            }
            if (truncated) { result.Error = "truncated"; return result; }
            int distance, bias = 1;
            if (Read(1) == 0) distance = Read(6) + 1;
            else if (Read(1) == 0) distance = Read(9) + 65;
            else if (Read(1) == 0) distance = Read(12) + 577;
            else
            {
                int value = Read(20);
                if (!truncated && value == EndValue) { result.EndMarker = true; result.EndMarkerBitOffset = start; break; }
                distance = value + 4673; bias = 2;
            }
            if (truncated) { result.Error = "truncated"; return result; }
            int k = 0;
            while (Read(1) == 1) { if (++k > MaxK) { result.Error = "k>11"; return result; } }
            int low = Read(k);
            if (truncated) { result.Error = "truncated"; return result; }
            int length = (1 << k) + low + bias;
            if (distance > result.DecodedLength) { result.Error = "distance before start"; return result; }
            if (length > decodedLimit - result.DecodedLength) { result.Error = "length past end"; return result; }
            result.Tokens.Add(new(LzKind.Match, distance, length, k, start, (int)(bit - start)));
            result.DecodedLength += length;
        }
        if (!result.EndMarker) return result;
        while ((bit & 7) != 0)
        {
            if (Read(1) != 1) { result.Error = "padding"; return result; }
            result.PaddingBits++;
        }
        for (long at = bit >> 3; at < stream.Length; at++)
        {
            if (stream[at] != 0xFF) { result.Error = "trailer"; return result; }
            result.GuardBytes++;
        }
        return result;
    }

    public static string Sha256(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));
}

/// <summary>SplitMix64: a self-contained seeded generator, so test inputs do not depend on a runtime's Random implementation.</summary>
internal sealed class LzRng(ulong seed)
{
    ulong state = seed;

    public ulong Next64()
    {
        ulong z = state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>Uniform integer in [low, high] (both inclusive).</summary>
    public int Next(int low, int high) => low + (int)(Next64() % (ulong)(high - low + 1));

    public double NextDouble() => (Next64() >> 11) * (1.0 / (1UL << 53));

    public void Fill(Span<byte> target)
    {
        int i = 0;
        for (; i + 8 <= target.Length; i += 8) BitConverter.TryWriteBytes(target[i..], Next64());
        if (i < target.Length) { ulong last = Next64(); for (; i < target.Length; i++, last >>= 8) target[i] = (byte)last; }
    }

    public byte[] Bytes(int count) { var data = new byte[count]; Fill(data); return data; }
}
