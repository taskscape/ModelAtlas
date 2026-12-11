namespace ModelAtlas.Core;
public static class Rules
{
    public static readonly string[] Types = ["System", "Actor", "Group", "App", "Store", "Component"];
    public static readonly string[] Statuses = ["Live", "Future", "Deprecated", "Removed"];
    public static readonly string[] StepTypes = ["Introduction", "Message", "Process", "Information", "Alternate", "Parallel", "Go to flow", "Conclusion"];
    // Keep storage and API identifiers compatible while using C4 terminology in the workspace.
    public static string DiagramLabel(string level) => level switch
    {
        "Context" => "System context", "Landscape" => "System landscape", "App" => "Container", _ => level
    };
    public static string? ChildDiagramLevel(string objectType) => objectType switch
    {
        "System" => "App",
        "App" or "Store" => "Component",
        _ => null
    };

    public static string Choice(string value, params string[] allowed)
    {
        Data.Check(allowed.Contains(value), "Invalid choice: " + value);
        return value;
    }

    public static void WebUrl(string url)
    {
        Data.Check(url == "" || Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https", "Only HTTP or HTTPS links are supported.");
    }

    public static bool Editable(Organization org, Seat seat, Element e) => seat.Role == "Admin" || seat.Role == "Editor" && (!e.Locked || org.Teams.Any(t => e.Teams.Contains(t.Id) && t.Members.Contains(seat.User)));
    public static string[] NewObjectTypes(string level) => level switch
    {
        // Both top-level views use the same C4 building blocks.
        "Landscape" or "Context" => ["System", "Actor", "Group"],
        "App" => ["App", "Store", "Group"],
        "Component" => ["Component", "Group"],
        _ => []
    };

    public static string VisibleEndpoint(Graph g, Diagram d, string id)
    {
        // Model containment has at most three object levels.
        for (var depth = 0; id != "" && depth < 3; depth++)
        {
            if (d.Places.Any(p => p.Object == id)) return id;
            id = g.Objects.FirstOrDefault(o => o.Id == id)?.Parent ?? "";
        }
        return "";
    }

    public static IEnumerable<Edge> ConnectionsBetween(Graph g, Diagram d, string from, string to)
    {
        foreach (var edge in g.Connections)
        {
            var a = VisibleEndpoint(g, d, edge.From);
            var b = VisibleEndpoint(g, d, edge.To);
            if (a == from && b == to || edge.Direction != "One-way" && a == to && b == from)
                yield return edge;
        }
    }

    // Validate the architecture itself so every plan can describe the same systems and scenarios.
    public static void Validate(Graph g)
    {
        var all = g.Objects.Cast<Item>().Concat(g.Connections).Concat(g.Diagrams).Concat(g.DiagramGroups).Concat(g.Flows).Concat(g.Domains).Concat(g.Decisions).Concat(g.Taxonomy).ToList();
        Data.Check(all.All(i => !string.IsNullOrWhiteSpace(i.Name) && i.Name.Length <= 1000), "Every item needs a name of at most 1,000 characters.");
        Data.Check(all.Select(i => i.Id).Distinct().Count() == all.Count, "Duplicate identifier.");
        foreach (var e in g.Objects)
        {
            Choice(e.Type, Types);
            Choice(e.Status, Statuses);
            g.Domains.Find(e.Domain);
            WebUrl(e.Link);
            foreach (var resource in e.Resources)
                WebUrl(resource);
            var parent = e.Parent == "" ? null : g.Objects.Find(e.Parent);
            Data.Check(e.Type switch
            {
                "App" or "Store" => parent?.Type == "System",
                "Component" => parent?.Type is "App" or "Store",
                _ => parent == null
            }, "Invalid parent for " + e.Type);
            Data.Check(parent == null || parent.Domain == e.Domain, "A child must use its parent's domain.");
            Data.Check(!g.Objects.Any(o => o.Id != e.Id && o.Domain == e.Domain && o.Name.Equals(e.Name, StringComparison.OrdinalIgnoreCase) && (o.Parent == e.Parent || g.Below(e.Id, o.Id))), "This name already exists in this scope.", 409);
            Data.Check(e.Groups.All(id => g.Objects.Find(id).Type == "Group" && id != e.Id), "Invalid group.");
            ValidateTags(g, e.Tags, e.Tech);
            Data.Check(e.Icon == "" || e.Tech.Contains(e.Icon), "Choose an assigned technology as icon.");
        }

        foreach (var e in g.Connections)
        {
            g.Objects.Find(e.From);
            g.Objects.Find(e.To);
            if (e.Via != "")
                g.Objects.Find(e.Via);
            Choice(e.Status, Statuses);
            Choice(e.Direction, "One-way", "Bidirectional", "Undirected");
            Choice(e.Shape, "Straight", "Square", "Curved");
            Choice(e.LabelPosition, "Start", "Middle", "End");
            ValidateTags(g, e.Tags, e.Tech);
        }

        Data.Check(g.DiagramGroups.DistinctBy(x=>x.Name.Trim(),StringComparer.OrdinalIgnoreCase).Count()==g.DiagramGroups.Count,
            "A diagram group with that name already exists.", 409);
        var groupIds = g.DiagramGroups.Select(x=>x.Id).ToHashSet();
        foreach (var d in g.Diagrams)
        {
            Data.Check(d.GroupId==null || groupIds.Contains(d.GroupId), "Choose a group in this landscape and version.");
            g.Domains.Find(d.Domain);
            var parent = d.Parent == "" ? null : g.Objects.Find(d.Parent);
            Data.Check(parent == null ? d.Level is "Context" or "Landscape" : d.Level == ChildDiagramLevel(parent.Type), "Select a valid diagram parent.");
            // A focused view must actually show the system it explains, even after imports and draft merges.
            if (d.Focus != null)
                Data.Check(d.Level == "Context" && g.Objects.Any(o => o.Id == d.Focus && o.Type == "System") &&
                    d.Places.Any(p => p.Object == d.Focus), "A system context must display its system in focus.");
            foreach (var p in d.Places)
            {
                g.Objects.Find(p.Object);
                Data.Check(double.IsFinite(p.X) && double.IsFinite(p.Y) && Math.Abs(p.X) <= 10000 && Math.Abs(p.Y) <= 10000, "Invalid position.");
                if (p.Zoom != "")
                    Data.Check(g.Diagrams.Find(p.Zoom).Parent == p.Object, "Zoom target must belong to this object.");
            }

            Data.Check(d.Places.DistinctBy(p => p.Object).Count() == d.Places.Count, "Object already placed.");
            foreach (var id in d.Edges)
            {
                var e = g.Connections.Find(id);
                Data.Check(VisibleEndpoint(g, d, e.From) != "" && VisibleEndpoint(g, d, e.To) != "", "Place both endpoints first.");
            }
        }

        // Validate successors on the merged graph as well as direct commands to catch concurrent replacements.
        var predecessors = g.Decisions.Where(d => d.Supersedes != null).ToArray();
        var approved = g.Decisions.Where(d => d.Status == "Approved").ToDictionary(d => d.Id);
        Data.Check(predecessors.All(d => approved.ContainsKey(d.Supersedes!)), "Only an approved decision can be superseded.");
        Data.Check(predecessors.Where(d => d.Status == "Approved").DistinctBy(d => d.Supersedes).Count() ==
            predecessors.Count(d => d.Status == "Approved"), "This decision already has an approved replacement.");
        foreach (var d in predecessors)
        {
            var seen = new HashSet<string> { d.Id };
            for (var prior = d.Supersedes; prior != null; prior = approved[prior].Supersedes)
                Data.Check(seen.Add(prior), "A decision cannot supersede itself or create a cycle.");
        }
        foreach (var f in g.Flows)
        {
            var d = g.Diagrams.Find(f.Diagram);
            foreach (var st in f.Steps)
            {
                Choice(st.Type, StepTypes);
                if (st.Type == "Message")
                    Data.Check(d.Edges.Contains(st.Ref), "Choose a connection on this diagram.");
                if (st.Type == "Process")
                    Data.Check(d.Places.Any(p => p.Object == st.Ref), "Choose a placed object.");
                if (st.Type == "Go to flow")
                    Data.Check(st.Ref != f.Id && g.Flows.Any(other => other.Id == st.Ref), "Choose another flow.");
                if (st.Branch != "")
                    Data.Check(st.Path != "" && f.Steps.TakeWhile(x => x.Id != st.Id).Any(x => x.Id == st.Branch && x.Type is "Parallel" or "Alternate"), "A branch requires a preceding path group and a path name.");
            }
        }
    }

    static void ValidateTags(Graph g, string[] tags, string[] tech)
    {
        Data.Check(tags.All(id => g.Taxonomy.Find(id).Kind == "Tag") && tech.All(id => g.Taxonomy.Find(id).Kind == "Technology"), "Invalid taxonomy assignment.");
    }
}
