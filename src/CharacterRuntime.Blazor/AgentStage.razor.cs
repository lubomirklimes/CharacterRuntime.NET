using System.Globalization;
using CharacterRuntime.Core;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace CharacterRuntime.Blazor;

/// <summary>A pointer event on an <see cref="AgentStage"/>: the stage point (CSS pixels) and the agent whose visible pixel is there.</summary>
public sealed record AgentStagePointerEventArgs(double X, double Y, long Button, CharacterAgent? Agent, PointerEventArgs Pointer);

/// <summary>
/// The reusable browser surface that presents the agents of a <see cref="BlazorAgentHost"/> (the counterpart of
/// <c>CharacterRuntime.Wpf.AgentStage</c>): transparent character pixels at their logical position and scale (logical units = CSS pixels),
/// runtime visibility, the mouth overlay during speech and the speech/thought balloon. Logical behavior stays in the runtime: the host
/// advances it once per animation frame and the stage draws what the agents report.
/// </summary>
public sealed partial class AgentStage : ComponentBase, IDisposable
{
    BlazorAgentHost? attached;
    bool refreshQueued;

    [Parameter, EditorRequired] public BlazorAgentHost Host { get; set; } = default!;
    /// <summary>Stage width in CSS pixels (the balloon is kept inside it).</summary>
    [Parameter] public double Width { get; set; } = 640;
    [Parameter] public double Height { get; set; } = 480;
    [Parameter] public string? Class { get; set; }
    [Parameter] public string? Style { get; set; }
    [Parameter] public EventCallback<AgentStagePointerEventArgs> OnPointerDown { get; set; }
    [Parameter] public EventCallback<AgentStagePointerEventArgs> OnPointerMove { get; set; }
    [Parameter] public EventCallback<AgentStagePointerEventArgs> OnPointerUp { get; set; }

    protected override void OnParametersSet()
    {
        ArgumentNullException.ThrowIfNull(Host);
        if (!ReferenceEquals(attached, Host)) { attached?.Detach(this); Host.Attach(this); attached = Host; }
    }
    protected override void OnAfterRender(bool firstRender)
    {
        refreshQueued = false;
        // New canvases exist now: bind and draw them at once instead of waiting for the next frame.
        attached?.Present();
    }
    /// <summary>Re-renders the stage (agents added or removed, a balloon changed). Coalesced to one render.</summary>
    internal void Refresh()
    {
        if (refreshQueued) return;
        refreshQueued = true;
        _ = InvokeAsync(StateHasChanged);
    }
    Task Down(PointerEventArgs e) => Raise(OnPointerDown, e);
    Task Move(PointerEventArgs e) => OnPointerMove.HasDelegate ? Raise(OnPointerMove, e) : Task.CompletedTask;
    Task Up(PointerEventArgs e) => Raise(OnPointerUp, e);
    Task Raise(EventCallback<AgentStagePointerEventArgs> callback, PointerEventArgs e)
        => callback.HasDelegate ? callback.InvokeAsync(new(e.OffsetX, e.OffsetY, e.Button, Host.AgentAt(e.OffsetX, e.OffsetY), e)) : Task.CompletedTask;
    static string Css(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
    public void Dispose() { attached?.Detach(this); attached = null; }
}
