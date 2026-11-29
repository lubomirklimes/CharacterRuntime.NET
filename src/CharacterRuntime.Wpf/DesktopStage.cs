using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using CharacterRuntime.Core;

namespace CharacterRuntime.Wpf;

/// <summary>A mouse press on a desktop character's visible pixels (<paramref name="Position"/> in desktop logical units).</summary>
public sealed class DesktopAgentMouseEventArgs(CharacterAgent agent, MouseButton button, Point position, int clickCount) : EventArgs
{
    public CharacterAgent Agent { get; } = agent;
    public MouseButton Button { get; } = button;
    public Point Position { get; } = position;
    public int ClickCount { get; } = clickCount;
}

/// <summary>
/// Desktop presentation: every agent gets its own borderless, per-pixel transparent, topmost tool window that covers
/// only the character image and its balloon and follows them after every tick. Positions are desktop logical units
/// (<see cref="DesktopLayout"/>). The windows never take the keyboard focus (no activation), stay out of the taskbar and Alt+Tab, and
/// let clicks on transparent pixels through to the applications below. Characters can be dragged (immediate <see cref="CharacterAgent.SetPosition"/>,
/// not a movement request). It is a platform hosting feature: the agents, their requests, speech and resources are unchanged, so an agent
/// can move between an <see cref="AgentStage"/> and a desktop stage at any time (<see cref="WpfAgentHost.Present"/>).
/// </summary>
/// <remarks>Create and use it on the UI thread. For correct physical coordinates on monitors with different scale factors the application
/// must be per-monitor DPI aware (PerMonitorV2 in its manifest; see <see cref="DesktopLayout"/>).</remarks>
public sealed class DesktopStage : IDisposable
{
    readonly List<DesktopAgentWindow> windows = [];
    readonly bool drivesHost;
    RenderTick? tick;
    DateTime layoutRead = DateTime.MinValue;
    bool disposed;

    /// <param name="host">The agents' host.</param>
    /// <param name="drivesHost">True: the stage advances the host once per rendered frame itself. False: the owner (such as
    /// <see cref="WpfAgentHost"/>) advances the host and calls <see cref="Present"/>.</param>
    public DesktopStage(AgentHost host, bool drivesHost = true)
    {
        Host = host ?? throw new ArgumentNullException(nameof(host));
        this.drivesHost = drivesHost;
        Layout = DesktopLayout.Current();
        if (drivesHost) tick = new RenderTick(Tick);
    }

    public AgentHost Host { get; }
    public IReadOnlyList<DesktopAgentWindow> Windows => windows;
    public IReadOnlyList<AgentView> Views => windows.Select(w => w.View).ToArray();
    /// <summary>The monitors (re-read at most once per second, so display changes are followed).</summary>
    public DesktopLayout Layout { get; private set; }
    /// <summary>Characters can be dragged with the left mouse button (default true).</summary>
    public bool AllowDrag { get; set; } = true;
    public IReadOnlyList<AgentEvent> LastEvents { get; private set; } = [];
    public event EventHandler<IReadOnlyList<AgentEvent>>? Ticked;
    /// <summary>A mouse button was pressed on a character (for selection or a context menu).</summary>
    public event EventHandler<DesktopAgentMouseEventArgs>? AgentPressed;

    /// <summary>Presents <paramref name="agent"/> on the desktop (adding it to the host when needed).</summary>
    public DesktopAgentWindow Add(CharacterAgent agent, PresentationBudget? budget = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (windows.Any(w => ReferenceEquals(w.Agent, agent))) throw new InvalidOperationException($"{agent} is already on the desktop.");
        if (!Host.Agents.Contains(agent)) Host.Add(agent);
        var window = new DesktopAgentWindow(this, new AgentView(agent, budget));
        windows.Add(window);
        window.UpdatePresentation();
        return window;
    }
    /// <summary>Closes the agent's window; <paramref name="unload"/> also unloads (disposes) the agent.</summary>
    public bool Remove(CharacterAgent agent, bool unload = true)
    {
        var window = windows.FirstOrDefault(w => ReferenceEquals(w.Agent, agent));
        if (window == null) return false;
        windows.Remove(window); window.CloseAndRelease();
        if (unload) Host.Unload(agent);
        return true;
    }
    public DesktopAgentWindow? WindowOf(CharacterAgent agent) => windows.FirstOrDefault(w => ReferenceEquals(w.Agent, agent));

    public void Tick() { if (!disposed) Present(Host.Advance()); }
    public void Present(IReadOnlyList<AgentEvent> events)
    {
        if (disposed) return;
        if (DateTime.UtcNow - layoutRead > TimeSpan.FromSeconds(1)) { Layout = DesktopLayout.Current(); layoutRead = DateTime.UtcNow; }
        LastEvents = events;
        foreach (var window in windows.ToArray()) window.UpdatePresentation();
        Ticked?.Invoke(this, events);
    }
    internal void RaisePressed(DesktopAgentMouseEventArgs e) => AgentPressed?.Invoke(this, e);

