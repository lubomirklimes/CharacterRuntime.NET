using System.Diagnostics;
using System.Globalization;
using CharacterPlayer.Blazor.Services;
using CharacterRuntime.Blazor;
using CharacterRuntime.Core;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;

namespace CharacterPlayer.Blazor.Pages;

public sealed partial class Player
{
    const double StageWidth = 640, StageHeight = 400;
    /// <summary>Largest character file accepted from the file input.</summary>
    const long MaxFileBytes = 64L * 1024 * 1024;
    enum Tab { Events, Script, Package }
    PlayerRuntime? runtime;
    Tab tab = Tab.Events;
    BlazorAgentHost? host => runtime?.Host;
    PlayerSession? session => runtime?.Session;
    string? animation;
    string filter = "", speech = "Hello! I am running in your browser.", audioState = "…";
    bool fast;
    double x = 200, y = 120;
    (CharacterAgent Agent, double Dx, double Dy)? drag;
    (CharacterAgent Agent, double X, double Y)? press;
    readonly Stopwatch renderThrottle = Stopwatch.StartNew();
    long lastFrames;

    CharacterAgent? Agent => session?.Agent;
    bool NoAgent => Agent == null;
    string? RemoveBlocked => session?.Selected is { } item ? session.RemoveBlockedReason(item) : null;
    bool LogDetails { get => session?.LogDetails ?? false; set { if (session != null) session.LogDetails = value; } }

