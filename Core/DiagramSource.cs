using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ModelAtlas.Core;

/// <summary>Translates a bounded C4 dialect and reports fields the reader would lose before saving.</summary>
public static partial class DiagramSource
{
    // Capture unknown sketch fields so preview can name them instead of silently discarding them.
    public abstract record SourceRow
    {
        [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
    }
    public sealed record Node(string Id, string Name, string Type, string Parent = "", string? Description = null,
        bool External = false, string? Technology = null) : SourceRow;
    public sealed record Link(string From, string To, string Name, string? Technology = null, string? Id = null) : SourceRow;
    public sealed record Sketch(string Name, Node[] Nodes, Link[] Links, string? Level = null, string? Focus = null) : SourceRow;
    public sealed record ImportPreview(string Level, string Focus, bool UpdatesView, int NewObjects, int ReusedObjects,
        int NewConnections, int ReusedConnections, string[] Warnings);

    [GeneratedRegex(@"^(\w+)\((.*)\)\s*(\{)?$")]
    private static partial Regex Call();
    [GeneratedRegex("""\G\s*(?:"((?:[^"\\]|\\.)*)"|([^,"]*?))\s*(?:,|$)""")]
    private static partial Regex Args();

    // Run the same import and graph rules as the save against a detached graph. Preview is read-only.
    public static ImportPreview Preview(Graph g, Command c, Organization org, Seat seat)
    {
        var copy = Data.Copy(g);
        var (_, summary) = Apply(copy, c, org, seat, "latest", preview: true);
        Rules.Validate(copy);
        return summary;
    }

    public static Outcome Create(Graph g, Command c, Organization org, Seat seat, Session session)
    {
        var (diagram, summary) = Apply(g, c, org, seat, session.Version, preview: false);
        return new(diagram.Id, summary.UpdatesView ? "Diagram updated" : "Diagram created");
    }

    static (Diagram, ImportPreview) Apply(Graph g, Command c, Organization org, Seat seat, string version, bool preview)
    {
        var warnings = new List<string>();
        var title = c.Required("name");
        var input = c.Required("source");
        var format = Rules.Choice(c.V("format", "Mermaid"), "Mermaid", "Sketch");
        Sketch sketch;
        try
        {
            sketch = format == "Sketch" ? JsonSerializer.Deserialize<Sketch>(input, Data.Json) ?? throw new Fault("Invalid sketch.")
                : Parse(input, title, warnings);
        }
        catch (JsonException) { throw new Fault("Invalid JSON sketch."); }

        Data.Check(sketch.Nodes is { Length: > 0 } && sketch.Links != null, "Supply nodes and links.");
        var nodes = sketch.Nodes!;
        var links = sketch.Links!;
        Data.Check(nodes.All(n => n != null && !string.IsNullOrWhiteSpace(n.Id) && !string.IsNullOrWhiteSpace(n.Name)
            && n.Name.Length <= 1000 && Rules.Types.Contains(n.Type)), "Each node needs an alias, name and supported type.");
        Data.Check(links.All(l => l != null && !string.IsNullOrWhiteSpace(l.From) && !string.IsNullOrWhiteSpace(l.To) &&
            !string.IsNullOrWhiteSpace(l.Name) && l.Name.Length <= 1000), "Each relationship needs endpoints and a name.");
        foreach (var row in nodes.Cast<SourceRow>().Concat(links).Append(sketch))
            if (row.Extra?.Count > 0) warnings.Add($"Ignored {row.GetType().Name} fields: {string.Join(", ", row.Extra.Keys)}.");

        var ns = c.V("namespace");
        var viewKey = c.V("viewKey");
        Data.Check((ns == "") == (viewKey == ""), "Supply both a source namespace and a stable view key, or neither.");
        // Hash structured keys so aliases shared between views resolve to the same entity across renames and revisions.
        string Identity(string kind, params string[] parts) => ns == "" ? Data.Id() :
            "source-" + Data.Hash(JsonSerializer.Serialize(new[] { ns, kind }.Concat(parts)));
        var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var n in nodes) Data.Check(aliases.TryAdd(n.Id, Identity("object", n.Id)), "Duplicate source alias: " + n.Id);
        string Resolve(string? alias) => string.IsNullOrEmpty(alias) ? "" :
            aliases.TryGetValue(alias, out var id) ? id : throw new Fault("Unknown source alias: " + alias);
        var level = (sketch.Level ?? "Context") switch
        {
            "C4Context" or "Context" => "Context", "C4Container" or "Container" or "App" => "App",
            "C4Component" or "Component" => "Component", "Landscape" => "Landscape", _ => throw new Fault("Unsupported diagram level.")
        };
        bool Candidate(Node n) => level == "Component" ? n.Type is "App" or "Store" : n.Type == "System";
        var focusAlias = c.V("focusAlias", sketch.Focus ?? "");
        if (focusAlias == "" && level != "Landscape")
        {
            var candidates = nodes.Where(n => Candidate(n) && !n.External).ToArray();
            if (candidates.Length == 1) focusAlias = candidates[0].Id;
            else if (level is "App" or "Component" || sketch.Level != null && level == "Context")
                throw new Fault("Choose the focus alias from the source: " + string.Join(", ", nodes.Where(Candidate).Select(n => n.Id)));
        }
        if (focusAlias != "")
            Data.Check(level != "Landscape" && nodes.Any(n => n.Id == focusAlias && Candidate(n)), "Choose a focus alias of the correct C4 type.");
        var focus = Resolve(focusAlias);
        var viewId = Identity("view", viewKey);
        var existing = g.Diagrams.FirstOrDefault(d => d.Id == viewId);
        var d = existing ?? new Diagram { Id = viewId };
        d.Name = title;
        d.Domain = c.V("domain", d.Domain);
        d.Level = level;
        d.Focus = level == "Context" && focus != "" ? focus : null;
        d.Parent = level is "App" or "Component" ? focus : "";
        if (existing == null) g.Diagrams.Add(d);
        int newObjects = 0, newLinks = 0;

