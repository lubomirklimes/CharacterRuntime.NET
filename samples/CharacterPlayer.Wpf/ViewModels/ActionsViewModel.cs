using CharacterPlayer.Wpf.Models;
using CharacterPlayer.Wpf.Services;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterPlayer.Wpf.ViewModels;

/// <summary>
/// The runtime actions of the selected character, each one call of the public SDK API (no runtime semantics here). Queued requests
/// (Play, State, Show, Hide, Speak, Think, MoveTo, GestureAt, Wait) are tracked in the request list; immediate operations (position, scale,
/// cancel, stop all, pause/resume, reset, settings) take effect at once. Each action also shows the C# it corresponds to.
/// </summary>
public sealed class ActionsViewModel : ObservableObject
{
    readonly MainViewModel main;
    string speechText = "Hello! I am a character played by CharacterRuntime.";
    bool fast;
    double targetX, targetY, moveSpeed = 400;

    public ActionsViewModel(MainViewModel main)
    {
        this.main = main;
        bool Has() => main.Selected != null;
        string? Anim(object? p) => p switch { string s => s, AnimationItem a => a.Name, _ => main.Selected?.SelectedAnimation?.Name };
        string? State(object? p) => p switch { string s => s, StateItem s => s.Name, _ => main.Selected?.SelectedState?.Name };
        PlayCommand = new(p => Play(Anim(p), false), p => Has() && Anim(p) != null);
        InterruptCommand = new(p => Play(Anim(p), true), p => Has() && Anim(p) != null);
        PlayStateCommand = new(p => PlayState(State(p), false), p => Has() && State(p) != null);
        InterruptStateCommand = new(p => PlayState(State(p), true), p => Has() && State(p) != null);
        ShowCommand = new(() => Do("Show", a => a.Show(Fast), flag: Fast), Has);
        HideCommand = new(() => Do("Hide", a => a.Hide(Fast), flag: Fast), Has);
        SpeakCommand = new(() => Do("Speak", a => a.Speak(SpeechText), SpeechText), () => Has() && SpeechText.Length > 0);
        SpeakNowCommand = new(() => Do("Speak", a => a.Speak(SpeechText, new(Interrupt: true)), SpeechText, flag: true), () => Has() && SpeechText.Length > 0);
        ThinkCommand = new(() => Do("Think", a => a.Think(SpeechText), SpeechText), () => Has() && SpeechText.Length > 0);
        MoveToCommand = new(() => Do("MoveTo", a => a.MoveTo(TargetX, TargetY, MoveSpeed), x: TargetX, y: TargetY, speed: MoveSpeed), Has);
        SetPositionCommand = new(() => SetPosition(TargetX, TargetY), Has);
        GestureAtCommand = new(() => Do("GestureAt", a => a.GestureAt(TargetX, TargetY), x: TargetX, y: TargetY), Has);
        CentreCommand = new(Centre, () => main.Selected is { IsOnDesktop: false });
        ScaleCommand = new(p => { if (p is string s && double.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, out double v)) SetScale(v); }, _ => Has());
        StopCommand = new(() => { if (main.Selected?.Agent.ActiveRequest is { } r) { r.Cancel(); Show("Cancel"); } }, () => main.Selected?.Agent.ActiveRequest != null);
        StopAllCommand = new(StopAll, Has);
        PauseCommand = new(() => { main.Selected?.Agent.Pause(); Show("Pause"); RelayCommand.Refresh(); }, () => main.Selected is { IsPaused: false });
        ResumeCommand = new(() => { main.Selected?.Agent.Resume(); Show("Resume"); RelayCommand.Refresh(); }, () => main.Selected is { IsPaused: true });
        ResetCommand = new(() => { if (main.Selected is { } c) { c.Agent.Reset(); main.Note(c, "Reset: every request cancelled immediately."); Show("Reset"); } }, Has);
        DismissBalloonCommand = new(() => main.Selected?.Agent.DismissBalloon(), () => main.Selected?.Agent.Balloon.Visible == true);
        CancelRequestCommand = new(() => { if (main.Requests.Selected?.Handle is { } h) { h.Cancel(); Show("Cancel"); } }, () => main.Requests.Selected is { IsTerminal: false, Handle: not null });
        InterruptRequestCommand = new(InterruptSelectedRequest, () => main.Requests.Selected is { Status: RequestStatus.Running } r
            && main.Characters.FirstOrDefault(c => ReferenceEquals(c.Agent, r.Agent))?.SelectedAnimation != null);
        WaitForRequestCommand = new(WaitForSelectedRequest, () => main.Selected != null && main.Requests.Selected is { IsTerminal: false, Handle: not null } r && !ReferenceEquals(r.Agent, main.Selected.Agent));
    }

    public CharacterViewModel? Character => main.Selected;
    public string SpeechText { get => speechText; set { if (Set(ref speechText, value ?? "")) RelayCommand.Refresh(); } }
    public bool Fast { get => fast; set => Set(ref fast, value); }
    public double TargetX { get => targetX; set => Set(ref targetX, value); }
    public double TargetY { get => targetY; set => Set(ref targetY, value); }
    public double MoveSpeed { get => moveSpeed; set => Set(ref moveSpeed, Math.Max(0, value)); }

    internal void OnSelectionChanged()
    {
        Raise(nameof(Character));
        if (main.Selected is { } c) { TargetX = Math.Round(c.Agent.Position.X); TargetY = Math.Round(c.Agent.Position.Y); }
    }
    void Show(string operation, string? name = null, double x = 0, double y = 0, double? speed = null, bool flag = false)
    {
        if (main.Selected is { } c) main.Code.Show(CodeExamples.Snippet(operation, main.Code.Variable(c), name, x, y, speed, flag));
    }

    /// <summary>Submits a request of <paramref name="vm"/>'s agent and tracks its handle. Request problems become Failed rows with their
    /// reason; misuse (text over the balloon limit) is reported in the status bar.</summary>
    public AgentRequest? Submit(CharacterViewModel vm, Func<CharacterAgent, AgentRequest> submit)
    {
        try
        {
            var request = submit(vm.Agent);
            main.Requests.Track(request, vm.DisplayName, vm.Agent.Clock.NowMs);
            main.Status = request.Status == RequestStatus.Failed ? $"{vm.DisplayName}: #{request.Id} {request.Name} failed: {request.Detail}" : $"{vm.DisplayName}: #{request.Id} {request.Kind} {request.Name} {request.Status}";
            // Speak without audio is announced at once (never a silent "success").
            if (request.Kind == RequestKind.Speak && request.Status != RequestStatus.Failed && vm.Agent.SpeechAudioProblem is { } silent) main.Status += " — " + silent;
            RelayCommand.Refresh();
            return request;
        }
        catch (Exception ex) when (ex is ArgumentException or ObjectDisposedException)
        {
            main.Status = ex.Message; main.Note(vm, ex.Message, EventCategory.Error);
            return null;
        }
    }
    AgentRequest? Do(string operation, Func<CharacterAgent, AgentRequest> submit, string? name = null, double x = 0, double y = 0, double? speed = null, bool flag = false)
    {
        if (main.Selected is not { } c) return null;
        Show(operation, name, x, y, speed, flag);
        return Submit(c, submit);
    }

    public AgentRequest? Play(string? animation, bool interrupt) => animation == null ? null : Do("Play", a => a.Play(animation, interrupt), animation, flag: interrupt);
    public AgentRequest? PlayState(string? state, bool interrupt) => state == null ? null : Do("PlayState", a => a.PlayState(state, interrupt), state, flag: interrupt);
    public AgentRequest? Speak(string text, bool interrupt = false) { SpeechText = text; return Do("Speak", a => a.Speak(text, new(Interrupt: interrupt)), text, flag: interrupt); }
    public AgentRequest? Think(string text) { SpeechText = text; return Do("Think", a => a.Think(text), text); }
    /// <summary>Speaks a WAV file with the speech text in the balloon (recorded speech).</summary>
    public AgentRequest? SpeakRecorded(string wavPath)
    {
        try { var content = RecordedSpeech.FromWave(wavPath, SpeechText); return Do("SpeakRecorded", a => a.Speak(content), SpeechText); }
        catch (Exception ex) when (ex is AcsFormatException or NotSupportedException or System.IO.IOException or UnauthorizedAccessException or ArgumentException)
        { main.Status = $"Cannot speak {System.IO.Path.GetFileName(wavPath)}: {ex.Message}"; return null; }
    }
    /// <summary>Walks the selected character so that its centre arrives at a point (stage click).</summary>
    public AgentRequest? MoveCentreTo(double x, double y)
    {
        if (main.Selected is not { } c) return null;
        TargetX = Math.Round(x - c.Agent.Info.Width * c.Agent.Scale / 2); TargetY = Math.Round(y - c.Agent.Info.Height * c.Agent.Scale / 2);
        return Do("MoveTo", a => a.MoveTo(TargetX, TargetY, MoveSpeed), x: TargetX, y: TargetY, speed: MoveSpeed);
    }
    public AgentRequest? GestureToward(double x, double y) => Do("GestureAt", a => a.GestureAt(x, y), x: x, y: y);
    /// <summary>Places the selected character immediately (not a request; a running MoveTo continues from there).</summary>
    public void SetPosition(double x, double y)
    {
        if (main.Selected is not { } c) return;
        c.Agent.SetPosition(x, y); TargetX = Math.Round(x); TargetY = Math.Round(y);
        Show("SetPosition", x: TargetX, y: TargetY); c.Update(force: true);
    }
    public void SetScale(double scale) { if (main.Selected is { } c) { c.Scale = scale; Show("Scale", x: c.Scale); } }
    void Centre()
    {
        if (main.Selected is not { } c) return;
        var (w, h) = main.StageSize;
        SetPosition(Math.Round(Math.Max(0, (w - c.Agent.Info.Width * c.Agent.Scale) / 2)), Math.Round(Math.Max(0, (h - c.Agent.Info.Height * c.Agent.Scale) / 2)));
    }
    void StopAll()
    {
        if (main.Selected is not { } c) return;
        int n = c.Agent.StopAll();
        main.Note(c, $"Stop all: {n} request(s) stopped gracefully."); Show("StopAll");
    }
    /// <summary>The selected request's character plays its selected animation, interrupting that running request.</summary>
    void InterruptSelectedRequest()
    {
        if (main.Requests.Selected is not { } r || main.Characters.FirstOrDefault(c => ReferenceEquals(c.Agent, r.Agent)) is not { SelectedAnimation: { } anim } owner) return;
        main.Code.Show(CodeExamples.Snippet("Play", main.Code.Variable(owner), anim.Name, flag: true));
        Submit(owner, a => a.Play(anim.Name, interrupt: true));
    }
    /// <summary>The selected character waits for the selected request of another character (cross-agent Wait).</summary>
    void WaitForSelectedRequest()
    {
        if (main.Selected is not { } c || main.Requests.Selected?.Handle is not { } target) return;
        Show("Wait");
        Submit(c, a => a.Wait(target));
    }

    public RelayCommand PlayCommand { get; }
    public RelayCommand InterruptCommand { get; }
    public RelayCommand PlayStateCommand { get; }
    public RelayCommand InterruptStateCommand { get; }
    public RelayCommand ShowCommand { get; }
    public RelayCommand HideCommand { get; }
    public RelayCommand SpeakCommand { get; }
    public RelayCommand SpeakNowCommand { get; }
    public RelayCommand ThinkCommand { get; }
    public RelayCommand MoveToCommand { get; }
    public RelayCommand SetPositionCommand { get; }
    public RelayCommand GestureAtCommand { get; }
    public RelayCommand CentreCommand { get; }
    public RelayCommand ScaleCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand StopAllCommand { get; }
    public RelayCommand PauseCommand { get; }
    public RelayCommand ResumeCommand { get; }
    public RelayCommand ResetCommand { get; }
    public RelayCommand DismissBalloonCommand { get; }
    public RelayCommand CancelRequestCommand { get; }
    public RelayCommand InterruptRequestCommand { get; }
    public RelayCommand WaitForRequestCommand { get; }
}
