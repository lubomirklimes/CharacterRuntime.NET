using System.Buffers.Binary;

namespace CharacterRuntime.Acs;

/// <summary>Portable sample conversions for the simple RIFF/WAVE codecs found in ACS characters: ITU-T G.711 µ-law
/// (WAVE_FORMAT_MULAW, tag 7) and A-law (WAVE_FORMAT_ALAW, tag 6), and IEEE floating point (WAVE_FORMAT_IEEE_FLOAT, tag 3).
/// Independently written from the G.711 segment definitions; output is signed 16-bit PCM.</summary>
/// <remarks>
/// G.711 expansion is exact: every 8-bit code maps to one 16-bit value (µ-law: the 14-bit linear value shifted left by 2, range
/// ±32124; A-law: the 13-bit linear value shifted left by 3, range ±32256), the same values as the classic reference decoders
/// (CCITT/Sun <c>g711.c</c>, CPython <c>audioop.ulaw2lin</c>/<c>alaw2lin</c>, Windows ACM <c>msg711</c>).
/// Float conversion is lossy (quantization to 16 bits, only for the derived preview copy): <c>clamp(roundHalfEven(x × 32768), −32768,
/// 32767)</c>, NaN → 0. This is the conversion of FFmpeg's <c>flt → s16</c> path (<c>lrintf(x · 2^15)</c>, clipped); there is no single
/// normative rule, so the choice is documented rather than claimed to match any particular Windows component.
/// </remarks>
public static class WaveCodecs
{
    public const int IeeeFloat=3,ALaw=6,MuLaw=7;

    /// <summary>One µ-law code (G.711) to 16-bit PCM.</summary>
    public static short MuLawToPcm(byte code)
    {
        int u=~code&0xFF;
        int magnitude=(((u&0x0F)<<3)+0x84)<<((u&0x70)>>4);
        return (short)((u&0x80)!=0?0x84-magnitude:magnitude-0x84);
    }

    /// <summary>One A-law code (G.711, even bits inverted on the line) to 16-bit PCM.</summary>
    public static short ALawToPcm(byte code)
    {
        int a=code^0x55;
        int magnitude=(a&0x0F)<<4;int segment=(a&0x70)>>4;
        magnitude=segment switch { 0=>magnitude+8, 1=>magnitude+0x108, _=>(magnitude+0x108)<<(segment-1) };
        return (short)((a&0x80)!=0?magnitude:-magnitude);
    }

    /// <summary>One IEEE float sample to 16-bit PCM (see the class remarks for the rule).</summary>
    public static short FloatToPcm(double sample)
    {
        if(double.IsNaN(sample))return 0;
        double scaled=Math.Round(sample*32768.0,MidpointRounding.ToEven);
        return (short)Math.Clamp(scaled,short.MinValue,short.MaxValue);
    }

    /// <summary>Expands G.711 or IEEE float sample data (all channels interleaved) to 16-bit PCM samples.</summary>
    internal static short[] Decode(int tag,int bitsPerSample,ReadOnlySpan<byte> data)
    {
        switch(tag)
        {
            case MuLaw:{var output=new short[data.Length];for(int i=0;i<data.Length;i++)output[i]=MuLawToPcm(data[i]);return output;}
            case ALaw:{var output=new short[data.Length];for(int i=0;i<data.Length;i++)output[i]=ALawToPcm(data[i]);return output;}
            case IeeeFloat when bitsPerSample==32:
            {
                var output=new short[data.Length/4];
                for(int i=0;i<output.Length;i++)output[i]=FloatToPcm(BinaryPrimitives.ReadSingleLittleEndian(data[(i*4)..]));
                return output;
            }
            case IeeeFloat when bitsPerSample==64:
            {
                var output=new short[data.Length/8];
                for(int i=0;i<output.Length;i++)output[i]=FloatToPcm(BinaryPrimitives.ReadDoubleLittleEndian(data[(i*8)..]));
                return output;
            }
            default:throw new NotSupportedException($"WAVE codec {tag} with {bitsPerSample} bits is not a sample codec.");
        }
    }
}

/// <summary>MPEG audio Layer III frame headers (ISO/IEC 11172-3, 13818-3 and the MPEG-2.5 extension) in the data chunk of a RIFF/WAVE
/// sound with format tag 0x55 (MPEGLAYER3WAVEFORMAT). Only the 32-bit frame headers are parsed — to find frame boundaries, the sample rate,
/// the channel mode and the exact number of complete frames, which gives the duration. No audio is decoded here (no codec is implemented):
/// playback is a platform capability (<see cref="WaveAudio.PlayableFormat"/>).</summary>
public static class MpegAudioFrames
{
    public const int Tag=0x55;
    /// <summary>Largest number of bytes skipped while looking for the first frame or resynchronising between frames.</summary>
    public const int MaxJunkBytes=4096;
    static readonly int[] Mpeg1Rates=[0,32,40,48,56,64,80,96,112,128,160,192,224,256,320,0],Mpeg2Rates=[0,8,16,24,32,40,48,56,64,80,96,112,128,144,160,0];

