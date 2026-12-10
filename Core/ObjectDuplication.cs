namespace ModelAtlas.Core;

internal static class ObjectDuplication
{
    internal static string SuggestName(Graph g, Element source)
    {
        var scope = g.Objects.Where(o => o.Domain == source.Domain &&
            (o.Parent == source.Parent || g.Below(source.Id, o.Id))).Select(o => o.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; ; i++)
        {
            var suffix = i == 1 ? " (copy)" : $" (copy {i})";
            var name = source.Name[..Math.Min(source.Name.Length, 1000 - suffix.Length)] + suffix;
            if (!scope.Contains(name)) return name;
        }
    }

    internal static Outcome Apply(Graph g, Organization org, Seat seat, Session session, Command command)
    {
        var selection = Data.Parts(command.V("objects"));
        Data.Check(selection.Length > 0, "Select an object to duplicate.");
        var selected = selection.ToHashSet();
        foreach (var id in selected) g.Objects.Find(id);
        var canvas = command.V("diagram") == "" ? null : g.Diagrams.Find(command.V("diagram"));
        if (canvas != null)
            Data.Check(selected.IsSubsetOf(canvas.Places.Select(p => p.Object)), "The diagram selection changed.", 409);

        var nested = command.Yes("nested");
        var parents = g.Objects.ToDictionary(o => o.Id, o => o.Parent);
        var sources = g.Objects.Where(o => selected.Contains(o.Id) ||
            nested && (selected.Contains(o.Parent) || parents.TryGetValue(o.Parent, out var owner) && selected.Contains(owner)))
            .ToArray();
        var ids = sources.ToDictionary(o => o.Id, _ => Data.Id());
        var ownedViews = nested ? g.Diagrams.Where(d => ids.ContainsKey(d.Parent)).ToArray() : [];
        var views = ownedViews.ToDictionary(d => d.Id, _ => Data.Id());
        var represented = ownedViews.SelectMany(d => d.Edges).ToHashSet();
        var relations = g.Connections.Where(e => ids.ContainsKey(e.From) && ids.ContainsKey(e.To) ||
            represented.Contains(e.Id) && (ids.ContainsKey(e.From) || ids.ContainsKey(e.To) || ids.ContainsKey(e.Via))).ToArray();
        var edges = relations.ToDictionary(e => e.Id, _ => Data.Id());

        foreach (var source in sources)
        {
            Data.Check(Rules.Editable(org, seat, source), "Ownership permission required to duplicate a selected object.", 403);
            var copy = Data.Copy(source);
            copy.Id = ids[source.Id];
            copy.ImportMetadata = null;
            copy.Parent = ids.GetValueOrDefault(source.Parent, source.Parent);
            if (selected.Count == 1 && selected.Contains(source.Id) && command.V("name") != "")
                copy.Name = command.Required("name");
            else if (!ids.ContainsKey(source.Parent))
                copy.Name = SuggestName(g, source);
            copy.Groups = source.Groups.Select(id => ids.GetValueOrDefault(id, id)).ToArray();
            g.Objects.Add(copy);
        }
        foreach (var e in relations)
        {
            Data.Check(Rules.Editable(org, seat, g.Objects.Find(e.From)), "Ownership permission required for an outgoing connection.", 403);
            var copy = Data.Copy(e);
            copy.Id = edges[e.Id];
            copy.From = ids.GetValueOrDefault(e.From, e.From);
            copy.To = ids.GetValueOrDefault(e.To, e.To);
            copy.Via = ids.GetValueOrDefault(e.Via, e.Via);
            g.Connections.Add(copy);
        }
        foreach (var d in ownedViews)
        {
            g.Diagrams.Add(new Diagram {
                Id = views[d.Id], Name = d.Name, Parent = ids[d.Parent], Domain = d.Domain, Level = d.Level, GroupId = d.GroupId, Author = session.User,
                Places = d.Places.Select(p => p with { Object = ids.GetValueOrDefault(p.Object, p.Object),
                    Zoom = views.GetValueOrDefault(p.Zoom, ids.ContainsKey(p.Object) ? "" : p.Zoom) }).ToList(),
                Edges = d.Edges.Select(id => edges.GetValueOrDefault(id, id)).ToList()
            });
        }
        var originalFlows = g.Flows.Where(f => views.ContainsKey(f.Diagram)).ToArray();
        var flows = originalFlows.ToDictionary(f => f.Id, _ => Data.Id());
        foreach (var f in originalFlows)
        {
            var copy = ModelCommands.CopyFlow(f, flows[f.Id], f.Name, views[f.Diagram], session.User, flows);
            foreach (var step in copy.Steps)
                if (step.Type == "Message") step.Ref = edges.GetValueOrDefault(step.Ref, step.Ref);
                else if (step.Type == "Process") step.Ref = ids.GetValueOrDefault(step.Ref, step.Ref);
            g.Flows.Add(copy);
        }
        if (canvas != null)
        {
            var originals = canvas.Places.Where(p => selected.Contains(p.Object)).ToArray();
            var (dx, dy) = CopyOffset(originals, canvas.Places);
            canvas.Places.AddRange(originals.Select(p => new Place(ids[p.Object], p.X + dx, p.Y + dy, views.GetValueOrDefault(p.Zoom, ""))));
            var additions = canvas.Edges.Where(edges.ContainsKey).Select(id => edges[id]).ToArray();
            canvas.Edges.AddRange(additions.Where(id => {
                var e = g.Connections.Find(id);
                return Rules.VisibleEndpoint(g, canvas, e.From) != "" && Rules.VisibleEndpoint(g, canvas, e.To) != "";
            }));
            canvas.Author = session.User;
            canvas.Edited = DateTimeOffset.UtcNow;
        }
        return new(ids[selection[0]], sources.Length == 1 ? "Duplicated object" : $"Duplicated {sources.Length} objects");
    }

    static (double X, double Y) CopyOffset(Place[] originals, List<Place> occupied)
    {
        bool Fits(double dx, double dy) => originals.All(p =>
            Math.Abs(p.X + dx) <= 10000 && Math.Abs(p.Y + dy) <= 10000 &&
            !occupied.Any(o => Math.Abs(o.X - p.X - dx) < 210 && Math.Abs(o.Y - p.Y - dy) < 100));
        // Try nearby rows and columns first, keeping the arrangement inside the selection intact.
        for (int radius = 1; radius <= 200; radius++)
        {
            for (int i = -radius; i <= radius; i++)
            {
                if (Fits(i * 220, radius * 110)) return (i * 220, radius * 110);
                if (Fits(i * 220, -radius * 110)) return (i * 220, -radius * 110);
                if (Fits(radius * 220, i * 110)) return (radius * 220, i * 110);
                if (Fits(-radius * 220, i * 110)) return (-radius * 220, i * 110);
            }
        }
        throw new Fault("There is no room to place this selection together. Duplicate it from the model objects list or select fewer objects.");
    }
}
