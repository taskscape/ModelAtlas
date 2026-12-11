using System.Text.Json;

namespace ModelAtlas.Core;

public record EditChange(string Kind, string Diagram, string Key, string? Before, string? After, int OldIndex, int NewIndex);
public record DiagramEdit(string Id, string Action, List<EditChange> Changes)
{
    // A stable undo order lets two Git sessions append independent edits without renumbering old files.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? GitSequence { get; init; }
}
public sealed class DiagramHistory
{
    public string User { get; set; } = "";
    public string Version { get; set; } = "";
    public string Diagram { get; set; } = "";
    public List<DiagramEdit> Entries { get; set; } = [];
    public int Position { get; set; }

    internal static DiagramHistory? Find(Landscape land, Session s, string diagram) =>
        land.EditorHistory.FirstOrDefault(h => h.User == s.User && h.Version == s.Version && h.Diagram == diagram);

    // Keep history outside the graph. Model exports, versions and drafts contain only model data.
    internal static void Record(Landscape land, Session s, string diagram, Command command, Graph before, Graph after)
    {
        var action = command.Action;
        if (diagram == "" || action is not ("move-selection" or "place" or "move" or "unplace" or "object" or
            "detach-connection" or "remove-connection" or "flow" or "step" or "step-operation" or "remove-flow" or "duplicate-flow" or "batch-objects" or "remove-object" or "connection" or "reuse-connection" or "diagram" or "duplicate-diagram" or "duplicate-objects" or "pin")) return;

        var changes = new List<EditChange>();
        if (action == "move-selection" || action == "move" || action == "place")
        {
            // Moving even a large selection touches only placements on the target diagram.
            var target = command.Required("diagram");
            Compare("placement", target, before.Diagrams.Find(target).Places, after.Diagrams.Find(target).Places, p => p.Object);
        }
        else
        {
            Compare("object", "", before.Objects, after.Objects, e => e.Id);
            Compare("connection", "", before.Connections, after.Connections, e => e.Id);
            Compare("flow", "", before.Flows, after.Flows, e => e.Id);
            var oldDiagrams = before.Diagrams.ToDictionary(d => d.Id);
            var newDiagrams = after.Diagrams.ToDictionary(d => d.Id);
            foreach (var id in oldDiagrams.Keys.Union(newDiagrams.Keys))
            {
                var a = oldDiagrams.GetValueOrDefault(id);
                var b = newDiagrams.GetValueOrDefault(id);
                if (a == null || b == null)
                    changes.Add(new("diagram", "", id, Pack(a), Pack(b), a == null ? -1 : before.Diagrams.IndexOf(a), b == null ? -1 : after.Diagrams.IndexOf(b)));
                else
                {
                    var oldHeader = Pack(Header.Of(a));
                    var newHeader = Pack(Header.Of(b));
                    if (oldHeader != newHeader) changes.Add(new("header", id, id, oldHeader, newHeader, 0, 0));
                    Compare("placement", id, a.Places, b.Places, p => p.Object);
                    Compare("attachment", id, a.Edges, b.Edges, e => e);
                }
            }
        }
        if (changes.Count == 0) return;
        var history = Find(land, s, diagram);
        if (history == null)
        {
            history = new() { User = s.User, Version = s.Version, Diagram = diagram };
            land.EditorHistory.Add(history);
        }
        history.Entries.RemoveRange(history.Position, history.Entries.Count - history.Position);
        history.Entries.Add(new(Data.Id(), action, changes));
        if (history.Entries.Count > 50) history.Entries.RemoveAt(0);
        history.Position = history.Entries.Count;

        void Compare<T>(string kind, string scope, List<T> oldList, List<T> newList, Func<T, string> key) where T : class
        {
            var oldItems = oldList.Select((v,i) => (v,i)).ToDictionary(x => key(x.v));
            var newItems = newList.Select((v,i) => (v,i)).ToDictionary(x => key(x.v));
            foreach (var id in oldItems.Keys.Union(newItems.Keys))
            {
                var a = oldItems.GetValueOrDefault(id);
                var b = newItems.GetValueOrDefault(id);
                var left = Pack(a.v);
                var right = Pack(b.v);
                if (left != right) changes.Add(new(kind, scope, id, left, right, a.i, b.i));
            }
        }
    }

    private record Header(string Name, string Level, string Parent, string Domain, bool Pinned,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? GroupId = null,
        // Missing focus preserves the serialized headers of historical undo records.
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Focus = null)
    {
        public static Header Of(Diagram d) => new(d.Name, d.Level, d.Parent, d.Domain, d.Pinned, d.GroupId,d.Focus);
        public void Set(Diagram d) => (d.Name,d.Level,d.Parent,d.Domain,d.Pinned,d.GroupId,d.Focus) = (Name,Level,Parent,Domain,Pinned,GroupId,Focus);
    }
    private static string? Pack<T>(T? value) where T : class => value == null ? null : JsonSerializer.Serialize(value, Data.Json);
    private static T Unpack<T>(string json) => JsonSerializer.Deserialize<T>(json, Data.Json)!;

