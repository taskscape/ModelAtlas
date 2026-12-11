using System.Text.Json;
using System.Text.Json.Nodes;

namespace ModelAtlas.Core;

// The Git schema is an allowlist. Security records and operational queues have no representation here.
internal sealed class GitRecords
{
    internal const string Root = "model-atlas/";
    readonly Dictionary<string, string> files;
    GitRecords(Dictionary<string, string> files) => this.files = files;
    // Common IDs are readable in Git tools. Hash free-form IDs to keep filenames portable and collision-safe.
    static string Key(string value) => value.Length is > 0 and <= 80 &&
        value.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_') ? "id-" + value : "hash-" + Data.Hash(value);
    void Put<T>(string path, T value) => files.Add(Root + path + ".json", JsonSerializer.Serialize(value, Data.Json) + "\n");
    T Get<T>(string path) => JsonSerializer.Deserialize<T>(files[Root + path + ".json"], Data.Json)!;
    // Older Git snapshots lack this optional record. Preserve its absence across decode/encode validation.
    BriefContext? ReadBriefContext(string folder) => files.ContainsKey(Root + folder + "/brief-context.json")
        ? Get<BriefContext>(folder + "/brief-context") : null;
    IEnumerable<T> Rows<T>(string directory)
    {
        var prefix = Root + directory + "/";
        return files.Where(p => p.Key.StartsWith(prefix, StringComparison.Ordinal) &&
            !p.Key.AsSpan(prefix.Length).Contains('/')).Select(p => JsonSerializer.Deserialize<T>(p.Value, Data.Json)!);
    }
    void Items<T>(string path, IEnumerable<T> items) where T : Item
    {
        foreach (var item in items) Put(path + "/" + Key(item.Id), item);
    }

    // Only architecture audit events travel with the model. Account operations can contain names and emails.
    static readonly HashSet<string> Actions = new(("object connection flow step step-operation diagram diagram-group " +
        "assign-diagram-group remove-diagram-group diagram-from-source duplicate-objects duplicate-diagram duplicate-flow " +
        "detach-connection remove-connection remove-object remove-flow reuse-connection domain place unplace move move-selection " +
        "batch-objects batch-connections taxonomy pin decision landscape draft archive merge snapshot revert schedule " +
        "import undo-edit redo-edit comment reply resolve settings").Split(' '));
    static bool Portable(Entry e) => e.Land != "" && (e.Action.StartsWith("Viewed ", StringComparison.Ordinal) ||
        e.Action == "Weekly snapshot" || Actions.Contains(e.Action.Split(" · ", 2)[0]));

    record Settings(int Format, string Id, string Name, string Plan, bool Sharing, bool McpWrite, string JoinDomain, string[] FederatedDomains);
    record LandInfo(string Id, string Name, bool Weekly, string LastWeekly);
    record VersionInfo(string Id, string Name, string Notes, DateTimeOffset Created);
    record DraftInfo(string Id, string Name, string Notes, DateTimeOffset Created, DateTimeOffset Edited, string Author, string Status, List<string> Contributors);
    record Undo(string User, string Version, string Diagram, long Position, bool Applied, DiagramEdit Entry);
    record ObjectRow(int Index, ObjectEvent Event);

