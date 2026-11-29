global using Xunit;
using System.IO;
using System.Text.Json;
using CharacterPlayer.Wpf.Models;
using CharacterPlayer.Wpf.ViewModels;
using CharacterRuntime.Core;
using CharacterRuntime.Tests.Baseline;
using CharacterRuntime.Tests.Legacy;

namespace CharacterPlayer.Wpf.Tests;

/// <summary>The player's behavior over the public runtime API (manual clock, fixed seeds, fake speech, silent audio).</summary>
public sealed class PlayerTests
{
    [Fact]
    public Task OpeningListsAnimationsStatesAndShowsTheCharacter() => Sta.Run(async () =>
    {
        using var h = new PlayerHarness();
        var vm = await h.Open();
        var agent = vm.Agent;
        Assert.Same(vm, h.Player.Selected);
        Assert.Equal(agent.Character.Animations.Length, vm.Animations.Count);
        Assert.Contains(vm.Animations, a => a.Name == "Greet" && a.Frames == 3 && a.DurationMs == 300 && a.Available);
        Assert.Contains(vm.States, s => s.Name == "GREETINGS" && s.Animations.Count == 3 && s.Usable == 2);
        Assert.Contains(vm.Information, i => i.Key == "Format" && i.Value.StartsWith("Acs2 2."));
        Assert.Contains(vm.Information, i => i.Key == "Random seed" && i.Value == "7");
        Assert.Equal(3, vm.Voices.Count);
        Assert.Null(vm.Voices[0].Id);
        var show = Assert.Single(h.Player.Requests.Rows);
        Assert.Equal(RequestKind.Show, show.Kind);
        h.RunUntil(() => show.IsTerminal);
        Assert.Equal(RequestStatus.Completed, show.Status);
        Assert.Equal(AgentVisibility.Visible, agent.Visibility);
        Assert.Contains(h.Player.Events.All, e => e.Event is VisibilityChangedEvent { Visibility: AgentVisibility.Visible });
        Assert.Contains(h.Player.Events.All, e => e.Event is AnimationStartedEvent { AnimationName: "Appear" });
        Assert.StartsWith("Visible", vm.LiveVisibility);
        Assert.Equal($"{vm.DisplayName} — CharacterPlayer", h.Player.Title);
        Assert.Contains("LoadAsync", h.Player.Code.Generated);
        Assert.Contains(h.RuntimeFile, h.Player.RecentFiles);
    });

    [Fact]
    public Task SeveralCharactersIncludingTheSameFileTwiceRunIndependently() => Sta.Run(async () =>
    {
        using var h = new PlayerHarness(showOnOpen: false);
        var first = await h.Open();
        var second = await h.Open();                               // the same file again
        var third = await h.Open(h.File(SyntheticAcs.Character(), "Baseline.acs"));
        Assert.Equal(3, h.Player.Characters.Count);
        Assert.Equal(3, h.Wpf.Host.Agents.Count); Assert.Equal(3, h.Wpf.Stage.Views.Count);
        Assert.NotSame(first.Agent, second.Agent);
        Assert.Equal(first.Agent.Name + " (2)", second.DisplayName);
        Assert.NotSame(first.Agent.Resources, second.Agent.Resources);
        Assert.NotEqual(first.Agent.Position, second.Agent.Position);      // staggered
        // Actions apply to the selected character only.
        h.Player.Selected = second;
        var forever = h.Actions.Play("Forever", false)!;
        h.Run(300);
        Assert.Same(second.Agent, forever.Agent);
        Assert.Null(first.Agent.ActiveRequest); Assert.Null(third.Agent.ActiveRequest);
        h.Actions.StopAllCommand.Execute(null);
        h.RunUntil(() => forever.IsTerminal);
        Assert.Equal(RequestEndReason.Stopped, forever.Reason);
        Assert.All(h.Player.Requests.Rows, r => Assert.Same(second.Agent, r.Agent));
        // The request list can show only the selected character.
        h.Player.Selected = first; h.Actions.Play("Wave", false); h.Tick();
        h.Player.Requests.SelectedOnly = true;
        Assert.All(h.Player.Requests.View.Cast<RequestRow>(), r => Assert.Same(first.Agent, r.Agent));
        // Removing one leaves the others running and releases it.
        h.Player.Selected = second; h.Player.RemoveCommand.Execute(null);
        Assert.Equal(2, h.Player.Characters.Count); Assert.Equal(2, h.Wpf.Host.Agents.Count);
        Assert.DoesNotContain(h.Player.Requests.Rows, r => ReferenceEquals(r.Agent, second.Agent));
        Assert.DoesNotContain(second.DisplayName, h.Player.Events.CharacterNames);
        h.Player.CloseAllCommand.Execute(null);
        Assert.Empty(h.Player.Characters); Assert.Empty(h.Wpf.Host.Agents); Assert.Empty(h.Wpf.Stage.Views);
        Assert.Null(h.Player.Selected);
    });

