using System.Text;
using System.Text.Json.Serialization;
using System.Xml.Linq;

namespace ModelAtlas.Core;

// Capture the explicit decision link so a saved review can open the decision as it stood in that version.
public sealed record BriefQuestion(string Diagram, string Text,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Decision = null)
{
    public static BriefQuestion From(Discussion thread) => new(thread.Diagram, thread.Name, thread.Decision);
}
public sealed record BriefContext(BriefQuestion[] Questions, Dictionary<string, string> OwnerNames)
{
    // Keep only information a brief can publish. Replies, accounts and team memberships stay out of version records.
    public static BriefContext Capture(Landscape land, Organization org)
    {
        var owners = land.Model.Objects.SelectMany(o => o.Teams).ToHashSet();
        return new(land.Comments.Where(c => c.Type == "Question" && !c.Resolved)
                .Select(BriefQuestion.From).ToArray(),
            org.Teams.Where(t => owners.Contains(t.Id)).ToDictionary(t => t.Id, t => t.Name));
    }
}

public static class SystemBrief
{
    // The exported document uses local fragments and inline artwork to work offline and in print.
    const string Style = """
        *{box-sizing:border-box}body{max-width:60rem;margin:auto;padding:2rem;color:#173042;font:1rem/1.5 system-ui,sans-serif}
        h1,h2,h3{line-height:1.2}h2{border-bottom:1px solid #aebdc3;padding-bottom:.4rem;margin-top:2rem}
        a{color:#185577}figure{margin:1rem 0}svg{display:block;width:100%;height:auto;margin:.5rem 0}
        li{margin:.35rem 0}body{overflow-wrap:anywhere}
        @media print{body{padding:0;font-size:10pt}figure,article,li{break-inside:avoid}h2,h3{break-after:avoid}}
        """;

    internal static string C4Type(Element o) => o.Type switch
    {
        "Actor" => "Person", "App" => "Container · Application", "Store" => "Container · Data store",
        "System" when o.External => "External software system", "System" => "Software system", _ => o.Type
    };

    // Hash model IDs only for HTML anchors so arbitrary imported identifiers can be followed safely.
    static string Anchor(string id) => "item-" + Data.Hash(id);
    static XElement Link(Item item) => new("a", new XAttribute("href", "#" + Anchor(item.Id)), item.Name);
    static XAttribute Id(Item item) => new("id", Anchor(item.Id));
    static XElement? Paragraph(string value) => string.IsNullOrWhiteSpace(value) ? null : new("p", value);
    static XElement Section(string name, params object?[] contents) => new("section", new XElement("h2", name), contents);

    // Share membership logic with the preview. Only legacy context views need placement-based inference.
    public static IEnumerable<Diagram> DiagramsFor(Graph g, string systemId) => g.Diagrams.Where(d =>
        d.Level == "App" && d.Parent == systemId || d.Level == "Context" &&
        (d.Focus != null ? d.Focus == systemId : d.Places.Any(p => p.Object == systemId) &&
            (d.Places.Any(p => p.Object == systemId && p.Zoom != "") ||
             d.Places.Select(p => g.Objects.Find(p.Object)).Where(o => o.Type == "System" && !o.External)
                 .Select(o => o.Id).SequenceEqual([systemId]))))
        .OrderByDescending(d => d.Level == "Context").ThenBy(d => d.Name, StringComparer.Ordinal).ThenBy(d => d.Id);

