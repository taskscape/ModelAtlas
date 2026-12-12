using System.Globalization;
using System.Text.Json;
using static ModelAtlas.Core.DiagramSource;

namespace ModelAtlas.Core;

// Map compiled workspaces to the normal graph so editing, validation and publication use the same records.
internal static class StructurizrSource
{
    static readonly HashSet<string> BuiltInTags = new(["Element", "Person", "Software System", "Container",
        "Component", "Relationship", "External", "Internal"], StringComparer.OrdinalIgnoreCase);
    static readonly (string Key, string Level, string Scope)[] StaticViews =
        [("systemLandscapeViews", "Landscape", ""), ("systemContextViews", "Context", "softwareSystemId"),
        ("containerViews", "App", "softwareSystemId"), ("componentViews", "Component", "containerId")];

    public static (string Id, ImportPreview Report) Apply(Graph graph, Command command, Organization org, Seat seat, string version)
    {
        var source = command.V("source");
        Data.Check(source.Length is > 0 and <= 2_000_000, "Supply a Structurizr JSON workspace under two megabytes.");
        var ns = command.Required("namespace");
        var domain = command.V("domain", "default");
        graph.Domains.Find(domain);
        JsonDocument document;
        try { document = JsonDocument.Parse(source); }
        catch (JsonException) { throw new Fault("Invalid Structurizr workspace JSON."); }
        using (document)
        {
            var root = document.RootElement;
            var model = Property(root, "model");
            Data.Check(model.ValueKind == JsonValueKind.Object, "Supply the compiled Structurizr workspace.json with its model.");
            return new Import(graph, org, seat, version, ns, domain).Run(root, model);
        }
    }

