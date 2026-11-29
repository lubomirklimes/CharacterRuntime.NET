using System.Buffers.Binary;

namespace CharacterRuntime.Acs;

/// <summary>How the playable bytes of a <see cref="WaveAudio"/> are encoded.</summary>
public enum WavePlayableFormat
{
    /// <summary>A PCM RIFF/WAVE file (8/16-bit PCM as stored, or 16-bit PCM decoded from ADPCM, G.711 or float).</summary>
    PcmWave,
    /// <summary>An MPEG audio Layer III elementary stream (the source data chunk, unchanged); decoding is a platform capability.</summary>
    MpegLayer3,
}

/// <summary>Bounded RIFF/WAVE sound. PCM 8/16-bit plays as stored; Microsoft ADPCM (2), IMA ADPCM (0x11), G.711 A-law (6) and
/// µ-law (7) and IEEE float (3) are decoded portably into a derived 16-bit PCM RIFF for preview only; MPEG Layer-3 (0x55) is validated
/// by its frame headers and handed to the platform as its unchanged MPEG stream (<see cref="WavePlayableFormat.MpegLayer3"/>).
/// Original bytes are never rewritten. Other codecs are unsupported (<see cref="NotSupportedException"/>), and
/// <see cref="Inspect"/> still identifies them.</summary>
public sealed class WaveAudio
{
    public const int MaxBytes=16*1024*1024;
    public const double MaxDurationMs=60_000;
    readonly byte[] bytes;
    public int Channels { get; }
    public int SampleRate { get; }
    /// <summary>Bits per sample of the playable PCM (16 for decoded sources; 0 for an MPEG stream, which has no fixed sample size).</summary>
    public int BitsPerSample { get; }
    public double DurationMs { get; }
    /// <summary>Length of the playable bytes returned by <see cref="ToArray"/>.</summary>
    public int ByteLength => bytes.Length;
    /// <summary>WAVE format tag of the source envelope: 1 PCM, 2 Microsoft ADPCM, 3 IEEE float, 6 A-law, 7 µ-law, 0x11 IMA ADPCM, 0x55 MPEG Layer-3.</summary>
    public int SourceCodec { get; }
    /// <summary>Exact length of the source RIFF envelope (RIFF size + 8).</summary>
    public int EnvelopeLength { get; }
    /// <summary>Encoding of the playable bytes.</summary>
    public WavePlayableFormat PlayableFormat { get; }
    /// <summary>File extension a file-based platform player needs for the playable bytes (".wav" or ".mp3").</summary>
    public string FileExtension => PlayableFormat==WavePlayableFormat.MpegLayer3?".mp3":".wav";
    /// <summary>True when the playable bytes are PCM decoded from another codec (not the source envelope itself).</summary>
    public bool IsDecoded => SourceCodec!=1&&PlayableFormat==WavePlayableFormat.PcmWave;
    public string CodecName => Name(SourceCodec);
    WaveAudio(byte[] bytes,int channels,int rate,int bits,double duration,int codec,int envelope,WavePlayableFormat format=WavePlayableFormat.PcmWave)
    { this.bytes=bytes;Channels=channels;SampleRate=rate;BitsPerSample=bits;DurationMs=duration;SourceCodec=codec;EnvelopeLength=envelope;PlayableFormat=format; }
    /// <summary>Playable bytes. For PCM sources these are exactly the source envelope bytes; for MPEG Layer-3 exactly the source data chunk.</summary>
    public byte[] ToArray()=>bytes.ToArray();

    /// <summary>Display name of a WAVE format tag (registered names from the Windows <c>mmreg.h</c> list for the tags seen in ACS characters).</summary>
    public static string Name(int tag)=>tag switch
    {
        1=>"PCM", AdpcmDecoder.MsAdpcm=>"Microsoft ADPCM", AdpcmDecoder.ImaAdpcm=>"IMA ADPCM", WaveCodecs.IeeeFloat=>"IEEE float", WaveCodecs.ALaw=>"A-law",
        WaveCodecs.MuLaw=>"µ-law", MpegAudioFrames.Tag=>"MPEG Layer-3", 0x22=>"DSP Group TrueSpeech", 0x31=>"GSM 6.10", 0x32=>"MSN Audio", 0x70=>"Lernout & Hauspie CELP",
        0x130=>"Sipro ACELP.net", 0xFFFE=>"WAVE_FORMAT_EXTENSIBLE", _=>"codec "+tag,
    };
    /// <summary>True for the format tags <see cref="Read"/> decodes or hands to the platform.</summary>
    public static bool IsPlayableCodec(int tag)=>tag is 1 or AdpcmDecoder.MsAdpcm or AdpcmDecoder.ImaAdpcm or WaveCodecs.IeeeFloat or WaveCodecs.ALaw or WaveCodecs.MuLaw or MpegAudioFrames.Tag;