    [Fact]
    public Task PlayQueuesInOrderAndInterruptPreemptsTheRunningRequest() => Sta.Run(async () =>
    {
        using var h = new PlayerHarness(showOnOpen: false);
        var vm = await h.Open();
        var greet = h.Actions.Play("Greet", false)!; var wave = h.Actions.Play("Wave", false)!;
        h.Tick();
        Assert.Equal(RequestStatus.Running, greet.Status); Assert.Equal(RequestStatus.Queued, wave.Status);
        Assert.StartsWith($"#{greet.Id} Play Greet", vm.LiveRequest);
        Assert.Contains($"#{wave.Id} Wave", vm.LiveQueue);
        h.RunUntil(() => wave.IsTerminal);
        Assert.True(greet.EndedAtMs <= wave.StartedAtMs);
        var forever = h.Actions.Play("Forever", false)!;
        h.Run(500);
        var urgent = h.Actions.Play("Greet", true)!;
        Assert.Contains("interrupt: true", h.Player.Code.Generated);
        h.RunUntil(() => urgent.IsTerminal);
        Assert.Equal(RequestEndReason.Interrupted, forever.Reason);
        Assert.Equal("Interrupted", h.Player.Requests.Find(vm.Agent, forever.Id)!.Reason);
        // Interrupting the selected running request from the request list.
        var loop = h.Actions.Play("Forever", false)!; h.Run(200);
        h.Player.Requests.Selected = h.Player.Requests.Find(vm.Agent, loop.Id);
        vm.SelectedAnimation = vm.Animations.Single(a => a.Name == "Wave");
        Assert.True(h.Actions.InterruptRequestCommand.CanExecute(null));
        h.Actions.InterruptRequestCommand.Execute(null);
        h.RunUntil(() => loop.IsTerminal);
        Assert.Equal(RequestEndReason.Interrupted, loop.Reason);
    });

    [Fact]
    public Task StatesCancelStopAllResetPauseAndFailures() => Sta.Run(async () =>
    {
        using var h = new PlayerHarness(showOnOpen: false);
        var vm = await h.Open();
        var state = h.Actions.PlayState("Greetings", false)!;
        h.Tick();
        Assert.Equal(RequestStatus.Running, state.Status);
        h.RunUntil(() => state.IsTerminal);
        var running = h.Actions.Play("Forever", false)!; var queued = h.Actions.Play("Wave", false)!;
        h.Tick();
        h.Player.Requests.Selected = h.Player.Requests.Find(vm.Agent, queued.Id);
        h.Actions.CancelRequestCommand.Execute(null); h.Tick();
        Assert.Equal(RequestEndReason.CancelledByCaller, queued.Reason);
        h.Actions.StopCommand.Execute(null);
        h.RunUntil(() => running.IsTerminal);
        Assert.Equal(RequestStatus.Cancelled, running.Status);
        var c = h.Actions.Play("Forever", false)!; h.Tick();
        h.Actions.ResetCommand.Execute(null);
        Assert.True(c.IsTerminal);
        var missing = h.Actions.Play("NoSuchAnimation", false)!;
        h.Tick();
        Assert.Equal(RequestStatus.Failed, missing.Status);
        Assert.NotEmpty(h.Player.Requests.Find(vm.Agent, missing.Id)!.Detail);
        Assert.Contains("failed", h.Player.Status);
        var p = h.Actions.Play("Greet", false)!; h.Tick();
        h.Actions.PauseCommand.Execute(null); Assert.True(vm.IsPaused);
        h.Run(1000); Assert.Equal(RequestStatus.Running, p.Status);
        h.Actions.ResumeCommand.Execute(null); h.RunUntil(() => p.IsTerminal); Assert.Equal(RequestStatus.Completed, p.Status);
    });