    static JsonElement Property(JsonElement row, string name) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(name, out var value) ? value : default;
    static string Value(JsonElement row, string name) => Property(row, name) switch
    {
        { ValueKind: JsonValueKind.String } value => value.GetString() ?? "",
        { ValueKind: JsonValueKind.Number } value => value.GetRawText(),
        _ => ""
    };
    static bool Supplied(JsonElement row, string name) => Property(row, name).ValueKind == JsonValueKind.String;
    static string Need(JsonElement row, string name)
    {
        var value = Value(row, name).Trim();
        Data.Check(value != "", $"A Structurizr record is missing {name}.");
        return value;
    }
    static IEnumerable<JsonElement> Rows(JsonElement row, string name)
    {
        var value = Property(row, name);
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) yield break;
        Data.Check(value.ValueKind == JsonValueKind.Array, $"Structurizr {name} must be an array.");
        foreach (var item in value.EnumerateArray())
        {
            Data.Check(item.ValueKind == JsonValueKind.Object, $"Structurizr {name} must contain objects.");
            yield return item;
        }
    }
    static int Order(JsonElement row) => int.TryParse(Value(row, "order"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
    static string Name(JsonElement row, string fallback) => Value(row, "title").Trim() is { Length: > 0 } title ? title : fallback;

    sealed class Import(Graph graph, Organization org, Seat seat, string version, string ns, string domain)
    {
        readonly List<string> warnings = [];
        readonly List<string> notices = [];
        readonly List<SourceChange> changes = [];
        readonly Dictionary<string, (Element Item, JsonElement Source)> elements = new(StringComparer.Ordinal);
        readonly Dictionary<string, Edge> edges = new(StringComparer.Ordinal);
        readonly Dictionary<string, Diagram> views = new(StringComparer.Ordinal);
        readonly HashSet<string> decisions = [];
        int newElements, newEdges, updatedViews;
        string Status => version == "latest" ? "Live" : "Future";
        string Id(string kind, params string[] parts) => SourceIdentity(ns, "structurizr-" + kind, parts);

        public (string, ImportPreview) Run(JsonElement root, JsonElement model)
        {
            foreach (var person in Rows(model, "people")) AddElement(person, "Actor");
            foreach (var system in Rows(model, "softwareSystems"))
            {
                var parent = AddElement(system, "System");
                foreach (var container in Rows(system, "containers"))
                {
                    var tags = Data.Parts(Value(container, "tags"));
                    var type = tags.Any(tag => tag.Equals("Database", StringComparison.OrdinalIgnoreCase) ||
                                               tag.Equals("Data Store", StringComparison.OrdinalIgnoreCase)) ? "Store" : "App";
                    var app = AddElement(container, type, parent);
                    foreach (var component in Rows(container, "components")) AddElement(component, "Component", app);
                }
            }
            Data.Check(elements.Count != 0, "The Structurizr workspace has no supported C4 elements.");
            foreach (var (element, row) in elements.Values)
            {
                foreach (var relation in Rows(row, "relationships")) AddRelationship(relation, element);
                AddDocumentation(Property(row, "documentation"), element);
            }
            var systems = elements.Values.Select(e => e.Item).Where(e => e.Type == "System").ToArray();
            AddDocumentation(Property(root, "documentation"), systems.Length == 1 ? systems[0] : null, "workspace");
            var inputViews = Property(root, "views");
            foreach (var (key, level, scope) in StaticViews)
                foreach (var view in Rows(inputViews, key)) AddView(view, level, scope);
            foreach (var view in Rows(inputViews, "dynamicViews")) AddDynamicView(view);
            AddZoomLinks();

            // Report the workspace constructs without a ModelAtlas equivalent before the atomic import.
            foreach (var unsupported in new[] { "deploymentViews", "filteredViews", "customViews", "imageViews" })
                if (Rows(inputViews, unsupported).Any()) warnings.Add($"Skipped Structurizr {unsupported}.");
            if (Rows(model, "deploymentNodes").Any()) warnings.Add("Deployment nodes and instances are omitted.");
            if (Rows(model, "customElements").Any()) warnings.Add("Custom elements are omitted.");
            if (Property(inputViews, "configuration").ValueKind == JsonValueKind.Object)
                warnings.Add("View themes and styling are omitted.");
            notices.Add($"{views.Count} static views and {decisions.Count} decision records mapped.");
            var issues = ArchitectureInspection.Find(elements.Values.Select(e => e.Item), edges.Values, views.Values);
            return (views.Values.FirstOrDefault(d => d.Level == "Context")?.Id ?? views.Values.FirstOrDefault()?.Id ?? "",
                new("Structurizr workspace", Value(root, "name"), updatedViews > 0, newElements, elements.Count - newElements,
                    newEdges, edges.Count - newEdges, warnings.Distinct().ToArray())
                { Changes = changes.ToArray(), Notices = notices.Concat(issues).ToArray() });
        }

        Element AddElement(JsonElement row, string type, Element? parent = null)
        {
            var externalId = Need(row, "id");
            var id = Id("element", externalId);
            var existing = graph.Objects.FirstOrDefault(o => o.Id == id);
            var item = existing ?? new Element { Id = id, Status = Status, Domain = parent?.Domain ?? domain };
            Data.Check(elements.TryAdd(externalId, (item, row)), "Duplicate Structurizr element ID: " + externalId);
            var name = Need(row, "name");
            var external = Value(row, "location") switch
            {
                "External" => true, "Internal" => false, _ => (bool?)null
            };
            var tags = Data.Parts(Value(row, "tags"));
            if (tags.Contains("External", StringComparer.OrdinalIgnoreCase)) external = true;
            var description = Supplied(row, "description") ? Value(row, "description") : null;
            var technology = Supplied(row, "technology") ? Value(row, "technology") : null;
            var parentId = parent?.Id ?? "";
            if (existing == null)
            {
                graph.Objects.Add(item);
                newElements++;
            }
            else
            {
                Data.Check(Rules.Editable(org, seat, item), "An imported object is locked to its owner.", 403);
                RecordChanges(graph, changes, item, name, type, parentId, external, description, technology, version);
                if (parent != null && item.Domain != parent.Domain)
                    changes.Add(new(item.Name, "Domain", graph.Label(item.Domain), graph.Label(parent.Domain), AffectedViews(graph,item), true));
            }
            item.Name = name;
            item.Type = type;
            item.Parent = parentId;
            item.Domain = parent?.Domain ?? item.Domain;
            item.External = external ?? item.External;
            item.Summary = description ?? item.Summary;
            var url = Value(row, "url");
            if (url != "" && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
                item.Link = url;
            else if (url != "") warnings.Add("Only HTTP or HTTPS element links are imported.");
            item.Tags = WithTags(item.Tags, tags);
            item.Tech = WithTech(item.Tech, technology);
            if (!item.Tech.Contains(item.Icon)) item.Icon = "";
            if (Value(row, "group") != "" || Rows(row, "perspectives").Any()) warnings.Add("Element groups and perspectives are omitted.");
            return item;
        }

        void AddRelationship(JsonElement row, Element containing)
        {
            var alias = Need(row, "id");
            var source = Value(row, "sourceId");
            var from = containing;
            if (source != "" && elements.TryGetValue(source, out var mapped)) from = mapped.Item;
            if ((source != "" && !elements.ContainsKey(source)) || !elements.TryGetValue(Need(row, "destinationId"), out var destination))
            {
                warnings.Add($"Relationship {alias} references an unsupported element and was skipped.");
                return;
            }
            var id = Id("relationship", alias);
            var existing = graph.Connections.FirstOrDefault(e => e.Id == id);
            var edge = existing ?? new Edge { Id = id, Status = Status };
            Data.Check(edges.TryAdd(alias, edge), "Duplicate Structurizr relationship ID: " + alias);
            Data.Check(Rules.Editable(org, seat, from) && (existing == null || Rules.Editable(org, seat, graph.Objects.Find(existing.From))),
                "The imported relationship is locked to its owner.", 403);
            var description = Value(row, "description").Trim();
            var name = description.Length == 0 ? "Unlabeled relationship" : description[..Math.Min(description.Length, 1000)];
            var technology = Supplied(row, "technology") ? Value(row, "technology") : null;
            if (existing == null)
            {
                graph.Connections.Add(edge);
                newEdges++;
            }
            else RecordConnectionChanges(graph, changes, edge, name, from.Id, destination.Item.Id, technology);
            edge.Name = name;
            edge.Description = description.Length > name.Length ? description : edge.Description;
            edge.From = from.Id;
            edge.To = destination.Item.Id;
            edge.Tech = WithTech(edge.Tech, technology);
            edge.Tags = WithTags(edge.Tags, Data.Parts(Value(row, "tags")));
            if (Value(row, "linkedRelationshipId") != "") warnings.Add("Implied relationships are imported as separate relationships without their source lineage.");
            if (Value(row, "interactionStyle") != "" || Value(row, "url") != "" || Rows(row, "perspectives").Any())
                warnings.Add("Relationship interaction style, links and perspectives are omitted when present.");
        }

        void AddView(JsonElement row, string level, string scopeField)
        {
            var key = Need(row, "key");
            var focus = scopeField == "" ? null : Resolve(Need(row, scopeField));
            var id = Id("view", key);
            var existing = graph.Diagrams.FirstOrDefault(d => d.Id == id);
            var view = existing ?? new Diagram { Id = id, Domain = focus?.Domain ?? domain, Level = level };
            Data.Check(views.TryAdd(key, view), "Duplicate Structurizr view key: " + key);
            if (existing == null) graph.Diagrams.Add(view);
            else
            {
                updatedViews++;
                // Changing an imported view's C4 scope can invalidate its local placements and flow evidence.
                var before = view.Focus ?? view.Parent;
                var after = focus?.Id ?? "";
                if (view.Level != level || before != after)
                    changes.Add(new(view.Name, "View scope", Rules.DiagramLabel(view.Level) + " " + graph.Label(before),
                        Rules.DiagramLabel(level) + " " + graph.Label(after), [view.Name], true));
            }
            view.Name = Name(row, key);
            if (Value(row, "description") != "") warnings.Add("View descriptions are omitted. View titles and keys are retained.");
            view.Level = level;
            view.Focus = level == "Context" ? focus?.Id : null;
            view.Parent = level is "App" or "Component" ? focus!.Id : "";
            foreach (var position in Rows(row, "elements"))
            {
                var alias = Need(position, "id");
                if (!elements.TryGetValue(alias, out var element))
                {
                    warnings.Add($"View {key} omits unsupported element {alias}.");
                    continue;
                }
                if (element.Item.Id == view.Parent) continue;
                AddPlacement(view, element.Item.Id, position);
            }
            if (view.Focus != null) AddPlacement(view, view.Focus, default);
            foreach (var relation in Rows(row, "relationships"))
            {
                var alias = Need(relation, "id");
                if (!edges.TryGetValue(alias, out var edge) ||
                    Rules.VisibleEndpoint(graph, view, edge.From) == "" || Rules.VisibleEndpoint(graph, view, edge.To) == "")
                {
                    warnings.Add($"View {key} omits relationship {alias} because an endpoint is unavailable in the view.");
                    continue;
                }
                if (!view.Edges.Contains(edge.Id)) view.Edges.Add(edge.Id);
                if (Rows(relation, "vertices").Any() || Value(relation, "routing") != "")
                    warnings.Add("Per-view relationship routing is omitted.");
            }
            if (Property(row, "automaticLayout").ValueKind == JsonValueKind.Object)
                warnings.Add("Automatic layout settings are omitted. Unpositioned objects use the ModelAtlas grid.");
        }

        static void AddPlacement(Diagram view, string id, JsonElement position)
        {
            if (view.Places.Any(p => p.Object == id)) return;
            var i = view.Places.Count;
            var x = Coordinate(position, "x", 45 + i % 6 * 250);
            var y = Coordinate(position, "y", Math.Min(50 + i / 6 * 130, 10000));
            view.Places.Add(new(id, x, y));
        }

        static double Coordinate(JsonElement row, string key, int fallback) =>
            double.TryParse(Value(row, key), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n)
                ? Math.Clamp(n, -10000, 10000) : fallback;

        void AddDynamicView(JsonElement row)
        {
            var key = Need(row, "key");
            var steps = Rows(row, "relationships").Select(r => (Row: r, Edge: edges.GetValueOrDefault(Need(r, "id")))).ToArray();
            var numbered = steps.Select(s => int.TryParse(Value(s.Row, "order"), out var n) ? n : -1).ToArray();
            var scope = Value(row, "elementId");
            var scopeId = scope == "" ? "" : elements.GetValueOrDefault(scope).Item?.Id;
            var view = views.Values.FirstOrDefault(v => (scope == "" || v.Parent == scopeId || v.Focus == scopeId)
                && steps.All(s => s.Edge != null && v.Edges.Contains(s.Edge.Id)));
            if (steps.Length == 0 || view == null || numbered.Any(n => n < 0) || numbered.Distinct().Count() != numbered.Length)
            {
                warnings.Add($"Dynamic view {key} needs a supported static view and a linear sequence. It was skipped.");
                return;
            }
            var flowId = Id("dynamic", key);
            // Keep a locally edited scenario and its stable step references on repeated import.
            if (graph.Flows.Any(f => f.Id == flowId))
            {
                notices.Add($"Kept the existing scenario for dynamic view {key}.");
                return;
            }
            var flow = new Flow { Id = flowId, Name = Name(row, key), Diagram = view.Id, Author = seat.User };
            foreach (var i in Enumerable.Range(0, steps.Length).OrderBy(i => numbered[i]))
            {
                var (step, edge) = steps[i];
                var label = Value(step, "description");
                flow.Steps.Add(new Step { Id = Id("step", key, Value(step, "order")),
                    Name = label == "" ? edge!.Name : label, Type = "Message", Ref = edge!.Id,
                    Reverse = Property(step, "response").ValueKind == JsonValueKind.True });
            }
            graph.Flows.Add(flow);
        }

        void AddDocumentation(JsonElement docs, Element? owner, string scope = "")
        {
            var sections = Rows(docs, "sections").OrderBy(Order).Select(s => Value(s, "content")).Where(s => s != "").ToArray();
            if (sections.Length > 0)
            {
                if (owner == null) warnings.Add("Workspace documentation has no single system to attach to and was skipped.");
                else if (owner.Description == "") owner.Description = string.Join("\n\n", sections);
                else if (owner.Description != string.Join("\n\n", sections)) warnings.Add($"Kept the existing documentation for {owner.Name}; additional source text was omitted.");
                if (owner != null) notices.Add("Documentation and decision content are displayed as text, including Markdown or AsciiDoc markup.");
            }
            if (Rows(docs, "images").Any()) warnings.Add("Documentation and decision images are omitted.");
            if (Rows(docs, "decisions").Any())
                notices.Add("Documentation and decision content are displayed as text, including Markdown or AsciiDoc markup.");
            foreach (var row in Rows(docs, "decisions"))
            {
                var alias = Need(row, "id");
                var id = Id("decision", scope == "" ? owner?.Id ?? "" : scope, alias);
                Data.Check(decisions.Add(id), "Duplicate Structurizr decision ID in the same scope: " + alias);
                var target = owner;
                var sourceTarget = Value(row, "elementId");
                if (sourceTarget != "" && elements.TryGetValue(sourceTarget, out var mapped)) target = mapped.Item;
                else if (sourceTarget != "") warnings.Add($"Decision {alias} references an unsupported element.");
                if (target == null) notices.Add($"Decision {alias} has no system scope. Select it explicitly when publishing.");
                var status = Value(row, "status") switch
                {
                    "Accepted" => "Approved", "Rejected" => "Rejected", "Superseded" => "Superseded",
                    "Deprecated" => "Deprecated", _ => "In progress"
                };
                var existing = graph.Decisions.FirstOrDefault(d => d.Id == id);
                var title = Need(row, "title");
                var content = Value(row, "content");
                if (existing?.Status == "Approved" || existing?.Supersedes != null)
                {
                    if (existing.Name != title || existing.Description != content || existing.Status != status ||
                        (target != null && !existing.Related.Contains(target.Id)))
                        warnings.Add($"Approved decision {existing.Name} was kept. Use a follow-up decision to change approved content.");
                    continue;
                }
                var decision = existing ?? new Decision { Id = id };
                decision.Name = title;
                decision.Description = content;
                decision.Status = status;
                if (target != null) decision.Related = decision.Related.Append(target.Id).Distinct().ToArray();
                if (DateTimeOffset.TryParse(Value(row, "date"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date))
                    decision.Created = date;
                if (existing == null) graph.Decisions.Add(decision);
            }
        }

        void AddZoomLinks()
        {
            foreach (var view in views.Values)
                for (var i = 0; i < view.Places.Count; i++)
                {
                    var place = view.Places[i];
                    if (place.Zoom != "") continue;
                    var candidates = views.Values.Where(d => d.Parent == place.Object).Take(2).ToArray();
                    if (candidates.Length == 1) view.Places[i] = place with { Zoom = candidates[0].Id };
                }
        }

        Element Resolve(string alias) => elements.TryGetValue(alias, out var element)
            ? element.Item : throw new Fault("Unknown Structurizr view scope: " + alias);
        string[] WithTags(string[] existing, string[] tags) => existing.Concat(tags.Where(t => !BuiltInTags.Contains(t))
            .Select(t => Taxonomy(t, "Tag"))).Distinct().ToArray();
        string[] WithTech(string[] previous, string? value) => value == null ? previous :
            string.IsNullOrWhiteSpace(value) ? [] : [Taxonomy(value.Trim(), "Technology")];
        string Taxonomy(string name, string kind)
        {
            var match = graph.Taxonomy.FirstOrDefault(t => t.Kind == kind && t.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (match != null) return match.Id;
            var item = new Taxon { Name = name, Kind = kind };
            graph.Taxonomy.Add(item);
            return item.Id;
        }
    }
}
