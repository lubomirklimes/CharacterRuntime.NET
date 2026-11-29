using System.Buffers.Binary;

namespace CharacterRuntime.Acs;

public sealed record DecodeLimits(int MaxDimension = 2048, int MaxBitmapBytes = 16 * 1024 * 1024,
    long MaxAnimationBytes = 128 * 1024 * 1024, long MaxImageCacheBytes = 128 * 1024 * 1024,
    int MaxImages = 20_000, int MaxLayersPerFrame = 1024);

/// <summary>Owns a bounded original ACS snapshot and its inspection model, and decodes its images and sounds. No WPF types.
/// Frame and mouth composition over these images live in the composition layer (<c>AcsComposition</c>).</summary>
/// <remarks>Ownership: the file bytes are private and never exposed. Image and sound decoding uses a private
/// copy of the record locators, palette and key index taken when the document is opened, so changing the arrays of the public
/// <see cref="Character"/> inspection model cannot redirect reads into the file or change decoded colors of this document. The
/// inspection model itself is read-only by contract (see <see cref="CharacterRuntime.Acs.Character"/>).</remarks>
public sealed class AcsDocument : IAcsDocument
{
    readonly byte[] bytes;
    readonly DecodeLimits limits;
    readonly Locator[] imageBlocks, soundBlocks;
    readonly uint[] palette;
    readonly byte transparent;
    /// <summary>The inspection model read from the file. Read-only by contract: its arrays are not copied on access.</summary>
    public Character Character { get; }
    /// <summary>The decode policy this document was opened with.</summary>
    public DecodeLimits Limits => limits;
    public string Source { get; }
    public WaveAudio ReadSound(int index)
    {
        if((uint)index>=soundBlocks.Length)throw new ArgumentOutOfRangeException(nameof(index));
        var block=soundBlocks[index];
        return WaveAudio.Read(bytes.AsSpan((int)block.Offset,(int)block.Size));
    }
    AcsDocument(byte[] bytes, string source, DecodeLimits limits)
    {
        this.bytes=bytes; this.limits=limits; Source=source; Character=AcsReader.Read(bytes);
        imageBlocks=Array.ConvertAll(Character.Images,i=>i.Block); soundBlocks=Array.ConvertAll(Character.Sounds,s=>s.Block);
        palette=Character.Palette.ToArray(); transparent=Character.TransparentIndex;
        if (Character.Images.Length > limits.MaxImages) throw Error("image-limit", "Image count exceeds decode policy.");
        CheckDimensions(Character.Width, Character.Height, limits);
    }
    public static AcsDocument Open(string path, DecodeLimits? limits=null)
    {
        using var stream=File.OpenRead(path);
        return new(ReadBounded(stream),Path.GetFullPath(path),limits??new());
    }
    /// <summary>Opens an ACS from bytes already in memory (for example downloaded or embedded). The bytes are copied, so the caller may
    /// reuse its buffer. <paramref name="sourceName"/> only labels diagnostics; nothing is read from or written to the file system.</summary>
    public static AcsDocument Open(ReadOnlySpan<byte> bytes, string sourceName, DecodeLimits? limits=null)
    {
        ArgumentNullException.ThrowIfNull(sourceName);
        if(bytes.Length>AcsReader.MaxFileBytes) throw Error("limit","File exceeds 256 MiB policy.");
        return new(bytes.ToArray(),sourceName,limits??new());
    }
    /// <summary>Opens an ACS by reading <paramref name="stream"/> to its end (bounded by the 256 MiB file policy). The stream is not closed.</summary>
    public static AcsDocument Open(Stream stream, string sourceName, DecodeLimits? limits=null)
    {
        ArgumentNullException.ThrowIfNull(stream);ArgumentNullException.ThrowIfNull(sourceName);
        return new(ReadBounded(stream),sourceName,limits??new());
    }
    static byte[] ReadBounded(Stream stream)
    {
        if(stream.CanSeek)
        {
            if(stream.Length-stream.Position>AcsReader.MaxFileBytes) throw Error("limit","File exceeds 256 MiB policy.");
            byte[] bytes=new byte[(int)(stream.Length-stream.Position)]; stream.ReadExactly(bytes); return bytes;
        }
        using var copy=new MemoryStream(); var buffer=new byte[81920]; int read;
        while((read=stream.Read(buffer))>0)
        {
            if(copy.Length+read>AcsReader.MaxFileBytes) throw Error("limit","File exceeds 256 MiB policy.");
            copy.Write(buffer,0,read);
        }
        return copy.ToArray();
    }
    /// <summary>Decodes image <paramref name="index"/> to straight-alpha RGBA with color-key transparency, adding format warnings to <paramref name="warnings"/>.</summary>
    public RgbaBitmap DecodeImage(uint index,ISet<string>? warnings=null)
    {
        if(index>=imageBlocks.Length) throw Error("image-index","Missing image reference.");
        var block=imageBlocks[index];
        return DecodeImageRecord(bytes.AsSpan((int)block.Offset,(int)block.Size),palette,transparent,limits,warnings);
    }
    /// <summary>The palette decoding uses (the private snapshot taken at open; read-only view, not the public model's array).</summary>
    public ReadOnlyMemory<uint> DecodePalette => palette;
    /// <summary>The transparent (color-key) index decoding uses (snapshot taken at open).</summary>
    public byte DecodeTransparentIndex => transparent;
    /// <summary>Decodes image <paramref name="index"/> to its palette indices (bottom-up, padded rows) without expanding it to RGBA. Same
    /// parser, checks, check order, codes, messages and warnings as <see cref="DecodeImage"/>, including the palette check of every
    /// visible pixel, so an image is decodable here exactly when it is decodable there.</summary>
    public IndexedImage DecodeIndexedImage(uint index,ISet<string>? warnings=null)
    {
        if(index>=imageBlocks.Length) throw Error("image-index","Missing image reference.");
        var block=imageBlocks[index];
        var (padded,width,height)=ParseImageRecord(bytes.AsSpan((int)block.Offset,(int)block.Size),limits,warnings);
        ValidateIndexed(padded,width,height,palette,transparent,limits);
        return IndexedImage.Adopt(width,height,padded);
    }
    /// <summary>The checks of <see cref="DecodeIndexed"/>, in its order and with its messages, without producing RGBA: dimensions, padded
    /// length, palette size, then every visible pixel top-down (the first index outside the palette is reported).</summary>
    public static void ValidateIndexed(ReadOnlySpan<byte> indices,int width,int height,ReadOnlySpan<uint> palette,byte transparent,DecodeLimits? policy=null)
    {
        var limits=policy??new(); CheckDimensions(width,height,limits); int stride=(width+3)&~3;
        if(indices.Length!=(long)stride*height) throw Error("image-length","Indexed scanline byte count mismatch.");
        if(palette.Length>256) throw Error("palette","Palette has more than 256 entries.");
        if(palette.Length==256) return; // every byte value is a palette entry
        for(int y=0;y<height;y++)
        {
            var row=indices.Slice((height-1-y)*stride,width);
            foreach(byte i in row) if(i!=transparent&&i>=palette.Length) throw Error("palette","Pixel index "+i+" is outside palette.");
        }
    }
    public static RgbaBitmap DecodeImageRecord(ReadOnlySpan<byte> record,uint[] palette,byte transparent,DecodeLimits? policy=null,ISet<string>? warnings=null)
    {
        var limits=policy??new();var (indices,width,height)=ParseImageRecord(record,limits,warnings);
        return DecodeIndexed(indices,width,height,palette,transparent,limits);
    }
    /// <summary>Read-only comparison: the original palette indices of image <paramref name="index"/>, top-down without row padding.
    /// The same parser as <see cref="DecodeImageRecord"/>; nothing is decompiled or written.</summary>
    public (int Width,int Height,byte[] Visible) DecodeImageIndices(uint index)
    {
        if(index>=imageBlocks.Length) throw Error("image-index","Missing image reference.");
        var block=imageBlocks[index];
        var (padded,width,height)=ParseImageRecord(bytes.AsSpan((int)block.Offset,(int)block.Size),limits,null);
        int stride=(width+3)&~3;var visible=new byte[width*height];
        for(int y=0;y<height;y++)padded.AsSpan((height-1-y)*stride,width).CopyTo(visible.AsSpan(y*width));
        foreach(byte i in visible)if(i!=transparent&&i>=palette.Length)throw Error("palette","Pixel index "+i+" is outside palette.");
        return (width,height,visible);
    }
    static (byte[] Padded,int Width,int Height) ParseImageRecord(ReadOnlySpan<byte> record,DecodeLimits limits,ISet<string>? warnings)
    {
        // Shared record layout (ImageRecordFormat); the checks, their order, codes and messages are this decoder's own policy.
        if(!ImageRecordFormat.TryReadHeader(record,out var header)) throw Error("image-bounds","Image header is truncated.");
        int width=header.Width,height=header.Height;
        if(header.Flag!=1) throw Error("unsupported-image","Unsupported/empty image flag "+header.Flag+".");
        CheckDimensions(width,height,limits);
        long expected=header.PaddedLength;
        if(expected>ImageCompression.MaxDecodedBytes) throw Error("image-limit","Indexed output exceeds decompressor policy.");
        if(!ImageRecordFormat.PayloadFits(record,header)) throw Error("image-bounds","Image payload exceeds its declared asset block.");
        ReadOnlySpan<byte> payload=ImageRecordFormat.Payload(record,header);
        if(header.Compression==0&&payload.Length!=expected) throw Error("image-length","Uncompressed scanlines do not match padded dimensions.");
        byte[] indices=ImageRecordFormat.ExpandIndices(payload,header.Compression,(int)expected)
            ?? throw Error("unsupported-image","Unknown compression flag "+header.Compression+".");
        ReadOnlySpan<byte> tail=ImageRecordFormat.Suffix(record,header);
        if(tail.Length>0)
        {
            // Observed auxiliary region: compressed size, decoded size, region stream.
            if(tail.Length<8 || BinaryPrimitives.ReadUInt32LittleEndian(tail)>tail.Length-8)
                throw Error("unsupported-region","Unrecognized auxiliary region envelope.");
            warnings?.Add("Auxiliary image regions/masks are not applied; preview uses palette color-key transparency only (fidelity unverified).");
        }
        return (indices,width,height);
    }
    public static RgbaBitmap DecodeIndexed(ReadOnlySpan<byte> indices,int width,int height,uint[] palette,byte transparent,DecodeLimits? policy=null)
    {
        var limits=policy??new(); CheckDimensions(width,height,limits); int stride=(width+3)&~3;
        if(indices.Length!=(long)stride*height) throw Error("image-length","Indexed scanline byte count mismatch.");
        if(palette.Length>256) throw Error("palette","Palette has more than 256 entries.");
        byte[] rgba=new byte[width*height*4];
        for(int y=0;y<height;y++) for(int x=0;x<width;x++)
        {
            byte i=indices[(height-1-y)*stride+x]; int at=(y*width+x)*4;
            if(i==transparent) continue; // Canonical transparent pixels: RGBA 0,0,0,0.
            if(i>=palette.Length) throw Error("palette","Pixel index "+i+" is outside palette.");
            uint color=palette[i]; rgba[at]=(byte)(color>>16); rgba[at+1]=(byte)(color>>8); rgba[at+2]=(byte)color; rgba[at+3]=255;
        }
        return RgbaBitmap.Adopt(width,height,rgba);
    }
    static void CheckDimensions(int width,int height,DecodeLimits limits)
    {
        if(width<1 || height<1 || width>limits.MaxDimension || height>limits.MaxDimension || (long)width*height*4>limits.MaxBitmapBytes)
            throw Error("image-limit",$"Dimensions {width}x{height} exceed decode policy or are empty.");
    }
    static AcsFormatException Error(string code,string message)=>new(code,message);
}
