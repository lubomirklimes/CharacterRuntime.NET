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
public sealed class WindowsAudioSink : IEncodedAudioSink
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
    /// <summary>Encoded speech (R3, Runtime.md §16.5): written once as an MP3 file and decoded by Windows Media Foundation. Every condition
    /// that keeps it silent goes to <paramref name="problem"/>; the runtime stops the voice at the speech end, so longer audio is cut there.</summary>
    public void PlayEncoded(EncodedAudio audio, double offsetMs, Action<string> problem)
    {
        ArgumentNullException.ThrowIfNull(audio); ArgumentNullException.ThrowIfNull(problem);
        ObjectDisposedException.ThrowIf(disposed, this);
        Stop();
        string path;
        try { path=files.PathOf(audio); }
        catch(Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException){report("Speech audio file not written: "+ex.Message);problem("the audio file could not be written: "+ex.Message);return;}
        var player=new MediaPlayer();current=player;var delay=Stopwatch.StartNew();
        player.MediaOpened+=(_,_)=>
        {
            if(!ReferenceEquals(current,player))return;
            try
            {
                double position=offsetMs+delay.Elapsed.TotalMilliseconds;
                if(!player.HasAudio){Stop();report("Encoded speech opened without audio; skipped.");problem("Windows found no audio in the "+audio.MediaType+" data");return;}
                if(position>=audio.DurationMs){Stop();report("Encoded speech opened too late; skipped.");return;}
                player.Volume=1;player.Position=TimeSpan.FromMilliseconds(position);player.Play();
                report($"Windows media playing encoded {audio.MediaType} speech (declared {audio.DurationMs} ms) from {position:0} ms. Audible output not directly measured.");
            }
            catch(Exception ex){Stop();report("Audio backend error: "+ex.Message);problem("audio backend error: "+ex.Message);}
        };
        player.MediaFailed+=(_,e)=>{if(ReferenceEquals(current,player)){Stop();report("Windows audio unavailable: "+e.ErrorException.Message);problem("Windows could not play the "+audio.MediaType+" data: "+e.ErrorException.Message);}};
        player.MediaEnded+=(_,_)=>{if(ReferenceEquals(current,player)){Stop();report("Encoded speech audio ended.");}};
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
