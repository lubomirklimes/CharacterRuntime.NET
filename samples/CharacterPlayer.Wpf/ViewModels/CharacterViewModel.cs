using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CharacterPlayer.Wpf.Models;
using CharacterRuntime.Core;
using CharacterRuntime.Wpf;

namespace CharacterPlayer.Wpf.ViewModels;

/// <summary>Where a loaded character came from: a file, a Package entry, or a script's <c>LoadCharacter</c> (a Script character, owned by its
/// instance).</summary>
public enum CharacterOrigin { File, Package, Script }

/// <summary>
/// One loaded character: its <see cref="CharacterAgent"/>, lists (animations, states, voices), metadata and diagnostics, session settings
/// and the live state shown in the Now section. Settings go straight to the agent (session-only; the character file is never changed).
/// </summary>
public sealed class CharacterViewModel : ObservableObject
{
    readonly WpfAgentHost wpf;
    readonly ICollectionView animationsView;
    AnimationItem? selectedAnimation;
    StateItem? selectedState;
    VoiceItem? selectedVoice;
    string animationFilter = "", displayName;
    string liveRequest = "", liveQueue = "", liveFrame = "", liveVisibility = "", livePosition = "", liveIdle = "", liveSpeech = "", liveAudio = "", liveCache = "";
    double lastCacheRefresh = double.NegativeInfinity;
    AgentPresentation presentation;