        // Only supplied descriptions and technologies replace local values. Other fields, including teams,
        // tags, layouts and decision links, remain attached to the existing records.
        string[] Technologies(string? value, string[] previous)
        {
            if (value == null) return previous;
            if (value == "") return [];
            var tech = g.Taxonomy.FirstOrDefault(t => t.Kind == "Technology" && t.Name.Equals(value, StringComparison.OrdinalIgnoreCase));
            if (tech == null)
            {
                tech = new Taxon { Name = value, Kind = "Technology" };
                g.Taxonomy.Add(tech);
            }
            return [tech.Id];
        }

        foreach (var n in nodes)
        {
            var id = Resolve(n.Id);
            var obj = g.Objects.FirstOrDefault(o => o.Id == id);
            if (obj == null)
            {
                obj = new Element { Id = id, Status = version == "latest" ? "Live" : "Future" };
                g.Objects.Add(obj);
                newObjects++;
            }
            else Data.Check(Rules.Editable(org, seat, obj), "An imported object is locked to its owner.", 403);
            obj.Name = n.Name;
            obj.Type = n.Type;
            // A second view can cite an existing container without redeclaring its entire ownership hierarchy.
            if (!string.IsNullOrEmpty(n.Parent)) obj.Parent = Resolve(n.Parent);
            else if (obj.Parent == "" && ((level == "App" && n.Type is "App" or "Store") || (level == "Component" && n.Type == "Component")))
                obj.Parent = focus;
            else if (n.Type is not ("App" or "Store" or "Component")) obj.Parent = "";
            obj.Domain = d.Domain;
            obj.External = n.External;
            obj.Summary = n.Description ?? obj.Summary;
            obj.Tech = Technologies(n.Technology,obj.Tech);
            if (!obj.Tech.Contains(obj.Icon)) obj.Icon = "";
        }

        // Represent the parent as the scope of a detailed view. Include peer systems and retain local placements
        // on repeat imports; source omission alone must never delete a documented scenario.
        var parentSystem = d.Parent == "" ? "" : g.Objects.Find(d.Parent).Parent;
        foreach (var n in nodes)
        {
            var id = Resolve(n.Id);
            bool visible = level switch
            {
                "App" => id != focus && (g.Objects.Find(id).Parent == focus || n.Type is "Actor" or "System" or "Group"),
                "Component" => id != focus && id != parentSystem && (n.Type != "Component" || g.Objects.Find(id).Parent == focus),
                _ => sketch.Level == null || n.Type is "System" or "Actor" or "Group"
            };
            if (visible && !d.Places.Any(p => p.Object == id))
            {
                var i = d.Places.Count;
                d.Places.Add(new(id, 45 + i % 3 * 250, 50 + i / 3 * 130));
            }
        }

