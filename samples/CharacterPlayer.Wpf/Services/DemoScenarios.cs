using CharacterRuntime.Core;
using CharacterRuntime.Wpf;

namespace CharacterPlayer.Wpf.Services;

/// <summary>
/// Small built-in demonstrations driven only by the public SDK API. Animation names are resolved from each character (several common
/// candidates, then a fallback); a missing capability is reported and skipped, never substituted silently. Not a scripting format.
/// </summary>
/// <param name="options">The options of the characters the desktop demonstration loads (the player's own loading options, so they speak
/// like every other character); null = the host's defaults.</param>
public sealed class DemoScenarios(WpfAgentHost wpf, Action<string> report, Func<long, AgentOptions, AgentOptions>? options = null)
{
    public static readonly string[] Names = ["Single character", "Two-character conversation", "Request management", "Desktop demonstration"];

    /// <summary>The first available animation among <paramref name="candidates"/> (case-insensitive), or null.</summary>
    public static string? Find(CharacterAgent agent, params string[] candidates)
    {
        var unavailable = agent.Diagnostics.UnavailableAnimations;
        foreach (string c in candidates)
        {
            string? name = agent.Character.Animations.Select(a => a.Name).FirstOrDefault(n => n.Equals(c, StringComparison.OrdinalIgnoreCase));
            if (name != null && !unavailable.ContainsKey(name)) return name;
        }
        return null;
    }
    /// <summary>Any animation that is available and not a state's helper (for "an animation" when no named candidate exists).</summary>
    public static string? AnyAnimation(CharacterAgent agent, string? except = null)
        => agent.Character.Animations.Select(a => a.Name)
            .FirstOrDefault(n => !agent.Diagnostics.UnavailableAnimations.ContainsKey(n) && n != except && !n.StartsWith("Idle", StringComparison.OrdinalIgnoreCase)
                && !agent.States.Values.Any(s => s.Contains(n, StringComparer.OrdinalIgnoreCase)));

    async Task<RequestResult?> Play(CharacterAgent agent, string what, CancellationToken token, params string[] candidates)
    {
        string? name = Find(agent, candidates);
        if (name == null) { report($"{agent.Name}: no {what} animation ({string.Join("/", candidates)}); skipped."); return null; }
        var r = await agent.PlayAsync(name, token);
        report($"{agent.Name}: {name} → {r.Status} {r.Reason}");
        return r;
    }

    public Task Run(string scenario, IReadOnlyList<CharacterAgent> agents, IReadOnlyList<string> files, CancellationToken token) => scenario switch
    {
        "Single character" => SingleCharacter(One(agents), token),
        "Two-character conversation" => Conversation(agents, token),
        "Request management" => RequestManagement(One(agents), token),
        "Desktop demonstration" => DesktopDemonstration(files, token),
        _ => throw new ArgumentException("Unknown scenario " + scenario),
    };
    static CharacterAgent One(IReadOnlyList<CharacterAgent> agents) => agents.Count > 0 ? agents[0] : throw new InvalidOperationException("Open a character first.");

    /// <summary>Load (already loaded), show, greet, speak, think, move, hide.</summary>
    public async Task SingleCharacter(CharacterAgent agent, CancellationToken token)
    {
        report($"Single character: {agent.Name}");
        await agent.ShowAsync(cancellation: token);
        await Play(agent, "greeting", token, "Greet", "Greeting", "Wave", "Hello");
        await agent.SpeakAsync($"Hello! I am {agent.Name}.", cancellation: token);
        await agent.ThinkAsync("What should I do next?", token);
        var p = agent.Position;
        await agent.MoveToAsync(p.X + 120, p.Y, cancellation: token);
        await agent.MoveToAsync(p.X, p.Y, cancellation: token);
        await agent.HideAsync(cancellation: token);
        report("Single character: done.");
    }

