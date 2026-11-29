using CharacterRuntime.Core;
using CharacterRuntime.Tests;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

// The test renderer reads render batches, which are framework types (BL0006); only stable members are used.
#pragma warning disable BL0006

namespace CharacterRuntime.Blazor.Tests;

/// <summary>The stage's pointer handlers are registered Blazor event handlers (not literal <c>@onpointer…</c> attributes) and deliver
/// stage coordinates and the agent under the pointer to the component's callbacks.</summary>
public sealed class AgentStageEventTests
{
    sealed class NoServices : IServiceProvider { public object? GetService(Type serviceType) => null; }

    /// <summary>A renderer that keeps the attribute frames of the last render batch.</summary>
    sealed class CapturingRenderer() : Renderer(new NoServices(), NullLoggerFactory.Instance)
    {
        public List<RenderTreeFrame> Attributes { get; } = [];
        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();
        public Task<int> Render(IComponent component, ParameterView parameters)
            => Dispatcher.InvokeAsync(async () => { int id = AssignRootComponentId(component); await RenderRootComponentAsync(id, parameters); return id; });
        public Task Dispatch(ulong handler, EventArgs args) => Dispatcher.InvokeAsync(() => DispatchEventAsync(handler, null, args));
        protected override void HandleException(Exception exception) => throw exception;
        protected override Task UpdateDisplayAsync(in RenderBatch batch)
        {
            for (int i = 0; i < batch.ReferenceFrames.Count; i++)
                if (batch.ReferenceFrames.Array[i].FrameType == RenderTreeFrameType.Attribute) Attributes.Add(batch.ReferenceFrames.Array[i]);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task PointerHandlersAreRegisteredEventsThatReachTheCallbacks()
    {
        var host = new BlazorAgentHost(new RecordingBridge(), clock: new ManualClock());
        var agent = host.Load(RuntimeCharacter.Bytes(), "Runtime.acs", new AgentOptions
        {
            InitialVisibility = AgentVisibility.Visible, Idle = new(Enabled: false), InitialPosition = new(100, 50),
        });
        agent.Play("Greet"); host.Tick();
        var received = new List<(string Kind, AgentStagePointerEventArgs Args)>();
        var stage = new AgentStage();
        using var renderer = new CapturingRenderer();
        await renderer.Render(stage, ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(AgentStage.Host)] = host,
            [nameof(AgentStage.OnPointerDown)] = EventCallback.Factory.Create<AgentStagePointerEventArgs>(this, e => received.Add(("down", e))),
            [nameof(AgentStage.OnPointerMove)] = EventCallback.Factory.Create<AgentStagePointerEventArgs>(this, e => received.Add(("move", e))),
            [nameof(AgentStage.OnPointerUp)] = EventCallback.Factory.Create<AgentStagePointerEventArgs>(this, e => received.Add(("up", e))),
        }));

        Assert.DoesNotContain(renderer.Attributes, a => a.AttributeName.StartsWith('@'));
        ulong Handler(string name) => Assert.Single(renderer.Attributes, a => a.AttributeName == name).AttributeEventHandlerId;
        ulong down = Handler("onpointerdown"), move = Handler("onpointermove"), up = Handler("onpointerup");
        Assert.All(new[] { down, move, up }, id => Assert.NotEqual(0UL, id));

        await renderer.Dispatch(down, new PointerEventArgs { OffsetX = 101, OffsetY = 51, Button = 0 });
        await renderer.Dispatch(move, new PointerEventArgs { OffsetX = 99, OffsetY = 49, Button = -1 });
        await renderer.Dispatch(up, new PointerEventArgs { OffsetX = 101, OffsetY = 51, Button = 2 });
        Assert.Equal(["down", "move", "up"], received.Select(r => r.Kind));
        Assert.Equal((101.0, 51.0, 0L), (received[0].Args.X, received[0].Args.Y, received[0].Args.Button));
        Assert.Same(agent, received[0].Args.Agent);  // a visible pixel of the character
        Assert.Null(received[1].Args.Agent);         // outside the character
        Assert.Equal(2, received[2].Args.Button);
        await host.DisposeAsync();
    }
}