    internal static Outcome Replay(Organization org, Seat seat, Landscape land, Graph graph, Session s, Command cmd)
    {
        var diagram = cmd.Required("diagram");
        graph.Diagrams.Find(diagram);
        var history = Find(land, s, diagram);
        var redo = cmd.Action == "redo-edit";
        var index = (history?.Position ?? 0) - (redo ? 0 : 1);
        Data.Check(history != null && index >= 0 && index < history.Entries.Count, redo ? "Nothing to redo." : "Nothing to undo.", 409);
        var edit = history!.Entries[index];
        Data.Check(cmd.Id == edit.Id, "Edit history changed. Retry with the current history.", 409);
        var objectsBefore = graph.Objects.ToDictionary(o => o.Id);
        var senders = new HashSet<string>();
        // Insert restored siblings in their original order, even after a cascading removal.
        foreach (var change in edit.Changes.OrderBy(c => redo ? c.NewIndex : c.OldIndex))
        {
            var source = redo ? change.Before : change.After;
            var target = redo ? change.After : change.Before;
            var position = redo ? change.NewIndex : change.OldIndex;
            if (target == null && change.Kind is "object" or "connection" or "diagram" or "flow")
                Data.Check(!graph.Decisions.Any(d => d.Related.Contains(change.Key)), "A decision record now references this item.", 409);
            switch (change.Kind)
            {
                case "object":
                    var existing = objectsBefore.GetValueOrDefault(change.Key);
                    if (existing != null) CheckOwner(existing);
                    if (target != null)
                    {
                        var restored = Unpack<Element>(target);
                        CheckOwner(restored);
                        Data.Check(restored.Teams.All(id => org.Teams.Any(t => t.Id == id)), "An ownership team has changed.", 409);
                        if (existing != null && (restored.Locked != existing.Locked || !restored.Teams.SequenceEqual(existing.Teams)))
                            Data.Check(seat.Role == "Admin" || org.Teams.Any(t => existing.Teams.Contains(t.Id) && t.Members.Contains(s.User)), "Ownership permission required.", 403);
                    }
                    Restore(graph.Objects, o => o.Id);
                    break;
                case "connection":
                    if (source != null) senders.Add(Unpack<Edge>(source).From);
                    if (target != null) senders.Add(Unpack<Edge>(target).From);
                    Restore(graph.Connections, e => e.Id);
                    break;
                case "flow": Restore(graph.Flows, f => f.Id); break;
                case "diagram":
                    if (target == null)
                        Data.Check(!land.Shares.Any(link => link.Version == s.Version && link.Diagram == change.Key) &&
                            (s.Version != "latest" || !land.Comments.Any(note => note.Diagram == change.Key)),
                            "This diagram is now shared or has comments. It must remain available.", 409);
                    Restore(graph.Diagrams, d => d.Id);
                    break;
                default:
                    var d = graph.Diagrams.FirstOrDefault(d => d.Id == change.Diagram) ?? throw new Fault("The diagram was removed.", 409);
                    if (change.Kind == "placement") Restore(d.Places, p => p.Object);
                    else if (change.Kind == "attachment") Restore(d.Edges, e => e);
                    else
                    {
                        Match(Pack(Header.Of(d)));
                        Unpack<Header>(target!).Set(d);
                    }
                    d.Edited = DateTimeOffset.UtcNow;
                    d.Author = s.User;
                    break;
            }

            void Match(string? actual) => Data.Check(actual == source, "This edit overlaps a later change. Its history could not be applied.", 409);
            void Restore<T>(List<T> list, Func<T,string> key) where T : class
            {
                int i = list.FindIndex(item => key(item) == change.Key);
                var current = i < 0 ? null : list[i];
                // Author and timestamp are revision metadata. Content determines conflicts.
                if (current is Diagram currentDiagram && source != null)
                {
                    var recorded = Unpack<Diagram>(source);
                    var comparable = Data.Copy(currentDiagram);
                    comparable.Edited = recorded.Edited;
                    comparable.Author = recorded.Author;
                    Match(Pack(comparable));
                }
                else Match(Pack(current));
                if (target == null) list.RemoveAt(i);
                else if (i >= 0) list[i] = Unpack<T>(target);
                else list.Insert(Math.Min(position, list.Count), Unpack<T>(target));
            }
        }
        foreach (var id in senders)
        {
            if (objectsBefore.TryGetValue(id, out var previous)) CheckOwner(previous);
            if (graph.Objects.FirstOrDefault(o => o.Id == id) is {} current) CheckOwner(current);
        }
        history.Position += redo ? 1 : -1;
        return new(diagram, redo ? "Edit redone" : "Edit undone");

        void CheckOwner(Element e) => Data.Check(Rules.Editable(org, seat, e), "Ownership permission required.", 403);
    }
}