    /// <summary>Both appear; the first speaks; the second waits for that request, replies; both play independent animations.</summary>
    public async Task Conversation(IReadOnlyList<CharacterAgent> agents, CancellationToken token)
    {
        if (agents.Count < 2) { report("Two-character conversation needs two loaded characters (the same file may be opened twice)."); return; }
        var (a, b) = (agents[0], agents[1]);
        report($"Conversation: {a.Name} and {b.Name}");
        await Task.WhenAll(a.ShowAsync(cancellation: token), b.ShowAsync(cancellation: token));
        var question = a.Speak($"Hello {b.Name}! How are you today?");
        using var cancel = token.Register(() => { a.StopAll(); b.StopAll(); });
        var wait = b.Wait(question);
        var answer = b.Speak($"Hello {a.Name}! I waited until you finished. I am fine.");
        var r = await answer.Completion;
        report($"{b.Name} waited (Wait #{wait.Id} {wait.Status}, ended {wait.EndedAtMs:0} ms; question ended {question.EndedAtMs:0} ms) and replied: {r.Status}");
        string? ax = AnyAnimation(a), bx = AnyAnimation(b);
        var both = new List<Task>();
        if (ax != null) both.Add(a.PlayAsync(Find(a, "Pleased", "Congratulate", "Wave") ?? ax, token));
        if (bx != null) both.Add(b.PlayAsync(Find(b, "Pleased", "Congratulate", "Wave") ?? bx, token));
        await Task.WhenAll(both);
        report("Conversation: done.");
    }

    /// <summary>Queue several animations, interrupt the running one, cancel a queued one, wait for completion, report terminal results.</summary>
    public async Task RequestManagement(CharacterAgent agent, CancellationToken token)
    {
        report($"Request management: {agent.Name}");
        await agent.ShowAsync(cancellation: token);
        string? first = Find(agent, "Explain", "Process", "Read", "Write", "Search") ?? AnyAnimation(agent);
        string? second = Find(agent, "Wave", "Greet", "Pleased") ?? AnyAnimation(agent, first);
        string? urgent = Find(agent, "Surprised", "Alert", "Pleased", "Congratulate") ?? second;
        if (first == null || second == null || urgent == null) { report("Not enough available animations."); return; }
        var r1 = agent.Play(first); var r2 = agent.Play(second); var r3 = agent.Play(second);
        await r1.Started;
        r3.Cancel();                                     // a queued request: removed (CancelledByCaller)
        var r4 = agent.Play(urgent, interrupt: true);    // cancels the running request and the rest of the queue (Interrupted)
        foreach (var r in new[] { r1, r2, r3, r4 }) { var result = await r.Completion; report($"#{result.RequestId} {result.Name}: {result.Status} ({result.Reason}){(result.Detail.Length > 0 ? " " + result.Detail : "")}"); }
        report("Request management: done.");
    }

    /// <summary>Fresh copies of the given characters on the desktop: show, walk across the primary work area, speak, hide, unload.</summary>
    public async Task DesktopDemonstration(IReadOnlyList<string> files, CancellationToken token)
    {
        if (files.Count == 0) { report("Desktop demonstration needs at least one opened character file."); return; }
        var work = wpf.Desktop.Layout.Primary.WorkArea;
        var agents = new List<CharacterAgent>();
        try
        {
            for (int i = 0; i < Math.Min(2, files.Count); i++)
                {
                var o = new AgentOptions { InitialPosition = new(work.Left + 60 + i * 260, work.Bottom - 320), Idle = new(Enabled: false), Seed = 90 + i };
                agents.Add(await wpf.LoadAsync(files[i], options?.Invoke(90 + i, o) ?? o, AgentPresentation.Desktop, token));
            }
            report($"Desktop demonstration: {string.Join(", ", agents.Select(a => a.Name))} on a {work.Width:0} × {work.Height:0} work area");
            await Task.WhenAll(agents.Select(a => a.ShowAsync(cancellation: token)));
            var hello = agents[0].Speak("Hello from the Windows desktop!");
            if (agents.Count > 1) { agents[1].Wait(hello); agents[1].Speak("And me too!"); }
            await Task.WhenAll(agents.Select(a => a.MoveToAsync(Math.Max(work.Left, work.Right - 320 - agents.IndexOf(a) * 260), work.Top + 80, 500, token)));
            await Task.WhenAll(agents.Select(a => a.HideAsync(cancellation: token)));
            report("Desktop demonstration: done.");
        }
        finally { foreach (var a in agents) wpf.Unload(a); }
    }
}
