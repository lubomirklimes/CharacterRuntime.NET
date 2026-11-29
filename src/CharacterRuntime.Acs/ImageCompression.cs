namespace CharacterRuntime.Acs;

/// <summary>Bounded ACS LZ bitstream decoder. Does not compose or interpret pixels.</summary>
public static class ImageCompression
{
    public const int MaxDecodedBytes = 16 * 1024 * 1024;
    public static byte[] Decode(byte[] source, int targetSize,CancellationToken cancellation=default,bool requireCompleteStream=false)
    {
        cancellation.ThrowIfCancellationRequested();
        if (targetSize < 0 || targetSize > MaxDecodedBytes) throw Error("Decoded size exceeds policy.");
        if (source.Length < 8 || source[0] != 0 || source.TakeLast(5).Any(b => b != 255))
            throw Error("Missing compressed stream header/trailer.");
        var bits = new Bits(source); var output = new byte[targetSize]; int position = 0;
        while (position < targetSize)
        {
            cancellation.ThrowIfCancellationRequested();
            if (bits.Read(1) == 0) { output[position++] = (byte)bits.Read(8); continue; }
            int distance, bias = 1;
            if (bits.Read(1) == 0) distance = bits.Read(6) + 1;
            else if (bits.Read(1) == 0) distance = bits.Read(9) + 65;
            else if (bits.Read(1) == 0) distance = bits.Read(12) + 577;
            else
            {
                int value = bits.Read(20);
                if (value == 0xfffff) throw Error("End marker before expected output length.");
                distance = value + 4673; bias = 2;
            }
            int k = 0;
            while (bits.Read(1) != 0) { if (++k > 11) throw Error("Run length prefix exceeds supported limit."); }
            int length = (1 << k) + bits.Read(k) + bias;
            if (distance > position || length > targetSize - position) throw Error("Invalid back-reference distance or length.");
            for (int i = 0; i < length; i++) { output[position] = output[position - distance]; position++; }
        }
        if(requireCompleteStream)
        {
            if(bits.Read(24)!=0xffffff)throw Error("Missing final compressed end marker.");
            bits.RequireOnes(cancellation);
        }
        return output;
    }
    static AcsFormatException Error(string message) => new("compression", message);
    sealed class Bits(byte[] source)
    {
        long bit = 8;
        public long Remaining=>(long)source.Length*8-bit;
        public void RequireOnes(CancellationToken cancellation)
        {
            while((bit&7)!=0&&Remaining>0)if(Read(1)!=1)throw Error("Unknown bits after compressed end marker.");
            for(long at=bit>>3;at<source.Length;at++)
            {
                if((at&4095)==0)cancellation.ThrowIfCancellationRequested();
                if(source[at]!=255)throw Error("Unknown bytes after compressed end marker.");
            }
            bit=(long)source.Length*8;cancellation.ThrowIfCancellationRequested();
        }
        public int Read(int count)
        {
            if (bit + count > (long)source.Length * 8) throw Error("Truncated compressed bitstream.");
            int value = 0;
            for (int i = 0; i < count; i++, bit++) value |= ((source[bit >> 3] >> (int)(bit & 7)) & 1) << i;
            return value;
        }
    }
}