    /// <summary>Closes every window (the agents stay loaded in the host unless the host is disposed too).</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true; tick?.Dispose(); tick = null;
        foreach (var window in windows) window.CloseAndRelease();
        windows.Clear();
    }
}

/// <summary>The top-level window of one desktop character (see <see cref="DesktopStage"/>).</summary>
public sealed class DesktopAgentWindow : Window
{
    const double Edge = 4;
    readonly DesktopStage stage;
    readonly Canvas space = new();
    IntPtr hwnd;
    Int32Rect placed;
    Point? dragOffset;
    bool closing;

    internal DesktopAgentWindow(DesktopStage stage, AgentView view)
    {
        this.stage = stage; View = view;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
        Topmost = true; ShowInTaskbar = false; ShowActivated = false; Focusable = false; SizeToContent = SizeToContent.Manual;
        Title = view.Agent.Name; Width = 1; Height = 1; Left = -32000; Top = -32000;
        space.Children.Add(view.Root);
        Content = new Canvas { ClipToBounds = true, Children = { space } };
        hwnd = new WindowInteropHelper(this).EnsureHandle();
        // A tool window that is never activated: no taskbar button, not in Alt+Tab, never takes the keyboard focus.
        long ex = (long)Native.GetWindowLongPtr(hwnd, Native.GwlExStyle);
        Native.SetWindowLongPtr(hwnd, Native.GwlExStyle, new IntPtr((ex | Native.WsExToolWindow | Native.WsExNoActivate) & ~Native.WsExAppWindow));
        MouseLeftButtonDown += OnLeftDown; MouseMove += OnMove; MouseLeftButtonUp += OnLeftUp;
        MouseRightButtonDown += (_, e) => Pressed(e, MouseButton.Right);
        Closing += (_, e) => { if (!closing) { e.Cancel = true; } }; // only the stage closes it (Alt+F4 cannot reach a non-activated window anyway)
    }

    public CharacterAgent Agent => View.Agent;
    public AgentView View { get; }
    /// <summary>The desktop logical rectangle the window covers (empty while hidden).</summary>
    public Rect Shown { get; private set; } = Rect.Empty;
    /// <summary>The physical pixel rectangle of the window (empty while hidden).</summary>
    public Int32Rect Placement => Shown.IsEmpty ? Int32Rect.Empty : placed;
    public IntPtr Handle => hwnd;

    /// <summary>Redraws and moves the window over the character image and balloon; hides it when nothing is shown.</summary>
    internal void UpdatePresentation()
    {
        if (closing) return;
        var layout = stage.Layout;
        var frame = Agent.CurrentFrame;
        var centre = new Point(frame.Position.X + frame.Width * frame.Scale / 2, frame.Position.Y + frame.Height * frame.Scale / 2);
        View.Update(layout.MonitorAt(centre).WorkArea);
        var r = View.ImageBounds; r.Union(View.BalloonBounds);
        if (r.IsEmpty) { if (IsVisible) Hide(); Shown = Rect.Empty; return; }
        r.Inflate(Edge, Edge);
        var physical = layout.ToPhysical(r);
        var logical = new Rect(physical.X / layout.PrimaryScale, physical.Y / layout.PrimaryScale, physical.Width / layout.PrimaryScale, physical.Height / layout.PrimaryScale);
        if (!IsVisible) Show();
        if (!physical.Equals(placed))
        {
            placed = physical;
            Native.SetWindowPos(hwnd, Native.HwndTopmost, physical.X, physical.Y, physical.Width, physical.Height, Native.SwpNoActivate | Native.SwpNoOwnerZOrder);
        }
        // The window's own scale is applied by WPF; scale the logical content to the primary-scale space and move it to the window origin.
        double k = layout.ContentScale(VisualTreeHelper.GetDpi(this).DpiScaleX);
        space.RenderTransform = new MatrixTransform(k, 0, 0, k, -logical.X * k, -logical.Y * k);
        Shown = logical;
    }

    void Pressed(MouseButtonEventArgs e, MouseButton button)
    {
        var p = e.GetPosition(space);
        if (!View.HitTest(p)) return;
        stage.RaisePressed(new(Agent, button, p, e.ClickCount));
        e.Handled = true;
    }
    void OnLeftDown(object sender, MouseButtonEventArgs e)
    {
        var p = e.GetPosition(space);
        if (!View.HitTest(p)) return;
        stage.RaisePressed(new(Agent, MouseButton.Left, p, e.ClickCount));
        if (stage.AllowDrag) { dragOffset = new(p.X - Agent.Position.X, p.Y - Agent.Position.Y); CaptureMouse(); }
        e.Handled = true;
    }
    void OnMove(object sender, MouseEventArgs e)
    {
        if (dragOffset is not { } offset || e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(space);
        Agent.SetPosition(p.X - offset.X, p.Y - offset.Y);
        UpdatePresentation();
    }
    void OnLeftUp(object sender, MouseButtonEventArgs e) { dragOffset = null; ReleaseMouseCapture(); }

    internal void CloseAndRelease()
    {
        if (closing) return;
        closing = true;
        space.Children.Clear();
        View.Dispose();
        Close();
    }
}