    public static Download File(Graph graph, Landscape land, Organization org, string version, string systemId)
    {
        var system = graph.Objects.Find(systemId);
        Data.Check(system.Type == "System", "Choose a software system for the C4 brief.");
        var saved = version == "latest" ? null : land.Drafts.Cast<Snapshot>().Concat(land.Versions).Find(version);
        var context = saved == null ? BriefContext.Capture(land, org) : saved.BriefContext;
        var edition = saved switch
        {
            Draft draft => $"Draft · {draft.Name} · revision {draft.Revision} · {draft.Id}",
            Snapshot snapshot => $"Snapshot · {snapshot.Name} · {snapshot.Created.UtcDateTime:yyyy-MM-dd HH:mm} UTC · {snapshot.Id}",
            _ => $"Latest · revision {land.Revision}"
        };

        var diagrams = DiagramsFor(graph, systemId).ToArray();
        var diagramIds = diagrams.Select(d => d.Id).ToHashSet();
        var flows = graph.Flows.Where(f => diagramIds.Contains(f.Diagram)).OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();
        var edgeIds = diagrams.SelectMany(d => d.Edges).ToHashSet();
        var edges = graph.Connections.Where(e => edgeIds.Contains(e.Id)).OrderBy(e => e.Name, StringComparer.Ordinal).ToArray();
        var placed = diagrams.SelectMany(d => d.Places).Select(p => p.Object).ToHashSet();
        var objects = graph.Objects.Where(o => placed.Contains(o.Id) || o.Id == systemId).OrderBy(o => o.Name, StringComparer.Ordinal).ToArray();
        var targets = objects.Cast<Item>().Concat(edges).Concat(diagrams).Concat(flows).ToDictionary(i => i.Id);
        // Give each cited step its own offline anchor within the published flow.
        var steps = flows.SelectMany(f => f.Steps.Select(s => new Item { Id = DecisionTargets.StepId(f,s), Name = f.Name + " · " + s.Name })).ToArray();
        foreach (var step in steps) targets.Add(step.Id,step);
        // Neighboring systems appear as context, but their own decision registers belong to their briefs.
        var subjects = objects.Where(o => graph.Below(o.Id, systemId)).Select(o => o.Id)
            .Concat(edgeIds).Concat(diagramIds).Concat(flows.Select(f => f.Id)).Concat(steps.Select(s => s.Id)).ToHashSet();
        // A replacement with no explicit scope inherits its predecessor's brief membership.
        var included = graph.Decisions.Where(d => d.Related.Any(subjects.Contains)).Select(d => d.Id).ToHashSet();
        var successors = graph.Decisions.Where(d => d.Supersedes != null && d.Related.Length == 0).ToLookup(d => d.Supersedes!);
        var pending = new Queue<string>(included);
        while (pending.TryDequeue(out var predecessor))
            foreach (var successor in successors[predecessor])
                if (included.Add(successor.Id)) pending.Enqueue(successor.Id);
        var decisions = graph.Decisions.Where(d => included.Contains(d.Id)).OrderBy(d => d.Name, StringComparer.Ordinal).ToArray();
        var replacement = decisions.Where(d => d.Status == "Approved" && d.Supersedes != null).ToDictionary(d => d.Supersedes!);
        var backlinks = decisions.SelectMany(d => d.Related.Select(id => (id, d))).ToLookup(p => p.id, p => p.d);
        XElement? Rationale(string id) => backlinks.Contains(id)
            ? new XElement("p", "Linked decisions · ", Separated(backlinks[id].Select(Link))) : null;

        // The text alongside each diagram includes unabridged names and directions for screen readers and paper copies.
        XElement DiagramFigure(Diagram d)
        {
            var title = $"{(d.Level == "Context" ? "System context" : "Container")} diagram · {system.Name}";
            return new("figure", Id(d), new XAttribute("aria-label", title + " — " + d.Name), Exports.DiagramSvg(graph, d, system),
                d.Edges.Count == 0 ? Paragraph("No relationships displayed.") : new XElement("ul", d.Edges.Select(id =>
                {
                    var e = graph.Connections.Find(id);
                    var from = graph.Label(Rules.VisibleEndpoint(graph, d, e.From));
                    var to = graph.Label(Rules.VisibleEndpoint(graph, d, e.To));
                    return new XElement("li", $"{from} {Arrow(e)} {to} · ", Link(e), $" · {e.Status}");
                })), Rationale(d.Id));
        }

        // Emit each model target once, even when several views refer to the same relationship or participant.
        XElement ObjectEntry(Element o) => new("li", Id(o), new XElement("strong", o.Name), $" · {C4Type(o)} · {o.Status}",
            Paragraph(o.Summary), Paragraph(o.Description), Technology(o.Tech), Owners(o, context), Rationale(o.Id));
        XElement EdgeEntry(Edge e) => new("li", Id(e), new XElement("strong", e.Name),
            $" · {graph.Label(e.From)} {Arrow(e)} {graph.Label(e.To)} · {e.Status}", e.Via == "" ? null : $" via {graph.Label(e.Via)}",
            Paragraph(e.Description), Technology(e.Tech), Rationale(e.Id));
        XElement? Technology(string[] ids) => ids.Length == 0 ? null : new("p", "Technology · ", string.Join(", ", ids.Select(graph.Label)));

        XElement Scenario(Flow f) => new("article", Id(f), new XElement("h3", f.Name),
            new XElement("p", "Diagram · ", Link(graph.Diagrams.Find(f.Diagram))),
            f.Steps.Count == 0 ? Paragraph("No steps recorded.") :
                new XElement("ol", f.Steps.Select(s => new XElement("li", Id(targets[DecisionTargets.StepId(f,s)]), new XElement("strong", s.Name),
                    " · ", StepContent(graph, f, s, targets), Paragraph(s.Detail), Rationale(DecisionTargets.StepId(f,s))))), Rationale(f.Id));
        XElement DecisionEntry(Decision d) => new("article", Id(d), new XElement("h3", d.Name), new XElement("p", d.Status),
            d.Supersedes != null && included.Contains(d.Supersedes) ? new XElement("p", "Supersedes · ", Link(graph.Decisions.Find(d.Supersedes))) : null,
            replacement.TryGetValue(d.Id, out var newer) ? new XElement("p", "Superseded by · ", Link(newer)) : null,
            Paragraph(d.Summary), Paragraph(d.Description), Field("Context", d.Context), Field("Decision", d.Choice),
            Field("Consequences", d.Consequences), !d.Related.Any(targets.ContainsKey) ? null : new XElement("p", "Applies to · ",
                Separated(d.Related.Where(targets.ContainsKey).Select(id => Link(targets[id])))));
        var questions = context?.Questions.Where(q => diagramIds.Contains(q.Diagram)).OrderBy(q => q.Text, StringComparer.Ordinal).ToArray();
        var title = system.Name + " — C4 system brief";
        var body = new XElement("main", new XElement("h1", title), new XElement("p", edition), Paragraph(system.Summary), Owners(system, context),
            Section("Architecture diagrams", diagrams.Length == 0 ? Paragraph("No authored context or container views for this system.") : null,
                diagrams.Select(DiagramFigure)),
            Section("Responsibilities", new XElement("ul", objects.Select(ObjectEntry))),
            Section("Relationships", edges.Length == 0 ? Paragraph("No relationships in these views.") : new XElement("ul", edges.Select(EdgeEntry))),
            Section("Runtime scenarios", flows.Length == 0 ? Paragraph("No flows on these diagrams.") : null, flows.Select(Scenario)),
            Section("Architecture decisions", decisions.Length == 0 ? Paragraph("No decisions linked to this system or its published views.") : null, decisions.Select(DecisionEntry)),
            Section("Open questions", questions == null ? Paragraph("Questions were not captured for this version.") :
                questions.Length == 0 ? Paragraph("No open questions on these diagrams.") : new XElement("ul", questions.Select(q =>
                    new XElement("li", q.Text, " · ", Link(graph.Diagrams.Find(q.Diagram)),
                        // Only link rationale already published in this edition.
                        q.Decision != null && included.Contains(q.Decision) ? new XElement("span", " · ", Link(graph.Decisions.Find(q.Decision))) : null)))));
        var html = new XElement("html", new XAttribute("lang", "en"), new XElement("head", new XElement("meta", new XAttribute("charset", "utf-8")),
            new XElement("meta", new XAttribute("name", "viewport"), new XAttribute("content", "width=device-width, initial-scale=1")),
            new XElement("title", title), new XElement("style", Style)), new XElement("body", body));
        return new(Encoding.UTF8.GetBytes("<!doctype html>\n" + html), "text/html; charset=utf-8", "c4-system-brief.html");
    }

