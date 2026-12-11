using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;

namespace ModelAtlas.Core;
public static class Data
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };
    public static string Id() => Guid.NewGuid().ToString("N");
    public static string Token() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    public static readonly PasswordHasher<string> Passwords = new();
    public static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.SerializeToUtf8Bytes(value, Json), Json)!;
    public static void Check(bool ok, string message, int code = 400)
    {
        if (!ok)
            throw new Fault(message, code);
    }

    public static string[] Parts(string value) => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToArray();
}

public sealed class Fault(string message, int code = 400) : Exception(message)
{
    public int Code { get; } = code;
}

public class Item
{
    public string Id { get; set; } = Data.Id();
    public string Name { get; set; } = "";
}

public class Account : Item
{
    public string Email { get; set; } = "";
    public string Password { get; set; } = "";
    public bool Cursors { get; set; } = true;
    public bool Ai { get; set; }
}

public class Seat
{
    public string User { get; set; } = "";
    public string Role { get; set; } = "Viewer";
    public string[] Landscapes { get; set; } = [];
    public bool Billing { get; set; }
}

public class Invite : Item
{
    public bool Billing { get; set; }
    public string Hash { get; set; } = "";
    public string Email { get; set; } = "";
    public string Role { get; set; } = "Viewer";
    public string[] Landscapes { get; set; } = [];
    public DateTimeOffset Expires { get; set; } = DateTimeOffset.UtcNow.AddDays(7);
}

public class Team : Item
{
    public string[] Members { get; set; } = [];
}

public class Credential : Item
{
    public string Hash { get; set; } = "";
    public string User { get; set; } = "";
    public string Land { get; set; } = "";
    public bool Write { get; set; }
}

public class Hook : Item
{
    public string Url { get; set; } = "";
    public string Secret { get; set; } = "";
}

public class Delivery : Item
{
    public string Hook { get; set; } = "";
    public string Payload { get; set; } = "";
    public int Attempts { get; set; }
    public DateTimeOffset Next { get; set; } = DateTimeOffset.UtcNow;
    // A time horizon replaces the old eight-attempt cutoff; explicit states make recovery visible to administrators.
    public DateTimeOffset Created { get; set; } = DateTimeOffset.UtcNow;
    public string Status { get; set; } = "Pending";
    public string Failure { get; set; } = "";
}

public record Entry(DateTimeOffset Time, string User, string Action, string Land, string Source, string Domain = "", ObjectEventRef[]? ObjectEdits = null);
public record JoinRequest(string User, DateTimeOffset Created);
public sealed record MailJob(string Id, string Email, string Path)
{
    // Defaults preserve old queue records while persisting retry schedules and terminal failures across restarts.
    public int Attempts { get; init; }
    public DateTimeOffset Next { get; init; } = DateTimeOffset.UtcNow;
    public string Status { get; init; } = "Pending";
    public string Failure { get; init; } = "";
}
public class Organization : Item
{
    public string[] FederatedDomains { get; set; } = [];
    public string JoinDomain { get; set; } = "";
    public List<JoinRequest> Requests { get; set; } = [];
    public List<MailJob> Mail { get; set; } = [];
    public string Plan { get; set; } = "Growth";
    public bool Sharing { get; set; } = true;
    public bool McpWrite { get; set; }
    public List<Seat> Seats { get; set; } = [];
    public List<Invite> Invitations { get; set; } = [];
    public List<Team> Teams { get; set; } = [];
    public List<Credential> Keys { get; set; } = [];
    public List<Hook> Hooks { get; set; } = [];
    public List<Delivery> Deliveries { get; set; } = [];
    public List<Landscape> Landscapes { get; set; } = [];
    public List<Entry> Audit { get; set; } = [];
    public Dictionary<string, int> Usage { get; set; } = [];
}

public class Element : Item
{
    public string[] Resources { get; set; } = [];
    public System.Text.Json.Nodes.JsonObject? ImportMetadata { get; set; }
    public string Type { get; set; } = "System";
    public string Parent { get; set; } = "";
    public string Domain { get; set; } = "default";
    public string Status { get; set; } = "Live";
    public string Summary { get; set; } = "";
    public string Description { get; set; } = "";
    public string Link { get; set; } = "";
    public bool External { get; set; }
    public string[] Tags { get; set; } = [];
    public string[] Tech { get; set; } = [];
    public string Icon { get; set; } = "";
    public string[] Teams { get; set; } = [];
    public string[] Groups { get; set; } = [];
    public bool Locked { get; set; }
}

