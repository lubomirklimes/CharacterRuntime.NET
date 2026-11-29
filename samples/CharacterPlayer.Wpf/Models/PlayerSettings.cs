using CharacterRuntime.Wpf;

namespace CharacterPlayer.Wpf.Models;

/// <summary>The player's own preferences (never written into a character file or the repository). Stored as JSON in the user's local
/// application data folder by <see cref="Services.PlayerSettingsStore"/>.</summary>
public sealed record PlayerSettings
{
    public List<string> RecentFiles { get; init; } = [];
    /// <summary>Where newly opened characters are presented.</summary>
    public AgentPresentation Presentation { get; init; } = AgentPresentation.Embedded;
    public bool ShowOnOpen { get; init; } = true;
    public bool IdleOnOpen { get; init; } = true;
    /// <summary>Speech audio on for every opened character (session setting <c>SpeechEnabled = true</c>), whatever its historical Style TTS
    /// flag says (characters without a TTS block would otherwise be silent). Off: follow the character's TTS setting.</summary>
    public bool SpeechAudioOnOpen { get; init; } = true;
    public bool ShowFrames { get; init; }
    public bool ShowSounds { get; init; }
    public bool ShowSpeechDetail { get; init; }
    public WindowPlacement? Window { get; init; }

    public const int MaxRecentFiles = 10;
    public PlayerSettings WithRecent(string path)
    {
        var list = RecentFiles.Where(f => !f.Equals(path, StringComparison.OrdinalIgnoreCase)).Prepend(path).Take(MaxRecentFiles).ToList();
        return this with { RecentFiles = list };
    }
}

/// <summary>The main window's last normal bounds (device-independent pixels) and whether it was maximized.</summary>
public sealed record WindowPlacement(double Left, double Top, double Width, double Height, bool Maximized);