    protected override async Task OnInitializedAsync()
    {
        if (!OperatingSystem.IsBrowser()) return;
        // The host runs on a manual clock that only the script host moves; the runtime drives both from the animation frames.
        // The page renders while StartAsync awaits the JavaScript module: publish the runtime only once it has started.
        var started = new PlayerRuntime(new JSBrowserBridge(), ownsBridge: true);
        started.Session.StageWidth = StageWidth; started.Session.StageHeight = StageHeight;
        await started.StartAsync();
        runtime = started;
        runtime.Host.Ticked += OnTicked;
        audioState = runtime.Host.Audio.State;
        // ?open=Genie.acs (several allowed; also a .charpack or .charscript): files bundled with the site, fetched from its own origin only.
        var query = new Uri(Navigation.Uri).Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in query.Where(p => p.StartsWith("open=", StringComparison.Ordinal)))
        {
            string name = Uri.UnescapeDataString(part[5..]);
            if (name.Contains("//", StringComparison.Ordinal) || name.Contains(':', StringComparison.Ordinal)) continue; // same origin only
            try
            {
                using var response = await Http.GetAsync(name, HttpCompletionOption.ResponseHeadersRead);
                response.EnsureSuccessStatusCode();
                await using var stream = await response.Content.ReadAsStreamAsync();
                await Open(stream, Path.GetFileName(name), response.Content.Headers.ContentLength ?? 0);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or CharacterRuntime.Acs.AcsFormatException or NotSupportedException or ArgumentException or InvalidOperationException)
            { Report($"Could not open {name}: {ex.Message}"); }
        }
    }

    void OnTicked(object? sender, IReadOnlyList<AgentEvent> events)
    {
        if (runtime is not { IsDisposed: false } || !ReferenceEquals(sender, runtime.Host)) return; // a stale host after a page refresh
        // The stage is drawn by the host every frame without rendering; the panels re-render at most four times a second.
        if (renderThrottle.ElapsedMilliseconds < 250) return;
        renderThrottle.Restart();
        audioState = host!.Audio.State;
        _ = InvokeAsync(StateHasChanged);
    }

    async Task OpenFiles(InputFileChangeEventArgs e)
    {
        foreach (var file in e.GetMultipleFiles(16))
        {
            try
            {
                await using var stream = file.OpenReadStream(MaxFileBytes);
                await Open(stream, file.Name, file.Size);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or CharacterRuntime.Acs.AcsFormatException or NotSupportedException or ArgumentException or InvalidOperationException)
            { Report($"Could not open {file.Name}: {ex.Message}"); }
        }
    }
    async Task Open(Stream stream, string name, long bytes)
    {
        if (name.EndsWith(".charpack", StringComparison.OrdinalIgnoreCase))
        {
            runtime!.OpenPackage(await ReadAll(stream, name), name);
            tab = Tab.Package;
            StateHasChanged();
            return;
        }
        if (name.EndsWith(".charscript", StringComparison.OrdinalIgnoreCase))
        {
            runtime!.Script.Load(System.Text.Encoding.UTF8.GetString(await ReadAll(stream, name)), ScriptSourceKind.File, name);
            tab = Tab.Script;
            StateHasChanged();
            return;
        }
        var item = await session!.OpenAsync(stream, name, bytes);
        animation = item.Agent.Animations.FirstOrDefault(a => a.Equals("Greet", StringComparison.OrdinalIgnoreCase)) ?? item.Agent.Animations.FirstOrDefault();
        var p = item.Agent.Position; x = Math.Round(p.X); y = Math.Round(p.Y);
        StateHasChanged();
    }
    /// <summary>Reads a Package or Script from a file input or a response (the browser's 64 MiB file cap applies).</summary>
    static async Task<byte[]> ReadAll(Stream stream, string name)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920]; int read;
        while ((read = await stream.ReadAsync(chunk)) > 0)
        {
            if (buffer.Length + read > MaxFileBytes) throw new InvalidDataException($"{name} is larger than {MaxFileBytes / (1024 * 1024)} MiB.");
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }
    void Report(string text) { Console.WriteLine(text); lastError = text; }
    string? lastError;

    void Select(CharacterItem item)
    {
        session!.Selected = item;
        animation = item.Agent.Animations.Contains(animation ?? "") ? animation : item.Agent.Animations.FirstOrDefault();
        var p = item.Agent.Position; x = Math.Round(p.X); y = Math.Round(p.Y);
    }
    void RemoveSelected() { if (session?.Selected is { } s) session.Remove(s); }
    void PlaySelected(bool interrupt) { if (animation != null) session!.Play(animation, interrupt); }
    void ChooseVoice(ChangeEventArgs e) { if (Agent is { } a) a.VoiceId = string.IsNullOrEmpty(e.Value as string) ? null : (string)e.Value!; }
    void UnlockAudio() => audioState = host!.Audio.Unlock();

    void StageDown(AgentStagePointerEventArgs e)
    {
        if (session == null) return;
        press = null;
        if (e.Agent != null)
        {
            var item = session.Characters.FirstOrDefault(c => ReferenceEquals(c.Agent, e.Agent));
            if (item != null) Select(item);
            if (e.Button == 0) press = (e.Agent, e.X, e.Y);
            if (e.Button == 0) { var p = e.Agent.Position; drag = (e.Agent, e.X - p.X, e.Y - p.Y); }
            return;
        }
        if (Agent is not { } a) return;
        if (e.Button == 2) { session.GestureAt(e.X, e.Y); return; }
        // Click on empty stage: walk there (the character's centre to the point).
        x = Math.Round(e.X - a.Character.Width * a.Scale / 2); y = Math.Round(e.Y - a.Character.Height * a.Scale / 2);
        session.MoveTo(x, y);
    }
    void StageMove(AgentStagePointerEventArgs e)
    {
        if (drag is not { } d) return;
        d.Agent.SetPosition(Math.Round(e.X - d.Dx), Math.Round(e.Y - d.Dy));
    }
    void StageUp(AgentStagePointerEventArgs e)
    {
        if (drag is { } d) { var p = d.Agent.Position; x = p.X; y = p.Y; }
        drag = null;
        // A click (press and release without dragging) on a character is also reported to a live script instance (Click / DoubleClick).
        if (press is { } c && Math.Abs(e.X - c.X) < 4 && Math.Abs(e.Y - c.Y) < 4) runtime!.Script.ReportClick(c.Agent, runtime.Host.Bridge.Now());
        press = null;
    }

    static string FrameText(CharacterAgent a)
    {
        var f = a.CurrentFrame;
        if (f.Animation < 0) return "—";
        return $"{a.Character.Animations[f.Animation].Name} {f.Frame + 1}{(f.Mouth is { } m ? $" · mouth {m}" : "")}{(f.Blank ? " · blank" : "")}";
    }

    IEnumerable<(string, string)> Performance()
    {
        if (host == null) { yield return ("Runtime", "not in a browser"); yield break; }
        var t = host.Statistics;
        var r0 = runtime!;
        long frames = r0.RealTime.Frames; double fps = (frames - lastFrames) * 4; lastFrames = frames;
        yield return ("Ticks", $"{t.Ticks:N0} (≈{fps:0} per second)");
        yield return ("Logical time", $"{r0.Scripts.ProcessedTime / 1000:0.000} s{(r0.Scripts.IsSuspended ? " (frozen: paused)" : r0.Target > r0.Scripts.ProcessedTime ? $", {r0.Target - r0.Scripts.ProcessedTime:0} ms behind" : "")}");
        yield return ("Script advance last / max", $"{r0.LastAdvanceMs:0.00} / {r0.MaxAdvanceMs:0.00} ms · budget {PlayerRuntime.FrameAdvanceBudget:N0}, {r0.PartialAdvances:N0} partial");
        yield return ("Advance median", $"{t.AdvanceMedianMs:0.00} ms");
        yield return ("Present median / p95 / max", $"{t.PresentMedianMs:0.00} / {t.PresentP95Ms:0.00} / {t.PresentMaxMs:0.00} ms");
        yield return ("Tick p95", $"{t.TickP95Ms:0.00} ms");
        yield return ("Canvas draws", $"{t.Draws:N0}");
        if (session?.Selected is { } c)
        {
            yield return ("Load", $"{c.LoadMs:0} ms ({c.Bytes / 1024.0:0} KiB)");
            var v = host.ViewOf(c.Agent)?.Statistics;
            if (v is { } vs) yield return ("Draw last / max", $"{vs.LastDrawMs:0.00} / {vs.MaxDrawMs:0.00} ms · presented cache {vs.Frames.Frames.Bytes / 1048576.0:0.0} MiB");
            var r = c.Agent.Resources.Statistics;
            yield return ("Runtime caches", $"images {r.Images.Bytes / 1048576.0:0.0} MiB, frames {r.Frames.Bytes / 1048576.0:0.0} MiB");
        }
        var m = host.Bridge.Memory();
        yield return ("Managed heap", $"{GC.GetTotalMemory(false) / 1048576.0:0.0} MiB");
        yield return ("WebAssembly memory", m.Length > 2 && m[2] >= 0 ? $"{m[2] / 1048576.0:0.0} MiB" : "not reported");
        yield return ("JS heap", m.Length > 0 && m[0] >= 0 ? $"{m[0] / 1048576.0:0.0} MiB" : "not reported");
        var a = host.Audio.Statistics;
        yield return ("Audio buffers", $"{a.Clips} ({a.Bytes / 1048576.0:0.0} MiB), {a.Plays} played, {a.Skipped} skipped");
        if (lastError != null) yield return ("Last error", lastError);
    }

    public async ValueTask DisposeAsync()
    {
        if (runtime is { } r) { r.Host.Ticked -= OnTicked; await r.DisposeAsync(); }
    }
}