    public static WaveAudio Read(ReadOnlySpan<byte> data)
    {
        if(data.Length<12||data.Length>MaxBytes||!data[..4].SequenceEqual("RIFF"u8)||!data.Slice(8,4).SequenceEqual("WAVE"u8))throw new NotSupportedException("Expected bounded RIFF/WAVE audio.");
        long end=8L+BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
        if(end>data.Length||end<12)throw new ArgumentException("Truncated RIFF payload.");
        int channels=0,rate=0,bits=0,align=0,byteRate=0,tag=0,dataStart=-1,length=-1;long factSamples=-1;ReadOnlySpan<byte> fmt=default;bool format=false;
        for(int p=12;p<end;)
        {
            if(p+8>end)throw new ArgumentException("Truncated WAVE chunk header.");
            uint size=BinaryPrimitives.ReadUInt32LittleEndian(data[(p+4)..]);long next=p+8L+size+(size&1);
            if(next>end)throw new ArgumentException("Truncated WAVE chunk.");
            var body=data.Slice(p+8,(int)size);
            if(data.Slice(p,4).SequenceEqual("fmt "u8))
            {
                if(format||size<16)throw new ArgumentException("Invalid WAVE format chunk.");format=true;fmt=body;
                tag=BinaryPrimitives.ReadUInt16LittleEndian(body);
                if(!IsPlayableCodec(tag))throw new NotSupportedException($"WAVE codec {tag} ({Name(tag)}) is preserved but unsupported; PCM (1), Microsoft ADPCM (2), IMA ADPCM (17), A-law (6), µ-law (7), IEEE float (3) and MPEG Layer-3 (85) are enabled.");
                channels=BinaryPrimitives.ReadUInt16LittleEndian(body[2..]);uint rawRate=BinaryPrimitives.ReadUInt32LittleEndian(body[4..]),rawByteRate=BinaryPrimitives.ReadUInt32LittleEndian(body[8..]);
                if(rawRate>192000||rawByteRate>768000)throw new ArgumentException("Sample/byte rate exceeds policy.");
                rate=(int)rawRate;byteRate=(int)rawByteRate;align=BinaryPrimitives.ReadUInt16LittleEndian(body[12..]);bits=BinaryPrimitives.ReadUInt16LittleEndian(body[14..]);
            }
            else if(data.Slice(p,4).SequenceEqual("data"u8)){if(length>=0)throw new ArgumentException("Duplicate WAVE data.");length=(int)size;dataStart=p+8;}
            else if(data.Slice(p,4).SequenceEqual("fact"u8)&&size>=4)factSamples=BinaryPrimitives.ReadUInt32LittleEndian(body);
            p=(int)next;
        }
        if(!format)throw new ArgumentException("Missing WAVE format chunk.");
        if(tag==1)
        {
            if(channels is <1 or >2||rate is <8000 or >192000||bits is not(8 or 16)||align!=channels*(bits/8)||byteRate!=rate*align||length<=0||length%align!=0)
                throw new ArgumentException("Unsupported or malformed PCM format/data.");
            double duration=length*1000.0/byteRate;if(duration>MaxDurationMs)throw new NotSupportedException("Sound exceeds 60 second policy.");
            return new(data[..(int)end].ToArray(),channels,rate,bits,duration,1,(int)end);
        }
        if(tag is WaveCodecs.ALaw or WaveCodecs.MuLaw or WaveCodecs.IeeeFloat)
        {
            // G.711: 8 bits per sample. IEEE float: 32 or 64 bits. Interleaved frames of align = channels × bytes per sample.
            bool g711=tag!=WaveCodecs.IeeeFloat;
            if(channels is <1 or >2||rate is <4000 or >192000||(g711?bits!=8:bits is not (32 or 64))||align!=channels*(bits/8)||byteRate!=rate*align||length<=0)
                throw new ArgumentException($"Unsupported or malformed {Name(tag)} format/data.");
            int count=length/align;
            if(count<=0)throw new ArgumentException($"{Name(tag)} sound has no complete sample frame.");
            if(factSamples>0&&factSamples<count)count=(int)factSamples;
            double duration=count*1000.0/rate;if(duration>MaxDurationMs)throw new NotSupportedException("Sound exceeds 60 second policy.");
            var pcm=WaveCodecs.Decode(tag,bits,data.Slice(dataStart,count*align));
            return new(Pcm16(pcm,channels,rate),channels,rate,16,duration,tag,(int)end);
        }
        if(tag==MpegAudioFrames.Tag)
        {
            // MPEGLAYER3WAVEFORMAT: the frame headers, not the fact chunk, give the length (the corpus fact values are unreliable).
            // The stream must agree with the format chunk.
            if(channels is <1 or >2||length<=0)throw new ArgumentException("Malformed MPEG Layer-3 format/data.");
            var stream=data.Slice(dataStart,length);
            var walk=MpegAudioFrames.Read(stream,(int)(MaxDurationMs*48000/1000/576)+1);
            if(walk.SampleRate!=rate||walk.Channels!=channels)
                throw new ArgumentException($"MPEG Layer-3 frames ({walk.SampleRate} Hz, {walk.Channels} channels) disagree with the format chunk ({rate} Hz, {channels} channels).");
            if(walk.DurationMs>MaxDurationMs)throw new NotSupportedException("Sound exceeds 60 second policy.");
            return new(stream.ToArray(),channels,rate,0,walk.DurationMs,tag,(int)end,WavePlayableFormat.MpegLayer3);
        }
        var adpcm=AdpcmDecoder.ReadFormat(tag,fmt);
        if(length<=0)throw new ArgumentException("ADPCM sound has no data chunk.");
        var samples=AdpcmDecoder.Decode(adpcm,data.Slice(dataStart,length),(int)(adpcm.SampleRate*MaxDurationMs/1000));
        int frames=samples.Length/adpcm.Channels;
        // The documented fact chunk states the exact decoded length; the final block may carry encoder padding beyond it.
        if(factSamples>0&&factSamples<frames)frames=(int)factSamples;
        if(frames<=0)throw new ArgumentException("ADPCM sound decodes to no samples.");
        return new(Pcm16(samples.AsSpan(0,frames*adpcm.Channels),adpcm.Channels,adpcm.SampleRate),adpcm.Channels,adpcm.SampleRate,16,frames*1000.0/adpcm.SampleRate,tag,(int)end);
    }

