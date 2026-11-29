using System.Buffers.Binary;
using System.Text;

namespace CharacterRuntime.Acs;

/// <summary>Character Style bits of the ACS 2.1 header (offset +33 of the header block). Evidence and names:
/// conformance/specifications/ACS.md §3.1.</summary>
/// <remarks>
/// Structurally verified (815/815 corpus files): exactly one bit of the voice pair (<see cref="VoiceNone"/>/<see cref="VoiceTts"/>) and of
/// the balloon pair (<see cref="BalloonNone"/>/<see cref="BalloonOn"/>) is set, and the TTS / balloon block is present exactly when
/// <see cref="VoiceTts"/> / <see cref="BalloonOn"/> is set. The names of the "none" bits are a hypothesis (ACD keywords), and how Microsoft
/// Agent treats them has not been executed. <see cref="SizeToText"/> and <see cref="SystemCharacter"/> are corroborated by an independent
/// decompiler's ACD; <see cref="NoAutoHide"/> and <see cref="NoAutoPace"/> are known only from Double Agent's keyword table.
/// </remarks>
public static class CharacterStyle
{
    public const uint VoiceNone=0x10, VoiceTts=0x20, BalloonNone=0x100, BalloonOn=0x200;
    public const uint SizeToText=0x10000, NoAutoHide=0x20000, NoAutoPace=0x40000, SystemCharacter=0x100000;
    /// <summary>Every bit with an observed or documented name; the others never occur in the corpus.</summary>
    public const uint NamedBits=VoiceNone|VoiceTts|BalloonNone|BalloonOn|SizeToText|NoAutoHide|NoAutoPace|SystemCharacter;

    /// <summary>True when the TTS block is present (and required).</summary>
    public static bool HasTts(uint style)=>(style&VoiceTts)!=0;
    /// <summary>True when the balloon block is present (and required).</summary>
    public static bool HasBalloon(uint style)=>(style&BalloonOn)!=0;
    /// <summary>Sets exactly one bit of the voice pair; every other bit is kept.</summary>
    public static uint WithTts(uint style,bool enabled)=>enabled?(style|VoiceTts)&~VoiceNone:(style|VoiceNone)&~VoiceTts;
    /// <summary>Sets exactly one bit of the balloon pair; every other bit is kept.</summary>
    public static uint WithBalloon(uint style,bool enabled)=>enabled?(style|BalloonOn)&~BalloonNone:(style|BalloonNone)&~BalloonOn;
    /// <summary>Sets or clears one flag bit; every other bit is kept.</summary>
    public static uint WithFlag(uint style,uint flag,bool set)=>set?style|flag:style&~flag;
    /// <summary>Bits outside <see cref="NamedBits"/> (preserved, never interpreted).</summary>
    public static uint UnknownBits(uint style)=>style&~NamedBits;
}

/// <summary>The ACS TTS block (follows the header word after Style when <see cref="CharacterStyle.VoiceTts"/> is set).</summary>
/// <param name="Engine">+0, GUID (Windows memory order): ACD <c>TTSEngineID</c>. Historical SAPI 4 identifier; kept even when no such
/// engine is installed, never replaced by a modern voice.</param>
/// <param name="Mode">+16, GUID: ACD <c>TTSModeID</c>.</param>
/// <param name="Speed">+32, i32; −1 in 538/728 corpus blocks (hypothesis: engine default), otherwise 100–241.</param>
/// <param name="Pitch">+36, i16; −1 in 325/728 (hypothesis: engine default).</param>
/// <param name="Voice">+38, present when the u8 flag at +38 is 1 (727/728); null when it is 0.</param>
public sealed record TtsMetadata(Guid Engine,Guid Mode,int Speed,short Pitch,TtsVoice? Voice);

/// <summary>Optional part of the TTS block (after the flag byte).</summary>
/// <param name="Language">u16 LANGID: ACD <c>TTSLangID</c>.</param>
/// <param name="LanguageText">STR whose meaning is unknown: "" 508, "US English" 168, "Standard" 46, "American English" 5. Preserved, not edited.</param>
/// <param name="Gender">u16: ACD <c>TTSGender</c> (SAPI 4 convention 0 neutral, 1 female, 2 male; corpus 0/1/2).</param>
/// <param name="Age">u16: ACD <c>TTSAge</c>.</param>
/// <param name="Style">STR: ACD <c>TTSStyle</c>.</param>
public sealed record TtsVoice(ushort Language,string LanguageText,ushort Gender,ushort Age,string Style);