public class Edge : Item
{
    public string Status { get; set; } = "Live";
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public string Via { get; set; } = "";
    public string Direction { get; set; } = "One-way";
    public string Shape { get; set; } = "Straight";
    public string LabelPosition { get; set; } = "Middle";
    public string Description { get; set; } = "";
    public string[] Tags { get; set; } = [];
    public string[] Tech { get; set; } = [];
}

public record Place(string Object, double X, double Y, string Zoom = "");
public class Diagram : Item
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? GroupId { get; set; }

    // Older context views have no declared focus. Omit absent values to keep existing history and Git records comparable.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Focus { get; set; }
    public string Level { get; set; } = "Context";
    public string Parent { get; set; } = "";
    public string Domain { get; set; } = "default";
    public List<Place> Places { get; set; } = [];
    public List<string> Edges { get; set; } = [];
    public bool Pinned { get; set; }
    public DateTimeOffset Edited { get; set; } = DateTimeOffset.UtcNow;
    public string Author { get; set; } = "";
}

public class Step : Item
{
    public string Type { get; set; } = "Message";
    public string Ref { get; set; } = "";
    public bool Reverse { get; set; }
    public string Detail { get; set; } = "";
    public string Branch { get; set; } = "";
    public string Path { get; set; } = "";
}

public class Flow : Item
{
    public string Diagram { get; set; } = "";
    public List<Step> Steps { get; set; } = [];
    public bool Pinned { get; set; }
    public DateTimeOffset Edited { get; set; } = DateTimeOffset.UtcNow;
    public string Author { get; set; } = "";
}

public class Taxon : Item
{
    public string Kind { get; set; } = "Tag";
    public string Group { get; set; } = "";
    public string Color { get; set; } = "#607da1";
    public string Description { get; set; } = "";
    public string Website { get; set; } = "";
}

public class Decision : Item
{
    public string Context { get; set; } = "";
    public string Choice { get; set; } = "";
    public string Consequences { get; set; } = "";
    public string Status { get; set; } = "In progress";
    public string Summary { get; set; } = "";
    public string Description { get; set; } = "";
    // Supersession belongs to the later decision so the approved text and earlier snapshots stay immutable.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Supersedes { get; set; }
    public string[] Related { get; set; } = [];
    public DateTimeOffset Created { get; set; } = DateTimeOffset.UtcNow;
}

public class Graph
{
    public List<Item> Domains { get; set; } = [new()
    {
        Id = "default",
        Name = "Default domain"
    }

    ];
    public List<Element> Objects { get; set; } = [];
    public List<Edge> Connections { get; set; } = [];
    public List<Item> DiagramGroups { get; set; } = [];
    public List<Diagram> Diagrams { get; set; } = [];
    public List<Flow> Flows { get; set; } = [];
    public List<Taxon> Taxonomy { get; set; } = [];
    public List<Decision> Decisions { get; set; } = [];
    public List<Item> TagGroups { get; set; } = [];

    public string Label(string id) => Objects.Cast<Item>().Concat(Connections).Concat(Diagrams).Concat(Flows).Concat(Domains).Concat(Taxonomy).Concat(Decisions).FirstOrDefault(x => x.Id == id)?.Name ?? id;
    public bool Below(string id, string ancestor)
    {
        var seen = new HashSet<string>();
        while (id != "" && seen.Add(id))
        {
            if (id == ancestor)
                return true;
            id = Objects.FirstOrDefault(x => x.Id == id)?.Parent ?? "";
        }

        return false;
    }
}

public class Snapshot : Item
{
    // Questions and owner names live outside Graph. Freeze their publication values alongside the model.
    // A missing value identifies older snapshots whose discussion history cannot be reconstructed.
    public BriefContext? BriefContext { get; set; }
    public string Notes { get; set; } = "";
    public Graph Model { get; set; } = new();
    public DateTimeOffset Created { get; set; } = DateTimeOffset.UtcNow;
}