    public static Dictionary<string, string> Encode(Organization org)
    {
        var writer = new GitRecords([]);
        writer.Put("organization", new Settings(1, org.Id, org.Name, org.Plan, org.Sharing, org.McpWrite, org.JoinDomain, org.FederatedDomains));
        writer.Events("history", org.Audit.Where(Portable));
        foreach (var land in org.Landscapes)
        {
            var path = "landscapes/" + Key(land.Id);
            writer.Put(path, new LandInfo(land.Id, land.Name, land.Weekly, land.LastWeekly));
            writer.GraphFiles(path + "/model", land.Model);
            writer.Items(path + "/discussions", land.Comments);
            writer.Events(path + "/visits", land.Visits);
            writer.Events(path + "/diagram-edits", land.DiagramEdits);
            foreach (var (id, entries) in land.ObjectEvents)
                for (int i = 0; i < entries.Count; i++)
                    writer.Put(path + "/object-history/" + Key(id) + "-" + i, new ObjectRow(i, entries[i]));
            foreach (var h in land.EditorHistory)
            {
                long sequence = -1;
                for (int i = 0; i < h.Entries.Count; i++)
                {
                    var edit = h.Entries[i];
                    sequence = edit.GitSequence ?? sequence + 1;
                    writer.Put(path + "/editor-history/" + Key(edit.Id),
                        new Undo(h.User, h.Version, h.Diagram, sequence, i < h.Position, edit with { GitSequence = null }));
                }
            }
            foreach (var v in land.Versions)
            {
                var folder = path + "/snapshots/" + Key(v.Id);
                writer.Put(folder, new VersionInfo(v.Id, v.Name, v.Notes, v.Created));
                if (v.BriefContext != null) writer.Put(folder + "/brief-context", v.BriefContext);
                writer.GraphFiles(folder + "/model", v.Model);
            }
            foreach (var d in land.Drafts)
            {
                var folder = path + "/drafts/" + Key(d.Id);
                writer.Put(folder, new DraftInfo(d.Id, d.Name, d.Notes, d.Created, d.Edited, d.Author, d.Status, d.Contributors));
                if (d.BriefContext != null) writer.Put(folder + "/brief-context", d.BriefContext);
                writer.GraphFiles(folder + "/model", d.Model);
                writer.GraphFiles(folder + "/base", d.Base);
            }
        }
        return writer.files;
    }

    void Events<T>(string path, IEnumerable<T> entries)
    {
        // Immutable activity rows need stable independent names even when two sessions append concurrently.
        var counts = new Dictionary<string, int>();
        foreach (var entry in entries)
        {
            var hash = Key(JsonSerializer.Serialize(entry, Data.Json));
            var occurrence = counts.GetValueOrDefault(hash);
            counts[hash] = occurrence + 1;
            Put(path + "/" + hash + "-" + occurrence, entry);
        }
    }

    void GraphFiles(string p, Graph g)
    {
        Items(p + "/objects", g.Objects);
        Items(p + "/relationships", g.Connections);
        Items(p + "/diagrams", g.Diagrams);
        Items(p + "/diagram-groups", g.DiagramGroups);
        Items(p + "/flows", g.Flows);
        Items(p + "/domains", g.Domains);
        Items(p + "/taxonomy", g.Taxonomy);
        Items(p + "/decisions", g.Decisions);
        Items(p + "/tag-groups", g.TagGroups);
    }

    Graph GraphAt(string p) => new() {
        Objects = Rows<Element>(p + "/objects").ToList(), Connections = Rows<Edge>(p + "/relationships").ToList(),
        Diagrams = Rows<Diagram>(p + "/diagrams").ToList(), DiagramGroups = Rows<Item>(p + "/diagram-groups").ToList(),
        Flows = Rows<Flow>(p + "/flows").ToList(), Domains = Rows<Item>(p + "/domains").ToList(),
        Taxonomy = Rows<Taxon>(p + "/taxonomy").ToList(), Decisions = Rows<Decision>(p + "/decisions").ToList(),
        TagGroups = Rows<Item>(p + "/tag-groups").ToList()
    };

