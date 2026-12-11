using System.Text.Json;

namespace ModelAtlas.Core;

// Keep presentation edits available for history and diagram counts without treating them as dependency changes.
public sealed record LayoutEdit(string Description, string? RelationshipId = null);
public sealed record DiagramReview(string Id, string Name, bool Exists, List<string> Changes, List<LayoutEdit> Layout);

public static class DraftReview
{
    // Compare with the branch point so unrelated work in Latest cannot appear as a draft change.
    public static List<DiagramReview> Diagrams(Draft draft) => Diagrams(draft.Base,draft.Model);
    internal static List<DiagramReview> Diagrams(Graph before, Graph after)
    {
        var objects = Changed(before.Objects,after.Objects);
        var connections = ChangedRelationships(before, after);
        var styling = ChangedRelationshipLayouts(before, after);
        var flows = Changed(before.Flows,after.Flows, f=>new { f.Name, f.Diagram, f.Steps, f.Pinned });
        var groups = Changed(before.DiagramGroups,after.DiagramGroups);
        var oldFlowsByDiagram = before.Flows.ToLookup(f=>f.Diagram,f=>f.Id);
        var newFlowsByDiagram = after.Flows.ToLookup(f=>f.Diagram,f=>f.Id);
        var oldViews = before.Diagrams.ToDictionary(d=>d.Id);
        var newViews = after.Diagrams.ToDictionary(d=>d.Id);
        var reviews = new List<DiagramReview>();
        foreach (var id in oldViews.Keys.Union(newViews.Keys))
        {
            var a = oldViews.GetValueOrDefault(id);
            var b = newViews.GetValueOrDefault(id);
            var changes = new List<string>();
            var layout = new List<LayoutEdit>();
            if (a == null || b == null) changes.Add(a == null ? "Diagram added" : "Diagram removed");
            else
            {
                // A change of focus can move the view into a different publication.
                if ((a.Name,a.Parent,a.Level,a.Domain,a.Pinned,a.Focus) != (b.Name,b.Parent,b.Level,b.Domain,b.Pinned,b.Focus))
                    changes.Add("Diagram properties changed");
                if (a.GroupId!=b.GroupId || b.GroupId!=null && groups.ContainsKey(b.GroupId)) changes.Add("Catalog group changed");
                var oldPlaces = a.Places.ToDictionary(p=>p.Object);
                var newPlaces = b.Places.ToDictionary(p=>p.Object);
                foreach (var key in oldPlaces.Keys.Union(newPlaces.Keys))
                {
                    var previous = oldPlaces.GetValueOrDefault(key);
                    var current = newPlaces.GetValueOrDefault(key);
                    if (current == null) changes.Add("Removed from diagram · "+before.Label(key));
                    else if (previous == null) changes.Add("Placed on diagram · "+after.Label(key));
                    else
                    {
                        if (current.X!=previous.X || current.Y!=previous.Y) layout.Add(new("Moved · "+after.Label(key)));
                        if (current.Zoom!=previous.Zoom) changes.Add("Zoom destination changed · "+after.Label(key));
                    }
                    if (current!=null && previous!=null && objects.TryGetValue(key,out var name)) changes.Add("Object changed · "+name);
                }
                var oldEdges=a.Edges.ToHashSet();
                var newEdges=b.Edges.ToHashSet();
                foreach (var key in oldEdges.Union(newEdges))
                {
                    if (!oldEdges.Contains(key)) changes.Add("Connection added to diagram · "+after.Label(key));
                    else if (!newEdges.Contains(key)) changes.Add("Connection removed from diagram · "+before.Label(key));
                    else if (connections.TryGetValue(key,out var name)) changes.Add("Connection changed · "+name);
                    // Report styling independently even when the same relationship also changed meaning.
                    if (oldEdges.Contains(key) && newEdges.Contains(key) && styling.TryGetValue(key, out var styled))
                        layout.Add(styled);
                }
                var oldFlows = oldFlowsByDiagram[id].ToHashSet();
                var newFlows = newFlowsByDiagram[id].ToHashSet();
                foreach (var key in oldFlows.Union(newFlows))
                    if (flows.TryGetValue(key,out var name))
                        changes.Add((!oldFlows.Contains(key) ? "Flow added · " : !newFlows.Contains(key) ? "Flow removed · " : "Flow changed · ")+name);
            }
            if (changes.Count + layout.Count > 0) reviews.Add(new(id,(b??a)!.Name,b!=null,changes,layout));
        }
        return reviews.OrderBy(r=>r.Name,StringComparer.OrdinalIgnoreCase).ToList();
    }

    // Both review entry points use the same semantic fields. Reordering tags or protocols changes no architectural fact.
    internal static Dictionary<string,string> ChangedRelationships(Graph before, Graph after) =>
        Changed(before.Connections, after.Connections, e => new { e.Name, e.From, e.To, e.Via, e.Direction, e.Status,
            e.Description, Tags = e.Tags.Order(StringComparer.Ordinal), Tech = e.Tech.Order(StringComparer.Ordinal) });

    // Compare just the visual fields here, including when a relationship has no authored placement.
    internal static Dictionary<string,LayoutEdit> ChangedRelationshipLayouts(Graph before, Graph after)
    {
        var previous = before.Connections.ToDictionary(e => e.Id);
        return after.Connections.Where(e => previous.TryGetValue(e.Id, out var old) &&
                (e.Shape, e.LabelPosition) != (old.Shape, old.LabelPosition))
            .ToDictionary(e => e.Id, e => new LayoutEdit("Connection layout changed · " + e.Name, e.Id));
    }

    static Dictionary<string,string> Changed<T>(IEnumerable<T> prior, IEnumerable<T> current, Func<T,object>? content = null) where T : Item
    {
        var old = prior.ToDictionary(x=>x.Id);
        var now = current.ToDictionary(x=>x.Id);
        var changed = new Dictionary<string,string>();
        foreach (var id in old.Keys.Union(now.Keys))
        {
            var a = old.GetValueOrDefault(id);
            var b = now.GetValueOrDefault(id);
            if (a==null || b==null || JsonSerializer.Serialize(content?.Invoke(a)??a,Data.Json)!=JsonSerializer.Serialize(content?.Invoke(b)??b,Data.Json))
                changed[id]=(b??a)!.Name;
        }
        return changed;
    }
}
