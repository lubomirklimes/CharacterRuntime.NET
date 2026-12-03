namespace CharacterRuntime.Pack.Tests.Kit;

/// <summary>A test-only RFC 1951 encoder with exact control over block types and bit positions: stored blocks, fixed-Huffman blocks
/// (literals and length/distance pairs) and dynamic-Huffman blocks (complete canonical codes, code-length run-length symbols 16/17/18).
/// It exists to craft streams for the bounded-inflation tests (V-5); the runtime never encodes DEFLATE.</summary>
internal sealed class DeflateWriter
{
    readonly List<byte> bytes = [];
    int bitBuffer, bitCount;
    readonly List<byte> output = [];

    /// <summary>Bits written so far.</summary>
    public long BitLength => bytes.Count * 8L + bitCount;
    /// <summary>The uncompressed bytes the stream decodes to.</summary>
    public byte[] Expected => output.ToArray();

    public void Bits(int value, int count)
    {
        for (int i = 0; i < count; i++)
        {
            bitBuffer |= (value >> i & 1) << bitCount;
            if (++bitCount == 8) { bytes.Add((byte)bitBuffer); bitBuffer = 0; bitCount = 0; }
        }
    }

    /// <summary>A Huffman code: most significant bit first.</summary>
    void Code(int code, int length) { for (int i = length - 1; i >= 0; i--) Bits(code >> i & 1, 1); }

    void AlignToByte() { if (bitCount > 0) Bits(0, 8 - bitCount); }

    public byte[] ToArray()
    {
        var result = new List<byte>(bytes);
        if (bitCount > 0) result.Add((byte)bitBuffer);
        return result.ToArray();
    }

    public DeflateWriter Stored(byte[] data, bool final)
    {
        Bits(final ? 1 : 0, 1); Bits(0, 2); AlignToByte();
        Bits(data.Length, 16); Bits(~data.Length & 0xFFFF, 16);
        foreach (byte b in data) Bits(b, 8);
        output.AddRange(data);
        return this;
    }

    static void FixedLiteral(DeflateWriter w, int symbol)
    {
        if (symbol < 144) w.Code(0x30 + symbol, 8);
        else if (symbol < 256) w.Code(0x190 + symbol - 144, 9);
        else if (symbol < 280) w.Code(symbol - 256, 7);
        else w.Code(0xC0 + symbol - 280, 8);
    }

    /// <summary>A fixed-Huffman block of items: a literal byte (value 0–255), or a back-reference (length 3–10, distance 1–4) given as
    /// <c>(length, distance)</c>.</summary>
    public DeflateWriter Fixed(IEnumerable<(int Literal, int Length, int Distance)> items, bool final)
    {
        Bits(final ? 1 : 0, 1); Bits(1, 2);
        foreach (var (literal, length, distance) in items)
        {
            if (length == 0) { FixedLiteral(this, literal); output.Add((byte)literal); continue; }
            if (length is < 3 or > 10 || distance is < 1 or > 4 || distance > output.Count) throw new ArgumentOutOfRangeException(nameof(items));
            FixedLiteral(this, 257 + length - 3);
            Code(distance - 1, 5);
            for (int i = 0; i < length; i++) output.Add(output[^distance]);
        }
        FixedLiteral(this, 256);
        return this;
    }

    public DeflateWriter FixedLiterals(byte[] data, bool final) => Fixed(data.Select(b => ((int)b, 0, 0)), final);

    /// <summary>Lengths of a complete prefix code over <paramref name="count"/> symbols (two or more): with k = ⌈log2 count⌉, 2^k − count
    /// symbols get length k − 1 and the others length k.</summary>
    static int[] CompleteLengths(int count)
    {
        int k = 1; while (1 << k < count) k++;
        int shorter = (1 << k) - count;
        return Enumerable.Range(0, count).Select(i => i < shorter ? k - 1 : k).ToArray();
    }

    /// <summary>Canonical codes for code lengths (RFC 1951 §3.2.2).</summary>
    static int[] Canonical(int[] lengths)
    {
        int max = lengths.Max();
        var counts = new int[max + 1];
        foreach (int l in lengths) if (l > 0) counts[l]++;
        var next = new int[max + 2];
        int code = 0;
        for (int bits = 1; bits <= max; bits++) { code = (code + counts[bits - 1]) << 1; next[bits] = code; }
        var codes = new int[lengths.Length];
        for (int s = 0; s < lengths.Length; s++) if (lengths[s] > 0) codes[s] = next[lengths[s]]++;
        return codes;
    }

    static readonly int[] CodeLengthOrder = [16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15];

    /// <summary>A dynamic-Huffman block of literals only: the literal/length code covers the distinct bytes of <paramref name="data"/>
    /// and end-of-block with a complete code; the distance code is one code of length 1; the code lengths are sent with symbols 0–15 and
    /// the zero-run symbols 17 and 18.</summary>
    public DeflateWriter Dynamic(byte[] data, bool final)
    {
        var used = data.Distinct().Select(b => (int)b).Append(256).Order().ToArray();
        var symbolLengths = CompleteLengths(Math.Max(2, used.Length));
        var literalLengths = new int[257];
        for (int i = 0; i < used.Length; i++) literalLengths[used[i]] = symbolLengths[i];
        if (used.Length == 1) literalLengths[0] = 1; // a single symbol cannot form a complete code; add an unused one
        int[] all = [.. literalLengths, 1]; // HLIT = 257 codes, HDIST = 1 code of length 1
        // Code-length symbols: runs of zeros as 17/18, other lengths literally.
        var sequence = new List<(int Symbol, int Extra, int ExtraBits)>();
        for (int i = 0; i < all.Length;)
        {
            if (all[i] == 0)
            {
                int run = 0; while (i + run < all.Length && all[i + run] == 0 && run < 138) run++;
                if (run >= 11) { sequence.Add((18, run - 11, 7)); i += run; continue; }
                if (run >= 3) { sequence.Add((17, run - 3, 3)); i += run; continue; }
            }
            sequence.Add((all[i], 0, 0)); i++;
        }
        var clSymbols = sequence.Select(x => x.Symbol).Distinct().Order().ToArray();
        var clSymbolLengths = CompleteLengths(Math.Max(2, clSymbols.Length));
        var clLengths = new int[19];
        for (int i = 0; i < clSymbols.Length; i++) clLengths[clSymbols[i]] = clSymbolLengths[i];
        if (clSymbols.Length == 1) clLengths[clSymbols[0] == 0 ? 1 : 0] = 1;
        int hclen = 19; while (hclen > 4 && clLengths[CodeLengthOrder[hclen - 1]] == 0) hclen--;
        var clCodes = Canonical(clLengths);
        var literalCodes = Canonical(literalLengths);

        Bits(final ? 1 : 0, 1); Bits(2, 2);
        Bits(0, 5); Bits(0, 5); Bits(hclen - 4, 4);
        for (int i = 0; i < hclen; i++) Bits(clLengths[CodeLengthOrder[i]], 3);
        foreach (var (symbol, extra, extraBits) in sequence) { Code(clCodes[symbol], clLengths[symbol]); Bits(extra, extraBits); }
        foreach (byte b in data) { Code(literalCodes[b], literalLengths[b]); output.Add(b); }
        Code(literalCodes[256], literalLengths[256]);
        return this;
    }
}