    /// <summary>One Layer III frame header.</summary>
    /// <param name="Version">1 = MPEG-1, 2 = MPEG-2, 25 = MPEG-2.5.</param>
    public readonly record struct Header(int Version,int SampleRate,int BitrateKbps,int Channels,int Length,int SamplesPerFrame);

    /// <summary>Result of a frame walk.</summary>
    /// <param name="Frames">Complete frames.</param>
    /// <param name="FirstFrame">Offset of the first frame in the data chunk.</param>
    /// <param name="JunkBytes">Bytes skipped before the first frame and between frames.</param>
    /// <param name="PartialTail">Bytes of an incomplete last frame (not counted, not decodable).</param>
    public sealed record Walk(int Version,int SampleRate,int Channels,int Frames,long Samples,int FirstFrame,int JunkBytes,int PartialTail,int MinBitrateKbps,int MaxBitrateKbps)
    {
        public double DurationMs=>Samples*1000.0/SampleRate;
    }

    /// <summary>Parses the frame header at the start of <paramref name="data"/>, or returns null when it is not a Layer III header
    /// (free-format and reserved bitrates, reserved sample rates and other layers are not headers here).</summary>
    public static Header? TryHeader(ReadOnlySpan<byte> data)
    {
        if(data.Length<4)return null;
        uint h=BinaryPrimitives.ReadUInt32BigEndian(data);
        if((h>>21&0x7FF)!=0x7FF)return null;
        int versionBits=(int)(h>>19&3),layer=(int)(h>>17&3),rateIndex=(int)(h>>12&15),sampleIndex=(int)(h>>10&3),padding=(int)(h>>9&1),mode=(int)(h>>6&3);
        if(versionBits==1||layer!=1||rateIndex is 0 or 15||sampleIndex==3)return null;
        int version=versionBits switch { 3=>1, 2=>2, _=>25 };
        int baseRate=sampleIndex switch { 0=>44100, 1=>48000, _=>32000 };
        int rate=version==1?baseRate:version==2?baseRate/2:baseRate/4;
        int kbps=version==1?Mpeg1Rates[rateIndex]:Mpeg2Rates[rateIndex];
        int samples=version==1?1152:576;
        int length=samples/8*kbps*1000/rate+padding;
        return new(version,rate,kbps,mode==3?1:2,length,samples);
    }

    /// <summary>Walks the frames of a data chunk. All frames must share version, sample rate and channel count.</summary>
    /// <exception cref="ArgumentException">No frame, inconsistent frames, or more than <see cref="MaxJunkBytes"/> bytes without a frame.</exception>
    public static Walk Read(ReadOnlySpan<byte> data,int maxFrames)
    {
        int p=0,junk=0,frames=0,first=-1,minRate=int.MaxValue,maxRate=0;long samples=0;Header? reference=null;int partial=0;
        while(p<data.Length)
        {
            var header=TryHeader(data[p..]);
            if(header is {} h&&(reference==null||h.Version==reference.Value.Version&&h.SampleRate==reference.Value.SampleRate&&h.Channels==reference.Value.Channels))
            {
                if(p+h.Length>data.Length){partial=data.Length-p;break;}
                if(first<0)first=p;
                reference??=h;frames++;samples+=h.SamplesPerFrame;minRate=Math.Min(minRate,h.BitrateKbps);maxRate=Math.Max(maxRate,h.BitrateKbps);
                if(frames>maxFrames)throw new NotSupportedException("MPEG audio exceeds the sound duration policy.");
                p+=h.Length;continue;
            }
            if(data.Length-p<4&&first>=0){partial=data.Length-p;break;}
            if(++junk>MaxJunkBytes)throw new ArgumentException(first<0?"No MPEG Layer III frame header found in the data chunk.":"MPEG Layer III frame sequence is interrupted by unknown bytes.");
            p++;
        }
        if(reference is not {} r||frames==0)throw new ArgumentException("MPEG Layer III data chunk contains no complete frame.");
        return new(r.Version,r.SampleRate,r.Channels,frames,samples,first,junk,partial,minRate,maxRate);
    }
}