        var seen = new HashSet<string>();
        foreach (var l in links)
        {
            string from = Resolve(l.From), to = Resolve(l.To);
            var id = string.IsNullOrEmpty(l.Id) ? Identity("edge-by-endpoints", l.From, l.To) : Identity("edge-by-id", l.Id);
            Data.Check(seen.Add(id), "Parallel relationships in a repeatable import need distinct Sketch link IDs.");
            var edge = g.Connections.FirstOrDefault(e => e.Id == id);
            if (edge == null)
            {
                edge = new Edge { Id = id, Status = version == "latest" ? "Live" : "Future" };
                g.Connections.Add(edge);
                newLinks++;
            }
            else Data.Check(Rules.Editable(org,seat,g.Objects.Find(edge.From)), "The imported relationship is locked to its owner.", 403);
            edge.Name = l.Name;
            edge.From = from;
            edge.To = to;
            edge.Tech = Technologies(l.Technology,edge.Tech);
            string a = Rules.VisibleEndpoint(g,d,from), b = Rules.VisibleEndpoint(g,d,to);
            if (a == "" || b == "" || a == b && from != to)
                warnings.Add($"Relationship “{l.Name}” is retained in the model but is outside the visible detail of this view.");
            else if (!d.Edges.Contains(id)) d.Edges.Add(id);
        }

        var notices = warnings.Distinct().ToArray();
        if (!preview && notices.Length != 0 && !c.Yes("acceptLoss"))
            throw new Fault(string.Join(" ", notices) + " Review the import and confirm the listed omissions.");
        return (d, new(Rules.DiagramLabel(level), focus == "" ? "" : g.Label(focus), existing != null,
            newObjects, nodes.Length - newObjects, newLinks, links.Length - newLinks, notices));
    }

    static Sketch Parse(string input, string name, List<string> warnings)
    {
        var nodes = new List<Node>();
        var links = new List<Link>();
        var parents = new Stack<string>();
        string? level = null;
        foreach (var raw in input.Split('\n'))
        {
            var line = raw.Trim();
            if (line == "" || line.StartsWith("%%")) continue;
            if (line.StartsWith("title "))
            {
                if (line[6..].Trim() != name) warnings.Add("The supplied diagram name replaces the source title.");
                continue;
            }
            if (line is "C4Context" or "C4Container" or "C4Component")
            {
                Data.Check(level == null, "Use a single C4 diagram declaration.");
                level = line;
                continue;
            }
            if (line == "}")
            {
                Data.Check(parents.Count > 0, "Unmatched closing brace.");
                parents.Pop();
                continue;
            }
            var call = Call().Match(line);
            Data.Check(call.Success, "Unsupported C4 statement: " + line);
            var op = call.Groups[1].Value;
            var arguments = call.Groups[2].Value;
            var matches = Args().Matches(arguments).Where(m => m.Length > 0).ToArray();
            Data.Check(matches.Sum(m => m.Length) == arguments.Length, "Invalid C4 arguments in " + op);
            var args = matches.Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value.Trim()).ToArray();
            Data.Check(args.Length >= 2, "Missing C4 arguments.");
            if (op == "Rel")
            {
                Data.Check(args.Length >= 3, "Relationship needs endpoints and a label.");
                links.Add(new(args[0], args[1], args[2], args.ElementAtOrDefault(3)));
                if (args.Length > 4) warnings.Add($"Ignored extra relationship arguments on {args[2]}.");
                continue;
            }
            var type = op.Replace("_Ext", "") switch
            {
                "System" or "System_Boundary" => "System", "Person" => "Actor",
                "Container" or "Container_Boundary" => "App", "ContainerDb" => "Store", "Component" => "Component",
                _ => throw new Fault("Unsupported C4 element: " + op)
            };
            // C4 places technology before description on containers and components. Boundary arguments
            // describe presentation and are never inferred to be an implementation technology.
            bool boundary = op.EndsWith("_Boundary");
            bool technical = !boundary && type is "App" or "Store" or "Component";
            int supported = boundary ? 2 : technical ? 4 : 3;
            nodes.Add(new(args[0], args[1], type, parents.TryPeek(out var parent) ? parent : "",
                boundary ? null : args.ElementAtOrDefault(technical ? 3 : 2), op.EndsWith("_Ext"),
                technical ? args.ElementAtOrDefault(2) : null));
            if (args.Length > supported) warnings.Add($"Ignored extra {op} arguments on {args[0]}.");
            if (call.Groups[3].Success) parents.Push(args[0]);
        }
        Data.Check(parents.Count == 0, "Unclosed C4 boundary.");
        return new(name, nodes.ToArray(), links.ToArray(), level);
    }
}
