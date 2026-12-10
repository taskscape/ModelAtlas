using System.Text.Json;
using System.Text.RegularExpressions;

namespace ModelAtlas.Core;
/// <summary>Translates a constrained, documented interchange dialect in one model transaction.</summary>
public static partial class DiagramSource
{
    public sealed record Node(string Id, string Name, string Type, string Parent = "", string Description = "", bool External = false);
    public sealed record Link(string From, string To, string Name);
    public sealed record Sketch(string Name, Node[] Nodes, Link[] Links);
    [GeneratedRegex(@"^(\w+)\((.*)\)\s*(\{)?$")]
    private static partial Regex Call();
    [GeneratedRegex(@"(?:^|,)\s*(?:""((?:[^""\\]|\\.)*)""|([^,]+))\s*")]
    private static partial Regex Args();
    public static Outcome Create(Graph g, Command c)
    {
        var input = c.Required("source");
        Sketch sketch;
        try
        {
            sketch = c.V("format", "Mermaid") == "Sketch" ? JsonSerializer.Deserialize<Sketch>(input, Data.Json) ?? throw new Fault("Invalid sketch.") : Parse(input, c.Required("name"));
        }
        catch (JsonException)
        {
            throw new Fault("Invalid JSON sketch.");
        }

        Data.Check(sketch.Nodes is { Length: > 0 } && sketch.Links != null, "Supply nodes and links.");
        // Nullable annotations do not validate JSON rows. Reject malformed required members before building any model state.
        Data.Check(sketch.Nodes!.All(n => n != null && !string.IsNullOrWhiteSpace(n.Id) &&
            !string.IsNullOrWhiteSpace(n.Name) && n.Name.Length <= 1000 && Rules.Types.Contains(n.Type)),
            "Each sketch node requires an ID, a name of at most 1,000 characters, and a valid type.");
        Data.Check(sketch.Links!.All(l => l != null && !string.IsNullOrWhiteSpace(l.From) &&
            !string.IsNullOrWhiteSpace(l.To) && !string.IsNullOrWhiteSpace(l.Name) && l.Name.Length <= 1000),
            "Each sketch link requires sender and receiver aliases and a name of at most 1,000 characters.");
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var n in sketch.Nodes!)
        {
            Data.Check(!string.IsNullOrWhiteSpace(n.Id) && ids.TryAdd(n.Id, Data.Id()), "Duplicate or empty source alias.");
        }

        string Resolve(string? alias) => alias is null or "" ? "" : ids.TryGetValue(alias, out var id) ? id : throw new Fault("Unknown alias: " + alias);
        // Resolve all references up front so malformed later rows cannot partially modify direct callers' graphs either.
        foreach (var node in sketch.Nodes) _ = Resolve(node.Parent);
        foreach (var link in sketch.Links!) { _ = Resolve(link.From); _ = Resolve(link.To); }
        var diagram = new Diagram
        {
            Name = c.Required("name"),
            Domain = c.V("domain", "default")
        };
        foreach (var n in sketch.Nodes)
        {
            var obj = new Element
            {
                Id = ids[n.Id],
                Name = n.Name,
                Type = n.Type,
                Parent = Resolve(n.Parent),
                Summary = n.Description,
                External = n.External,
                Domain = diagram.Domain
            };
            g.Objects.Add(obj);
            int i = diagram.Places.Count;
            diagram.Places.Add(new(obj.Id, 45 + (i % 3) * 250, 50 + (i / 3) * 130));
        }

        foreach (var l in sketch.Links!)
        {
            var edge = new Edge
            {
                Name = l.Name,
                From = Resolve(l.From),
                To = Resolve(l.To)
            };
            g.Connections.Add(edge);
            diagram.Edges.Add(edge.Id);
        }

        g.Diagrams.Add(diagram);
        return new(diagram.Id, "Diagram created");
    }

    static Sketch Parse(string input, string name)
    {
        var nodes = new List<Node>();
        var links = new List<Link>();
        var parents = new Stack<string>();
        foreach (var raw in input.Split('\n'))
        {
            var line = raw.Trim();
            if (line == "" || line.StartsWith("%%") || line is "C4Context" or "C4Container" or "C4Component" || line.StartsWith("title "))
                continue;
            if (line == "}")
            {
                Data.Check(parents.Count > 0, "Unmatched closing brace.");
                parents.Pop();
                continue;
            }

            var call = Call().Match(line);
            Data.Check(call.Success, "Unsupported C4 statement: " + line);
            var op = call.Groups[1].Value;
            var args = Args().Matches(call.Groups[2].Value).Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value.Trim()).ToArray();
            Data.Check(args.Length >= 2, "Missing C4 arguments.");
            if (op == "Rel")
            {
                Data.Check(args.Length >= 3, "Relationship needs endpoints and a label.");
                links.Add(new(args[0], args[1], args[2]));
                continue;
            }

            var type = op.Replace("_Ext", "") switch
            {
                "System" or "System_Boundary" => "System",
                "Person" => "Actor",
                "Container" or "Container_Boundary" => "App",
                "ContainerDb" => "Store",
                "Component" => "Component",
                _ => throw new Fault("Unsupported C4 element: " + op)};
            nodes.Add(new(args[0], args[1], type, parents.Count > 0 ? parents.Peek() : "", args.Length > 2 ? args[^1] : "", op.EndsWith("_Ext")));
            if (call.Groups[3].Success)
                parents.Push(args[0]);
        }

        Data.Check(parents.Count == 0, "Unclosed C4 boundary.");
        return new(name, nodes.ToArray(), links.ToArray());
    }
}
