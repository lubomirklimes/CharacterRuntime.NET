using System.Windows;
using CharacterRuntime.Core;
using CharacterRuntime.Wpf;

namespace CharacterPlayer.Wpf.Examples;

// The C# examples of the player's Code panel. This file is compiled into the player (so every example uses the real, current API) and
// embedded as a resource (so the panel shows exactly this text). Each "#example" block is one entry; the tests execute them.
public static class ApiExamples
{
    // #example Create the WPF host
    public static WpfAgentHost CreateHost(Window window)
    {
        var wpf = new WpfAgentHost();           // system clock, embedded stage, desktop stage, Windows audio, SAPI 5 speech
        window.Content = wpf.Stage;             // the embedded stage is a Canvas: put it into any window or panel
        window.Closed += (_, _) => wpf.Dispose();   // unloads every character, stops speech and sounds, closes desktop windows
        return wpf;
    }
    // #end

    // #example Load a character (ACS 2.x or 1.5) into the window
    public static async Task<CharacterAgent> LoadEmbedded(WpfAgentHost wpf, string path)
    {
        var agent = await wpf.LoadAsync(path, new AgentOptions { InitialPosition = new(40, 40) });
        foreach (var problem in agent.Diagnostics.UnavailableAnimations) Console.WriteLine($"{problem.Key}: {problem.Value}");
        return agent;
    }
    // #end

    // #example Show a character on the Windows desktop
    public static async Task<CharacterAgent> LoadOnDesktop(WpfAgentHost wpf, string path)
    {
        // Desktop logical units: physical pixels ÷ the primary monitor's scale (WPF DIPs on the primary monitor).
        var work = wpf.Desktop.Layout.Primary.WorkArea;
        var agent = await wpf.LoadAsync(path, new AgentOptions { InitialPosition = new(work.Right - 200, work.Bottom - 200) },
            AgentPresentation.Desktop);
        await agent.ShowAsync();
        return agent;
    }
    // #end

    // #example Move a running character between the window and the desktop
    public static void SwitchPresentation(WpfAgentHost wpf, CharacterAgent agent)
    {
        // The same agent keeps running: requests, speech, balloon and resources are untouched.
        var target = wpf.PresentationOf(agent) == AgentPresentation.Desktop ? AgentPresentation.Embedded : AgentPresentation.Desktop;
        wpf.Present(agent, target);
    }
    // #end

    // #example Show and Hide
    public static async Task ShowAndHide(CharacterAgent agent)
    {
        await agent.ShowAsync();                // plays the Showing state, then Visible
        await agent.HideAsync(fast: true);      // fast: no Hiding animation
    }
    // #end

    // #example Play an animation and check the result
    public static async Task<bool> Play(CharacterAgent agent, string animation)
    {
        RequestResult result = await agent.PlayAsync(animation);     // never throws for request problems
        if (result.Status == RequestStatus.Failed) Console.WriteLine($"{animation}: {result.Detail}");
        return result.IsCompleted;
    }
    // #end

    // #example Play a state
    public static Task<RequestResult> PlayState(CharacterAgent agent, string state)
        => agent.PlayStateAsync(state);         // one usable animation of the state, chosen when it starts; interruptible
    // #end

    // #example Speak and Think
    public static async Task SpeakAndThink(CharacterAgent agent)
    {
        agent.SpeechEnabled = true;             // session setting (null = follow the character's TTS style flag)
        agent.BalloonEnabled = true;
        await agent.SpeakAsync("Hello! I can speak with lip-sync.");
        await agent.ThinkAsync("Hmm…");         // thought balloon, no audio
    }
    // #end

    // #example Choose a voice
    public static void ChooseVoice(CharacterAgent agent, string language)
    {
        var voices = agent.SpeechProvider!.GetVoices();
        agent.VoiceId = voices.FirstOrDefault(v => v.Language == language)?.Id;   // null = automatic (legacy language and gender)
        Console.WriteLine(agent.VoiceDecision.Reason);                             // the ACS TTS metadata is never changed
    }
    // #end

    // #example MoveTo, SetPosition and GestureAt
    public static async Task MoveAndGesture(CharacterAgent agent)
    {
        agent.SetPosition(20, 20);              // immediate, not queued
        await agent.MoveToAsync(300, 120);      // queued request with the directional Moving state, 400 units/s by default
        await agent.GestureAtAsync(0, 0);       // points toward a location (character-relative Gesturing state)
        agent.Scale = 2;                        // presentation scale; frames are not re-encoded
    }
    // #end

    // #example Request handles: start, completion, cancel
    public static async Task Handles(CharacterAgent agent, string first, string second)
    {
        AgentRequest a = agent.Play(first);     // returns at once (Queued, or Failed with a reason)
        AgentRequest b = agent.Play(second);
        bool started = await a.Started;         // false if it ended without starting
        b.Cancel();                             // queued: removed (Cancelled, CancelledByCaller)
        RequestResult r = await a.Completion;   // never faults
        Console.WriteLine($"{started} {r.Status} {r.Reason}; {b.Status} {b.Reason}");
    }
    // #end

    // #example Interrupt and StopAll
    public static async Task InterruptAndStop(CharacterAgent agent, string longAnimation, string urgent)
    {
        var running = agent.Play(longAnimation);
        await running.Started;
        var now = agent.Play(urgent, interrupt: true);   // the running request leaves through its exit branch
        await now.Completion;                            // running.Reason == RequestEndReason.Interrupted
        agent.Play(longAnimation);
        agent.StopAll();                                  // gracefully stops everything except Show/Hide
    }
    // #end

    // #example Two characters and a cross-agent Wait
    public static async Task Conversation(CharacterAgent first, CharacterAgent second)
    {
        await Task.WhenAll(first.ShowAsync(), second.ShowAsync());
        var question = first.Speak("How are you?");
        second.Wait(question);                  // the second queue holds until the first request is terminal
        await second.SpeakAsync("Fine, thank you!");
    }
    // #end

    // #example Typed events
    public static void Events(CharacterAgent agent)
    {
        agent.EventRaised += (_, e) =>          // raised on the UI thread during the host's tick
        {
            if (e is SpeechStartedEvent s) Console.WriteLine($"voice {s.Voice}, lip-sync {s.LipSync}");
            if (e is RequestFailedEvent f) Console.WriteLine($"#{f.RequestId} failed: {f.Reason}");
        };
    }
    // #end

    // #example Unload and dispose
    public static void Unload(WpfAgentHost wpf, CharacterAgent agent)
    {
        wpf.Unload(agent);                      // requests end with reason Disposed; speech, sounds and caches are released
    }
    // #end
}
