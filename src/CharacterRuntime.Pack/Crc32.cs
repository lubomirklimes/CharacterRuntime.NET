namespace CharacterRuntime.Pack;

/// <summary>CRC-32 of ZIP (PKWARE APPNOTE 4.4.7: polynomial 0x04C11DB7, reflected, initial and final value 0xFFFFFFFF).</summary>
internal static class Crc32
{
    static readonly uint[] Table = Build();
    static uint[] Build()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }
    /// <summary>Continues a running CRC (start with 0).</summary>
    public static uint Append(uint crc, ReadOnlySpan<byte> data)
    {
        uint c = ~crc;
        foreach (byte b in data) c = Table[(c ^ b) & 0xFF] ^ (c >> 8);
        return ~c;
    }
    public static uint Compute(ReadOnlySpan<byte> data) => Append(0, data);
}
