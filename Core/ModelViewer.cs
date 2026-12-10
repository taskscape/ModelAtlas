namespace ModelAtlas.Core;

public sealed record ViewerRoute(string From, string To, Edge[] Connections)
{
    public Edge Representative => Connections[0];
    public bool Direct(Edge edge) => From == edge.From && To == edge.To;
}

public sealed class ModelViewer
{
    public Diagram Diagram { get; } = new() { Id = "model-viewer", Name = "Model viewer" };
    public List<Element> Path { get; } = [];
    public Dictionary<string, ViewerRoute> Routes { get; } = [];
    public HashSet<string> Expandable { get; }
    public string Focus => Path.LastOrDefault()?.Id ?? "";

    public ModelViewer(Graph graph, string? focus, bool allLevels)
    {
        var objects = graph.Objects.ToDictionary(o => o.Id);
        var children = graph.Objects.ToLookup(o => o.Parent);
        var visible = new HashSet<string>();
        var candidates = children[""].Select(o => o.Id).ToHashSet();
        Expandable = graph.Objects.Select(o => o.Parent).Where(id => id != "").ToHashSet();
        if (!allLevels && focus != null && objects.TryGetValue(focus, out var selected))
        {
            for (var o = selected; o != null; o = objects.GetValueOrDefault(o.Parent))
                Path.Insert(0,o);
            foreach (var ancestor in Path) candidates.UnionWith(children[ancestor.Id].Select(o => o.Id));
            visible.Add(selected.Id);
            visible.UnionWith(children[selected.Id].Select(o => o.Id));
        }
        else visible.UnionWith(allLevels ? objects.Keys.AsEnumerable() : candidates);

        var projected = new Dictionary<string,string>();
        var inScope = new HashSet<string>();
        var focusId = Focus;
        if (focusId != "")
        {
            var pending = new Stack<string>();
            pending.Push(focusId);
            while (pending.TryPop(out var id))
                if (inScope.Add(id))
                    foreach (var child in children[id]) pending.Push(child.Id);
        }
        foreach (var o in graph.Objects)
        {
            var nearest = o;
            while (!allLevels && !candidates.Contains(nearest.Id) && objects.TryGetValue(nearest.Parent,out var parent))
                nearest = parent;
            projected[o.Id] = nearest.Id;
            if (focusId == "") inScope.Add(o.Id);
        }
        var groups = new Dictionary<(string From,string To,string Direction),List<Edge>>();
        foreach (var edge in graph.Connections)
        {
            if (!inScope.Contains(edge.From) && !inScope.Contains(edge.To)) continue;
            var from = projected[edge.From];
            var to = projected[edge.To];
            if (from == to && (edge.From != from || edge.To != to)) continue;
            visible.Add(from);
            visible.Add(to);
            var pair = (from,to,edge.Direction);
            if (!groups.TryGetValue(pair,out var members)) groups[pair] = members = [];
            members.Add(edge);
        }
        foreach (var (pair,members) in groups)
        {
            var sorted = members.OrderByDescending(e => e.From == pair.From && e.To == pair.To)
                .ThenBy(e => e.Name,StringComparer.OrdinalIgnoreCase).ThenBy(e => e.Id,StringComparer.Ordinal).ToArray();
            var route = new ViewerRoute(pair.From,pair.To,sorted);
            Routes[route.Representative.Id] = route;
            Diagram.Edges.Add(route.Representative.Id);
        }
        var ordered = graph.Objects.Where(o => visible.Contains(o.Id)).OrderBy(o => o.Id==Focus ? 0 : inScope.Contains(o.Id) ? 1 : 2)
            .ThenBy(o => o.Name,StringComparer.OrdinalIgnoreCase).ThenBy(o => o.Id,StringComparer.Ordinal);
        var columns = Math.Clamp((int)Math.Ceiling(Math.Sqrt(visible.Count)),1,8);
        Diagram.Places = ordered.Select((o,i) => new Place(o.Id,38+255*(i%columns),54+125*(i/columns))).ToList();
    }
}
