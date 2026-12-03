using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace CharacterRuntime.Conformance.Fixtures.Pack;

/// <summary>
/// Synthetic entry contents for the CharacterPack fixtures (CharacterPack.md §8): generated PCM WAVE files, MPEG Layer III frame
/// sequences with valid headers (no audio payload: every frame body is zero), minimal PNG and JPEG files, and manifest text. No
/// third-party data.
/// </summary>
static class PackMedia
{
    // ------------------------------------------------------------------ WAVE
    /// <summary>16-bit mono PCM WAVE at 8,000 Hz with <paramref name="frames"/> samples of a deterministic triangle wave.</summary>
    public static byte[] Wave(int frames, int seed = 1)
    {
        var data = new byte[frames * 2];
        for (int i = 0; i < frames; i++)
        {
            int phase = (i * seed * 7) % 64, v = (phase < 32 ? phase : 64 - phase) * 512 - 8192;
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i * 2), (short)v);
        }
        var o = new MemoryStream();
        void Text(string s) => o.Write(Encoding.ASCII.GetBytes(s));
        void U32(uint v) { var b = new byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(b, v); o.Write(b); }
        void U16(ushort v) { var b = new byte[2]; BinaryPrimitives.WriteUInt16LittleEndian(b, v); o.Write(b); }
        Text("RIFF"); U32((uint)(4 + 8 + 16 + 8 + data.Length)); Text("WAVE");
        Text("fmt "); U32(16); U16(1); U16(1); U32(8000); U32(16000); U16(2); U16(16);
        Text("data"); U32((uint)data.Length); o.Write(data);
        return o.ToArray();
    }

    // ------------------------------------------------------------------ MPEG Layer III
    /// <summary>An MPEG audio frame header (no CRC, mono). <paramref name="version"/>: 1 = MPEG-1, 2 = MPEG-2, 25 = MPEG-2.5.</summary>
    public static byte[] Mp3Header(int version, int bitrateIndex, int sampleRateIndex, bool padding = false, int layerBits = 1)
    {
        int v = version switch { 1 => 3, 2 => 2, 25 => 0, _ => 1 };
        return [0xFF, (byte)(0xE0 | (v << 3) | (layerBits << 1) | 1), (byte)((bitrateIndex << 4) | (sampleRateIndex << 2) | (padding ? 2 : 0)), 0xC0];
    }

    static readonly int[] bitrates1 = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320];
    static readonly int[] bitrates2 = [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160];
    static readonly int[] rates1 = [44100, 48000, 32000], rates2 = [22050, 24000, 16000];

    /// <summary>The length in bytes of a Layer III frame (CharacterPack.md §8.1 walk; ISO/IEC 11172-3 and 13818-3).</summary>
    public static int Mp3FrameLength(int version, int bitrateIndex, int sampleRateIndex, bool padding)
        => version == 1 ? 144 * bitrates1[bitrateIndex] * 1000 / rates1[sampleRateIndex] + (padding ? 1 : 0)
                        : 72 * bitrates2[bitrateIndex] * 1000 / rates2[sampleRateIndex] + (padding ? 1 : 0);

    /// <summary><paramref name="frames"/> frames with zero bodies.</summary>
    public static byte[] Mp3Frames(int frames, int version, int bitrateIndex, int sampleRateIndex, Func<int, bool>? padding = null)
    {
        var o = new MemoryStream();
        for (int i = 0; i < frames; i++)
        {
            bool pad = padding?.Invoke(i) ?? false;
            byte[] header = Mp3Header(version, bitrateIndex, sampleRateIndex, pad);
            o.Write(header); o.Write(new byte[Mp3FrameLength(version, bitrateIndex, sampleRateIndex, pad) - 4]);
        }
        return o.ToArray();
    }

    /// <summary>An ID3v2.3 tag with one TIT2 text frame (title), size as a synchsafe integer.</summary>
    public static byte[] Id3v2(string title)
    {
        byte[] text = Encoding.ASCII.GetBytes(title);
        var frame = new MemoryStream();
        frame.Write("TIT2"u8); var size = new byte[4]; BinaryPrimitives.WriteUInt32BigEndian(size, (uint)(text.Length + 1)); frame.Write(size);
        frame.Write([0, 0, 0]); frame.Write(text);
        byte[] body = frame.ToArray(); int n = body.Length;
        return [.. "ID3"u8, 3, 0, 0, (byte)((n >> 21) & 0x7F), (byte)((n >> 14) & 0x7F), (byte)((n >> 7) & 0x7F), (byte)(n & 0x7F), .. body];
    }

    /// <summary>An ID3v1 tag (128 bytes, "TAG" + title).</summary>
    public static byte[] Id3v1(string title)
    {
        var tag = new byte[128]; "TAG"u8.CopyTo(tag); Encoding.ASCII.GetBytes(title).CopyTo(tag, 3); tag[127] = 0xFF; return tag;
    }

    // ------------------------------------------------------------------ images
    /// <summary>A valid 1 × 1 RGBA PNG (zlib stream with one stored block).</summary>
    public static byte[] Png()
    {
        var o = new MemoryStream();
        o.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        void Chunk(string type, byte[] data)
        {
            var len = new byte[4]; BinaryPrimitives.WriteUInt32BigEndian(len, (uint)data.Length); o.Write(len);
            byte[] typed = [.. Encoding.ASCII.GetBytes(type), .. data]; o.Write(typed);
            var crc = new byte[4]; BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32.Compute(typed)); o.Write(crc);
        }
        Chunk("IHDR", [0, 0, 0, 1, 0, 0, 0, 1, 8, 6, 0, 0, 0]);
        byte[] raw = [0, 0x20, 0x80, 0xE0, 0xFF];      // filter 0, one RGBA pixel
        uint a = 1, b = 0; foreach (byte x in raw) { a = (a + x) % 65521; b = (b + a) % 65521; }
        byte[] zlib = [0x78, 0x01, 1, (byte)raw.Length, 0, (byte)~raw.Length, 0xFF, .. raw, (byte)(b >> 8), (byte)b, (byte)(a >> 8), (byte)a];
        Chunk("IDAT", zlib);
        Chunk("IEND", []);
        return o.ToArray();
    }

    /// <summary>A minimal JFIF file (SOI, APP0, EOI). Only the SOI marker FF D8 FF is the content check (§8).</summary>
    public static byte[] Jpeg() => [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, .. "JFIF"u8, 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00, 0xFF, 0xD9];

    public static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);
}

