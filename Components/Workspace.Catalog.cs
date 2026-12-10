using ModelAtlas.Core;

namespace ModelAtlas.Components;
public partial class Workspace
{
    record Row(string Key, string[] Cells, int Depth = 0, int? GroupSize = null, HistoryItem? Activity = null);
    string[] Columns => Section switch
    {
        "Model objects" => ["Object name", "Type", "Apps", "Stores", "Components", "Connections", "In diagrams"],
        "Model connections" => ["Name", "Sender", "Direction", "Receiver", "Status", "In diagrams", "In flows"],
        "Diagrams" => ["Diagram name", "Group", "Domain", "C4 level", "Contributors", "Last edit", "Views", "Edits"],
        "Flows" => ["Flow name", "Domain", "In diagram", "Steps", "Contributor", "Last edit", "Views"],
        "Drafts" => ["Draft name", "Status", "Contributors", "Created", "Last edit", "Changes", "Affected diagrams"],
        "Versions" => ["Version name", "Captured", "Notes"],
        "Decision records" => ["Decision", "Status", "Created", "Summary"],
        "Comments" => ["Comment", "Diagram", "Author", "Status"],
        "Ownership teams" => ["Team", "Members", "Assigned objects"],
        "Technologies" => ["Name", "Kind", "Description", "Website", "Assigned to"],
        "History" or "Audit log" => ["Date and time", "User", "Action", "Source", "Domain"],
        _ => ["Name"]
    };

    string SenderFilter = "", ReceiverFilter = "";
    readonly HashSet<string> SelectedConnections = [];

    bool MatchConnection(Edge e) =>
        (SenderFilter == "" || SenderFilter == e.From) && (ReceiverFilter == "" || ReceiverFilter == e.To)
        && (FStatus == "" || FStatus == e.Status) && (FTag == "" || e.Tags.Contains(FTag))
        && (FTech == "" || e.Tech.Contains(FTech))
        && (FDetailed == "" || (FDetailed == "Present") == !string.IsNullOrWhiteSpace(e.Description))
        && (FUsage switch
        {
            "On a diagram" => G.Diagrams.Any(d => d.Edges.Contains(e.Id)),
            "On no diagram" => !G.Diagrams.Any(d => d.Edges.Contains(e.Id)),
            "In a flow" => G.Flows.Any(f => f.Steps.Any(st => st.Type == "Message" && st.Ref == e.Id)),
            _ => true
        });

    string connectionAnchor = "";

    void PickConnection(string id, IReadOnlyList<Row> rows, Microsoft.AspNetCore.Components.Web.MouseEventArgs e)
    {
        if (Editable && e.ShiftKey)
        {
            var ids = rows.Select(row => row.Key).ToList();
            var start = ids.IndexOf(connectionAnchor);
            int end = ids.IndexOf(id);
            if (start < 0) start = end;
            SelectConnections(ids.GetRange(Math.Min(start,end), Math.Abs(start-end)+1), true);
            if (!ids.Contains(connectionAnchor)) connectionAnchor = id;
            return;
        }
        connectionAnchor = id;
        if (Editable && (e.CtrlKey || e.MetaKey)) SelectConnections([id], !SelectedConnections.Contains(id));
        else Inspect(id);
    }

    void SelectConnections(IEnumerable<string> ids, bool selected)
    {
        if (selected) SelectedConnections.UnionWith(ids);
        else SelectedConnections.ExceptWith(ids);
    }

