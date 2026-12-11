using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using ModelAtlas.Core;

namespace ModelAtlas.Components;

public partial class Workspace
{
    [SupplyParameterFromQuery(Name="group")] public string? CatalogGroup { get; set; }
    [SupplyParameterFromQuery(Name="period")] public string? PeriodParam { get; set; }
    [SupplyParameterFromQuery(Name="from")] public string? FromParam { get; set; }
    [SupplyParameterFromQuery(Name="through")] public string? ThroughParam { get; set; }

    [SupplyParameterFromQuery(Name="grouped")] public string? GroupedParam { get; set; }
    readonly HashSet<string> foldedDiagramGroups = [];
    bool GroupRows => GroupedParam=="1" && GroupChoice=="";
    void FoldGroup(string id)
    {
        if (!foldedDiagramGroups.Remove(id)) foldedDiagramGroups.Add(id);
    }
    IEnumerable<Row> SectionRows(List<Row> rows)
    {
        if (Section is "History" or "Audit log") return rows.Skip(HistoryPage*25).Take(25);
        if (Section!="Diagrams" || !GroupRows) return rows;
        return WithGroupHeaders(rows);
    }
    IEnumerable<Row> WithGroupHeaders(List<Row> rows)
    {
        var diagrams=G.Diagrams.ToDictionary(d=>d.Id);
        var names=G.DiagramGroups.ToDictionary(g=>g.Id,g=>g.Name);
        var groups=rows.GroupBy(r=>diagrams[r.Key].GroupId??"").OrderBy(g=>g.Key=="").ThenBy(g=>names.GetValueOrDefault(g.Key),StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            yield return new(group.Key,[names.GetValueOrDefault(group.Key)??"Ungrouped"],GroupSize:group.Count());
            if (!foldedDiagramGroups.Contains(group.Key))
                foreach (var row in group) yield return row;
        }
    }

    TimeZoneInfo catalogZone = TimeZoneInfo.Utc;
    string Period => ActivityPeriod.Choices.Contains(PeriodParam) ? PeriodParam! : "All time";
    DateOnly CatalogToday => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,catalogZone).DateTime);
    ActivityPeriod Window => ActivityPeriod.For(Period,CatalogToday,FromParam,ThroughParam);
    Item? ActiveGroup => G.DiagramGroups.FirstOrDefault(g=>g.Id==CatalogGroup);
    string GroupChoice => CatalogGroup=="ungrouped" ? "ungrouped" : ActiveGroup?.Id ?? "";
    static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    void CatalogQuery(Dictionary<string,object?> changes) => Nav.NavigateTo(Nav.GetUriWithQueryParameters(changes),replace:true);
    void SelectGroup(string? group) => CatalogQuery(new(){["group"]=string.IsNullOrEmpty(group) ? null : group});
    void SelectPeriod(string period)
    {
        bool custom=period=="Custom range";
        CatalogQuery(new() {
            ["period"]=period=="All time" ? null : period,
            ["from"]=custom ? Iso(CatalogToday.AddDays(-6)) : null,
            ["through"]=custom ? Iso(CatalogToday) : null
        });
    }

    async Task ReadCatalogTimeZone()
    {
        var zoneId=await JS.InvokeAsync<string>("atlas.timeZone");
        if (zoneId!=null && TimeZoneInfo.TryFindSystemTimeZoneById(zoneId,out var zone) && catalogZone.Id!=zone.Id)
        {
            catalogZone=zone;
            StateHasChanged();
        }
    }

    IEnumerable<Row> DiagramRows()
    {
        var group=GroupChoice;
        var diagrams=VisibleDiagrams.Where(d=>group=="" || (d.GroupId??"ungrouped")==group).ToArray();
        var window=Window;
        var counts=DiagramActivity.Totals(Land,S.Version,diagrams,window,catalogZone);
        var names=G.DiagramGroups.ToDictionary(x=>x.Id,x=>x.Name);
        foreach (var d in diagrams)
        {
            var usage=counts[d.Id];
            var latest=usage.LastEdit ?? d.Edited;
            var contributors=usage.Contributors.Append(d.Author).Where(id=>id!="").Distinct().Select(UserName).Order(StringComparer.OrdinalIgnoreCase);
            // Name the type of C4 view rather than its internal storage identifier.
            var level=d.Level switch { "Context"=>"Level 1 · System context","App"=>"Level 2 · Container","Landscape"=>"System landscape",_=>"Level 3 · Component" };
            yield return new(d.Id,[d.Name,d.GroupId==null ? "Ungrouped" : names[d.GroupId],G.Label(d.Domain),level,
                string.Join(", ",contributors),TimeZoneInfo.ConvertTime(latest,catalogZone).ToString("yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture),
                window.Valid ? usage.Views.ToString() : "—", window.Valid ? usage.Edits.ToString() : "—"]);
        }
    }
}