public class Draft : Snapshot
{
    public DateTimeOffset Edited { get; set; } = DateTimeOffset.UtcNow;
    public List<string> Contributors { get; set; } = [];
    public string Status { get; set; } = "In progress";
    public Graph Base { get; set; } = new();
    public string Author { get; set; } = "";
    public long Revision { get; set; }
}

public record Reply(string Author, string Text, DateTimeOffset At);
public class Discussion : Item
{
    // Omit absent links to keep older workspace and Git discussion records portable.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Decision { get; set; }
    public string Diagram { get; set; } = "";
    public string Type { get; set; } = "Question";
    public string Author { get; set; } = "";
    public bool Resolved { get; set; }
    public List<Reply> Replies { get; set; } = [];
    public double X { get; set; }
    public double Y { get; set; }
}

public class Share : Item
{
    public string Diagram { get; set; } = "";
    public string Version { get; set; } = "latest";
    public string Flow { get; set; } = "";
    public int Step { get; set; }
    public string Password { get; set; } = "";
    public string Selection { get; set; } = "";
    public string Tags { get; set; } = "";
    public double Zoom { get; set; } = 1;
    public string Protection { get; set; } = "Public";
    public bool Limited { get; set; } = true;
    public string Domain { get; set; } = "";
}

public class Landscape : Item
{
    public Graph Model { get; set; } = new();
    public long Revision { get; set; }
    public List<Draft> Drafts { get; set; } = [];
    public List<Snapshot> Versions { get; set; } = [];
    public List<Share> Shares { get; set; } = [];
    public List<Discussion> Comments { get; set; } = [];
    public bool Weekly { get; set; }
    public string LastWeekly { get; set; } = "";
    public Dictionary<string, List<ObjectEvent>> ObjectEvents { get; set; } = [];
    public Dictionary<string, SourceCheck> SourceChecks { get; set; } = [];
    public Dictionary<string, SourceWatch> SourceWatches { get; set; } = [];
    public List<DiagramHistory> EditorHistory { get; set; } = [];
    public List<DiagramEditEvent> DiagramEdits { get; set; } = [];
    public List<Visit> Visits { get; set; } = [];
}

public record Visit(string User, string Item, DateTimeOffset At, string Version = "latest");
public record DiagramEditEvent(string Diagram, string Version, string User, DateTimeOffset At);
public class Database
{
    // Connection details and pending branch heads stay local so restarts can resume authentication and pushes.
    public Dictionary<string, GitBinding> GitStores { get; set; } = [];
    // Older stores default to an empty journal; unfinished initial pushes survive without changing the storage format.
    public Dictionary<string, GitInitialization> GitInitializations { get; set; } = [];
    public List<GitNotice> GitNotices { get; set; } = [];
    public Dictionary<string, LoginTicket> Logins { get; set; } = [];
    public List<PendingImport> Imports { get; set; } = [];
    public int Format { get; set; } = 1;
    public List<Account> Users { get; set; } = [];
    public List<Organization> Organizations { get; set; } = [];
}

public sealed record PendingImport(string Id, Session Session, Command? Input, string Status, string? Error = null);
// Browser tabs share a login ID. API and scheduled operations use the published organization.
public record Session(string User, string Org, string Land, string Version = "latest", string Source = "Browser", string CredentialId = "", string Login = "");
public record Command(string Action, Dictionary<string, string> Fields, string Id = "")
{
    // JSON can violate nullable annotations; validate the complete command before any mutation or string access.
    public void Validate() => Data.Check(!string.IsNullOrWhiteSpace(Action) && Id != null && Fields != null &&
        Fields.All(p => p.Value != null), "Command requires an action, a non-null ID, and a fields object containing string values.");
    public string V(string name, string fallback = "")
    {
        Validate();
        return Fields.GetValueOrDefault(name, fallback).Trim();
    }
    public string Required(string name)
    {
        var v = V(name);
        Data.Check(v.Length is> 0 and <= 10000, $"Enter a valid {name}.");
        return v;
    }

    public bool Yes(string name) => V(name).Equals("true", StringComparison.OrdinalIgnoreCase);
}

public record Outcome(string Id = "", string Message = "Saved", string Secret = "");
public static class Lookup
{
    public static T Find<T>(this IEnumerable<T> items, string id)
        where T : Item => items.FirstOrDefault(x => x.Id == id) ?? throw new Fault("Item not found.", 404);
}
