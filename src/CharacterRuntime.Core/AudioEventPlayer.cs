using CharacterRuntime.Acs;
namespace CharacterRuntime.Core;

public interface IAudioSink : IDisposable
{
    void Play(WaveAudio clip,double offsetMs);
    void Stop();
}
/// <summary>One voice; latest eligible cue per update, max 250ms catch-up. Pause stops effects.</summary>
public sealed class AudioEventPlayer(IAudioSink sink,Func<int,int,int> soundIndex,Func<int,WaveAudio?> lookup) : IDisposable
{
    long owner;
    bool enabled, silentReturn;
    public string Status { get; private set; }="Muted";
    public bool Enabled { get=>enabled; set { if(enabled==value)return;enabled=value;if(!value){Stop();Status="Muted";}else Status="Ready for sound effects."; } }
    public void Stop(){try{sink.Stop();}catch(Exception ex){Status="Audio stop failed: "+ex.Message;}owner=0;}
    public void Process(IReadOnlyList<AnimationEvent> entries,double now)
    {
        if(!double.IsFinite(now)||now<0)throw new ArgumentOutOfRangeException(nameof(now));
        AnimationEvent? latest=null;WaveAudio? clip=null;
        foreach(var e in entries)
        {
            if(e.Kind=="paused"||(e.Kind=="cancelled"&&(e.RequestId==owner||latest?.RequestId==e.RequestId))){Stop();latest=null;clip=null;}
            if(e.Kind=="transition")silentReturn=e.Detail=="interrupt-exit";
            if(e.Kind!="frame"||silentReturn)continue;
            int index=soundIndex(e.AnimationIndex,e.FrameIndex);
            if(index<0)continue;
            var sound=lookup(index);if(sound==null){Status=$"Unsupported sound {index}; skipped.";continue;}
            latest=e;clip=sound;
        }
        if(!enabled||latest==null||clip==null)return;
        double late=Math.Max(0,now-latest.TimeMs);
        if(late>250||late>=clip.DurationMs){Status="Skipped late sound cue.";return;}
        try{sink.Stop();sink.Play(clip,late);owner=latest.RequestId;Status=$"Effect request #{owner} at {latest.TimeMs:0} ms; catch-up {late:0} ms.";}
        catch(Exception ex){Status="Audio unavailable: "+ex.Message;owner=0;}
    }
    public void Dispose(){Stop();try{sink.Dispose();}catch(Exception ex){Status="Audio disposal failed: "+ex.Message;}}
}