    [Fact]
    public Task SpeechVoicesRecordedSpeechThinkAndCancellation() => Sta.Run(async () =>
    {
        using var h = new PlayerHarness();
        var vm = await h.Open();
        var agent = vm.Agent;
        h.RunUntil(() => agent.Visibility == AgentVisibility.Visible);
        vm.SpeechEnabled = true; vm.BalloonEnabled = true;
        vm.SelectedVoice = vm.Voices.Single(v => v.Id == FakeSpeechProvider.Czech.Id);
        Assert.Equal(FakeSpeechProvider.Czech.Id, agent.VoiceId);
        Assert.Equal("cs-CZ", vm.SelectedVoice!.Language);
        Assert.Contains("Fake Czech", vm.VoiceDecision);
        var speak = h.Actions.Speak("Dobrý den, jak se máte?")!;
        h.RunUntil(() => agent.SpeechState != null);
        Assert.Contains("Fake Czech", vm.LiveSpeech); Assert.Contains("lip-sync", vm.LiveSpeech);
        h.RunUntil(() => speak.IsTerminal);
        Assert.Equal(RequestStatus.Completed, speak.Status);
        Assert.Contains("Speech audio sent to the output", vm.LiveAudio);
        Assert.Contains(h.Player.Events.All, e => e.Event is SpeechStartedEvent);
        Assert.DoesNotContain(h.Player.Events.Shown, e => e.Category == EventCategory.SpeechDetail);
        // Speech cancellation stops the audio and ends the request.
        var longSpeech = h.Actions.Speak(string.Join(" ", Enumerable.Repeat("word", 40)))!;
        h.RunUntil(() => agent.SpeechState != null);
        int stops = SilentSink.Stops;
        h.Actions.StopCommand.Execute(null);
        h.RunUntil(() => longSpeech.IsTerminal);
        Assert.Equal(RequestStatus.Cancelled, longSpeech.Status);
        Assert.True(SilentSink.Stops > stops);
        // Recorded speech from a WAV file.
        string wav = h.File(CharacterRuntime.Tests.RuntimeCharacter.Pcm(400), "hello.wav");
        h.Actions.SpeechText = "Recorded hello";
        var recorded = h.Actions.SpeakRecorded(wav)!;
        h.RunUntil(() => recorded.IsTerminal);
        Assert.Equal(RequestStatus.Completed, recorded.Status);
        Assert.Contains("SpeechContent", h.Player.Code.Generated);
        Assert.Null(h.Actions.SpeakRecorded(h.File([1, 2, 3], "bad.wav")));
        Assert.StartsWith("Cannot speak bad.wav", h.Player.Status);
        h.Actions.ThinkCommand.Execute(null);
        h.RunUntil(() => agent.Balloon.Visible && agent.Balloon.Kind == BalloonKind.Thought);
        h.Actions.SpeechText = new string('x', 100_000);
        Assert.Null(h.Actions.Speak(h.Actions.SpeechText));
        Assert.Contains("exceeds", h.Player.Status);
        // The session voice never changes the character's TTS metadata or file.
        Assert.Equal(CharacterRuntime.Tests.RuntimeCharacter.Bytes(), File.ReadAllBytes(h.RuntimeFile));
    });

    [Fact]
    public Task PositionScaleMovementGesturesAndFitting() => Sta.Run(async () =>
    {
        using var h = new PlayerHarness(showOnOpen: false);
        h.Player.StageSize = (400, 300);
        var vm = await h.Open();
        var agent = vm.Agent;
        agent.Show(fast: true);
        Assert.Equal(new AgentPoint(188, 140), agent.Position);
        vm.Scale = 2;
        Assert.Equal(new AgentPoint(176, 130), agent.Position);
        h.Actions.ScaleCommand.Execute("1");
        h.Actions.TargetX = 10; h.Actions.TargetY = 20; h.Actions.SetPositionCommand.Execute(null);
        Assert.Equal(new AgentPoint(10, 20), agent.Position);
        Assert.Contains("SetPosition(10, 20)", h.Player.Code.Generated);
        var move = h.Actions.MoveCentreTo(112, 70)!;
        h.RunUntil(() => move.IsTerminal);
        Assert.Equal(new AgentPoint(100, 60), agent.Position);
        Assert.Contains(h.Player.Events.All, e => e.Event is AnimationStartedEvent a && a.AnimationName.StartsWith("Walk"));
        var gesture = h.Actions.GestureToward(0, 70)!;
        h.RunUntil(() => gesture.IsTerminal);
        Assert.Contains(h.Player.Events.All, e => e.Event is AnimationStartedEvent { AnimationName: "PointRight" });
        // A character larger than the stage opens scaled to fit.
        h.Player.StageSize = (20, 30);
        var small = await h.Open();
        Assert.Equal(0.75, small.Agent.Scale);
    });

