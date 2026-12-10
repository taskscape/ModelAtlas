using System.Globalization;

namespace ModelAtlas.Core;

public sealed class DiagramUsage
{
    public int Views { get; set; }
    public int Edits { get; set; }
    public DateTimeOffset? LastEdit { get; set; }
    public HashSet<string> Contributors { get; } = [];
}

public sealed record ActivityPeriod(DateOnly? From, DateOnly? Through, bool Valid = true)
{
    public static readonly string[] Choices = ["All time", "Today", "Yesterday", "This week", "This month", "Custom range"];

    public static ActivityPeriod For(string period, DateOnly today, string? from, string? through)
    {
        switch (period)
        {
            case "Today": return new(today,today);
            case "Yesterday": var yesterday=today.AddDays(-1); return new(yesterday,yesterday);
            case "This week": return new(today.AddDays(-(((int)today.DayOfWeek+6)%7)),today);
            case "This month": return new(new(today.Year,today.Month,1),today);
            case "Custom range":
                if (DateOnly.TryParseExact(from,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var start)
                    && DateOnly.TryParseExact(through,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var end) && start<=end)
                    return new(start,end);
                return new(null,null,false);
            default: return new(null,null);
        }
    }

    public bool Includes(DateTimeOffset instant, TimeZoneInfo zone)
    {
        if (!Valid) return false;
        if (From==null && Through==null) return true;
        var date=DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant,zone).DateTime);
        return (From==null || date>=From) && (Through==null || date<=Through);
    }
}

public static class DiagramActivity
{
    public static void Record(Landscape land, Session session, Graph before, Graph after, string? layoutDiagram = null)
    {
        var time=DateTimeOffset.UtcNow;
        // Dragging or placing objects can change only the placements of the named diagram.
        if (layoutDiagram!=null)
        {
            if (!before.Diagrams.Find(layoutDiagram).Places.SequenceEqual(after.Diagrams.Find(layoutDiagram).Places))
                land.DiagramEdits.Add(new(layoutDiagram,session.Version,session.User,time));
            return;
        }
        foreach (var view in DraftReview.Diagrams(before,after))
            land.DiagramEdits.Add(new(view.Id,session.Version,session.User,time));
    }

    public static Dictionary<string,DiagramUsage> Totals(Landscape land, string version, IEnumerable<Diagram> diagrams,
        ActivityPeriod period, TimeZoneInfo zone)
    {
        var totals=diagrams.ToDictionary(d=>d.Id,_=>new DiagramUsage());
        foreach (var v in land.Visits)
            if (v.Version==version && totals.TryGetValue(v.Item,out var usage) && period.Includes(v.At,zone))
                usage.Views++;
        foreach (var edit in land.DiagramEdits)
        {
            if (edit.Version!=version || !totals.TryGetValue(edit.Diagram,out var usage)) continue;
            if (period.Includes(edit.At,zone)) usage.Edits++;
            usage.Contributors.Add(edit.User);
            if (usage.LastEdit==null || edit.At>usage.LastEdit) usage.LastEdit=edit.At;
        }
        return totals;
    }
}
