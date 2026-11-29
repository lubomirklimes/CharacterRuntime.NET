using System.Buffers.Binary;

namespace CharacterRuntime.Acs;

/// <summary>Bounded decoders for the two documented RIFF ADPCM codecs found in ACS characters:
/// Microsoft ADPCM (WAVE_FORMAT_ADPCM, tag 2; Microsoft Multimedia Standards Update, 1994) and
/// IMA/DVI ADPCM (WAVE_FORMAT_DVI_ADPCM, tag 0x11; IMA Recommended Practices for Digital Audio, 1992).
/// Output is interleaved signed 16-bit PCM. Any header value outside the documented layout is rejected, never guessed.</summary>
public static class AdpcmDecoder
{
    public const int MsAdpcm=2,ImaAdpcm=0x11;
    static readonly int[] MsAdaptation=[230,230,230,230,307,409,512,614,768,614,512,409,307,230,230,230];
    static readonly short[,] MsStandardCoefficients={{256,0},{512,-256},{0,0},{192,64},{240,0},{460,-208},{392,-232}};
    static readonly int[] ImaIndex=[-1,-1,-1,-1,2,4,6,8,-1,-1,-1,-1,2,4,6,8];
    static readonly int[] ImaStep=[7,8,9,10,11,12,13,14,16,17,19,21,23,25,28,31,34,37,41,45,50,55,60,66,73,80,88,97,107,118,130,143,157,173,190,209,230,253,279,307,
        337,371,408,449,494,544,598,658,724,796,876,963,1060,1166,1282,1411,1552,1707,1878,2066,2272,2499,2749,3024,3327,3660,4026,4428,4871,5358,5894,6484,7132,7845,8630,
        9493,10442,11487,12635,13899,15289,16818,18500,20350,22385,24623,27086,29794,32767];

    /// <summary>Format chunk fields needed by the decoders. <paramref name="extra"/> is the cbSize extension after the 18-byte WAVEFORMATEX.</summary>
    public sealed record Format(int Tag,int Channels,int SampleRate,int BlockAlign,int BitsPerSample,int SamplesPerBlock,short[,]? Coefficients);

    public static Format ReadFormat(int tag,ReadOnlySpan<byte> fmt)
    {
        if(fmt.Length<20)throw new ArgumentException("ADPCM format chunk lacks the documented cbSize/wSamplesPerBlock extension.");
        int channels=BinaryPrimitives.ReadUInt16LittleEndian(fmt[2..]);uint rate=BinaryPrimitives.ReadUInt32LittleEndian(fmt[4..]);
        int align=BinaryPrimitives.ReadUInt16LittleEndian(fmt[12..]),bits=BinaryPrimitives.ReadUInt16LittleEndian(fmt[14..]),extra=BinaryPrimitives.ReadUInt16LittleEndian(fmt[16..]);
        if(channels is <1 or >2||rate is <4000 or >96000||bits!=4)throw new ArgumentException("ADPCM requires 4-bit mono/stereo at 4..96 kHz.");
        if(18+extra>fmt.Length||extra<2)throw new ArgumentException("ADPCM cbSize exceeds its format chunk.");
        int perBlock=BinaryPrimitives.ReadUInt16LittleEndian(fmt[18..]);
        if(tag==MsAdpcm)
        {
            if(extra<4)throw new ArgumentException("Microsoft ADPCM requires wNumCoef.");
            int count=BinaryPrimitives.ReadUInt16LittleEndian(fmt[20..]);
            if(count is <7 or >256||extra<4+count*4)throw new ArgumentException("Microsoft ADPCM coefficient table is missing or truncated.");
            var coefficients=new short[count,2];
            for(int i=0;i<count;i++){coefficients[i,0]=BinaryPrimitives.ReadInt16LittleEndian(fmt[(22+i*4)..]);coefficients[i,1]=BinaryPrimitives.ReadInt16LittleEndian(fmt[(24+i*4)..]);}
            // The documented codec fixes the first seven predictor pairs; differing tables are a different, unverified encoding.
            for(int i=0;i<7;i++)if(coefficients[i,0]!=MsStandardCoefficients[i,0]||coefficients[i,1]!=MsStandardCoefficients[i,1])
                throw new NotSupportedException("Microsoft ADPCM with nonstandard predictor coefficients is preserved but not decoded.");
            int header=7*channels;
            if(align<=header||perBlock!=2+(align-header)*2/channels)throw new ArgumentException("Microsoft ADPCM block alignment and samples-per-block disagree.");
            return new(tag,channels,(int)rate,align,bits,perBlock,coefficients);
        }
        if(tag==ImaAdpcm)
        {
            int header=4*channels;
            if(align<=header||(align-header)%(4*channels)!=0||perBlock!=1+(align-header)*2/channels)throw new ArgumentException("IMA ADPCM block alignment and samples-per-block disagree.");
            return new(tag,channels,(int)rate,align,bits,perBlock,null);
        }
        throw new NotSupportedException($"WAVE codec {tag} is not ADPCM.");
    }

