using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using CharacterRuntime.Core;

namespace CharacterRuntime.Wpf;

/// <summary>The WPF presentation of one agent on an <see cref="AgentStage"/> or a <see cref="DesktopStage"/> window: an <see cref="Image"/>
/// of the current frame (bounded <see cref="FramePresenter{TFrame}"/> cache) and a balloon drawn from <see cref="CharacterAgent.Balloon"/>.</summary>
public sealed class AgentView : IDisposable
{
    readonly AgentPresenter<BitmapSource> presenter;
    readonly Image image = new() { Stretch = Stretch.Fill };
    readonly Border balloon = new() { BorderThickness = new(1), Padding = new(8, 5, 8, 5), Visibility = Visibility.Collapsed, SnapsToDevicePixels = true };
    readonly TextBlock text = new() { TextWrapping = TextWrapping.NoWrap };
    readonly Polygon tail = new() { StrokeThickness = 1, Visibility = Visibility.Collapsed };
    readonly Canvas thought = new() { Visibility = Visibility.Collapsed };
    BalloonState? shownBalloon;
    AgentFrame shownFrame;

    internal AgentView(CharacterAgent agent, PresentationBudget? budget)
    {
        Agent = agent;
        presenter = new(agent, RgbaFrames.ToBitmapSource, budget);
        balloon.Child = text;
        Root.Children.Add(image); Root.Children.Add(tail); Root.Children.Add(thought); Root.Children.Add(balloon);
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
    }
    public CharacterAgent Agent { get; }
    /// <summary>The element added to the surface (image and balloon).</summary>
    public Canvas Root { get; } = new();
    public Image Image => image;
    public Border Balloon => balloon;
    /// <summary>The last presentation problem (null when the frame was presented).</summary>
    public string? Problem => presenter.Problem;
    public PresentationStatistics Statistics => presenter.Frames.Statistics;
    /// <summary>The character image's rectangle in surface coordinates (empty when nothing is shown).</summary>
    public Rect ImageBounds => image.Visibility == Visibility.Visible && image.Width > 0 ? new(Canvas.GetLeft(image), Canvas.GetTop(image), image.Width, image.Height) : Rect.Empty;
    /// <summary>The balloon's rectangle in surface coordinates (empty when no balloon is shown).</summary>
    public Rect BalloonBounds => balloon.Visibility == Visibility.Visible ? new(Canvas.GetLeft(balloon), Canvas.GetTop(balloon), balloon.DesiredSize.Width, balloon.DesiredSize.Height) : Rect.Empty;

    /// <summary>Whether a surface point is on a visible (alpha &gt; 0) pixel of the shown frame.</summary>
    public bool HitTest(Point surfacePoint)
    {
        if (image is not { Source: BitmapSource bitmap, Visibility: Visibility.Visible } || image.Width <= 0 || image.Height <= 0) return false;
        double x = surfacePoint.X - Canvas.GetLeft(image), y = surfacePoint.Y - Canvas.GetTop(image);
        if (x < 0 || y < 0 || x >= image.Width || y >= image.Height) return false;
        int px = Math.Clamp((int)(x * bitmap.PixelWidth / image.Width), 0, bitmap.PixelWidth - 1), py = Math.Clamp((int)(y * bitmap.PixelHeight / image.Height), 0, bitmap.PixelHeight - 1);
        var pixel = new byte[4];
        try { new FormatConvertedBitmap(new CroppedBitmap(bitmap, new(px, py, 1, 1)), PixelFormats.Bgra32, null, 0).CopyPixels(pixel, 4, 0); }
        catch (ArgumentException) { return true; }
        return pixel[3] > 0;
    }

