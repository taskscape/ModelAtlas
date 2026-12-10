using System.Text.Json;
using System.Text.Json.Nodes;
using YamlDotNet.Serialization;

namespace ModelAtlas.Core;
public static class ImportFile
{
    public static void Apply(Graph g, string content, bool prune)
    {
        // Malformed rows/duplicate keys are terminal input errors, not infrastructure failures to retry forever.
        try { ApplyCore(g, content, prune); }
        catch (Exception error) when (error is JsonException or InvalidOperationException or ArgumentException or FormatException)
        { throw new Fault("Invalid import schema or row."); }
    }

    static void ApplyCore(Graph g, string content, bool prune)
    {
        Data.Check(content.Length <= 2_000_000, "Import exceeds two megabytes.");
        JsonObject root;
        try
        {
            if (content.TrimStart().StartsWith('{'))
                root = JsonNode.Parse(content) as JsonObject ?? throw new Fault("Import requires an object document.");
            else
            {
                var yaml = new DeserializerBuilder().WithDuplicateKeyChecking().Build().Deserialize<object>(content);
                // YAML null/scalar documents are invalid input, not unexpected failures for the worker to retry.
                root = JsonNode.Parse(new SerializerBuilder().JsonCompatible().Build().Serialize(yaml)) as JsonObject
                    ?? throw new Fault("Import requires an object document.");
            }
        }
        catch (Exception e) when (e is JsonException or YamlDotNet.Core.YamlException or InvalidOperationException or ArgumentException or FormatException)
        {
            throw new Fault("Invalid JSON or YAML import.");
        }

        string Field(JsonNode? n, string k, string fallback = "") => n?[k]?.ToString() ?? fallback;
        // An omitted collection retains its existing empty-import semantics; a supplied malformed collection must never mean deletion.
        JsonArray? ArrayField(JsonObject row, string key)
        {
            if (!row.ContainsKey(key)) return null;
            return row[key] as JsonArray ?? throw new Fault($"Import {key} must be an array.");
        }
        JsonNode[] Rows(string key) => ArrayField(root, key)?.Select(x =>
            x is JsonObject ? x : throw new Fault($"Import {key} requires object rows.")).ToArray() ?? [];
        Data.Check(!root.ContainsKey("objects") && !root.ContainsKey("diagrams"), "Use the import schema, not a model export.");
        Data.Check(new[] { "modelObjects", "modelConnections", "tags", "tagGroups" }.Any(root.ContainsKey), "Use the import schema, not a model export.");
        // Validate all collection shapes before changing any graph state, including collections encountered late during import.
        var collections = new[] { "modelObjects", "modelConnections", "tags", "tagGroups" }.ToDictionary(key => key, Rows);
        var prefix = "import-" + Data.Hash(Field(root, "namespace", "default"))[..12] + "-";
        string Key(string id) => id == "" ? "" : prefix + id;
        string KeyOf(JsonNode n)
        {
            var id = Field(n, "id");
            Data.Check(id.Length is> 0 and < 150, "Missing or invalid import ID.");
            return Key(id);
        }

        // Wrongly typed reference lists must not silently clear assignments; validate their members before any mutation too.
        string[] Refs(JsonNode n, string field) => ArrayField(n.AsObject(), field)?.Select(x =>
            x is JsonValue value && value.TryGetValue<string>(out var id) && !string.IsNullOrWhiteSpace(id)
                ? Key(id) : throw new Fault($"Import {field} requires nonempty string references.")).ToArray() ?? [];
        foreach (var row in collections["modelObjects"].Concat(collections["modelConnections"]))
            foreach (var field in new[] { "tagIds", "technologyIds", "groupIds" }) _ = Refs(row, field);
        var rows = collections["modelObjects"];
        var domains = rows.Where(n => Field(n, "type") == "domain").ToDictionary(KeyOf);
        var groups = collections["tagGroups"].ToDictionary(KeyOf, n => Field(n, "name"));
        var keep = new HashSet<string>();
        foreach (var(id, name)in groups)
        {
            keep.Add(id);
            g.TagGroups.RemoveAll(x => x.Id == id);
            g.TagGroups.Add(new() { Id = id, Name = name });
        }

        foreach (var n in collections["tags"])
        {
            var id = KeyOf(n);
            keep.Add(id);
            g.Taxonomy.RemoveAll(i => i.Id == id);
            g.Taxonomy.Add(new() { Id = id, Name = Field(n, "name"), Group = groups.GetValueOrDefault(Key(Field(n, "groupId")), "Imported"), Color = Field(n, "color", "#577793") });
        }

        foreach (var(id, n)in domains)
        {
            keep.Add(id);
            g.Domains.RemoveAll(d => d.Id == id);
            g.Domains.Add(new() { Id = id, Name = Field(n, "name") });
        }

        foreach (var n in rows.Where(n => Field(n, "type") != "domain"))
        {
            var id = KeyOf(n);
            Data.Check(keep.Add(id), "Duplicate import ID.");
            var name = Field(n, "name");
            var type = Field(n, "type") == "database" ? "Store" : Rules.Types.FirstOrDefault(x => x.Equals(Field(n, "type"), StringComparison.OrdinalIgnoreCase)) ?? throw new Fault("Unknown object type.");
            var parent = Key(Field(n, "parentId"));
            var domain = g.Domains.Any(x => x.Id == parent) ? parent : "default";
            var obj = g.Objects.FirstOrDefault(x => x.Id == id) ?? new Element
            {
                Id = id
            };
            if (!g.Objects.Contains(obj))
                g.Objects.Add(obj);
            obj.ImportMetadata = n.DeepClone().AsObject();
            obj.Name = name;
            obj.Type = type;
            obj.Parent = parent == domain ? "" : parent;
            obj.Domain = domain;
            obj.Summary = Field(n, "displayDescription", obj.Summary);
            obj.Description = Field(n, "description", obj.Description);
            obj.Tags = Refs(n, "tagIds");
            if (n["external"] != null)
                obj.External = Field(n, "external").Equals("true", StringComparison.OrdinalIgnoreCase);
            if (n["status"] != null)
                obj.Status = Rules.Statuses.FirstOrDefault(x => x.Equals(Field(n, "status"), StringComparison.OrdinalIgnoreCase)) ?? obj.Status;
            obj.Tech = Refs(n, "technologyIds");
            foreach (var tech in obj.Tech)
            {
                keep.Add(tech);
                if (!g.Taxonomy.Any(t => t.Id == tech))
                    g.Taxonomy.Add(new() { Id = tech, Name = tech[prefix.Length..], Kind = "Technology" });
            }

            obj.Icon = Key(Field(n["icon"], "technologyId"));
            obj.Groups = Refs(n, "groupIds");
        }

        foreach (var n in rows.Where(n => Field(n, "type") != "domain"))
        {
            var obj = g.Objects.Find(KeyOf(n));
            var p = obj;
            var seen = new HashSet<string>();
            while (p.Parent != "")
            {
                Data.Check(seen.Add(p.Id), "Cyclic parent reference.");
                p = g.Objects.Find(p.Parent);
            }

            obj.Domain = p.Domain;
        }

        foreach (var n in collections["modelConnections"])
        {
            var id = KeyOf(n);
            Data.Check(keep.Add(id), "Duplicate import ID.");
            var prior = g.Connections.FirstOrDefault(e => e.Id == id);
            var status = Rules.Statuses.FirstOrDefault(s => s.Equals(Field(n, "status"), StringComparison.OrdinalIgnoreCase)) ?? prior?.Status ?? "Live";
            g.Connections.RemoveAll(x => x.Id == id);
            g.Connections.Add(new() { Id = id, Status = status, Name = Field(n, "name"), From = Key(Field(n, "originId")), To = Key(Field(n, "targetId")), Via = Key(Field(n, "viaId")), Tags = Refs(n, "tagIds"), Direction = Field(n, "direction", "outgoing") switch
            {
                "bidirectional" => "Bidirectional",
                "none" => "Undirected",
                _ => "One-way"
            } });
        }

        if (prune)
        {
            bool stale(Item i) => i.Id.StartsWith(prefix, StringComparison.Ordinal) && !keep.Contains(i.Id);
            var ids = g.Objects.Where(stale).Select(x => x.Id).ToHashSet();
            g.Connections.RemoveAll(x => stale(x));
            ModelCommands.DeleteObjects(g, ids);
            g.Domains.RemoveAll(x => stale(x));
            g.TagGroups.RemoveAll(x => stale(x));
            g.Taxonomy.RemoveAll(x => stale(x));
        }
    }
}
