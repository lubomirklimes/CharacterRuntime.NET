using CharacterRuntime.Acs;
namespace CharacterRuntime.Core;

public sealed record VisemeCue(double TimeMs,MouthShape? Shape);
/// <summary>Externally timestamped ACS mouth shapes, no text/TTS synthesis. Duplicate times use the last cue.</summary>
public sealed class VisemeTimeline
{
    VisemeCue[] cues=[];
    public bool HasCues=>cues.Length>0;
    public bool IsFinished(double time)=>cues.Length==0||(time>=cues[^1].TimeMs&&cues[^1].Shape==null);
    public void Load(IEnumerable<VisemeCue> source)
    {
        var copy=source.Take(4097).ToArray();if(copy.Length>4096)throw new ArgumentException("Viseme event limit exceeded.");
        double last=-1;
        foreach(var cue in copy)
        {
            if(!double.IsFinite(cue.TimeMs)||cue.TimeMs<0||cue.TimeMs<last||(cue.Shape!=null&&!Enum.IsDefined(cue.Shape.Value)))throw new ArgumentException("Invalid viseme timestamp/order/shape.");
            last=cue.TimeMs;
        }
        cues=copy;
    }
    public void Clear()=>cues=[];
    public MouthShape? At(double time)
    {
        if(!double.IsFinite(time)||time<0)throw new ArgumentOutOfRangeException(nameof(time));
        int lo=0,hi=cues.Length;while(lo<hi){int mid=lo+(hi-lo)/2;if(cues[mid].TimeMs<=time)lo=mid+1;else hi=mid;}
        return lo==0?null:cues[lo-1].Shape;
    }
    /// <summary>Double Agent's documented-by-source SAPI5 visual-ID mapping. No speech engine dependency.</summary>
    public static MouthShape FromSapi5Viseme(int id)
    {
        int[] shapes=[0,2,4,5,3,2,5,6,6,5,6,3,1,1,1,1,1,1,1,1,1,0];
        if((uint)id>=shapes.Length)throw new ArgumentOutOfRangeException(nameof(id));return (MouthShape)shapes[id];
    }
}

public static class MouthCompositor
{
    /// <summary>Native mouth frame: frame layers in Agent paint order (layer 0 in front), Replace Body omits layer 0, and the overlay is drawn last.
    /// A null entry is an image the renderer cannot decode: as natively, drawing stops there.</summary>
    public static RgbaBitmap ComposeFrame(int width,int height,IReadOnlyList<BitmapLayer?> frameLayers,BitmapLayer? overlay,bool replaceBody,int maxBytes=16*1024*1024)
    {
        if(frameLayers.Count==0)throw new ArgumentException("A mouth overlay needs at least one frame layer.",nameof(frameLayers));
        var layers=Compositor.NativeFrameOrder(frameLayers).ToList();
        if(replaceBody)layers.RemoveAt(layers.Count-1);
        layers.Add(overlay);return Compositor.Compose(width,height,layers.TakeWhile(l=>l!=null).Select(l=>l!),maxBytes);
    }
    public static RgbaBitmap Compose(RgbaBitmap immutableBody,RgbaBitmap overlay,int x,int y,bool replaceSingleBaseLayer)
        =>Compositor.Compose(immutableBody.Width,immutableBody.Height,
            replaceSingleBaseLayer?[new BitmapLayer(overlay,x,y)]:[new BitmapLayer(immutableBody,0,0),new BitmapLayer(overlay,x,y)]);
}