    /// <summary>Decodes whole and trailing partial blocks. A trailing partial block decodes only the samples its bytes contain.</summary>
    public static short[] Decode(Format format,ReadOnlySpan<byte> data,int maxSamplesPerChannel)
    {
        int blocks=data.Length/format.BlockAlign,rest=data.Length%format.BlockAlign;
        long frames=(long)blocks*format.SamplesPerBlock+(rest>0?PartialSamples(format,rest):0);
        if(frames<=0)throw new ArgumentException("ADPCM data chunk contains no complete block header.");
        if(frames>maxSamplesPerChannel)throw new NotSupportedException("Decoded ADPCM exceeds the sound duration policy.");
        var output=new short[frames*format.Channels];int written=0;
        for(int offset=0;offset<data.Length;offset+=format.BlockAlign)
        {
            var block=data.Slice(offset,Math.Min(format.BlockAlign,data.Length-offset));
            if(block.Length<HeaderBytes(format)||format.Tag==ImaAdpcm&&block.Length<format.BlockAlign)break;
            written+=format.Tag==MsAdpcm?DecodeMs(format,block,output.AsSpan(written)):DecodeIma(format,block,output.AsSpan(written));
        }
        return written==output.Length?output:output[..written];
    }
    static int HeaderBytes(Format f)=>f.Tag==MsAdpcm?7*f.Channels:4*f.Channels;
    static long PartialSamples(Format f,int bytes)
    {
        int header=HeaderBytes(f);if(bytes<header)return 0;
        // The Windows IMA codec ignores a trailing partial block; Microsoft ADPCM decodes the bytes present.
        return f.Tag==MsAdpcm?2+(bytes-header)*2/f.Channels:0;
    }
    static short Clamp(int v)=>(short)Math.Clamp(v,short.MinValue,short.MaxValue);

    static int DecodeMs(Format f,ReadOnlySpan<byte> block,Span<short> output)
    {
        int ch=f.Channels;Span<int> predictor=stackalloc int[2],delta=stackalloc int[2],s1=stackalloc int[2],s2=stackalloc int[2];
        int p=0;
        for(int c=0;c<ch;c++){predictor[c]=block[p++];if(predictor[c]>=f.Coefficients!.GetLength(0))throw new ArgumentException("Microsoft ADPCM block predictor is outside the coefficient table.");}
        for(int c=0;c<ch;c++){delta[c]=BinaryPrimitives.ReadInt16LittleEndian(block[p..]);p+=2;}
        for(int c=0;c<ch;c++){s1[c]=BinaryPrimitives.ReadInt16LittleEndian(block[p..]);p+=2;}
        for(int c=0;c<ch;c++){s2[c]=BinaryPrimitives.ReadInt16LittleEndian(block[p..]);p+=2;}
        int o=0;
        for(int c=0;c<ch;c++)output[o++]=(short)s2[c];
        for(int c=0;c<ch;c++)output[o++]=(short)s1[c];
        int channel=0;
        for(;p<block.Length;p++)
            for(int half=0;half<2;half++)
            {
                int nibble=half==0?block[p]>>4:block[p]&15,signed=nibble>=8?nibble-16:nibble;
                int prediction=(s1[channel]*f.Coefficients![predictor[channel],0]+s2[channel]*f.Coefficients[predictor[channel],1])>>8;
                short sample=Clamp(prediction+signed*delta[channel]);
                s2[channel]=s1[channel];s1[channel]=sample;
                delta[channel]=Math.Max(16,MsAdaptation[nibble]*delta[channel]/256);
                output[o++]=sample;channel=(channel+1)%ch;
            }
        return o;
    }

    static int DecodeIma(Format f,ReadOnlySpan<byte> block,Span<short> output)
    {
        int ch=f.Channels;Span<int> predictor=stackalloc int[2],index=stackalloc int[2];
        for(int c=0;c<ch;c++)
        {
            predictor[c]=BinaryPrimitives.ReadInt16LittleEndian(block[(c*4)..]);index[c]=block[c*4+2];
            if(index[c]>88||block[c*4+3]!=0)throw new ArgumentException("IMA ADPCM block header has an invalid step index or reserved byte.");
            output[c]=(short)predictor[c];
        }
        int o=ch,groups=(block.Length-4*ch)/(4*ch);
        // Each channel contributes 4-byte groups of eight samples, low nibble first; groups interleave per channel.
        for(int g=0;g<groups;g++)
            for(int c=0;c<ch;c++)
            {
                var bytes=block.Slice(4*ch+(g*ch+c)*4,4);
                for(int n=0;n<8;n++)
                {
                    int nibble=(n&1)==0?bytes[n>>1]&15:bytes[n>>1]>>4,step=ImaStep[index[c]],diff=step>>3;
                    if((nibble&4)!=0)diff+=step;if((nibble&2)!=0)diff+=step>>1;if((nibble&1)!=0)diff+=step>>2;
                    predictor[c]=Clamp((nibble&8)!=0?predictor[c]-diff:predictor[c]+diff);
                    index[c]=Math.Clamp(index[c]+ImaIndex[nibble],0,88);
                    output[o+(g*8+n)*ch+c]=(short)predictor[c];
                }
            }
        return o+groups*8*ch;
    }
}