    // Preserve step direction, branch membership and process participants when turning playback into a readable list.
    static IEnumerable<object> StepContent(Graph graph, Flow flow, Step step, Dictionary<string, Item> targets)
    {
        if (step.Branch != "") yield return $"{flow.Steps.Find(step.Branch).Name} / {step.Path} · ";
        if (step.Type == "Message")
        {
            var edge = graph.Connections.Find(step.Ref);
            var (from, to) = step.Reverse ? (edge.To, edge.From) : (edge.From, edge.To);
            yield return $"{graph.Label(from)} → {graph.Label(to)} · ";
            yield return Link(edge);
            yield break;
        }
        yield return step.Type;
        if (step.Ref == "") yield break;
        yield return " · ";
        yield return targets.TryGetValue(step.Ref, out var item) ? Link(item) : graph.Label(step.Ref);
    }

    internal static string Arrow(Edge e) => e.Direction switch { "Bidirectional" => "↔", "Undirected" => "—", _ => "→" };
    static XElement? Field(string label, string value) => value == "" ? null : new("p", new XElement("strong", label + " · "), value);
    static XElement Owners(Element o, BriefContext? context) => new("p", "Owner · ", o.Teams.Length == 0 ? "Unassigned" :
        string.Join(", ", o.Teams.Select(id => context?.OwnerNames.GetValueOrDefault(id) ?? "Name unavailable for this version")));
    static IEnumerable<object> Separated(IEnumerable<XElement> links)
    {
        var first = true;
        foreach (var link in links)
        {
            if (!first) yield return ", ";
            yield return link;
            first = false;
        }
    }
}