    // Overlay only portable fields so authorization, shares and delivery secrets always come from local storage.
    public static void Restore(Organization org, Dictionary<string, string> files, long revision, bool validate = false)
    {
        var r = new GitRecords(files);
        var settings = r.Get<Settings>("organization");
        Data.Check(settings.Format == 1 && settings.Id == org.Id, "This Git repository belongs to another organization or format.");
        org.Name = settings.Name;
        org.Plan = Rules.Choice(settings.Plan, "Free", "Growth", "Scale", "Enterprise");
        org.Sharing = settings.Sharing;
        org.McpWrite = settings.McpWrite;
        org.JoinDomain = settings.JoinDomain;
        org.FederatedDomains = settings.FederatedDomains;
        org.Audit = org.Audit.Where(e => !Portable(e)).Concat(r.Rows<Entry>("history")).OrderBy(e => e.Time).ToList();
        var lands = new List<Landscape>();
        foreach (var info in r.Rows<LandInfo>("landscapes"))
        {
            var p = "landscapes/" + Key(info.Id);
            var land = org.Landscapes.FirstOrDefault(l => l.Id == info.Id) ?? new Landscape { Id = info.Id };
            land.Name = info.Name; land.Revision = revision; land.Weekly = info.Weekly; land.LastWeekly = info.LastWeekly;
            land.Model = r.GraphAt(p + "/model");
            land.Comments = r.Rows<Discussion>(p + "/discussions").ToList();
            land.Visits = r.Rows<Visit>(p + "/visits").OrderBy(v => v.At).ToList();
            land.DiagramEdits = r.Rows<DiagramEditEvent>(p + "/diagram-edits").OrderBy(v => v.At).ToList();
            land.ObjectEvents = r.Rows<ObjectRow>(p + "/object-history").GroupBy(x => x.Event.Object)
                .ToDictionary(g => g.Key, g => g.OrderBy(x => x.Index).Select(x => x.Event).ToList());
            land.EditorHistory = r.Rows<Undo>(p + "/editor-history").GroupBy(x => (x.User, x.Version, x.Diagram))
                .Select(g => new DiagramHistory { User = g.Key.User, Version = g.Key.Version, Diagram = g.Key.Diagram,
                    Entries = g.OrderByDescending(x => x.Applied).ThenBy(x => x.Position).ThenBy(x => x.Entry.Id, StringComparer.Ordinal)
                        .Select(x => x.Entry with { GitSequence = x.Position }).ToList(), Position = g.Count(x => x.Applied) }).ToList();
            land.Versions = r.Rows<VersionInfo>(p + "/snapshots").OrderBy(v => v.Created).Select(v => new Snapshot {
                BriefContext = r.ReadBriefContext(p + "/snapshots/" + Key(v.Id)),
                Id = v.Id, Name = v.Name, Notes = v.Notes, Created = v.Created, Model = r.GraphAt(p + "/snapshots/" + Key(v.Id) + "/model") }).ToList();
            land.Drafts = r.Rows<DraftInfo>(p + "/drafts").OrderBy(d => d.Created).Select(d => new Draft {
                BriefContext = r.ReadBriefContext(p + "/drafts/" + Key(d.Id)),
                Id = d.Id, Name = d.Name, Notes = d.Notes, Created = d.Created, Edited = d.Edited, Author = d.Author, Status = d.Status,
                Contributors = d.Contributors, Revision = revision, Base = r.GraphAt(p + "/drafts/" + Key(d.Id) + "/base"),
                Model = r.GraphAt(p + "/drafts/" + Key(d.Id) + "/model") }).ToList();
            if (validate)
            {
                // Restored live and historical models follow the same structural rules.
                Rules.Validate(land.Model);
                foreach (var g in land.Versions.Select(v => v.Model).Concat(land.Drafts.SelectMany(d => new[] { d.Model, d.Base })))
                    Rules.Validate(g);
            }
            lands.Add(land);
        }
        org.Landscapes = lands;
        if (validate)
        {
            Data.Check(lands.Count > 0, "The Git repository has no landscapes.");
            // Reject unknown records and injected private properties, but allow human edits and formatting.
            var expected = Encode(org);
            Data.Check(expected.Count == files.Count && expected.All(p => files.TryGetValue(p.Key, out var raw) &&
                JsonNode.DeepEquals(JsonNode.Parse(p.Value), JsonNode.Parse(raw))), "Invalid Git record path, reference or content.");
        }
    }
}