/// <summary>The ACS balloon block (follows the TTS block when <see cref="CharacterStyle.BalloonOn"/> is set).</summary>
/// <param name="Lines">+0, u8: ACD <c>NumLines</c>.</param>
/// <param name="CharsPerLine">+1, u8: ACD <c>CharsPerLine</c>.</param>
/// <param name="ForeColor">+2, u32 COLORREF 0x00BBGGRR (ACD <c>ForeColor</c> writes the same hex word).</param>
/// <param name="BackColor">+6, u32 COLORREF.</param>
/// <param name="BorderColor">+10, u32 COLORREF.</param>
/// <param name="FontName">+14, STR: ACD <c>FontName</c>.</param>
/// <param name="FontHeight">i32 after the name: LOGFONT-style height; ACD <c>FontHeight</c> 13 is stored as −13 (negative = character height in pixels).</param>
/// <param name="FontWeight">u16: 400 (695) or 700 (66) in the corpus (FW_NORMAL / FW_BOLD).</param>
/// <param name="UnknownWord1">u16 of unknown meaning, 0 in 761/761. Preserved, not edited.</param>
/// <param name="UnknownWord2">u16 of unknown meaning, 0 (740) or 1 (21) (Double Agent guesses italic). Preserved, not edited.</param>
public sealed record BalloonMetadata(byte Lines,byte CharsPerLine,uint ForeColor,uint BackColor,uint BorderColor,string FontName,int FontHeight,
    ushort FontWeight,ushort UnknownWord1,ushort UnknownWord2);

/// <summary>Typed, lossless reading and writing of the TTS and balloon blocks. Every byte of a well-formed block belongs to one field, so
/// <c>Write(Read(block))</c> reproduces the block exactly; a block that is not well formed is reported and left to be preserved opaque.</summary>
public static class CharacterMetadataCodec
{
    public const int MaxString=65536;

    /// <summary>Parses a TTS block. Returns false (with the reason) for truncated data, trailing bytes, a flag other than 0/1 or invalid strings.</summary>
    public static bool TryReadTts(ReadOnlySpan<byte> block,out TtsMetadata? value,out string? problem)
    {
        value=null;problem=null;var r=new Reader(block);
        if(!r.Guid(out var engine)||!r.Guid(out var mode)||!r.I32(out int speed)||!r.I16(out short pitch)||!r.U8(out byte flag)){problem="Truncated TTS block.";return false;}
        TtsVoice? voice=null;
        if(flag>1){problem=$"Unknown TTS flag {flag} (0 or 1 in every examined character).";return false;}
        if(flag==1)
        {
            if(!r.U16(out ushort language)||!r.String(out string? text,out problem)||!r.U16(out ushort gender)||!r.U16(out ushort age)||!r.String(out string? style,out problem))
            {problem??="Truncated TTS block.";return false;}
            voice=new(language,text!,gender,age,style!);
        }
        if(!r.End){problem=$"{r.Remaining} unknown bytes after the TTS block.";return false;}
        value=new(engine,mode,speed,pitch,voice);problem=null;return true;
    }

    /// <summary>Parses a balloon block. Returns false (with the reason) for truncated data, trailing bytes or invalid strings.</summary>
    public static bool TryReadBalloon(ReadOnlySpan<byte> block,out BalloonMetadata? value,out string? problem)
    {
        value=null;var r=new Reader(block);
        if(!r.U8(out byte lines)||!r.U8(out byte chars)||!r.U32(out uint fore)||!r.U32(out uint back)||!r.U32(out uint border)){problem="Truncated balloon block.";return false;}
        if(!r.String(out string? font,out problem)){return false;}
        if(!r.I32(out int height)||!r.U16(out ushort weight)||!r.U16(out ushort w1)||!r.U16(out ushort w2)){problem="Truncated balloon block.";return false;}
        if(!r.End){problem=$"{r.Remaining} unknown bytes after the balloon block.";return false;}
        value=new(lines,chars,fore,back,border,font!,height,weight,w1,w2);problem=null;return true;
    }

    public static byte[] Write(TtsMetadata value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var w=new Writer();w.Bytes(value.Engine.ToByteArray());w.Bytes(value.Mode.ToByteArray());w.I32(value.Speed);w.I16(value.Pitch);
        if(value.Voice is not {} v)w.U8(0);
        else{w.U8(1);w.U16(v.Language);w.String(v.LanguageText);w.U16(v.Gender);w.U16(v.Age);w.String(v.Style);}
        return w.ToArray();
    }

    public static byte[] Write(BalloonMetadata value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var w=new Writer();w.U8(value.Lines);w.U8(value.CharsPerLine);w.U32(value.ForeColor);w.U32(value.BackColor);w.U32(value.BorderColor);
        w.String(value.FontName);w.I32(value.FontHeight);w.U16(value.FontWeight);w.U16(value.UnknownWord1);w.U16(value.UnknownWord2);
        return w.ToArray();
    }

