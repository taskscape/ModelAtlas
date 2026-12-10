using System.Text.Json;

namespace ModelAtlas.Core;

public record FieldChange(string Field, string? Before, string? After);
// Each object's event list is append-only, including after deletion and undo.
public record ObjectEventRef(string Object, int Index);
public record ObjectEvent(string Object, string Version, DateTimeOffset At, string User, string Source, string Action,
    string[] Fields, string? Name = null, string? Domain = null, string? DomainName = null, FieldChange[]? Changes = null)
{
    public string Title() => $"{Action} object · {Name ?? Object}";
}

public record HistoryItem(string Key, Entry Entry, ObjectEvent? Change = null)
{
    public string Action => Change?.Title() ?? Entry.Action;
    public string Domain => Change?.Domain ?? Entry.Domain;
}

public static class ObjectActivity
{
    internal static void Record(Organization org, Landscape land, Session s, Graph before, Graph after, string operation,
        List<ObjectEventRef> edits)
    {
        var old = before.Objects.ToDictionary(o => o.Id);
        var current = after.Objects.ToDictionary(o => o.Id);
        var now = DateTimeOffset.UtcNow;
        foreach (var id in old.Keys.Union(current.Keys))
        {
            var a = old.GetValueOrDefault(id);
            var b = current.GetValueOrDefault(id);
            var changes = Compare(a, b, before, after, org).ToArray();
            if (changes.Length == 0) continue;
            var action = a == null ? "Created" : b == null ? "Deleted" : "Updated";
            action = operation switch {
                "undo-edit" => "Undo · " + action, "redo-edit" => "Redo · " + action,
                "merge" => "Merge · " + action, "revert" => "Revert · " + action,
                "import" => "Import · " + action, _ => action };
            var model = (b ?? a)!;
            var domainName = (b == null ? before : after).Label(model.Domain);
            if (!land.ObjectEvents.TryGetValue(id, out var list)) land.ObjectEvents[id] = list = [];
            edits.Add(new(id, list.Count));
            list.Add(new(id, s.Version, now, s.User, s.Source, action, changes.Select(c => c.Field).ToArray(),
                model.Name, model.Domain, domainName, changes));
        }
    }

    static IEnumerable<FieldChange> Compare(Element? old, Element? current, Graph before, Graph after, Organization org)
    {
        var left = JsonSerializer.SerializeToElement(old, Data.Json);
        var right = JsonSerializer.SerializeToElement(current, Data.Json);
        foreach (var property in (current == null ? left : right).EnumerateObject())
        {
            var field = property.Name;
            if (field is "id" or "importMetadata") continue;
            var a = old == null ? default : left.GetProperty(field);
            var b = current == null ? default : right.GetProperty(field);
            if (old != null && current != null && a.GetRawText() == b.GetRawText()) continue;
            var prior = Display(a, field, before, org);
            var next = Display(b, field, after, org);
            if (old == null && next == "" || current == null && prior == "") continue;
            if (prior == next && old != null && current != null)
            {
                // Distinguish references whose display names coincide.
                prior = a.ToString();
                next = b.ToString();
            }
            yield return new(Label(field), prior, next);
        }
    }

    static string? Display(JsonElement value, string field, Graph graph, Organization org)
    {
        string Name(string id) => field switch {
            "parent" or "groups" or "tags" or "tech" or "icon" or "domain" => graph.Label(id),
            "teams" => org.Teams.FirstOrDefault(t => t.Id == id)?.Name ?? id,
            _ => id
        };
        return value.ValueKind switch {
            JsonValueKind.Undefined or JsonValueKind.Null => null,
            JsonValueKind.Array => string.Join("\n", value.EnumerateArray().Select(v => Name(v.GetString()!))),
            JsonValueKind.True => "Yes",
            JsonValueKind.False => "No",
            _ => Name(value.GetString()!)
        };
    }

    static string Label(string field) => field switch {
        "summary" => "displayed description", "description" => "detailed description", "tech" => "technologies",
        "teams" => "ownership teams", "locked" => "edit restriction", "external" => "external",
        "link" => "primary resource link", "resources" => "resource links", _ => field
    };

    public static IEnumerable<ObjectEvent> ResolveEdits(Landscape land, Entry entry)
    {
        foreach (var link in entry.ObjectEdits ?? [])
            if (land.ObjectEvents.TryGetValue(link.Object, out var events) && link.Index >= 0 && link.Index < events.Count)
                yield return events[link.Index];
    }

    public static IEnumerable<HistoryItem> History(Organization org, Landscape land)
    {
        for (int i = 0; i < org.Audit.Count; i++)
        {
            var entry = org.Audit[i];
            if (entry.Land != land.Id) continue;
            if (entry.ObjectEdits == null)
                yield return new(i.ToString(), entry);
            else
                foreach (var change in ResolveEdits(land, entry))
                    yield return new($"{i}/{change.Object}", entry, change);
        }
    }

    public static IEnumerable<ObjectEvent> For(Landscape land, string version, string id)
    {
        if (!land.ObjectEvents.TryGetValue(id, out var entries)) return [];
        var cutoff = land.Drafts.FirstOrDefault(d => d.Id == version)?.Created ?? land.Versions.FirstOrDefault(v => v.Id == version)?.Created;
        return entries.AsEnumerable().Reverse().Where(e => e.Version == version ||
            cutoff.HasValue && e.Version == "latest" && e.At <= cutoff.Value);
    }
}
