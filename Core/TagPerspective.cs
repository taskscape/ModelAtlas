namespace ModelAtlas.Core;

// A presentation choice belongs to the viewer. The authored diagram and its flow steps keep their identities.
public sealed class TagPerspective
{
    public bool Open { get; set; }
    public string Group { get; set; } = "";
    public string Focus { get; set; } = "";
    public string Hover { get; set; } = "";
    public HashSet<string> Hidden { get; } = [];
    public HashSet<string> Pinned { get; } = [];

    public void Clear()
    {
        Focus = Hover = "";
        Hidden.Clear();
        Pinned.Clear();
    }

    public static string Color(Taxon tag) => tag.Color is { Length: 7 } color && color[0]=='#' && color.Skip(1).All(Uri.IsHexDigit)
        ? color : "#607da1";

    public void Reconcile(Taxon[] tags)
    {
        var ids = tags.Select(t => t.Id).ToHashSet();
        Pinned.IntersectWith(ids);
        Hidden.IntersectWith(ids);
        if (!ids.Contains(Focus)) Focus="";
        if (!ids.Contains(Hover)) Hover="";
        if (!tags.Any(t=>t.Group==Group)) Group=tags.FirstOrDefault()?.Group ?? "";
    }

    public (List<Place> Places, List<DrawnEdge> Edges, HashSet<string> Neighbors) Apply(
        Diagram diagram, List<DrawnEdge> lines, IReadOnlyDictionary<string,Element> objects)
    {
        if (!Open || (Focus=="" && Hidden.Count==0)) return (diagram.Places,lines,[]);
        var eligible = diagram.Places.Where(p=>!objects[p.Object].Tags.Any(Hidden.Contains)).ToList();
        var allowed = eligible.Select(p=>p.Object).ToHashSet();
        var direct = eligible.Where(p=>objects[p.Object].Tags.Contains(Focus)).Select(p=>p.Object).ToHashSet();
        var edges = lines.Where(line=>allowed.Contains(line.VisibleFrom) && allowed.Contains(line.VisibleTo)
            && !line.Edge.Tags.Any(Hidden.Contains) && (Focus=="" || direct.Contains(line.VisibleFrom)
            || direct.Contains(line.VisibleTo) || line.Edge.Tags.Contains(Focus))).ToList();
        if (Focus=="") return (eligible,edges,[]);
        var connected = edges.SelectMany(e=>new[]{e.VisibleFrom,e.VisibleTo}).ToHashSet();
        var places = eligible.Where(p=>direct.Contains(p.Object) || connected.Contains(p.Object)).ToList();
        connected.ExceptWith(direct);
        return (places,edges,connected);
    }
}
