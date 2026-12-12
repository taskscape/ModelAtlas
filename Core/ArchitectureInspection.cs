namespace ModelAtlas.Core;

// Inspect documentation quality separately from graph integrity so incomplete models remain editable.
public static class ArchitectureInspection
{
    public static IEnumerable<string> Find(IEnumerable<Element> objects, IEnumerable<Edge> edges, IEnumerable<Diagram> views)
    {
        var model = objects.ToDictionary(o => o.Id);
        var diagrams = views.ToArray();
        foreach (var item in model.Values.OrderBy(o => o.Name, StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(item.Summary) && string.IsNullOrWhiteSpace(item.Description))
                yield return $"{item.Name} has no documented responsibility.";
            if (item.Type == "System" && !item.External && !diagrams.Any(d => d.Level == "Context" &&
                (d.Focus == item.Id || d.Focus == null && d.Places.Any(p => p.Object == item.Id))))
                yield return $"{item.Name} has no system context view in this selection.";
        }
        foreach (var edge in edges.OrderBy(e => e.Name, StringComparer.Ordinal))
        {
            if (edge.Name.Equals("Uses", StringComparison.OrdinalIgnoreCase) || edge.Name == "Unlabeled relationship")
                yield return $"Describe why {Name(edge.From)} connects to {Name(edge.To)}.";
            if (edge.Tech.Length == 0 && (Detailed(edge.From) || Detailed(edge.To)))
                yield return $"{edge.Name} between {Name(edge.From)} and {Name(edge.To)} has no recorded technology.";
        }
        string Name(string id) => model.GetValueOrDefault(id)?.Name ?? id;
        bool Detailed(string id) => model.GetValueOrDefault(id)?.Type is "App" or "Store" or "Component";
    }
}