    public CharacterViewModel(WpfAgentHost wpf, CharacterAgent agent, string filePath, string displayName, long seed)
    {
        this.wpf = wpf; Agent = agent; FilePath = filePath; this.displayName = displayName; Seed = seed;
        presentation = wpf.PresentationOf(agent) ?? AgentPresentation.Embedded;
        var d = agent.Diagnostics; var info = agent.Info;
        foreach (var a in agent.Character.Animations) Animations.Add(AnimationItem.From(a, d.UnavailableAnimations));
        // Damaged animations a reader could not decode are not in the character model: list them as unavailable with the reason.
        foreach (var (name, why) in d.UnavailableAnimations)
            if (!Animations.Any(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) Animations.Add(new(name, 0, 0, "", why));
        foreach (var (state, names) in agent.States.OrderBy(s => s.Key, StringComparer.OrdinalIgnoreCase))
            States.Add(new(state, names, names.Count(n => Animations.Any(x => x.Available && x.Name.Equals(n, StringComparison.OrdinalIgnoreCase)))));
        animationsView = new ListCollectionView(Animations);
        animationsView.Filter = o => o is AnimationItem a && (animationFilter.Length == 0 || a.Name.Contains(animationFilter, StringComparison.OrdinalIgnoreCase));

        Information.Add(new("Name", agent.Name + (info.Description.Length > 0 ? " — " + info.Description : "")));
        Information.Add(new("File", filePath));
        Information.Add(new("Format", $"{d.Format} {d.Version}, {info.Width} × {info.Height} px, {Animations.Count} animations ({Animations.Count(a => !a.Available)} unavailable), {States.Count} states"));
        Information.Add(new("Style", $"0x{info.Style:X8} — TTS {(info.HasTts ? "on" : "off")}, balloon {(info.HasBalloon ? "on" : "off")}"));
        if (info.Tts is { } tts)
            Information.Add(new("Legacy TTS (ACS)", $"engine mode {tts.Mode}, speed {tts.Speed}, pitch {tts.Pitch}" + (tts.Voice is { } v
                ? $", language 0x{v.Language:X4}, gender {v.Gender switch { 1 => "female", 2 => "male", _ => "neutral" }}" : "")));
        if (info.Balloon is { } b) Information.Add(new("Balloon (ACS)", $"{b.Lines} lines × {b.CharsPerLine} characters, {b.FontName} {Math.Abs(b.FontHeight)} px"));
        if (d.TtsProblem != null) Information.Add(new("TTS metadata", d.TtsProblem));
        if (d.BalloonProblem != null) Information.Add(new("Balloon metadata", d.BalloonProblem));
        foreach (string w in d.Warnings) Information.Add(new("Warning", w));
        foreach (var (name, why) in d.UnavailableAnimations) Information.Add(new("Unavailable", $"{name} — {why}"));
        Information.Add(new("Random seed", seed.ToString()));
        Information.Add(new("Speech", $"provider {agent.SpeechProvider?.Name ?? "none"}; output {(agent.HasSpeechOutput ? "Windows audio (separate speech voice)" : "none")}"));

        Voices.Add(new(null, "Automatic (from the legacy TTS language and gender)", "", ""));
        try { foreach (var v in agent.SpeechProvider?.GetVoices() ?? []) Voices.Add(new(v.Id, $"{v.Name} — {v.Language}, {v.Gender}", v.Language, v.Gender.ToString())); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Information.Add(new("Voices", ex.Message)); }
        selectedVoice = Voices[0];
        selectedAnimation = Animations.FirstOrDefault(a => a.Available);
        selectedState = States.FirstOrDefault(s => s.Usable > 0);
        Update(force: true);
    }

    public CharacterAgent Agent { get; }
    public CharacterOrigin Origin { get; init; }
    /// <summary>"package" or "script" in the character list (empty for files).</summary>
    public string OriginText => Origin switch { CharacterOrigin.Package => " · package", CharacterOrigin.Script => " · script", _ => "" };
    public string FilePath { get; }
    public long Seed { get; }
    public string DisplayName { get => displayName; set => Set(ref displayName, value); }
    public bool HasProblems => Agent.Diagnostics.UnavailableAnimations.Count > 0 || Agent.Diagnostics.Warnings.Count > 0;
    public string FormatText => $"{Agent.Diagnostics.Format} {Agent.Diagnostics.Version}";
    public AgentPresentation Presentation { get => presentation; internal set { if (Set(ref presentation, value)) Raise(nameof(IsOnDesktop)); } }
    public bool IsOnDesktop => presentation == AgentPresentation.Desktop;
    public ObservableCollection<KeyValuePair<string, string>> Information { get; } = [];
    public ObservableCollection<AnimationItem> Animations { get; } = [];
    public ICollectionView AnimationsView => animationsView;
    public ObservableCollection<StateItem> States { get; } = [];
    public ObservableCollection<VoiceItem> Voices { get; } = [];
    public AnimationItem? SelectedAnimation { get => selectedAnimation; set { if (Set(ref selectedAnimation, value)) RelayCommand.Refresh(); } }
    public StateItem? SelectedState { get => selectedState; set { if (Set(ref selectedState, value)) RelayCommand.Refresh(); } }
    public string AnimationFilter { get => animationFilter; set { if (Set(ref animationFilter, value ?? "")) animationsView.Refresh(); } }

    // ---- session settings (never written into the character) ----
    public bool IdleEnabled { get => Agent.IdleEnabled; set { Agent.IdleEnabled = value; Raise(); Update(force: true); } }
    public bool SoundEffects { get => Agent.SoundEffects; set { Agent.SoundEffects = value; Raise(); } }
    /// <summary>Speech audio: null follows the character's Style (TTS flag).</summary>
    public bool? SpeechEnabled { get => Agent.SpeechEnabled; set { Agent.SpeechEnabled = value; Raise(); Raise(nameof(SpeechMode)); Update(force: true); } }
    /// <summary>The speech audio choices (an explicit list instead of a three-state check box, whose click order turned speech off).</summary>
    public IReadOnlyList<string> SpeechModes => ["On", "Off", $"Character's TTS setting ({(Agent.Info.HasTts ? "on" : "off")})"];
    public string SpeechMode
    {
        get => SpeechEnabled switch { true => SpeechModes[0], false => SpeechModes[1], null => SpeechModes[2] };
        set => SpeechEnabled = value == SpeechModes[0] ? true : value == SpeechModes[1] ? false : null;
    }
    public bool BalloonEnabled { get => Agent.BalloonEnabled; set { Agent.BalloonEnabled = value; Raise(); } }
    public VoiceItem? SelectedVoice
    {
        get => selectedVoice;
        set { if (Set(ref selectedVoice, value)) { Agent.VoiceId = value?.Id; Raise(nameof(VoiceDecision)); } }
    }
    public string VoiceDecision => Agent.VoiceDecision.Reason;
    public double Scale
    {
        get => Agent.Scale;
        set
        {
            if (!double.IsFinite(value)) return;
            value = Math.Clamp(value, 0.1, 8);
            // Keep the character's centre where it is.
            var p = Agent.Position; double w = Agent.Info.Width, h = Agent.Info.Height, s = Agent.Scale;
            if (s == value) return;
            Agent.Scale = value;
            Agent.SetPosition(p.X + w * (s - value) / 2, p.Y + h * (s - value) / 2);
            Raise(); Update(force: true);
        }
    }

    // ---- live state ----
    public string LiveRequest { get => liveRequest; private set => Set(ref liveRequest, value); }
    public string LiveQueue { get => liveQueue; private set => Set(ref liveQueue, value); }
    public string LiveFrame { get => liveFrame; private set => Set(ref liveFrame, value); }
    public string LiveVisibility { get => liveVisibility; private set => Set(ref liveVisibility, value); }
    public string LivePosition { get => livePosition; private set => Set(ref livePosition, value); }
    public string LiveIdle { get => liveIdle; private set => Set(ref liveIdle, value); }
    public string LiveSpeech { get => liveSpeech; private set => Set(ref liveSpeech, value); }
    public string LiveAudio { get => liveAudio; private set => Set(ref liveAudio, value); }
    public string LiveCache { get => liveCache; private set => Set(ref liveCache, value); }
    public bool IsPaused => Agent.IsPaused;
    public AgentVisibility Visibility => Agent.Visibility;

    /// <summary>Refreshes the live texts (each tick; cache statistics at most twice a second).</summary>
    public void Update(bool force = false)
    {
        var a = Agent;
        var active = a.ActiveRequest; var queued = a.QueuedRequests;
        LiveRequest = active == null ? "none" : $"#{active.Id} {active.Kind} {active.Name}";
        LiveQueue = queued.Count == 0 ? "empty" : $"{queued.Count}: " + string.Join(", ", queued.Take(3).Select(r => $"#{r.Id} {r.Name}")) + (queued.Count > 3 ? ", …" : "");
        var f = a.CurrentFrame;
        LiveFrame = f.Animation < 0 ? (a.Visibility == AgentVisibility.Visible ? "none yet (no animation has played)" : "none") : $"{a.Character.Animations[f.Animation].Name} {f.Frame + 1}/{a.Character.Animations[f.Animation].Frames.Length}"
            + (f.Blank ? " (blank)" : "") + (f.Mouth is { } m ? $", mouth {m}" : "");
        LiveVisibility = a.Visibility + (a.IsPaused ? ", paused" : "") + (IsOnDesktop ? ", desktop" : "");
        LivePosition = $"{a.Position}, scale {a.Scale:0.##}";
        LiveIdle = a.IdleEnabled ? $"on, level {a.IdleLevel}" : "off";
        var speak = active is { Kind: RequestKind.Speak } ? active : queued.FirstOrDefault(r => r.Kind == RequestKind.Speak);
        LiveSpeech = speak is { SpeechProgress: SpeechProgress.Synthesizing or SpeechProgress.Ready } ? $"#{speak.Id} {SpeechText(speak)}"
            : a.SpeechState is { } sp ? $"{sp.Voice ?? "no voice"} · lip-sync {sp.LipSync} · {sp.RevealedLength}/{sp.Text.Length}{(sp.HasAudio ? " · audio" : " · NO AUDIO")}"
            : speak != null ? $"#{speak.Id} {SpeechText(speak)}"
            : a.Balloon.Visible ? $"{a.Balloon.Kind} balloon" : "—";
        // A missing output is stated before Speak is pressed; afterwards the runtime's status of the latest speech audio.
        LiveAudio = a.SpeechAudioProblem ?? a.SpeechAudioStatus;
        double now = a.Clock.NowMs;
        if (force || now - lastCacheRefresh >= 500)
        {
            lastCacheRefresh = now;
            var r = a.Resources.Statistics;
            var view = wpf.Stage.Views.Concat(wpf.Desktop.Views).FirstOrDefault(v => ReferenceEquals(v.Agent, a));
            LiveCache = $"images {r.Images.Bytes / 1024} KiB, frames {r.Frames.Bytes / 1024} KiB"
                + (view != null ? $", bitmaps {view.Statistics.Frames.Bytes / 1024} KiB" : "") + (view?.Problem is { } problem ? " — " + problem : "");
        }
        Raise(nameof(IsPaused)); Raise(nameof(Visibility));
    }
    /// <summary>The speech progress of a Speak/Think request for the request list and the Now section.</summary>
    public static string SpeechText(AgentRequest r) => r.SpeechProgress switch
    {
        SpeechProgress.Synthesizing => "synthesizing…",
        SpeechProgress.Ready => r.Status == RequestStatus.Queued ? $"ready ({Dur(r)}{(r.SpeechHasAudio ? " audio" : ", no audio")}), queued" : $"ready ({Dur(r)})",
        SpeechProgress.Speaking => r.SpeechHasAudio ? $"speaking, {Dur(r)} audio" : $"speaking WITHOUT AUDIO — {r.SpeechNote}",
        SpeechProgress.Ended => r.SpeechHasAudio ? $"spoken, {Dur(r)} audio" : $"ended without audio — {r.SpeechNote}",
        _ => r.Status.ToString(),
    };
    static string Dur(AgentRequest r) => r.SpeechDurationMs is double ms ? $"{ms / 1000:0.0} s" : "?";
    public override string ToString() => DisplayName;
}
