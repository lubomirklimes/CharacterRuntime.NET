using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CharacterPlayer.Wpf.ViewModels;
using CharacterRuntime.Wpf;

namespace CharacterPlayer.Wpf.Controls;

/// <summary>
/// Hosts the embedded <see cref="AgentStage"/> and turns mouse input into public API calls on the selected character: clicking a character
/// selects it, dragging it places it immediately (<c>SetPosition</c>, not a movement request), clicking empty stage walks the selected
/// character there (<c>MoveTo</c>), right-click gestures toward the point (<c>GestureAt</c>). A click on a character is also reported to a
/// running script instance (<c>ReportClick</c>/<c>ReportDoubleClick</c>).
/// </summary>
public sealed class StageHost : ContentControl
{
    MainViewModel? main;
    Point? dragOffset;

    public StageHost() { Focusable = false; HorizontalContentAlignment = HorizontalAlignment.Stretch; VerticalContentAlignment = VerticalAlignment.Stretch; }

    public void Attach(MainViewModel model)
    {
        main = model;
        Content = model.Wpf.Stage;
        model.Wpf.Stage.SizeChanged += (_, e) => model.StageSize = (e.NewSize.Width, e.NewSize.Height);
    }
    AgentStage? Stage => main?.Wpf.Stage;

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (main == null || Stage == null) return;
        var p = e.GetPosition(Stage);
        if (Stage.AgentAt(p) is { } agent)
        {
            main.Selected = main.Characters.FirstOrDefault(c => ReferenceEquals(c.Agent, agent)) ?? main.Selected;
            main.Script.ReportClick(agent, e.ClickCount);      // host input for a running script's character events (Click, DoubleClick)
            dragOffset = new(p.X - agent.Position.X, p.Y - agent.Position.Y);
            CaptureMouse();
        }
        else if (main.Selected is { IsOnDesktop: false }) main.Actions.MoveCentreTo(p.X, p.Y);
        e.Handled = true;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragOffset is not { } offset || e.LeftButton != MouseButtonState.Pressed || main == null || Stage == null) return;
        var p = e.GetPosition(Stage);
        main.Actions.SetPosition(Math.Round(p.X - offset.X), Math.Round(p.Y - offset.Y));
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { base.OnMouseLeftButtonUp(e); dragOffset = null; ReleaseMouseCapture(); }
    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        if (main?.Selected is not { IsOnDesktop: false } || Stage == null) return;
        var p = e.GetPosition(Stage);
        main.Actions.GestureToward(p.X, p.Y); e.Handled = true;
    }
}