    IEnumerable<Row> Rows()
    {
        Row R(string id, params string[] cells) => new(id, cells);
        string Count(int x) => x.ToString();
        var rows = Section switch
        {
            "Model connections" => VisibleEdges.Where(MatchConnection).Select(e => R(e.Id, e.Name, G.Label(e.From), e.Direction, G.Label(e.To), e.Status, Count(G.Diagrams.Count(d => d.Edges.Contains(e.Id))), Count(G.Flows.Count(f => f.Steps.Any(st => st.Ref == e.Id))))),
            "Diagrams" => DiagramRows(),
            "Flows" => VisibleFlows.Select(f => R(f.Id, f.Name, G.Label(G.Diagrams.Find(f.Diagram).Domain), G.Label(f.Diagram), Count(f.Steps.Count), UserName(f.Author), Date(f.Edited), Count(Land.Visits.Count(v => v.Item == f.Id && v.Version == S.Version)))),
            "Drafts" => Land.Drafts.Select(d => R(d.Id, d.Name, d.Status, string.Join(", ", d.Contributors.Prepend(d.Author).Distinct().Select(UserName)), Date(d.Created), Date(d.Edited), Count(Diff(d).Count()), Count(DraftReview.Diagrams(d).Count))),
            "Versions" => Land.Versions.AsEnumerable().Reverse().Select(v => R(v.Id, v.Name, Date(v.Created), v.Notes)),
            "Decision records" => G.Decisions.OrderByDescending(a => a.Created).Select(a => R(a.Id, a.Name, a.Status, Date(a.Created), a.Summary)),
            "Comments" => Land.Comments.Where(ShowComment).Select(c => R(c.Id, c.Name, G.Label(c.Diagram), UserName(c.Author), c.Resolved ? "Resolved" : "Open")),
            "Ownership teams" => Org.Teams.Select(t => R(t.Id, t.Name, string.Join(", ", t.Members.Select(UserName)), Count(G.Objects.Count(o => o.Teams.Contains(t.Id))))),
            "Technologies" => G.Taxonomy.Select(t => R(t.Id, t.Name, t.Kind, t.Description, t.Website, Count(G.Objects.Count(e => e.Tags.Contains(t.Id) || e.Tech.Contains(t.Id)) + G.Connections.Count(e => e.Tags.Contains(t.Id) || e.Tech.Contains(t.Id))))),
            "History" or "Audit log" => ActivityRows(),
            _ => Enumerable.Empty<Row>()};
        rows = rows.Where(r => Query == "" || r.Cells.Any(v => v.Contains(Query, StringComparison.OrdinalIgnoreCase)));
        return Sorted(rows);
    }

    HistoryDialog? historyDialog;
    IEnumerable<Row> ActivityRows()
    {
        IEnumerable<HistoryItem> items = Section == "History" ? ObjectActivity.History(Org, Land)
            : Admin && Org.Plan is "Scale" or "Enterprise"
                ? Org.Audit.Select((e, i) => new HistoryItem(i.ToString(), e)) : [];
        return items.Where(item => Domain == "" || item.Domain == Domain).Reverse().Select(item => new Row(item.Key,
            [Date(item.Entry.Time), UserName(item.Entry.User), item.Action, item.Entry.Source,
             item.Change?.DomainName ?? G.Label(item.Domain)], Activity: item));
    }

    void ShowActivity(HistoryItem item)
    {
        var entry = item.Entry;
        var land = Org.Landscapes.FirstOrDefault(l => l.Id == entry.Land);
        var changes = item.Change != null ? new[] { item.Change } :
            land == null ? [] : ObjectActivity.ResolveEdits(land, entry).ToArray();
        historyDialog?.Show(item.Action, UserName(entry.User), entry.Time, entry.Source, land, changes,
            item.Change?.DomainName ?? land?.Model.Label(entry.Domain));
    }

    void ShowObjectEvent(ObjectEvent change) =>
        historyDialog?.Show(change.Title(), UserName(change.User), change.At, change.Source, Land, [change], change.DomainName);

    IEnumerable<Row> Sorted(IEnumerable<Row> rows)
    {
        int sort = Array.IndexOf(Columns, SortColumn);
        if (sort >= 0)
            rows = Descending ? rows.OrderByDescending(r => SortKey(r.Cells[sort])) : rows.OrderBy(r => SortKey(r.Cells[sort]));
        return rows;
    }

    static string SortKey(string value) => long.TryParse(value, out var n) ? n.ToString("D18") : value;
    static string Date(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-dd HH:mm");
    void Sort(string col)
    {
        Descending = SortColumn == col && !Descending;
        SortColumn = col;
    }

    void ChooseRow(Row r)
    {
        if (Section == "Comments")
            Go("Diagram", Land.Comments.Find(r.Key).Diagram);
        else if (Section == "Flows")
            Go("Flow", r.Key);
        else
            Inspect(r.Key);
    }
}
