using Microsoft.AspNetCore.Components;
using ModelAtlas.Core;

namespace ModelAtlas.Components;

public partial class Canvas
{
    [Parameter] public EventCallback<string> CreateTag { get; set; }
    [Parameter] public string[] InitialPins { get; set; } = [];
    [Parameter] public bool DimUnpinned { get; set; }
    HashSet<string> dimmedByPins = [];
    public IEnumerable<string> PinnedTags => perspective.Open ? perspective.Pinned : [];
    readonly TagPerspective perspective = new();
    string tagDiagram = "";
    Taxon[] tags = [];
    Dictionary<string,Taxon> tagsById = [];
    Dictionary<string,Element> objects = [];
    List<DrawnEdge> allLines = [];
    List<Place> places = [];
    HashSet<string> neighbors = [];

    void LoadPerspective()
    {
        objects = G.Objects.ToDictionary(o=>o.Id);
        tags = Generated ? [] : G.Taxonomy.Where(t=>t.Kind=="Tag").OrderBy(t=>t.Group).ThenBy(t=>t.Name).ToArray();
        tagsById = tags.ToDictionary(t=>t.Id);
        if (tagDiagram!=Diagram.Id)
        {
            tagDiagram=Diagram.Id;
            perspective.Clear();
            perspective.Pinned.UnionWith(InitialPins.Where(tagsById.ContainsKey));
            perspective.Open=perspective.Pinned.Count>0;
            perspective.Group=tags.FirstOrDefault(t=>perspective.Pinned.Contains(t.Id))?.Group ?? "";
        }
        perspective.Reconcile(tags);
        allLines=DiagramDrawing.Edges(G,Diagram);
        ApplyPerspective();
    }

    void ApplyPerspective()
    {
        (places,Lines,neighbors)=perspective.Apply(Diagram,allLines,objects);
        dimmedByPins.Clear();
        if (!DimUnpinned || !perspective.Open || perspective.Pinned.Count==0) return;
        dimmedByPins.UnionWith(places.Where(p=>!objects[p.Object].Tags.Any(perspective.Pinned.Contains)).Select(p=>p.Object));
        foreach (var line in Lines.Where(l=>l.Edge.Tags.Any(perspective.Pinned.Contains)))
        {
            dimmedByPins.Remove(line.VisibleFrom);
            dimmedByPins.Remove(line.VisibleTo);
        }
    }

    Taxon[] DisplayTags(string[] ids) => !perspective.Open ? [] : ids.Select(id=>tagsById.GetValueOrDefault(id)).OfType<Taxon>()
        .Where(tag=>tag.Group==perspective.Group || perspective.Pinned.Contains(tag.Id) || tag.Id==perspective.Focus).ToArray();
    Taxon? Highlight(Taxon[] choices) => choices.FirstOrDefault(t=>t.Id==perspective.Hover)
        ?? choices.FirstOrDefault(t=>perspective.Pinned.Contains(t.Id)) ?? choices.FirstOrDefault(t=>t.Id==perspective.Focus);
}