/// <summary>
/// An ordered JSON object for manifests: members keep the order they were written in (the archive's text is deliberately not canonical,
/// so the package digest must be computed from the parsed value, CharacterPack.md §11.2).
/// </summary>
sealed class JObj : List<KeyValuePair<string, object?>>
{
    public JObj Add(string key, object? value) { base.Add(new(key, value)); return this; }
    public object? this[string key]
    {
        get => this.First(p => p.Key == key).Value;
        set { int i = FindIndex(p => p.Key == key); if (i >= 0) base[i] = new(key, value); else Add(key, value); }
    }
    public bool Has(string key) => this.Any(p => p.Key == key);
    public JObj Without(string key) { var c = Clone(); c.RemoveAll(p => p.Key == key); return c; }
    public JObj With(string key, object? value) { var c = Clone(); c[key] = value; return c; }
    public JObj Clone() { var c = new JObj(); foreach (var p in this) c.Add(p.Key, CloneValue(p.Value)); return c; }
    static object? CloneValue(object? v) => v switch { JObj o => o.Clone(), List<object?> l => l.Select(CloneValue).ToList(), _ => v };

    /// <summary>JSON text: two-space indentation, members in insertion order; <paramref name="escapeNonAscii"/> writes \u escapes.</summary>
    public string ToText(bool escapeNonAscii = false) { var s = new StringBuilder(); Write(s, this, 0, escapeNonAscii); s.Append('\n'); return s.ToString(); }

    static void Write(StringBuilder s, object? v, int depth, bool esc)
    {
        string pad = new(' ', 2 * depth + 2), close = new(' ', 2 * depth);
        switch (v)
        {
            case null: s.Append("null"); break;
            case bool b: s.Append(b ? "true" : "false"); break;
            case int or long: s.Append(Convert.ToInt64(v, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)); break;
            case RawJson r: s.Append(r.Text); break;
            case string t:
                s.Append('"');
                foreach (char c in t)
                    if (c == '"' || c == '\\') s.Append('\\').Append(c);
                    else if (c < 0x20 || (esc && c > 0x7E)) s.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else s.Append(c);
                s.Append('"'); break;
            case JObj o:
                s.Append('{');
                for (int i = 0; i < o.Count; i++) { s.Append(i > 0 ? ",\n" : "\n").Append(pad); Write(s, o[i].Key, depth + 1, esc); s.Append(": "); Write(s, o[i].Value, depth + 1, esc); }
                s.Append(o.Count > 0 ? "\n" + close + "}" : "}"); break;
            case IEnumerable<object?> l:
                var items = l.ToList(); s.Append('[');
                for (int i = 0; i < items.Count; i++) { if (i > 0) s.Append(", "); Write(s, items[i], depth + 1, esc); }
                s.Append(']'); break;
            default: throw new InvalidOperationException("JSON value " + v.GetType().Name);
        }
    }

    /// <summary>The canonical value (CF §3.1) of this manifest, for the package digest.</summary>
    public SortedDictionary<string, object?> ToCanonical() => (SortedDictionary<string, object?>)Canon(this)!;
    static object? Canon(object? v) => v switch
    {
        JObj o => new SortedDictionary<string, object?>(o.ToDictionary(p => p.Key, p => Canon(p.Value)), StringComparer.Ordinal),
        int i => (long)i,
        RawJson => throw new InvalidOperationException("A manifest with raw JSON has no canonical value."),
        IEnumerable<object?> l when v is not string => l.Select(Canon).ToList(),
        _ => v,
    };
}

/// <summary>Literal JSON text inserted as is (malformed manifests).</summary>
sealed record RawJson(string Text);