    /// <summary>The typed TTS view of an inspected character, from its retained <c>tts</c> block (null when absent).</summary>
    public static TtsMetadata? Tts(Character character,out string? problem)
    {
        problem=null;var block=character.RetainedBlocks.FirstOrDefault(b=>b.Kind=="tts");
        if(block==null)return null;
        return TryReadTts(block.Bytes,out var value,out problem)?value:null;
    }
    /// <summary>The typed balloon view of an inspected character (null when absent).</summary>
    public static BalloonMetadata? Balloon(Character character,out string? problem)
    {
        problem=null;var block=character.RetainedBlocks.FirstOrDefault(b=>b.Kind=="balloon");
        if(block==null)return null;
        return TryReadBalloon(block.Bytes,out var value,out problem)?value:null;
    }

    /// <summary>A COLORREF (0x00BBGGRR) as #RRGGBB; the reserved high byte is not part of the color.</summary>
    public static string ColorText(uint colorRef)=>$"#{colorRef&0xFF:X2}{colorRef>>8&0xFF:X2}{colorRef>>16&0xFF:X2}";
    /// <summary>Red, green and blue of a COLORREF.</summary>
    public static (byte R,byte G,byte B) Rgb(uint colorRef)=>((byte)colorRef,(byte)(colorRef>>8),(byte)(colorRef>>16));
    /// <summary>A COLORREF with the given RGB and the reserved high byte of <paramref name="keep"/> (preserved, never interpreted).</summary>
    public static uint ColorRef(byte r,byte g,byte b,uint keep=0)=>(keep&0xFF000000)|(uint)b<<16|(uint)g<<8|r;

    ref struct Reader(ReadOnlySpan<byte> data)
    {
        readonly ReadOnlySpan<byte> data=data;int position;
        public readonly bool End=>position==data.Length;
        public readonly int Remaining=>data.Length-position;
        bool Take(int count,out ReadOnlySpan<byte> bytes){if(count<0||count>data.Length-position){bytes=default;return false;}bytes=data.Slice(position,count);position+=count;return true;}
        public bool U8(out byte value){value=0;if(!Take(1,out var b))return false;value=b[0];return true;}
        public bool U16(out ushort value){value=0;if(!Take(2,out var b))return false;value=BinaryPrimitives.ReadUInt16LittleEndian(b);return true;}
        public bool I16(out short value){value=0;if(!Take(2,out var b))return false;value=BinaryPrimitives.ReadInt16LittleEndian(b);return true;}
        public bool U32(out uint value){value=0;if(!Take(4,out var b))return false;value=BinaryPrimitives.ReadUInt32LittleEndian(b);return true;}
        public bool I32(out int value){value=0;if(!Take(4,out var b))return false;value=BinaryPrimitives.ReadInt32LittleEndian(b);return true;}
        public bool Guid(out Guid value){value=default;if(!Take(16,out var b))return false;value=new(b);return true;}
        /// <summary>ACS STR: u32 UTF-16 unit count, the units, and a u16 0 terminator only when the count is above 0.</summary>
        public bool String(out string? value,out string? problem)
        {
            value=null;problem=null;
            if(!U32(out uint count)){problem="Truncated string.";return false;}
            if(count==0){value="";return true;}
            if(count>MaxString){problem="String exceeds 65536 UTF-16 units.";return false;}
            if(!Take(checked((int)count*2),out var units)||!U16(out ushort terminator)){problem="Truncated string.";return false;}
            if(terminator!=0){problem="String is not NUL-terminated.";return false;}
            try{value=new UnicodeEncoding(false,false,true).GetString(units);}
            catch(DecoderFallbackException){problem="String contains unpaired UTF-16 units.";return false;}
            return true;
        }
    }

    sealed class Writer
    {
        readonly List<byte> bytes=[];
        public byte[] ToArray()=>bytes.ToArray();
        public void Bytes(ReadOnlySpan<byte> value){foreach(byte b in value)bytes.Add(b);}
        public void U8(byte value)=>bytes.Add(value);
        public void U16(ushort value){Span<byte> b=stackalloc byte[2];BinaryPrimitives.WriteUInt16LittleEndian(b,value);Bytes(b);}
        public void I16(short value){Span<byte> b=stackalloc byte[2];BinaryPrimitives.WriteInt16LittleEndian(b,value);Bytes(b);}
        public void U32(uint value){Span<byte> b=stackalloc byte[4];BinaryPrimitives.WriteUInt32LittleEndian(b,value);Bytes(b);}
        public void I32(int value){Span<byte> b=stackalloc byte[4];BinaryPrimitives.WriteInt32LittleEndian(b,value);Bytes(b);}
        public void String(string value)
        {
            ArgumentNullException.ThrowIfNull(value);
            if(value.Length>MaxString)throw new ArgumentException("ACS strings are limited to 65536 UTF-16 units.",nameof(value));
            byte[] units;
            try{units=new UnicodeEncoding(false,false,true).GetBytes(value);}
            catch(EncoderFallbackException){throw new ArgumentException("ACS strings cannot contain unpaired UTF-16 units.",nameof(value));}
            U32((uint)value.Length);if(value.Length>0){Bytes(units);U16(0);}
        }
    }
}
