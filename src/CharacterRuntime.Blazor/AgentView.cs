using System.Diagnostics;
using System.Globalization;
using System.Text;
using CharacterRuntime.Core;

namespace CharacterRuntime.Blazor;

/// <summary>Where a canvas is and how it is shown (CSS pixels inside the stage).</summary>
public readonly record struct CanvasPlacement(double X, double Y, double Width, double Height, bool Visible, bool Pixelated);

/// <summary>Presentation counters of one <see cref="AgentView"/>.</summary>
/// <param name="Draws">Frames copied to the canvas (one transfer each).</param>
/// <param name="Unchanged">Presentations that needed no transfer (same composed frame as the one shown).</param>
public readonly record struct AgentViewStatistics(long Draws, long Unchanged, double LastDrawMs, double MaxDrawMs, PresentationStatistics Frames);

/// <summary>
/// The browser presentation of one agent on an <see cref="AgentStage"/>: a &lt;canvas&gt; holding the current frame (bounded
/// <see cref="FramePresenter{TFrame}"/> cache of <see cref="CanvasFrame"/>s; a frame is transferred only when the composed frame changes) and
/// the balloon model the stage renders as HTML. The WPF counterpart is <c>CharacterRuntime.Wpf.AgentView</c>.
/// </summary>
public sealed class AgentView : IDisposable
{
    static int nextCanvas;
    readonly AgentPresenter<CanvasFrame> presenter;
    AgentFrame shownFrame;
    bool hasShownFrame;
    CanvasPlacement? placed;
    long draws, unchanged;
    double lastDrawMs, maxDrawMs;
    bool disposed;

    internal AgentView(CharacterAgent agent, PresentationBudget? budget)
    {
        Agent = agent;
        presenter = new(agent, CanvasFrame.From, budget);
        CanvasId = "agent-canvas-" + Interlocked.Increment(ref nextCanvas).ToString(CultureInfo.InvariantCulture);
    }
    public CharacterAgent Agent { get; }
    /// <summary>The id of this view's &lt;canvas&gt; element.</summary>
    public string CanvasId { get; }
    internal string BalloonKey => CanvasId + "-balloon";
    /// <summary>True once the canvas element was bound by the bridge.</summary>
    public bool IsAttached { get; private set; }
    /// <summary>The frame on the canvas (null before the first frame).</summary>
    public CanvasFrame? Shown { get; private set; }
    public CanvasPlacement? Placement => placed;
    /// <summary>The balloon as the stage renders it (null when no balloon is shown).</summary>
    public BalloonPresentation? Balloon { get; private set; }
    /// <summary>The last presentation problem (null when the frame was presented).</summary>
    public string? Problem => presenter.Problem;
    public AgentViewStatistics Statistics => new(draws, unchanged, Math.Round(lastDrawMs, 3), Math.Round(maxDrawMs, 3), presenter.Frames.Statistics);

    /// <summary>The character image's rectangle in stage coordinates (null when nothing is shown).</summary>
    public (double X, double Y, double Width, double Height)? ImageBounds => placed is { Visible: true } p ? (p.X, p.Y, p.Width, p.Height) : null;

    /// <summary>Whether a stage point is on a visible (alpha &gt; 0) pixel of the shown frame.</summary>
    public bool HitTest(double x, double y)
    {
        if (placed is not { Visible: true } p || Shown is not { } frame || p.Width <= 0 || p.Height <= 0) return false;
        double fx = (x - p.X) / p.Width * frame.Width, fy = (y - p.Y) / p.Height * frame.Height;
        if (fx < 0 || fy < 0 || fx >= frame.Width || fy >= frame.Height) return false;
        return frame.IsOpaqueAt((int)fx, (int)fy);
    }

    /// <summary>Forgets the canvas binding (the element was re-created or removed); the next presentation binds and redraws.</summary>
    internal void Detach(IBrowserBridge bridge)
    {
        if (IsAttached) bridge.DetachCanvas(CanvasId);
        IsAttached = false; placed = null; hasShownFrame = false; Shown = null;
    }

