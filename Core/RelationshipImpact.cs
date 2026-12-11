namespace ModelAtlas.Core;

public sealed record ReviewField(string Name, string Before, string After);
public sealed record ReviewTarget(string Id, string Name, string? Step = null, bool StartingOnly = false);
public sealed record RelationshipImpact(string Id, string Name, string Change, List<ReviewField> Fields,
    List<ReviewTarget> Diagrams, List<ReviewTarget> Steps, List<ReviewTarget> Decisions, List<ReviewTarget> Owners)
{
    // Index both versions once. Cascading deletes can remove every current diagram or message reference.
    public static List<RelationshipImpact> Compare(Draft draft, IEnumerable<Team> teams)
    {
        var changes = DraftReview.ChangedRelationships(draft.Base, draft.Model);
        if (changes.Count == 0) return [];
        var names = teams.ToDictionary(t => t.Id, t => t.Name);
        var before = new References(draft.Base, draft.BriefContext?.OwnerNames ?? names);
        var after = new References(draft.Model, names);
        var result = new List<RelationshipImpact>();
        foreach (var (id, name) in changes.OrderBy(p => p.Value, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Key, StringComparer.Ordinal))
        {
            var old = before.Edges.GetValueOrDefault(id);
            var proposed = after.Edges.GetValueOrDefault(id);
            var previousOwners = before.Owners(old);
            var currentOwners = after.Owners(proposed);
            var fields = CompareFields(old, proposed, before, after);
            if (!previousOwners.Select(t => t.Id).ToHashSet().SetEquals(currentOwners.Select(t => t.Id)))
                fields.Add(new("Owners", OwnerLabel(previousOwners), OwnerLabel(currentOwners)));
            result.Add(new(id, name, old == null ? "Added" : proposed == null ? "Removed" : "Changed", fields,
                Combine(before.Diagrams[id], after.Diagrams[id]), Combine(before.Steps[id], after.Steps[id]),
                Combine(before.Decisions[id], after.Decisions[id]), Combine(previousOwners, currentOwners)));
        }
        return result;
    }

    static string OwnerLabel(List<ReviewTarget> owners) =>
        owners.Count == 0 ? "Unassigned" : string.Join(", ", owners.Select(t => t.Name));

    // Prefer the proposed label, retaining a baseline-only reference as text instead of linking to a missing use.
    static List<ReviewTarget> Combine(IEnumerable<ReviewTarget> previous, IEnumerable<ReviewTarget> current) =>
        current.Concat(previous.Select(p => p with { StartingOnly = true })).DistinctBy(p => (p.Id, p.Step))
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Id, StringComparer.Ordinal).ToList();

    static List<ReviewField> CompareFields(Edge? a, Edge? b, References before, References after)
    {
        var rows = new List<ReviewField>();
        void Field(string name, string? old, string? proposed, string? oldLabel = null, string? newLabel = null)
        {
            if (old == proposed) return;
            // Distinct containers can have the same name. Preserve the identity of both endpoints in that case.
            if (oldLabel != null && oldLabel == newLabel && oldLabel != "")
            {
                oldLabel += " (" + old + ")";
                newLabel += " (" + proposed + ")";
            }
            rows.Add(new(name, Display(oldLabel ?? old), Display(newLabel ?? proposed)));
        }
        void Assignment(string name, string[]? old, string[]? proposed)
        {
            old ??= [];
            proposed ??= [];
            if (!old.ToHashSet().SetEquals(proposed))
                rows.Add(new(name, Display(string.Join(", ", old.Select(before.Label))), Display(string.Join(", ", proposed.Select(after.Label)))));
        }
        Field("Name", a?.Name, b?.Name);
        Field("Sender", a?.From, b?.From, before.Label(a?.From), after.Label(b?.From));
        Field("Receiver", a?.To, b?.To, before.Label(a?.To), after.Label(b?.To));
        Field("Via", a?.Via ?? "", b?.Via ?? "", before.Label(a?.Via), after.Label(b?.Via));
        Field("Direction", a?.Direction, b?.Direction);
        Field("Status", a?.Status, b?.Status);
        Field("Description", a?.Description ?? "", b?.Description ?? "");
        Assignment("Protocol / technology", a?.Tech, b?.Tech);
        Assignment("Tags", a?.Tags, b?.Tags);
        return rows;
    }

    static string Display(string? s) => string.IsNullOrEmpty(s) ? "—" : s;

    // Only explicit diagram edges, message references and decision links are evidence of impact.
    sealed class References
    {
        public readonly Dictionary<string, Edge> Edges;
        public readonly ILookup<string, ReviewTarget> Diagrams, Steps, Decisions;
        readonly Dictionary<string, Element> objects;
        readonly Dictionary<string, Taxon> taxonomy;
        readonly Dictionary<string, string> ownerNames;

        public References(Graph graph, Dictionary<string, string> ownerNames)
        {
            this.ownerNames = ownerNames;
            Edges = graph.Connections.ToDictionary(e => e.Id);
            objects = graph.Objects.ToDictionary(o => o.Id);
            taxonomy = graph.Taxonomy.ToDictionary(t => t.Id);
            Diagrams = graph.Diagrams.SelectMany(d => d.Edges.Select(id => (id, target: new ReviewTarget(d.Id, d.Name))))
                .ToLookup(p => p.id, p => p.target);
            Steps = graph.Flows.SelectMany(f => f.Steps.Select((s, i) => (step: s, number: i + 1))
                .Where(p => p.step.Type == "Message").Select(p => (p.step.Ref,
                    target: new ReviewTarget(f.Id, $"{f.Name} · Step {p.number} · {p.step.Name}", p.step.Id))))
                .ToLookup(p => p.Ref, p => p.target);
            Decisions = graph.Decisions.SelectMany(d => d.Related.Select(id => (id, target: new ReviewTarget(d.Id, d.Name))))
                .ToLookup(p => p.id, p => p.target);
        }

        public string Label(string? id) => id == null ? "" : objects.GetValueOrDefault(id)?.Name ?? taxonomy.GetValueOrDefault(id)?.Name ?? id;

        // Connections have no team field. Use the explicitly assigned teams on the sender, receiver and intermediary.
        public List<ReviewTarget> Owners(Edge? edge) => edge == null ? [] : new[] { edge.From, edge.To, edge.Via }
            .Where(objects.ContainsKey).SelectMany(id => objects[id].Teams).Distinct()
            .Select(id => new ReviewTarget(id, ownerNames.GetValueOrDefault(id, id))).OrderBy(t => t.Name).ToList();
    }
}
