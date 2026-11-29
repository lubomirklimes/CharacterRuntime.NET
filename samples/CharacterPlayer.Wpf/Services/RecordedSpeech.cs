using System.IO;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterPlayer.Wpf.Services;

/// <summary>Recorded speech: a WAV file spoken through <see cref="CharacterAgent.Speak(SpeechContent, SpeakOptions?)"/> (the runtime
/// plays it on the agent's speech output with approximate lip-sync from the text, since a plain WAV carries no cues).</summary>
public static class RecordedSpeech
{
    /// <exception cref="NotSupportedException">The file is not a WAV the runtime can play (also <see cref="ArgumentException"/> for damaged data).</exception>
    public static SpeechContent FromWave(string path, string text) => new(text, WaveAudio.Read(File.ReadAllBytes(path)));
}