    /// <summary>Redraws the current frame and balloon; the balloon is kept inside <paramref name="area"/> (surface coordinates).</summary>
    internal void Update(Rect area)
    {
        var frame = Agent.CurrentFrame;
        if (frame != shownFrame || image.Source == null && frame.HasImage)
        {
            image.Source = presenter.Present(frame);
            image.Visibility = frame.HasImage && image.Source != null ? Visibility.Visible : Visibility.Hidden;
            // Whole-number scales stay pixel-exact; other scales are filtered.
            RenderOptions.SetBitmapScalingMode(image, frame.Scale == Math.Round(frame.Scale) ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
            shownFrame = frame;
        }
        image.Width = frame.Width * frame.Scale; image.Height = frame.Height * frame.Scale;
        Canvas.SetLeft(image, frame.Position.X); Canvas.SetTop(image, frame.Position.Y);
        UpdateBalloon(Agent.Balloon, frame, area);
    }

    void UpdateBalloon(BalloonState state, AgentFrame frame, Rect area)
    {
        if (!state.Visible || !frame.Visible) { balloon.Visibility = tail.Visibility = thought.Visibility = Visibility.Collapsed; shownBalloon = null; return; }
        if (!ReferenceEquals(state, shownBalloon))
        {
            var s = state.Style;
            balloon.Background = Brush(s.BackColor); balloon.BorderBrush = Brush(s.BorderColor); text.Foreground = Brush(s.ForeColor);
            tail.Fill = balloon.Background; tail.Stroke = balloon.BorderBrush;
            text.FontFamily = new FontFamily(s.FontName); text.FontSize = Math.Clamp(Math.Abs(s.FontHeight), 6, 72);
            text.FontWeight = FontWeight.FromOpenTypeWeight(Math.Clamp((int)s.FontWeight, 1, 999));
            text.Text = string.Join("\n", state.VisibleLines);
            balloon.CornerRadius = new(state.Kind == BalloonKind.Thought ? 16 : 6);
            balloon.Visibility = Visibility.Visible; shownBalloon = state;
        }
        balloon.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = balloon.DesiredSize; const double gap = 12;
        bool bounded = area.Width > 0 && area.Height > 0;
        double minX = bounded ? area.Left : 0, maxX = bounded ? area.Right : double.MaxValue, minY = bounded ? area.Top : 0;
        double top = state.Anchor.Y - size.Height - gap;
        bool below = top < minY;
        if (below) top = frame.Position.Y + frame.Height * frame.Scale + gap;
        double left = Math.Max(minX, Math.Min(state.Anchor.X - size.Width / 2, maxX - size.Width));
        Canvas.SetLeft(balloon, left); Canvas.SetTop(balloon, top);
        double tipY = below ? frame.Position.Y + frame.Height * frame.Scale : state.Anchor.Y, baseY = below ? top + 1 : top + size.Height - 1;
        double baseX = Math.Clamp(state.Anchor.X, left + 10, left + Math.Max(10, size.Width - 10));
        if (state.Kind == BalloonKind.Speech)
        {
            thought.Visibility = Visibility.Collapsed; tail.Visibility = Visibility.Visible;
            tail.Points = [new(baseX - 6, baseY), new(baseX + 6, baseY), new(state.Anchor.X, tipY)];
        }
        else
        {
            tail.Visibility = Visibility.Collapsed; thought.Visibility = Visibility.Visible; thought.Children.Clear();
            for (int i = 0; i < 3; i++)
            {
                double k = (i + 1) / 4.0, d = 8 - i * 2;
                var dot = new Ellipse { Width = d, Height = d, Fill = balloon.Background, Stroke = balloon.BorderBrush, StrokeThickness = 1 };
                Canvas.SetLeft(dot, baseX + (state.Anchor.X - baseX) * k - d / 2); Canvas.SetTop(dot, baseY + (tipY - baseY) * k - d / 2);
                thought.Children.Add(dot);
            }
        }
    }
    static SolidColorBrush Brush(uint colorRef)
    {
        var b = new SolidColorBrush(Color.FromRgb((byte)colorRef, (byte)(colorRef >> 8), (byte)(colorRef >> 16))); b.Freeze(); return b;
    }
    public void Dispose() => presenter.Dispose();
}