    /// <summary>Presents the agent's current frame and balloon. Returns true when the stage must re-render (the balloon changed).</summary>
    internal bool Present(IBrowserBridge bridge, double stageWidth, double stageHeight)
    {
        if (disposed) return false;
        if (!IsAttached) { IsAttached = bridge.AttachCanvas(CanvasId); if (!IsAttached) return false; }
        var frame = Agent.CurrentFrame;
        if (!hasShownFrame || frame != shownFrame || Shown == null && frame.HasImage)
        {
            var next = presenter.Present(frame);
            if (next != null && !ReferenceEquals(next, Shown))
            {
                long start = Stopwatch.GetTimestamp();
                if (bridge.DrawFrame(CanvasId, next.Width, next.Height, next.Pixels)) { Shown = next; draws++; }
                lastDrawMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds; if (lastDrawMs > maxDrawMs) maxDrawMs = lastDrawMs;
            }
            else if (next != null) unchanged++;
            if (next == null && frame.HasImage) Shown = null; // a frame that cannot be composed: nothing is shown (Problem says why)
            shownFrame = frame; hasShownFrame = true;
        }
        else unchanged++;
        // Whole-number scales stay pixel-exact (as in WPF); other scales are filtered by the browser.
        var placement = new CanvasPlacement(frame.Position.X, frame.Position.Y, frame.Width * frame.Scale, frame.Height * frame.Scale,
            frame.HasImage && Shown != null, frame.Scale == Math.Round(frame.Scale));
        if (placed != placement) { bridge.PlaceCanvas(CanvasId, placement.X, placement.Y, placement.Width, placement.Height, placement.Visible, placement.Pixelated); placed = placement; }
        var balloon = BalloonPresentation.From(Agent.Balloon, frame, stageWidth, stageHeight);
        if (balloon == Balloon) return false;
        Balloon = balloon;
        return true;
    }
    public void Dispose() { if (disposed) return; disposed = true; presenter.Dispose(); }
}

/// <summary>
/// The word balloon as HTML: computed in C# from the runtime's <see cref="BalloonState"/> (text, revealed lines, colors, font, anchor) and
/// rendered by <see cref="AgentStage"/>. Placed above the character's top centre; below the character when there is no room above; kept
/// inside the stage horizontally using an estimated text width (the browser measures the final size).
/// </summary>
public sealed record BalloonPresentation(long RequestId, BalloonKind Kind, string Text, double CenterX, double Top, bool Below, double TailOffset,
    string Foreground, string Background, string Border, string FontFamily, double FontSize, int FontWeight)
{
    public const double Gap = 12;
    /// <summary>The CSS of the balloon box.</summary>
    public string Style => string.Create(CultureInfo.InvariantCulture,
        $"left:{CenterX:0.##}px;top:{Top:0.##}px;transform:translate(-50%,{(Below ? "0" : "-100%")});color:{Foreground};background:{Background};border-color:{Border};font-family:{FontFamily};font-size:{FontSize:0.##}px;font-weight:{FontWeight};border-radius:{(Kind == BalloonKind.Thought ? 16 : 6)}px");

    /// <summary>The balloon to render, or null when none is visible.</summary>
    public static BalloonPresentation? From(BalloonState state, AgentFrame frame, double stageWidth, double stageHeight)
    {
        if (!state.Visible || !frame.Visible) return null;
        var s = state.Style;
        double fontSize = Math.Clamp(Math.Abs(s.FontHeight), 6, 72);
        var lines = state.VisibleLines.Count > 0 ? state.VisibleLines : [""];
        double height = lines.Count * fontSize * 1.25 + 12, width = lines.Max(l => l.Length) * fontSize * 0.55 + 18;
        bool below = state.Anchor.Y - Gap - height < 0;
        double top = below ? frame.Position.Y + frame.Height * frame.Scale + Gap : state.Anchor.Y - Gap;
        double center = state.Anchor.X;
        if (stageWidth > 0) center = width >= stageWidth ? stageWidth / 2 : Math.Clamp(center, width / 2, stageWidth - width / 2);
        return new(state.RequestId, state.Kind, string.Join("\n", lines), Math.Round(center, 2), Math.Round(top, 2), below, Math.Round(state.Anchor.X - center, 2),
            Color(s.ForeColor), Color(s.BackColor), Color(s.BorderColor), Font(s.FontName), fontSize, Math.Clamp((int)s.FontWeight, 1, 999));
    }
    /// <summary>A Windows COLORREF (0x00BBGGRR) as CSS.</summary>
    public static string Color(uint colorRef) => $"#{(byte)colorRef:x2}{(byte)(colorRef >> 8):x2}{(byte)(colorRef >> 16):x2}";
    /// <summary>The character's font name as a CSS font list (characters that could escape the declaration are removed).</summary>
    public static string Font(string name)
    {
        var clean = new StringBuilder();
        foreach (char c in name ?? "") if (char.IsLetterOrDigit(c) || c is ' ' or '-' or '_') clean.Append(c);
        string n = clean.ToString().Trim();
        return n.Length == 0 ? "Tahoma, sans-serif" : $"'{n}', Tahoma, sans-serif";
    }
}
