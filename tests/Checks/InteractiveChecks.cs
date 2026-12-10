using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Logging;
using ModelAtlas.Components;
using ModelAtlas.Core;

#pragma warning disable BL0006 // Inspect the test renderer's public render-tree frames to dispatch actual Blazor events.

internal sealed class InteractiveChecks(IServiceProvider services, ILoggerFactory logger) : Renderer(services, logger)
{
    public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();

    protected override Task UpdateDisplayAsync(in RenderBatch batch) => Task.CompletedTask;
    protected override void HandleException(Exception error) => throw new InvalidOperationException("Blazor component failed.", error);
    public Task<List<object>> Tags(Graph graph, string diagramId, string[] actions) => Dispatcher.InvokeAsync(async () =>
    {
        var diagram = graph.Diagrams.Find(diagramId);
        var state = new TagPerspective();
        var tags = graph.Taxonomy.Where(t=>t.Kind=="Tag").ToArray();
        state.Reconcile(tags);
        var root = AssignRootComponentId(InstantiateComponent(typeof(TagBar)));
        await RenderRootComponentAsync(root,ParameterView.FromDictionary(new Dictionary<string,object?> { ["State"]=state, ["Tags"]=tags }));
        var objects = graph.Objects.ToDictionary(o=>o.Id);
        var lines = DiagramDrawing.Edges(graph,diagram);
        var results = new List<object>();
        foreach (var action in actions)
        {
            var frames = GetCurrentRenderTreeFrames(root);
            ulong handler = 0;
            for (int i=0;i<frames.Count;i++)
            {
                var frame = frames.Array[i];
                if (frame.FrameType!=RenderTreeFrameType.Element || frame.ElementName!="button") continue;
                var subtree=frames.Array.Skip(i+1).Take(frame.ElementSubtreeLength-1).ToArray();
                var label=subtree.FirstOrDefault(f=>f.FrameType==RenderTreeFrameType.Attribute && f.AttributeName=="aria-label").AttributeValue?.ToString()
                    ?? string.Concat(subtree.Where(f=>f.FrameType==RenderTreeFrameType.Text).Select(f=>f.TextContent));
                if (action!=label) continue;
                handler=subtree.Single(f=>f.FrameType==RenderTreeFrameType.Attribute && f.AttributeName=="onclick").AttributeEventHandlerId;
                break;
            }
            if (handler==0) throw new InvalidOperationException("Tag control unavailable: "+action);
            await DispatchEventAsync(handler,null,new MouseEventArgs());
            var view=state.Apply(diagram,lines,objects);
            results.Add(new { places=view.Places.Select(p=>p.Object).ToArray(), edges=view.Edges.Select(e=>e.Edge.Id).ToArray(), neighbors=view.Neighbors, pins=state.Pinned.ToArray() });
        }
        return results;
    });

    public Task<IEnumerable<object>> Play(Graph graph, string flow, string[] actions) => Dispatcher.InvokeAsync(async () =>
    {
        var component = InstantiateComponent(typeof(FlowPlayer));
        int root = AssignRootComponentId(component);
        string diagram = "", active = "";
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object?> { ["G"] = graph, ["Flow"] = graph.Flows.Find(flow), ["Change"] = EventCallback.Factory.Create<(string Diagram, string Active)>(this, entry =>
        {
            diagram = entry.Diagram;
            active = entry.Active;
        }) });
        await RenderRootComponentAsync(root, parameters);
        var results = new List<object>();
        void Record()
        {
            var frames = GetCurrentRenderTreeFrames(root);
            results.Add(new { active, diagram, text = string.Join(" ", frames.Array.Take(frames.Count).Where(f => f.FrameType == RenderTreeFrameType.Text).Select(f => f.TextContent)) });
        }

        Record();
        foreach (var action in actions)
        {
            var frames = GetCurrentRenderTreeFrames(root);
            ulong target = 0;
            for (var i = 0; i < frames.Count; i++)
            {
                var element = frames.Array[i];
                if (element.FrameType != RenderTreeFrameType.Element || element.ElementName != "button")
                    continue;
                var subtree = frames.Array.Skip(i + 1).Take(element.ElementSubtreeLength - 1).ToArray();
                var label = string.Concat(subtree.Where(f => f.FrameType == RenderTreeFrameType.Text).Select(f => f.TextContent));
                if (label != action)
                    continue;
                var handler = subtree.Single(f => f.FrameType == RenderTreeFrameType.Attribute && f.AttributeName == "onclick");
                target = handler.AttributeEventHandlerId;
                break;
            }

            if (target == 0)
                throw new InvalidOperationException("Action unavailable: " + action);
            await DispatchEventAsync(target, null, new MouseEventArgs());
            Record();
        }

        return (IEnumerable<object>)results;
    });
}
