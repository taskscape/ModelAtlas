using System.Globalization;

namespace ModelAtlas.Core;
public static class ModelCommands
{
    static double Number(Command c, string field, double fallback) => double.TryParse(c.V(field), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : fallback;
    static T Edit<T>(List<T> list, Command c)
        where T : Item, new()
    {
        if (c.Id != "")
            return list.Find(c.Id);
        var item = new T();
        list.Add(item);
        return item;
    }

    static void Unlock(Organization org, Seat seat, Element model) => Data.Check(Rules.Editable(org, seat, model), "Only the owner or an administrator can edit this object.", 403);
    static void AssignOwners(Organization org, Seat seat, Element e, string[] owners, bool locked)
    {
        if (!owners.SequenceEqual(e.Teams) || locked != e.Locked)
            Data.Check(seat.Role == "Admin" || org.Teams.Any(t => e.Teams.Contains(t.Id) && t.Members.Contains(seat.User)), "Ownership permission required.", 403);
        Data.Check(owners.All(id => org.Teams.Any(t => t.Id == id)) && (!locked || owners.Length > 0), "Choose an ownership team.");
        e.Teams = owners;
        e.Locked = locked;
    }

    public static Outcome Apply(Organization org, Seat seat, Landscape land, Graph g, Session s, Command c)
    {
        switch (c.Action)
        {
            case "diagram-from-source":
                // Reimports update shared entities, so apply normal owner permissions and draft lifecycle defaults.
                return DiagramSource.Create(g, c, org, seat, s);
            case "domain":
            {
                var e = Edit(g.Domains, c);
                e.Name = c.Required("name");
                return new(e.Id);
            }

            case "object":
            {
                var e = Edit(g.Objects, c);
                var oldDomain = e.Domain;
                var oldParent = e.Parent;
                var editing = c.Id != "";
                if (editing)
                    Unlock(org, seat, e);
                var parent = c.V("parent", e.Parent);
                var type = c.V("type", e.Type);
                if (editing && s.Version != "latest")
                    Data.Check(e.Parent == parent && e.Type == type, "Type and parent are fixed inside a draft.");
                e.Name = c.Required("name");
                e.Type = type;
                e.Parent = parent;
                e.Domain = parent == "" ? c.V("domain", e.Domain) : g.Objects.Find(parent).Domain;
                e.Summary = c.V("summary", e.Summary);
                e.Description = c.V("description", e.Description);
                e.Link = c.V("link", e.Link);
                if (c.Fields.ContainsKey("resources"))
                    e.Resources = Data.Parts(c.V("resources"));
                e.Status = c.V("status", editing ? e.Status : s.Version == "latest" ? "Live" : "Future");
                if (c.Fields.ContainsKey("external"))
                    e.External = c.Yes("external");
                if (c.Fields.ContainsKey("locked") || c.Fields.ContainsKey("teams"))
                {
                    var owners = Data.Parts(c.V("teams", string.Join(',', e.Teams)));
                    var locked = c.Fields.ContainsKey("locked") ? c.Yes("locked") : e.Locked;
                    AssignOwners(org, seat, e, owners, locked);
                }

                e.Groups = Data.Parts(c.V("groups", string.Join(',', e.Groups)));
                e.Tags = Data.Parts(c.V("tags", string.Join(',', e.Tags)));
                e.Tech = Data.Parts(c.V("tech", string.Join(',', e.Tech)));
                e.Icon = c.V("icon", e.Tech.Contains(e.Icon) ? e.Icon : e.Tech.FirstOrDefault() ?? "");
                if (e.Domain != oldDomain && editing)
                {
                    foreach (var child in g.Objects.Where(x => g.Below(x.Id, e.Id)))
                    {
                        Unlock(org, seat, child);
                        child.Domain = e.Domain;
                    }

                    foreach (var diag in g.Diagrams.Where(d => g.Below(d.Parent, e.Id)))
                        diag.Domain = e.Domain;
                }

                if (c.V("diagram") != "")
                    Place(g, g.Diagrams.Find(c.V("diagram")), e.Id, c);
                if (editing && oldParent != e.Parent)
                {
                    var moved = g.Objects.Where(obj => g.Below(obj.Id, e.Id)).Select(obj => obj.Id).ToHashSet();
                    foreach (var edge in g.Connections.Where(edge => moved.Contains(edge.From) || moved.Contains(edge.To)))
                        PlaceMissingEndpoints(g, edge, s.User);
                }
                return new(e.Id);
            }

            case "remove-object":
            {
                Data.Check(c.Yes("confirm"), "Confirm model deletion.");
                g.Objects.Find(c.Id);
                var ids = g.Objects.Where(x => g.Below(x.Id, c.Id)).Select(x => x.Id).ToHashSet();
                foreach (var e in g.Objects.Where(x => ids.Contains(x.Id)))
                    Unlock(org, seat, e);
                foreach (var e in g.Connections.Where(x => ids.Contains(x.From) || ids.Contains(x.To) || ids.Contains(x.Via)))
                    Unlock(org, seat, g.Objects.Find(e.From));
                DeleteObjects(g, ids);
                return new(c.Id, "Deleted from model");
            }

            case "duplicate-objects": return ObjectDuplication.Apply(g, org, seat, s, c);
            case "duplicate-diagram":
            {
                var source = g.Diagrams.Find(c.Id);
                var copy = new Diagram
                {
                    Name = c.Required("name"), Level = source.Level, Focus = source.Focus, Parent = source.Parent, Domain = source.Domain, GroupId = source.GroupId,
                    Places = [..source.Places], Edges = [..source.Edges], Author = s.User
                };
                g.Diagrams.Add(copy);
                if (c.Yes("flows"))
                {
                    var originals = g.Flows.Where(f => f.Diagram == source.Id).ToArray();
                    var ids = originals.ToDictionary(f => f.Id, _ => Data.Id());
                    foreach (var flow in originals)
                        g.Flows.Add(CopyFlow(flow, ids[flow.Id], flow.Name, copy.Id, s.User, ids));
                }
                return new(copy.Id);
            }

            case "duplicate-flow":
            {
                var source = g.Flows.Find(c.Id);
                var copy = CopyFlow(source, Data.Id(), c.Required("name"), source.Diagram, s.User, []);
                g.Flows.Add(copy);
                return new(copy.Id);
            }

            case "diagram-group":
            {
                var group = Edit(g.DiagramGroups, c);
                group.Name = c.Required("name").Trim();
                return new(group.Id);
            }
            case "remove-diagram-group":
            {
                var group = g.DiagramGroups.Find(c.Id);
                Data.Check(c.Yes("confirm"), "Confirm removing this catalog group.");
                foreach (var diagram in g.Diagrams.Where(d=>d.GroupId==group.Id)) diagram.GroupId = null;
                g.DiagramGroups.Remove(group);
                return new();
            }
            case "assign-diagram-group":
            {
                var diagram = g.Diagrams.Find(c.Id);
                var group = c.V("groupId");
                if (group == "new")
                {
                    var created = new Item { Name = c.Required("groupName").Trim() };
                    g.DiagramGroups.Add(created);
                    group = created.Id;
                }
                diagram.GroupId = group == "" ? null : group;
                return new(diagram.Id);
            }
            case "diagram":
            {
                var d = Edit(g.Diagrams, c);
                d.Name = c.Required("name");
                if (c.Fields.ContainsKey("groupId")) d.GroupId = c.V("groupId") is { Length: >0 } group ? group : null;
                d.Level = c.V("level", d.Level);
                d.Parent = c.V("parent", d.Parent);
                // Focus controls publication while Parent controls the C4 containment hierarchy.
                d.Focus = d.Level == "Context" && c.V("focus", d.Focus ?? "") is { Length: >0 } focus ? focus : null;
                if (d.Focus != null && d.Places.All(p => p.Object != d.Focus))
                    Place(g, d, d.Focus, new("place", []));
                d.Domain = d.Parent == "" ? c.V("domain", d.Domain) : g.Objects.Find(d.Parent).Domain;
                d.Author = s.User;
                d.Edited = DateTimeOffset.UtcNow;
                return new(d.Id);
            }

            case "move-selection":
            {
                var diagram = g.Diagrams.Find(c.Required("diagram"));
                var dx = Number(c, "dx", double.NaN);
                var dy = Number(c, "dy", double.NaN);
                Data.Check(double.IsFinite(dx) && double.IsFinite(dy), "Enter a finite displacement.");
                Place[]? origins;
                try { origins = System.Text.Json.JsonSerializer.Deserialize<Place[]>(c.V("origins"), Data.Json); }
                catch (System.Text.Json.JsonException) { throw new Fault("Invalid selection."); }
                Data.Check(origins is { Length: > 0 } && origins.Length <= diagram.Places.Count, "The selection has changed.", 409);
                var ids = new HashSet<string>();
                var current = diagram.Places.ToDictionary(p => p.Object);
                foreach (var origin in origins!)
                    Data.Check(origin != null && !string.IsNullOrEmpty(origin.Object) && ids.Add(origin.Object) &&
                        current.TryGetValue(origin.Object, out var p) && p.X == origin.X && p.Y == origin.Y,
                        "A selected object moved or was removed. Select it again and retry.", 409);
                dx = Math.Clamp(dx, -10000 - origins.Min(p => p.X), 10000 - origins.Max(p => p.X));
                dy = Math.Clamp(dy, -10000 - origins.Min(p => p.Y), 10000 - origins.Max(p => p.Y));
                for (int i = 0; i < diagram.Places.Count; i++)
                {
                    var p = diagram.Places[i];
                    if (ids.Contains(p.Object)) diagram.Places[i] = p with { X = p.X + dx, Y = p.Y + dy };
                }
                diagram.Edited = DateTimeOffset.UtcNow;
                diagram.Author = s.User;
                return new(diagram.Id);
            }

            case "place":
            case "move":
            case "unplace":
            {
                var d = g.Diagrams.Find(c.Required("diagram"));
                var id = c.Required("object");
                if (c.Action == "unplace")
                {
                    d.Places.RemoveAll(p => p.Object == id);
                    Clean(g);
                }
                else
                {
                    g.Objects.Find(id);
                    Place(g, d, id, c);
                }

                d.Edited = DateTimeOffset.UtcNow;
                d.Author = s.User;
                return new(d.Id);
            }

            case "connection":
            {
                var original = c.Id != "" ? g.Connections.Find(c.Id) : null;
                bool asNew = c.V("mode") == "New connection" && original != null;
                if (original != null && !asNew)
                    Unlock(org, seat, g.Objects.Find(original.From));
                var e = asNew ? new Edge() : Edit(g.Connections, c);
                if (asNew)
                    g.Connections.Add(e);
                e.Name = c.Required("name");
                e.Status = c.V("status", original?.Status ?? (s.Version == "latest" ? "Live" : "Future"));
                e.From = c.Required("from");
                e.To = c.Required("to");
                Unlock(org, seat, g.Objects.Find(e.From));
                e.Via = c.V("via", e.Via);
                e.Direction = c.V("direction", e.Direction);
                e.Shape = c.V("shape", e.Shape);
                e.LabelPosition = c.V("labelPosition", e.LabelPosition);
                e.Description = asNew ? "" : c.V("description", e.Description);
                e.Tags = Data.Parts(c.V("tags", string.Join(',', e.Tags)));
                e.Tech = Data.Parts(c.V("tech", string.Join(',', e.Tech)));
                if (c.V("diagram") != "")
                {
                    var d = g.Diagrams.Find(c.V("diagram"));
                    if (!d.Edges.Contains(e.Id))
                        d.Edges.Add(e.Id);
                }

                PlaceMissingEndpoints(g, e, s.User);
                return new(e.Id);
            }

            case "detach-connection":
            case "remove-connection":
            case "remove-flow":
            {
                Data.Check(c.Yes("confirm"), "Confirm this removal.");
                bool detach = c.Action == "detach-connection";
                bool removeFlow = c.Action == "remove-flow";
                if (removeFlow) g.Flows.Remove(g.Flows.Find(c.Id));
                else
                {
                    var edge = g.Connections.Find(c.Id);
                    var views = detach ? [g.Diagrams.Find(c.Required("diagram"))] : g.Diagrams.Where(d => d.Edges.Contains(c.Id)).ToArray();
                    if (detach) Data.Check(views[0].Edges.Contains(c.Id),"The connection is no longer on this diagram.",409);
                    else
                    {
                        Unlock(org, seat, g.Objects.Find(edge.From));
                        g.Connections.Remove(edge);
                    }
                    foreach (var view in views)
                    {
                        view.Edges.RemoveAll(id => id == c.Id);
                        view.Author = s.User;
                        view.Edited = DateTimeOffset.UtcNow;
                    }
                }
                foreach (var flow in g.Flows.Where(f => !detach || f.Diagram == c.V("diagram")))
                {
                    int removed = flow.Steps.RemoveAll(st => st.Ref == c.Id && st.Type == (removeFlow ? "Go to flow" : "Message"));
                    if (removed == 0) continue;
                    flow.Author = s.User;
                    flow.Edited = DateTimeOffset.UtcNow;
                }
                return new(c.Id, detach ? "Removed from diagram" : removeFlow ? "Deleted flow" : "Deleted connection");
            }

            case "batch-objects":
            {
                var diagram = g.Diagrams.Find(c.Required("diagram"));
                var ids = Data.Parts(c.V("objects"));
                var placed = diagram.Places.Select(p => p.Object).ToHashSet();
                Data.Check(ids.Length > 0 && ids.All(placed.Contains), "Some selected objects are no longer on the diagram.", 409);
                var tags = Data.Parts(c.V("addTags"));
                var technologies = Data.Parts(c.V("addTech"));
                var groups = Data.Parts(c.V("addGroups"));
                var owners = Data.Parts(c.V("addOwners"));
                var status = c.V("status");
                Data.Check(status != "" || tags.Length + technologies.Length + groups.Length + owners.Length > 0, "Choose at least one change.");
                foreach (var id in ids)
                {
                    var model = g.Objects.Find(id);
                    Unlock(org, seat, model);
                    if (status != "") model.Status = status;
                    model.Tags = model.Tags.Union(tags).ToArray();
                    model.Tech = model.Tech.Union(technologies).ToArray();
                    model.Groups = model.Groups.Union(groups).ToArray();
                    if (owners.Length > 0) AssignOwners(org, seat, model, model.Teams.Union(owners).ToArray(), model.Locked);
                }
                return new(diagram.Id, $"Updated {ids.Length} selected objects");
            }
            case "batch-connections":
            {
                var ids = Data.Parts(c.Required("connections"));
                var tags = Data.Parts(c.V("addTags"));
                var tech = Data.Parts(c.V("addTech"));
                var status = c.V("status");
                var shape = c.V("shape");
                Data.Check(ids.Length > 0 && (tags.Length + tech.Length > 0 || status != "" || shape != ""), "Choose at least one connection and one change.");
                foreach (var id in ids)
                {
                    var edge = g.Connections.Find(id);
                    Unlock(org, seat, g.Objects.Find(edge.From));
                    if (status != "") edge.Status = status;
                    if (shape != "") edge.Shape = shape;
                    edge.Tags = edge.Tags.Union(tags).ToArray();
                    edge.Tech = edge.Tech.Union(tech).ToArray();
                }
                return new(ids[0], ids.Length == 1 ? "Updated 1 connection" : $"Updated {ids.Length} connections");
            }

            case "reuse-connection":
            {
                var d = g.Diagrams.Find(c.Required("diagram"));
                var e = g.Connections.Find(c.Required("connection"));
                if (!d.Edges.Contains(e.Id))
                    d.Edges.Add(e.Id);
                return new(e.Id);
            }

            case "taxonomy":
            {
                var t = Edit(g.Taxonomy, c);
                t.Name = c.Required("name");
                t.Kind = Rules.Choice(c.V("kind", "Tag"), "Tag", "Technology");
                t.Group = c.V("group");
                t.Website = c.V("website");
                Rules.WebUrl(t.Website);
                t.Color = c.V("color", "#647b98");
                Data.Check(System.Text.RegularExpressions.Regex.IsMatch(t.Color, "^#[a-fA-F0-9]{6}$"), "Use a six-digit hex color.");
                t.Description = c.V("description");
                return new(t.Id);
            }

            case "flow":
            {
                var f = Edit(g.Flows, c);
                f.Name = c.Required("name");
                f.Diagram = c.Required("diagram");
                f.Author = s.User;
                f.Edited = DateTimeOffset.UtcNow;
                return new(f.Id);
            }

            case "step":
            {
                var f = g.Flows.Find(c.Required("flow"));
                var st = Edit(f.Steps, c);
                st.Name = c.Required("name");
                st.Type = c.V("type", "Message");
                st.Ref = c.V("ref");
                st.Reverse = c.Yes("reverse");
                st.Detail = c.V("detail");
                st.Branch = c.V("branch");
                st.Path = c.V("path");
                f.Edited = DateTimeOffset.UtcNow;
                return new(st.Id);
            }

            case "step-operation":
            {
                var f = g.Flows.Find(c.Required("flow"));
                var st = f.Steps.Find(c.Required("step"));
                int i = f.Steps.IndexOf(st);
                switch (Rules.Choice(c.Required("operation"), "Up", "Down", "Duplicate", "Remove", "Move before"))
                {
                    case "Up":
                        if (i > 0)
                        {
                            f.Steps.RemoveAt(i);
                            f.Steps.Insert(i - 1, st);
                        }

                        break;
                    case "Down":
                        if (i < f.Steps.Count - 1)
                        {
                            f.Steps.RemoveAt(i);
                            f.Steps.Insert(i + 1, st);
                        }

                        break;
                    case "Move before":
                    case "Duplicate":
                    case "Remove":
                    {
                        var ids = new HashSet<string> { st.Id };
                        // Parents precede children, so one pass finds even nested path groups.
                        foreach (var child in f.Steps.Skip(i + 1))
                            if (ids.Contains(child.Branch)) ids.Add(child.Id);
                        var block = f.Steps.Where(x => ids.Contains(x.Id)).ToList();
                        if (c.V("operation") == "Duplicate")
                        {
                            var copies = block.Select(Data.Copy).ToList();
                            var newIds = copies.ToDictionary(x => x.Id, _ => Data.Id());
                            foreach (var copy in copies)
                            {
                                copy.Id = newIds[copy.Id];
                                copy.Branch = newIds.GetValueOrDefault(copy.Branch, copy.Branch);
                            }
                            f.Steps.InsertRange(f.Steps.IndexOf(block[^1])+1,copies);
                        }
                        else if (c.V("operation") == "Remove") f.Steps.RemoveAll(x => ids.Contains(x.Id));
                        else
                        {
                            var target = c.V("before") == "" ? null : f.Steps.Find(c.V("before"));
                            if (target == st) break;
                            Data.Check(target == null || !ids.Contains(target.Id), "A path cannot move inside itself.");
                            f.Steps.RemoveAll(x => ids.Contains(x.Id));
                            st.Branch = target?.Branch ?? "";
                            st.Path = target?.Path ?? "";
                            f.Steps.InsertRange(target == null ? f.Steps.Count : f.Steps.IndexOf(target),block);
                        }
                        break;
                    }
                }

                f.Edited = DateTimeOffset.UtcNow;
                return new(f.Id);
            }

            case "pin":
            {
                var d = g.Diagrams.FirstOrDefault(x => x.Id == c.Id);
                if (d != null)
                    d.Pinned = !d.Pinned;
                else
                {
                    var f = g.Flows.Find(c.Id);
                    f.Pinned = !f.Pinned;
                }

                return new(c.Id);
            }

            case "decision":
            {
                var a = Edit(g.Decisions, c);
                Data.Check(a.Status != "Approved", "Approved decisions are finalized.", 409);
                a.Name = c.Required("name");
                a.Summary = c.V("summary");
                a.Description = c.V("description", a.Description);
                a.Context = c.V("context", a.Context);
                a.Choice = c.V("choice", a.Choice);
                a.Consequences = c.V("consequences", a.Consequences);
                // The picker and integrations use the same stable IDs. Retain links on partial API edits.
                a.Supersedes = c.V("supersedes", a.Supersedes ?? "") is { Length: >0 } predecessor ? predecessor : null;
                a.Related = Data.Parts(c.V("related", string.Join(',', a.Related)));
                var selectable = DecisionTargets.Options(g, land).Select(item => item.Id).ToHashSet();
                foreach (var link in a.Related.Where(id => !selectable.Contains(id))) Rules.WebUrl(link);
                var status = c.V("status", "In progress");
                if (s.Source is "API" or "MCP")
                    status = status switch
                    {
                        "draft" => "In progress",
                        "accepted" => "Approved",
                        "rejected" => "Rejected",
                        _ => status
                    };
                a.Status = Rules.Choice(status, "In progress", "Approved", "Rejected");
                return new(a.Id);
            }

            default:
                throw new Fault("Unknown operation.");
        }
    }

    internal static Flow CopyFlow(Flow source, string id, string name, string diagram, string author, Dictionary<string, string> flowIds)
    {
        var copy = new Flow { Id = id, Name = name, Diagram = diagram, Author = author };
        var stepIds = source.Steps.ToDictionary(st => st.Id, _ => Data.Id());
        foreach (var original in source.Steps)
        {
            var step = Data.Copy(original);
            step.Id = stepIds[original.Id];
            if (step.Branch != "") step.Branch = stepIds[step.Branch];
            if (step.Type == "Go to flow") step.Ref = flowIds.GetValueOrDefault(step.Ref, step.Ref);
            copy.Steps.Add(step);
        }
        return copy;
    }

    static void PlaceMissingEndpoints(Graph g, Edge edge, string user)
    {
        foreach (var view in g.Diagrams.Where(d => d.Edges.Contains(edge.Id)))
        {
            foreach (var id in new[] { edge.From, edge.To }.Distinct())
            {
                if (Rules.VisibleEndpoint(g, view, id) != "") continue;
                Place(g, view, id, new("place", []));
                view.Author = user;
                view.Edited = DateTimeOffset.UtcNow;
            }
        }
    }

    static void Place(Graph g, Diagram d, string id, Command c)
    {
        var index = d.Places.FindIndex(p => p.Object == id);
        var old = index >= 0 ? d.Places[index] : null;
        double x = old?.X ?? 45, y = old?.Y ?? 70;
        if (old == null && (c.V("x") == "" || c.V("y") == ""))
        {
            // Search near the existing view first. Keep automatic placements clear of manually arranged nodes.
            var originX = d.Places.Count == 0 ? 45 : Math.Clamp(d.Places.Min(p=>p.X), -9750, 9500);
            var originY = d.Places.Count == 0 ? 70 : Math.Clamp(d.Places.Min(p=>p.Y), -9860, 9700);
            bool found = false;
            for (var i = 0; i < 80*143; i++)
            {
                var column = i < 3*143 ? i%3 : 3+(i-3*143)%77;
                var row = i < 3*143 ? i/3 : (i-3*143)/77;
                x = originX + column*250; if (x>10000) x-=20000;
                y = originY + row*140; if (y>10000) y-=20020;
                if (y < -10000 || d.Places.Any(p=>Math.Abs(p.X-x)<208 && Math.Abs(p.Y-y)<96)) continue;
                found=true; break;
            }
            Data.Check(found,"Choose a position for this object.");
        }
        x=Number(c,"x",x); y=Number(c,"y",y);
        var place = new Place(id, x, y, c.V("zoom", old?.Zoom ?? ""));
        if (index >= 0) d.Places[index] = place;
        else d.Places.Add(place);
    }

    public static void DeleteObjects(Graph g, HashSet<string> ids)
    {
        g.Objects.RemoveAll(x => ids.Contains(x.Id));
        g.Connections.RemoveAll(x => ids.Contains(x.From) || ids.Contains(x.To) || ids.Contains(x.Via));
        g.Diagrams.RemoveAll(x => ids.Contains(x.Parent));
        foreach (var d in g.Diagrams)
        {
            // Retain the remaining map after its focal system has been removed.
            if (d.Focus != null && ids.Contains(d.Focus)) { d.Focus = null; d.Level = "Landscape"; }
            d.Places.RemoveAll(x => ids.Contains(x.Object));
        }
        foreach (var x in g.Objects)
            x.Groups = x.Groups.Except(ids).ToArray();
        Clean(g);
    }

    static void Clean(Graph g)
    {
        foreach (var d in g.Diagrams)
        {
            d.Edges.RemoveAll(id => !g.Connections.Any(e => e.Id == id && Rules.VisibleEndpoint(g, d, e.From) != "" && Rules.VisibleEndpoint(g, d, e.To) != ""));
            d.Places = d.Places.Select(p => p.Zoom != "" && !g.Diagrams.Any(x => x.Id == p.Zoom) ? p with { Zoom = "" } : p).ToList();
        }

        g.Flows.RemoveAll(f => !g.Diagrams.Any(d => d.Id == f.Diagram));
        foreach (var f in g.Flows)
        {
            var d = g.Diagrams.Find(f.Diagram);
            f.Steps.RemoveAll(s => s.Type switch
            {
                "Message" => !d.Edges.Contains(s.Ref),
                "Process" => !d.Places.Any(p => p.Object == s.Ref),
                "Go to flow" => !g.Flows.Any(x => x.Id == s.Ref),
                _ => false
            });
        }
    }
}