    /// <summary>Identifies a sound record without decoding it: the format chunk fields and the support level of its codec. Never throws for
    /// malformed input; <see cref="WaveFormatInfo.Problem"/> describes what could not be read.</summary>
    public static WaveFormatInfo Inspect(ReadOnlySpan<byte> data)
    {
        if(data.Length<12||!data[..4].SequenceEqual("RIFF"u8)||!data.Slice(8,4).SequenceEqual("WAVE"u8))return new(0,0,0,0,-1,"Not a RIFF/WAVE record.");
        long end=Math.Min(data.Length,8L+BinaryPrimitives.ReadUInt32LittleEndian(data[4..]));
        int tag=0,channels=0,rate=0,bits=0,length=-1;bool format=false;
        for(long p=12;p+8<=end;)
        {
            uint size=BinaryPrimitives.ReadUInt32LittleEndian(data[(int)(p+4)..]);
            if(p+8+size>end)return new(tag,channels,rate,bits,length,"Truncated WAVE chunk.");
            var body=data.Slice((int)p+8,(int)size);
            if(!format&&data.Slice((int)p,4).SequenceEqual("fmt "u8)&&size>=16)
            {
                format=true;tag=BinaryPrimitives.ReadUInt16LittleEndian(body);channels=BinaryPrimitives.ReadUInt16LittleEndian(body[2..]);
                rate=(int)Math.Min(int.MaxValue,BinaryPrimitives.ReadUInt32LittleEndian(body[4..]));bits=BinaryPrimitives.ReadUInt16LittleEndian(body[14..]);
            }
            else if(length<0&&data.Slice((int)p,4).SequenceEqual("data"u8))length=(int)size;
            p+=8+size+(size&1);
        }
        return new(tag,channels,rate,bits,length,format?null:"Missing WAVE format chunk.");
    }

    /// <summary>Canonical 44-byte-header 16-bit PCM RIFF.</summary>
    public static byte[] Pcm16(ReadOnlySpan<short> samples,int channels,int rate)
    {
        int dataBytes=samples.Length*2;var result=new byte[44+dataBytes];var s=result.AsSpan();
        "RIFF"u8.CopyTo(s);BinaryPrimitives.WriteUInt32LittleEndian(s[4..],(uint)(36+dataBytes));"WAVEfmt "u8.CopyTo(s[8..]);
        BinaryPrimitives.WriteUInt32LittleEndian(s[16..],16);BinaryPrimitives.WriteUInt16LittleEndian(s[20..],1);BinaryPrimitives.WriteUInt16LittleEndian(s[22..],(ushort)channels);
        BinaryPrimitives.WriteUInt32LittleEndian(s[24..],(uint)rate);BinaryPrimitives.WriteUInt32LittleEndian(s[28..],(uint)(rate*channels*2));
        BinaryPrimitives.WriteUInt16LittleEndian(s[32..],(ushort)(channels*2));BinaryPrimitives.WriteUInt16LittleEndian(s[34..],16);
        "data"u8.CopyTo(s[36..]);BinaryPrimitives.WriteUInt32LittleEndian(s[40..],(uint)dataBytes);
        for(int i=0;i<samples.Length;i++)BinaryPrimitives.WriteInt16LittleEndian(s[(44+i*2)..],samples[i]);
        return result;
    }
}

/// <summary>Format chunk facts of one sound record (<see cref="WaveAudio.Inspect"/>).</summary>
/// <param name="DataBytes">Size of the data chunk, or −1 when there is none.</param>
public sealed record WaveFormatInfo(int Tag,int Channels,int SampleRate,int BitsPerSample,int DataBytes,string? Problem)
{
    public string CodecName=>WaveAudio.Name(Tag);
    /// <summary>True when the codec is one <see cref="WaveAudio.Read"/> decodes or hands to the platform (the record itself may still be malformed).</summary>
    public bool IsPlayableCodec=>Problem==null&&WaveAudio.IsPlayableCodec(Tag);
}
