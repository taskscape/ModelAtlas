namespace ModelAtlas.Core;

public static class DecisionTargets
{
    // Step IDs are local to a flow. Qualify them so a copied step cannot redirect an existing citation.
    public static string StepId(Flow flow, Step step) =>
        $"step/{Uri.EscapeDataString(flow.Id)}/{Uri.EscapeDataString(step.Id)}";

    public static IEnumerable<Item> Options(Graph graph, Landscape land)
    {
        static Item Option(string id, string name) => new() { Id = id, Name = name };
        var objects = graph.Objects.ToDictionary(o => o.Id);
        var domains = graph.Domains.ToDictionary(d => d.Id);
        var diagrams = graph.Diagrams.ToDictionary(d => d.Id);
        foreach (var o in graph.Objects)
            yield return Option(o.Id, $"{SystemBrief.C4Type(o)} · {o.Name} · {objects.GetValueOrDefault(o.Parent)?.Name ?? domains[o.Domain].Name}");
        foreach (var e in graph.Connections)
            yield return Option(e.Id, $"Relationship · {e.Name} · {objects[e.From].Name} → {objects[e.To].Name}");
        foreach (var d in graph.Diagrams)
            yield return Option(d.Id, $"{Rules.DiagramLabel(d.Level)} diagram · {d.Name}");
        foreach (var f in graph.Flows)
        {
            yield return Option(f.Id, $"Flow · {f.Name} · {diagrams[f.Diagram].Name}");
            foreach (var s in f.Steps)
                yield return Option(StepId(f, s), $"Step · {s.Name} · {f.Name}");
        }
        foreach (var d in graph.Decisions) yield return Option(d.Id, $"Decision · {d.Name}");
        foreach (var d in land.Drafts) yield return Option(d.Id, $"Draft · {d.Name}");
    }
}
