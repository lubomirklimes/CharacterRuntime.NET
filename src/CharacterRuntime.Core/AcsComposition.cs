using CharacterRuntime.Acs;

namespace CharacterRuntime.Core;

public sealed record DecodedAnimation(string Name, IReadOnlyList<RgbaBitmap> Frames, IReadOnlyList<int> DurationsMs, IReadOnlyList<string> Warnings);
public sealed record MouthFrame(RgbaBitmap Bitmap,IReadOnlyList<string> Warnings);

/// <summary>Whole-animation and mouth-frame composition of an opened ACS (layer order, hold frames, undecodable-layer stop,
/// mouth overlay rules). Composition is runtime behavior; decoding of the images it uses is format behavior (<see cref="AcsDocument"/>).</summary>
public static class AcsComposition
{
    /// <summary>The mouth record a frame shows for <paramref name="shape"/>, with this path's refusals (order and wording are this
    /// path's own). Shared by <see cref="DecodeMouthFrame"/> and the lazy runtime resources.</summary>
    public static MouthOverlayRecord SelectMouthRecord(this IAcsDocument document,int animationIndex,int frameIndex,MouthShape shape)
    {
        if((uint)animationIndex>=document.Character.Animations.Length||(uint)frameIndex>=document.Character.Animations[animationIndex].Frames.Length)
            throw new AcsFormatException("mouth-frame","Missing mouth source frame.");
        if(!Enum.IsDefined(shape))throw new ArgumentOutOfRangeException(nameof(shape));
        var frame=document.Character.Animations[animationIndex].Frames[frameIndex];
        if(frame.Layers.Length==0)throw new NotSupportedException("Mouth preview needs a frame with at least one image layer.");
        var records=MouthOverlayRecords.Read(frame.MouthOverlayBytes);
        // The one mouth rule (MouthEligibility.Check); the order and wording of the refusals are this path's own.
        var check=MouthEligibility.Check(records,shape,frame.Layers.Length);
        if(check.TooManyRecords||check.Matches!=1)throw new NotSupportedException("Missing, duplicate or excessive mouth shape records.");
        if(!check.CanDraw)throw new NotSupportedException("Mouth record has unsupported flags/region dependencies.");
        return check.Record!;
    }
    public static MouthFrame DecodeMouthFrame(this IAcsDocument document,int animationIndex,int frameIndex,MouthShape shape,CancellationToken cancellation=default)
    {
        var mouth=document.SelectMouthRecord(animationIndex,frameIndex,shape);
        var frame=document.Character.Animations[animationIndex].Frames[frameIndex];
        cancellation.ThrowIfCancellationRequested();var warnings=new HashSet<string>(StringComparer.Ordinal);
        RgbaBitmap? Tolerant(uint image){try{return document.DecodeImage(image,warnings);}catch(AcsFormatException ex) when (ex.IsUndecodableImage){warnings.Add($"Image {image} cannot be decoded ({ex.Code}); it is not drawn.");return null;}}
        var layers=frame.Layers.Select(l=>Tolerant(l.Image) is {} b?new BitmapLayer(b,l.X,l.Y):null).ToArray();
        cancellation.ThrowIfCancellationRequested();var overlay=Tolerant(mouth.Image);
        // UnknownX/Y are retained metadata, not assumed scale factors. Inspected native raster path does not apply them.
        return new(MouthCompositor.ComposeFrame(document.Character.Width,document.Character.Height,layers,overlay==null?null:new(overlay,mouth.X,mouth.Y),mouth.ReplaceFlag==1,document.Limits.MaxBitmapBytes),Array.AsReadOnly(warnings.ToArray()));
    }
    /// <summary>Explicit bulk operation: every frame of one animation composed to canvas RGBA (hold frames repeat the previous composed
    /// frame), bounded by the document's whole-animation limits (<see cref="DecodeLimits.MaxAnimationBytes"/>,
    /// <see cref="DecodeLimits.MaxImageCacheBytes"/>). Used by exports, checks and fixtures; runtime playback composes
    /// frames on demand instead (<see cref="CharacterResources"/>).</summary>
    public static DecodedAnimation DecodeAnimation(this IAcsDocument document,int animationIndex, CancellationToken cancellation=default)
        => Walk(document,animationIndex,cancellation,compose:true,null);
    /// <summary>Checks one animation exactly as <see cref="DecodeAnimation"/> would (same refusals, codes, messages and warnings, in the
    /// same order), decoding each distinct image once to its indices, but composing nothing and without the whole-animation byte limits
    /// (which only exist to bound eager composition). <paramref name="decoded"/> receives every decoded image (for a shared cache).</summary>
    public static IReadOnlyList<string> CheckAnimation(this IAcsDocument document,int animationIndex,Action<uint,IndexedImage>? decoded=null,CancellationToken cancellation=default)
        => Walk(document,animationIndex,cancellation,compose:false,decoded).Warnings;
    static Dictionary<uint,(IndexedImage? Image,HashSet<string> Warnings,AcsFormatException? Error)> PreDecode(IAcsDocument document,Animation animation,CancellationToken cancellation)
    {
        var distinct=animation.Frames.SelectMany(f=>f.Layers).Select(l=>l.Image).Distinct().ToArray();
        var results=new (IndexedImage?,HashSet<string>,AcsFormatException?)[distinct.Length];
        Parallel.For(0,distinct.Length,new ParallelOptions{CancellationToken=cancellation,MaxDegreeOfParallelism=Environment.ProcessorCount},i=>
        {
            var w=new HashSet<string>(StringComparer.Ordinal);
            try { results[i]=(document.DecodeIndexedImage(distinct[i],w),w,null); }
            catch(AcsFormatException ex) { results[i]=(null,w,ex); }
        });
        var map=new Dictionary<uint,(IndexedImage?,HashSet<string>,AcsFormatException?)>(distinct.Length);
        for(int i=0;i<distinct.Length;i++) map.Add(distinct[i],results[i]);
        return map;
    }
    static DecodedAnimation Walk(IAcsDocument document,int animationIndex,CancellationToken cancellation,bool compose,Action<uint,IndexedImage>? decoded)
    {
        if ((uint)animationIndex >= document.Character.Animations.Length) throw new AcsFormatException("animation-index", "Missing animation.");
        Animation animation=document.Character.Animations[animationIndex];
        var cache=new Dictionary<uint,RgbaBitmap?>(); var seen=new HashSet<uint>(); long imageBytes=0,frameBytes=0;
        var frames=new List<RgbaBitmap>(); var warnings=new HashSet<string>(document.Character.Warnings,StringComparer.Ordinal);
        if(animation.ReturnType!=2 || animation.ReturnName.Length>0) warnings.Add("Return/exit animation rules are not executed.");
        if(animation.UninterpretedTrailingBytes>0) warnings.Add("Uninterpreted animation trailing data is not executed.");
        RgbaBitmap? previous=null; bool composedAny=false;
        // Check mode decodes the distinct images up front, in parallel where the platform has threads (serial in the browser), and then
        // walks the frames in order over the outcomes, so refusals, their order and the warnings are those of the sequential decode.
        var outcomes=compose?null:PreDecode(document,animation,cancellation);
        static string Undecodable(uint image,AcsFormatException ex)=>$"Image {image} cannot be decoded ({ex.Code}); it and the layers in front of it are not drawn (CharacterRuntime rule; not verified against Microsoft Agent).";
        for(int f=0;f<animation.Frames.Length;f++)
        {
            cancellation.ThrowIfCancellationRequested(); Frame frame=animation.Frames[f];
            try
            {
                if(frame.Layers.Length>document.Limits.MaxLayersPerFrame) throw new AcsFormatException("layer-limit","Too many frame layers.");
                if(frame.Branches.Length>0 || frame.ExitFrame>=0) warnings.Add("Branches and exit-frame rules are not executed.");
                if(frame.Sound!=-1) warnings.Add("Sound is not played.");
                if(frame.MouthOverlayBytes.Length>0) warnings.Add("Mouth overlays are not applied.");
                if(frame.DurationTicks==0) warnings.Add("Zero-duration frames use a 1 ms preview scheduling floor; original duration remains 0.");
                if(!compose)
                {
                    // Same hold decision as Compositor.HoldsPreviousFrame: an image-less frame after a composed one draws nothing new.
                    if(frame.Layers.Length==0&&composedAny) continue;
                    int n=0;
                    foreach(var layer in frame.Layers)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        if(seen.Add(layer.Image))
                        {
                            var (image,imageWarnings,error)=outcomes![layer.Image];
                            warnings.UnionWith(imageWarnings);
                            if(error is { IsUndecodableImage: true }) warnings.Add(Undecodable(layer.Image,error));
                            else if(error!=null) throw new AcsFormatException(error.Code,$"layer {n}, image {layer.Image}: {error.Message}");
                            else decoded?.Invoke(layer.Image,image!);
                        }
                        n++;
                    }
                    composedAny=true; continue;
                }
                if(Compositor.HoldsPreviousFrame(frame.Layers.Length,previous)) { frames.Add(previous!); continue; }
                var layers=new List<BitmapLayer?>();
                foreach(var layer in frame.Layers)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if(!cache.TryGetValue(layer.Image,out var image))
                    {
                        try { image=document.DecodeImage(layer.Image,warnings); }
                        catch(AcsFormatException ex) when (ex.IsUndecodableImage)
                        { image=null; warnings.Add(Undecodable(layer.Image,ex)); }
                        catch(AcsFormatException ex) { throw new AcsFormatException(ex.Code,$"layer {layers.Count}, image {layer.Image}: {ex.Message}"); }
                        imageBytes+=image?.ByteLength??0;
                        if(imageBytes>document.Limits.MaxImageCacheBytes) throw new AcsFormatException("image-cache-limit","Decoded image cache exceeds policy.");
                        cache.Add(layer.Image,image);
                    }
                    layers.Add(image==null?null:new(image,layer.X,layer.Y));
                }
                frameBytes+=(long)document.Character.Width*document.Character.Height*4;
                if(frameBytes>document.Limits.MaxAnimationBytes) throw new AcsFormatException("animation-limit","Composed animation exceeds policy. Select a smaller animation or explicitly raise DecodeLimits.");
                previous=Compositor.ComposeFrame(document.Character.Width,document.Character.Height,layers,document.Limits.MaxBitmapBytes); frames.Add(previous);
            }
            catch(AcsFormatException ex) { throw new AcsFormatException(ex.Code,$"{document.Source}: animation '{animation.Name}', frame {f}: {ex.Message}"); }
        }
        return new(animation.Name,frames.AsReadOnly(),Array.AsReadOnly(animation.Frames.Select(f=>(int)f.DurationTicks*10).ToArray()),Array.AsReadOnly(warnings.Order(StringComparer.Ordinal).ToArray()));
    }
}
