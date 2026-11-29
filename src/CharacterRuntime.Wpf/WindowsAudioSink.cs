using System.Diagnostics;
using System.Windows.Media;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterRuntime.Wpf;

/// <summary>One-shot WPF media output (<see cref="MediaPlayer"/>) for <see cref="AudioEventPlayer"/>.</summary>
/// <remarks><see cref="MediaPlayer"/> plays files, so each clip is written once as a WAV file (an MP3 file for MPEG Layer-3 sounds, decoded
/// by the Windows Media Foundation MP3 decoder) into a folder owned by this sink
/// (<see cref="TemporaryAudioFiles"/>: under the user's temporary folder by default, never relative to the application or working
/// directory). <see cref="Dispose"/> stops playback and deletes exactly those files.</remarks>
public sealed class WindowsAudioSink : IAudioSink
{
    readonly Action<string> report;
    readonly TemporaryAudioFiles files;
    MediaPlayer? current;
    bool disposed;

    /// <param name="report">Receives backend status texts.</param>
    /// <param name="audioFolder">Parent folder for this sink's own WAV folder; <c>null</c> uses <see cref="TemporaryAudioFiles.DefaultRoot"/>.</param>
    public WindowsAudioSink(Action<string> report, string? audioFolder = null)
    {
        this.report = report ?? throw new ArgumentNullException(nameof(report));
        files = new(audioFolder);
    }
    /// <summary>The folder holding this sink's WAV files (null until the first clip plays).</summary>
    public string? AudioFolder => files.Folder;
    public void Play(WaveAudio clip,double offsetMs)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        Stop();
        string path=files.PathOf(clip);
        var player=new MediaPlayer();current=player;var delay=Stopwatch.StartNew();
        player.MediaOpened+=(_,_)=>
        {
            if(!ReferenceEquals(current,player))return;
            try
            {
                double position=offsetMs+delay.Elapsed.TotalMilliseconds;
                if(!player.HasAudio||position>=clip.DurationMs){Stop();report("Media opened too late or without audio; cue skipped.");return;}
                player.Volume=1;player.Position=TimeSpan.FromMilliseconds(position);player.Play();
                report($"Windows media playing {clip.CodecName}{(clip.IsDecoded?" (decoded to 16-bit PCM)":clip.PlayableFormat==WavePlayableFormat.MpegLayer3?" (MPEG stream, Windows decoder)":"")} {clip.SampleRate} Hz; HasAudio=true. Audible output not directly measured.");
            }
            catch(Exception ex){Stop();report("Audio backend error: "+ex.Message);}
        };
        player.MediaFailed+=(_,e)=>{if(ReferenceEquals(current,player)){Stop();report("Windows audio unavailable: "+e.ErrorException.Message);}};
        player.MediaEnded+=(_,_)=>{if(ReferenceEquals(current,player)){Stop();report("Windows media effect ended. Audible output not directly measured.");}};
        player.Open(new Uri(path));
    }
    public void Stop(){var player=current;current=null;player?.Close();}
    /// <summary>Stops playback and deletes this sink's files (only those). Idempotent.</summary>
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;Stop();files.Dispose();
    }
}