    [Fact]
    public Task CrossAgentWaitFromTheRequestList() => Sta.Run(async () =>
    {
        using var h = new PlayerHarness(showOnOpen: false);
        var a = await h.Open(); var b = await h.Open();
        h.Player.Selected = a;
        var first = h.Actions.Play("Greet", false)!;
        h.Tick();
        h.Player.Selected = b;
        h.Player.Requests.Selected = h.Player.Requests.Find(a.Agent, first.Id);
        Assert.True(h.Actions.WaitForRequestCommand.CanExecute(null));
        h.Actions.WaitForRequestCommand.Execute(null);
        var reply = h.Actions.Play("Wave", false)!;
        h.RunUntil(() => reply.IsTerminal);
        var wait = h.Player.Requests.Rows.Single(r => r.Kind == RequestKind.Wait);
        Assert.Same(b.Agent, wait.Agent);
        Assert.True(first.EndedAtMs <= reply.StartedAtMs);
        Assert.Equal(RequestStatus.Completed, wait.Status);
    });

    [Fact]
    public Task IdleRequestsOfTheRuntimeAppearInTheRequestList() => Sta.Run(async () =>
    {
        using var h = new PlayerHarness(idle: true, showOnOpen: false);
        var vm = await h.Open();
        vm.Agent.Show(fast: true);
        h.RunUntil(() => h.Player.Requests.Rows.Any(r => r.Kind == RequestKind.Idle && r.IsTerminal), 20_000);
        Assert.Equal(RequestStatus.Completed, h.Player.Requests.Rows.First(r => r.Kind == RequestKind.Idle).Status);
        vm.IdleEnabled = false;
        Assert.Equal("off", vm.LiveIdle);
    });

    [Fact]
    public Task EventLogFiltersPausesBoundsAndExportsJsonLines() => Sta.Run(async () =>
    {
        using var h = new PlayerHarness(showOnOpen: false, options: new PlayerOptions { Seed = 1, Audio = () => new SilentSink(), KeptEvents = 400, DisplayedEvents = 50, KeptRequests = 10 });
        var a = await h.Open(); var b = await h.Open();
        h.Player.Selected = a; var greet = h.Actions.Play("Greet", false)!;
        h.Player.Selected = b; var chime = h.Actions.Play("Chime", false)!;
        h.RunUntil(() => greet.IsTerminal && chime.IsTerminal);
        var log = h.Player.Events;
        Assert.Contains(log.All, e => e.Category == EventCategory.Frame);
        Assert.Contains(log.All, e => e.Category == EventCategory.Sound);
        Assert.DoesNotContain(log.Shown, e => e.Category is EventCategory.Frame or EventCategory.Sound);
        log.SetShown(EventCategory.Frame, true);
        Assert.Contains(log.Shown, e => e.Category == EventCategory.Frame);
        log.CharacterFilter = b.DisplayName;
        Assert.All(log.Shown, e => Assert.Equal(b.DisplayName, e.Character));
        log.CharacterFilter = EventLogViewModel.AllCharacters;
        // Pausing the log does not pause the runtime.
        log.Paused = true; int shown = log.Shown.Count;
        var wave = h.Actions.Play("Wave", false)!; h.RunUntil(() => wave.IsTerminal);
        Assert.Equal(shown, log.Shown.Count); Assert.Equal(RequestStatus.Completed, wave.Status);
        log.Paused = false;
        Assert.Contains(log.Shown, e => e.Text == $"#{wave.Id} completed Play Wave");
        // Bounds.
        for (int i = 0; i < 25; i++) h.Actions.Play("Wave", false);
        h.RunUntil(() => b.Agent.ActiveRequest == null && b.Agent.QueuedRequests.Count == 0, 60_000);
        Assert.True(log.All.Count <= 400); Assert.True(log.Shown.Count <= 50); Assert.True(h.Player.Requests.Rows.Count <= 10);
        // JSON Lines export: one object per row with the typed event's fields.
        string file = Path.Combine(Path.GetTempPath(), $"trace-{Guid.NewGuid():N}.jsonl");
        try
        {
            log.Export(file, all: true);
            var lines = File.ReadAllLines(file);
            Assert.Equal(log.All.Count, lines.Length);
            var objects = lines.Select(l => JsonDocument.Parse(l).RootElement).ToArray();
            var completed = objects.Last(o => o.GetProperty("type").GetString() == nameof(RequestCompletedEvent));
            Assert.Equal(b.DisplayName, completed.GetProperty("character").GetString());
            Assert.Equal("Play", completed.GetProperty("event").GetProperty("Kind").GetString());
            Assert.True(completed.GetProperty("event").GetProperty("RequestId").GetInt64() > 0);
        }
        finally { File.Delete(file); }
        log.Clear(); Assert.Empty(log.All); Assert.Empty(log.Shown);
    });

