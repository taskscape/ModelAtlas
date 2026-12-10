using Microsoft.AspNetCore.Components;
using ModelAtlas.Core;

namespace ModelAtlas.Components;

public partial class Workspace
{
    static readonly string[] RootObjectTypes = ["System", "Actor", "Group"];
    static readonly string[] ContainerTypes = ["App", "Store"];
    static readonly string[] ComponentType = ["Component"];

    static string[] ChildTypes(string type) => type switch
    {
        "System" => ContainerTypes,
        "App" or "Store" => ComponentType,
        _ => []
    };

    sealed record ObjectCatalog(ILookup<string, Row> Children, HashSet<string> Branches,
        HashSet<string> Open, HashSet<string> Matches, int Total, bool Filtering)
    {
        public bool AllOpen => Branches.Count > 0 && Branches.IsSubsetOf(Open);

        public IEnumerable<Row> VisibleRows(string parent = "", int depth = 0)
        {
            foreach (var row in Children[parent])
            {
                yield return row with { Depth = depth };
                if (Open.Contains(row.Key))
                    foreach (var child in VisibleRows(row.Key, depth + 1))
                        yield return child;
            }
        }

        public IEnumerable<string> BranchAndDescendants(string id)
        {
            if (!Branches.Contains(id))
                yield break;
            yield return id;
            foreach (var row in Children[id])
                foreach (var branch in BranchAndDescendants(row.Key))
                    yield return branch;
        }
    }

    void CatalogObjectMenu(string id)
    {
        Inspect(id);
    }

    string[]? lastObjectFilter;
    readonly HashSet<string> collapsedFilterBranches = [];

    ObjectCatalog BuildObjectCatalog()
    {
        var objects = VisibleObjects.ToDictionary(o => o.Id);
        var children = objects.Values.ToLookup(o => o.Parent);
        var connections = G.Connections.SelectMany(e => new[] { e.From, e.To }.Distinct()).ToLookup(id => id);
        var diagrams = G.Diagrams.SelectMany(d => d.Places.Select(p => p.Object).Distinct()).ToLookup(id => id);
        string[] criteria = [Query, FType, FStatus, FTag, FTech, FOwner, FGroup, FUsage, FDisplayed, FDetailed];
        bool filtering = criteria.Any(value => value != "");
        if (lastObjectFilter == null || !lastObjectFilter.SequenceEqual(criteria))
        {
            collapsedFilterBranches.Clear();
            lastObjectFilter = criteria;
        }

        var rows = new List<Row>(objects.Count);
        var matches = new HashSet<string>();
        var included = new HashSet<string>();
        foreach (var obj in objects.Values)
        {
            var direct = children[obj.Id];
            var containers = obj.Type == "System";
            int components = containers
                ? direct.Sum(child => children[child.Id].Count(c => c.Type == "Component"))
                : direct.Count(c => c.Type == "Component");
            string[] cells = [obj.Name, obj.Type,
                containers ? direct.Count(c => c.Type == "App").ToString() : "–",
                containers ? direct.Count(c => c.Type == "Store").ToString() : "–",
                ChildTypes(obj.Type).Length > 0 ? components.ToString() : "–",
                connections[obj.Id].Count().ToString(), diagrams[obj.Id].Count().ToString()];
            rows.Add(new(obj.Id, cells));
            if (!Match(obj) || !cells.Any(c => c.Contains(Query, StringComparison.OrdinalIgnoreCase)))
                continue;
            matches.Add(obj.Id);
            var id = obj.Id;
            while (id != "" && included.Add(id))
                id = objects[id].Parent;
        }

        var byParent = Sorted(rows.Where(r => included.Contains(r.Key))).ToLookup(r => objects[r.Key].Parent);
        var branches = included.Where(id => byParent.Contains(id) ||
            (Editable && !filtering && ChildTypes(objects[id].Type).Length > 0)).ToHashSet();
        var open = filtering ? branches.Except(collapsedFilterBranches).ToHashSet() : Expanded;
        return new(byParent, branches, open, matches, objects.Count, filtering);
    }

    void ToggleBranches(ObjectCatalog tree, IEnumerable<string> ids, bool open)
    {
        if (tree.Filtering)
        {
            if (open) collapsedFilterBranches.ExceptWith(ids);
            else collapsedFilterBranches.UnionWith(ids);
            return;
        }

        if (open) Expanded.UnionWith(ids);
        else Expanded.ExceptWith(ids);
        SaveExpandedBranches();
    }

    void SaveExpandedBranches()
    {
        var url = Nav.GetUriWithQueryParameters(new Dictionary<string, object?>
        {
            ["expanded"] = Expanded.Order(StringComparer.Ordinal).ToArray()
        });
        if (url != Nav.Uri)
            Nav.NavigateTo(url, replace: true);
    }

    void RevealParents(string id)
    {
        var obj = G.Objects.FirstOrDefault(o => o.Id == id);
        while (obj != null && obj.Parent != "")
        {
            Expanded.Add(obj.Parent);
            obj = G.Objects.FirstOrDefault(o => o.Id == obj.Parent);
        }
    }

    void AddCatalogObject(string type, string parent = "")
    {
        Open("object", "Add " + type.ToLowerInvariant(), pre: new()
        {
            ["type"] = type,
            ["parent"] = parent,
            ["domain"] = parent == "" ? (Domain == "" ? "default" : Domain) : G.Objects.Find(parent).Domain
        });
    }
}
