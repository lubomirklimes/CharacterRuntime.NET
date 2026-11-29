using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CharacterRuntime.Core;

namespace CharacterRuntime.Wpf;

/// <summary>
/// A reusable WPF surface that presents one or more <see cref="CharacterAgent"/>s: transparent character pixels at their logical position
/// and scale (logical units = WPF device-independent pixels, so WPF applies the monitor DPI), runtime visibility, the mouth overlay during
/// speech and the speech/thought balloon. Logical behavior stays in the runtime: a stage that drives its host advances it once per rendered
/// frame (<see cref="RenderTick"/>) and draws what the agents report. Embed it in any window or panel.
/// </summary>
public sealed class AgentStage : Canvas, IDisposable
{
    readonly List<AgentView> views = [];
    readonly bool ownsHost, drivesHost;
    RenderTick? tick;
    bool disposed;

    /// <param name="host">The agents' host (its clock drives them). Null creates a host on a <see cref="SystemClock"/>, owned by the stage.</param>
    /// <param name="drivesHost">True: the stage advances the host once per rendered frame while it is loaded. False: another owner (such as
    /// <see cref="WpfAgentHost"/>, which drives an embedded stage and a <see cref="DesktopStage"/> from one tick) advances the host and calls
    /// <see cref="Present"/>.</param>
    public AgentStage(AgentHost? host = null, bool drivesHost = true)
    {
        Host = host ?? new AgentHost(); ownsHost = host == null; this.drivesHost = drivesHost;
        ClipToBounds = true; Background = Brushes.Transparent; SnapsToDevicePixels = true;
        Loaded += (_, _) => { if (!disposed && this.drivesHost) tick ??= new RenderTick(Tick); };
        Unloaded += (_, _) => { tick?.Dispose(); tick = null; };
    }
    public AgentHost Host { get; }
    public IReadOnlyList<AgentView> Views => views;
    /// <summary>The events of the latest tick (all agents of the host, in host order).</summary>
    public IReadOnlyList<AgentEvent> LastEvents { get; private set; } = [];
    public event EventHandler<IReadOnlyList<AgentEvent>>? Ticked;

    /// <summary>Presents <paramref name="agent"/> on this stage (adding it to the host when needed).</summary>
    public AgentView Add(CharacterAgent agent, PresentationBudget? budget = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (views.Any(v => ReferenceEquals(v.Agent, agent))) throw new InvalidOperationException($"{agent} is already on this stage.");
        if (!Host.Agents.Contains(agent)) Host.Add(agent);
        var view = new AgentView(agent, budget); views.Add(view); Children.Add(view.Root);
        view.Update(new Rect(0, 0, ActualWidth, ActualHeight));
        return view;
    }
    /// <summary>Stops presenting an agent; <paramref name="unload"/> also unloads (disposes) it from the host. With
    /// <paramref name="unload"/> false the agent keeps running (its requests, speech and resources are untouched), for example to present it
    /// on a <see cref="DesktopStage"/>.</summary>
    public bool Remove(CharacterAgent agent, bool unload = true)
    {
        var view = views.FirstOrDefault(v => ReferenceEquals(v.Agent, agent));
        if (view == null) return false;
        views.Remove(view); Children.Remove(view.Root); view.Dispose();
        if (unload) Host.Unload(agent);
        return true;
    }
    /// <summary>The agent whose visible (non-transparent) pixel is at <paramref name="stagePoint"/>, topmost first, or null.</summary>
    public CharacterAgent? AgentAt(Point stagePoint)
    {
        for (int i = views.Count - 1; i >= 0; i--) if (views[i].HitTest(stagePoint)) return views[i].Agent;
        return null;
    }
    /// <summary>Advances the host and redraws (called once per WPF render frame when the stage drives its host; tests may call it directly).</summary>
    public void Tick() { if (!disposed) Present(Host.Advance()); }
    /// <summary>Redraws after the host was advanced by its owner and raises <see cref="Ticked"/> with that tick's events.</summary>
    public void Present(IReadOnlyList<AgentEvent> events)
    {
        if (disposed) return;
        LastEvents = events;
        var area = new Rect(0, 0, ActualWidth, ActualHeight);
        foreach (var view in views) view.Update(area);
        Ticked?.Invoke(this, events);
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true; tick?.Dispose(); tick = null;
        foreach (var view in views) view.Dispose();
        views.Clear(); Children.Clear();
        if (ownsHost) Host.Dispose();
    }
}