    [Fact]
    public Task BadFilesAreReportedAndDamagedAndAcs15CharactersPlay() => Sta.Run(async () =>
    {
        using var h = new PlayerHarness(showOnOpen: false);
        Assert.Null(await h.Player.OpenAsync(h.File([1, 2, 3, 4, 5, 6, 7, 8], "broken.acs")));
        Assert.StartsWith("Cannot open broken.acs", h.Player.Status);
        Assert.Contains(h.Player.Events.All, e => e.Category == EventCategory.Error);
        // The regression-baseline character: every available animation reaches a terminal state.
        var baseline = await h.Open(h.File(SyntheticAcs.Character(), "Baseline.acs"));
        foreach (var animation in baseline.Animations.Where(a => a.Available).ToArray())
        {
            var r = h.Actions.Play(animation.Name, false)!;
            h.RunUntil(() => r.IsTerminal, 60_000);
            Assert.True(r.Status == RequestStatus.Completed || r.Status == RequestStatus.Failed && r.Detail.Length > 0, $"{animation.Name}: {r.Status} {r.Detail}");
        }
        // ACS 1.5 (read-only support) and a partially damaged ACS 1.5 character: diagnostics shown, unavailable animations refused.
        var legacy = await h.Open(h.File(Acs15Fixtures.File(Acs15Fixtures.Full131()), "fixture131.acs"));
        Assert.Equal("Acs15 1.31", legacy.FormatText);
        var play = h.Actions.Play(legacy.Animations.First(a => a.Available).Name, false)!;
        h.RunUntil(() => play.IsTerminal);
        Assert.Equal(RequestStatus.Completed, play.Status);
        var damaged = await h.Open(h.File(Acs15Fixtures.File(Acs15Fixtures.Damaged131()), "damaged.acs"));
        Assert.True(damaged.HasProblems);
        Assert.Equal(4, damaged.Animations.Count(a => !a.Available));
        Assert.Contains(damaged.Information, i => i.Key == "Unavailable" && i.Value.StartsWith("Show"));
        Assert.Contains(h.Player.Events.All, e => e.Category == EventCategory.Error && e.Text.Contains("unavailable"));
        var refused = h.Actions.Play("Show", false)!;
        h.Tick();
        Assert.Equal(RequestStatus.Failed, refused.Status);       // never redirected to another animation
    });

    [Fact]
    public Task ScenariosRunThroughThePublicApi() => Sta.Run(async () =>
    {
        using var h = new PlayerHarness(showOnOpen: false);
        var a = await h.Open(); var b = await h.Open();
        h.Player.Selected = a;
        foreach (string scenario in new[] { "Single character", "Two-character conversation", "Request management" })
        {
            await h.Drive(h.Player.Scenarios.RunAsync(scenario));
            Assert.Equal($"Scenario '{scenario}' finished.", h.Player.Status);
        }
        var notes = h.Player.Events.All.Where(e => e.Text.StartsWith("Scenario:")).Select(e => e.Text).ToArray();
        Assert.Contains(notes, n => n.Contains("Single character: done."));
        Assert.Contains(notes, n => n.Contains("waited (Wait #"));
        Assert.True(notes.Any(n => n.Contains("(Interrupted)")), string.Join("\n", notes));
        Assert.Contains(notes, n => n.Contains("(CancelledByCaller)"));
        Assert.Contains(notes, n => n.Contains("Request management: done."));
        Assert.Equal(2, h.Player.Characters.Count);
        Assert.Same(b, h.Player.Characters[1]);
    });

    [Fact]
    public void CommandLineArguments()
    {
        var a = PlayerArguments.Parse(["Genie.acs", "Merlin.acs", "--seed", "42", "--desktop"]);
        Assert.Equal(["Genie.acs", "Merlin.acs"], a.Files);
        Assert.Equal(42, a.Seed); Assert.True(a.Desktop);
        var b = PlayerArguments.Parse([]);
        Assert.Empty(b.Files); Assert.Null(b.Seed); Assert.False(b.Desktop);
    }
}
