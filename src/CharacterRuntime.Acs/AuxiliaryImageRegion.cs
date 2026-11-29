using System.Buffers.Binary;

namespace CharacterRuntime.Acs;

/// <summary>Only the independently verified ACS LZ / canonical GDI rectangle silhouette variant.
/// Geometry is top-down; indexed storage is bottom-up and padded. No native Agent parity is implied.</summary>
public static class AuxiliaryImageRegion
{
    const int MaxRectangles=100_000;
    readonly record struct Rectangle(int Left,int Top,int Right,int Bottom);
    static AcsFormatException Error(string message)=>new("image-region",message);
    static void Require(bool condition,string message){if(!condition)throw Error(message);}
    static int Stride(int width,int height)
    {
        Require(width is >0 and <=2048&&height is >0 and <=2048,"Region dimensions exceed the supported 1..2048 policy.");
        return (width+3)&~3;
    }
    static void CheckIndices(byte[] indices,int width,int height)
    {
        ArgumentNullException.ThrowIfNull(indices);
        Require(indices.Length==(long)Stride(width,height)*height,"Region indices must contain exact bottom-up padded rows.");
    }
    public static byte[] Decode(byte[] suffix,int width,int height,CancellationToken cancellation=default)
    {
        ArgumentNullException.ThrowIfNull(suffix);cancellation.ThrowIfCancellationRequested();Stride(width,height);
        Require(suffix.Length>=16,"Truncated or absent nonempty region envelope.");
        uint packed=BinaryPrimitives.ReadUInt32LittleEndian(suffix),expanded=BinaryPrimitives.ReadUInt32LittleEndian(suffix.AsSpan(4));
        Require(packed==suffix.Length-8&&expanded>=32&&expanded<=32L+MaxRectangles*16L&&(expanded-32)%16==0,"Unsupported region envelope lengths or rectangle budget.");
        Require(packed<=expanded*2L+64,"Region compressed input exceeds the supported encoding budget.");
        byte[] data;
        try{data=ImageCompression.Decode(suffix[8..],(int)expanded,cancellation,true);}
        catch(AcsFormatException ex){throw Error("Invalid region compression: "+ex.Message);}
        uint U(int offset)=>BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));
        int I(int offset)=>BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset));
        Require(U(0)==32&&U(4)==1&&U(8)<=MaxRectangles&&data.LongLength==32L+U(8)*16&&U(12)<=ImageCompression.MaxDecodedBytes,"Unsupported region header/count/buffer metadata.");
        var mask=new byte[((width+3)&~3)*height];
        int bandTop=-1,bandBottom=-1,previousRight=-1;
        for(int at=32;at<data.Length;at+=16)
        {
            cancellation.ThrowIfCancellationRequested();
            int left=I(at),top=I(at+4),right=I(at+8),bottom=I(at+12);
            Require(left>=0&&top>=0&&left<right&&top<bottom&&right<=width&&bottom<=height,"Nonlocal or invalid region rectangle.");
            if(top==bandTop)
                Require(bottom==bandBottom&&left>previousRight,"Overlapping, adjacent or unordered region runs.");
            else
            {
                Require(top>=bandBottom,"Overlapping or unordered region bands.");
                bandTop=top;bandBottom=bottom;
            }
            previousRight=right;
            for(int y=top;y<bottom;y++)mask.AsSpan((height-1-y)*((width+3)&~3)+left,right-left).Fill(1);
        }
        byte[] canonical=Build(mask,width,height,0,cancellation);
        Require(data.AsSpan(16).SequenceEqual(canonical.AsSpan(16)),"Region bounds or rectangle bands are not canonical.");
        return data;
    }
    public static void ValidateSource(byte[] suffix,byte[] originalIndices,int width,int height,byte transparentIndex,CancellationToken cancellation=default)
    {
        CheckIndices(originalIndices,width,height);
        byte[] data=Decode(suffix,width,height,cancellation),expected=Build(originalIndices,width,height,transparentIndex,cancellation);
        Require(data.AsSpan(16).SequenceEqual(expected.AsSpan(16)),"Region geometry does not match the original transparent-index silhouette; authored or unknown masks remain read-only.");
    }
    public static byte[] Encode(byte[] indices,int width,int height,byte transparentIndex,CancellationToken cancellation=default)
    {
        CheckIndices(indices,width,height);cancellation.ThrowIfCancellationRequested();
        byte[] data=Build(indices,width,height,transparentIndex,cancellation);
        byte[] packed=AcsImageEncoder.Encode(data,cancellation:cancellation),suffix=new byte[8+packed.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(suffix,(uint)packed.Length);BinaryPrimitives.WriteUInt32LittleEndian(suffix.AsSpan(4),(uint)data.Length);
        packed.CopyTo(suffix,8);return suffix;
    }
    static byte[] Build(byte[] indices,int width,int height,byte transparent,CancellationToken cancellation)
    {
        CheckIndices(indices,width,height);
        int stride=(width+3)&~3,bandStart=0;var rectangles=new List<Rectangle>();var previous=new List<(int Left,int Right)>();
        for(int y=0;y<height;y++)
        {
            cancellation.ThrowIfCancellationRequested();var runs=new List<(int Left,int Right)>();int row=(height-1-y)*stride;
            for(int x=0;x<width;)
            {
                if(indices[row+x]==transparent){x++;continue;}
                int left=x++;while(x<width&&indices[row+x]!=transparent)x++;
                runs.Add((left,x));
            }
            if(runs.SequenceEqual(previous))
            {
                for(int i=bandStart;i<rectangles.Count;i++)rectangles[i]=rectangles[i] with {Bottom=y+1};
            }
            else
            {
                Require(rectangles.Count<=MaxRectangles-runs.Count,"Region rectangle budget exceeded.");
                bandStart=rectangles.Count;foreach(var run in runs)rectangles.Add(new(run.Left,y,run.Right,y+1));
            }
            previous=runs;
        }
        byte[] result=new byte[32+rectangles.Count*16];
        void Put(int offset,int value)=>BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(offset),value);
        Put(0,32);Put(4,1);Put(8,rectangles.Count);Put(12,rectangles.Count*16);
        if(rectangles.Count>0)
        {Put(16,rectangles.Min(r=>r.Left));Put(20,rectangles[0].Top);Put(24,rectangles.Max(r=>r.Right));Put(28,rectangles[^1].Bottom);}
        for(int i=0;i<rectangles.Count;i++)
        {var r=rectangles[i];int at=32+i*16;Put(at,r.Left);Put(at+4,r.Top);Put(at+8,r.Right);Put(at+12,r.Bottom);}
        return result;
    }
}
