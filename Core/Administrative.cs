using System.Text.Json;

namespace ModelAtlas.Core;
public static class Administrative
{
    static readonly HashSet<string> AdminOps = ["organization", "landscape", "invite", "revoke-invite", "seat", "remove-seat", "team", "settings", "review-join", "snapshot", "revert", "schedule", "key", "revoke-key", "hook", "revoke-hook", "retry-delivery", "import"];
    public static Outcome? Apply(Database db, Organization org, Seat seat, Landscape l, Graph g, Session s, Command c, List<ObjectEventRef> edits)
    {
        if (AdminOps.Contains(c.Action))
            Data.Check(seat.Role == "Admin", "Administrator access required.", 403);
        if (AdminOps.Contains(c.Action) || c.Action is "draft" or "merge" or "archive" or "comment" or "reply" or "resolve" or "share" or "revoke-share")
            Data.Check(s.Version == "latest", "Use the live workspace for this operation.");
        switch (c.Action)
        {
            case "organization":
                return new(Repository.MakeOrg(db, s.User, c.Required("name")).Id);
            case "landscape":
            {
                Data.Check(org.Plan != "Free" || org.Landscapes.Count == 0, "Free supports one landscape.", 409);
                var land = new Landscape
                {
                    Name = c.Required("name"),
                    Model = c.Yes("duplicate") ? Data.Copy(g) : new()
                };
                org.Landscapes.Add(land);
                return new(land.Id);
            }

            case "join-request":
            {
                var target = db.Organizations.Find(c.Required("target"));
                var account = db.Users.Find(s.User);
                Data.Check(target.JoinDomain != "" && account.Email.Split('@').Last() == target.JoinDomain && !target.Seats.Any(m => m.User == s.User), "No matching organization.", 403);
                if (!target.Requests.Any(r => r.User == s.User))
                    target.Requests.Add(new(s.User, DateTimeOffset.UtcNow));
                return new(target.Id, "Join request submitted");
            }

            case "review-join":
            {
                var request = org.Requests.SingleOrDefault(r => r.User == c.Id) ?? throw new Fault("Request not found.", 404);
                org.Requests.Remove(request);
                if (c.Yes("approve") && !org.Seats.Any(m => m.User == request.User))
                    org.Seats.Add(new() { User = request.User, Role = "Viewer" });
                return new();
            }

            case "invite":
            {
                var email = Repository.Email(c.Required("email"));
                Data.Check(!org.Seats.Any(t => db.Users.Find(t.User).Email == email), "Already a member.");
                var role = Role(c);
                CheckSeat(org, role);
                var token = Data.Token();
                var i = new Invite
                {
                    Email = email,
                    Name = email,
                    Hash = Data.Hash(token),
                    Role = Role(c),
                    Billing = c.Yes("billing"),
                    Landscapes = Scopes(org, c)
                };
                org.Invitations.RemoveAll(x => x.Email == email);
                org.Invitations.Add(i);
                org.Mail.RemoveAll(m => m.Email == email);
                if (c.Yes("deliver"))
                    org.Mail.Add(new(Data.Id(), email, "/join/" + token));
                return new(i.Id, "Invitation created", "/join/" + token);
            }

            case "revoke-invite":
            {
                var i = org.Invitations.Find(c.Id);
                org.Invitations.Remove(i);
                org.Mail.RemoveAll(m => m.Email == i.Email);
                return new();
            }

            case "seat":
            case "remove-seat":
            {
                var member = org.Seats.FirstOrDefault(x => x.User == c.Id) ?? throw new Fault("Member not found.", 404);
                Data.Check(member.User != s.User, "Another administrator must change your own seat.", 403);
                if (c.Action == "remove-seat")
                {
                    org.Seats.Remove(member);
                    org.Keys.RemoveAll(k => k.User == member.User);
                    foreach (var team in org.Teams)
                        team.Members = team.Members.Where(x => x != member.User).ToArray();
                }
                else
                {
                    CheckSeat(org, Role(c), member.User);
                    member.Role = Role(c);
                    member.Landscapes = Scopes(org, c);
                    member.Billing = c.Yes("billing");
                }

                return new();
            }

            case "settings":
            {
                org.Name = c.Required("name");
                if (c.Fields.ContainsKey("joinDomain"))
                    org.JoinDomain = c.V("joinDomain").TrimStart('@').ToLowerInvariant();
                if (c.Fields.ContainsKey("plan"))
                    org.Plan = Rules.Choice(c.V("plan"), "Free", "Growth", "Scale", "Enterprise");
                if (c.Fields.ContainsKey("ssoDomains"))
                    org.FederatedDomains = Data.Parts(c.V("ssoDomains").ToLowerInvariant());
                Data.Check(org.FederatedDomains.Length <= (org.Plan == "Free" ? 0 : org.Plan == "Growth" ? 1 : int.MaxValue), "Federated domain limit reached.", 409);
                if (c.Fields.ContainsKey("plan") && org.Plan == "Free")
                    // A plan change checks organization entitlements independently of the size of its models.
                    Data.Check(org.Seats.Count(m => m.Role != "Viewer") <= 1 && org.Landscapes.Count <= 1, "Reduce editing seats and landscapes before switching to Free.", 409);

                org.Sharing = c.Yes("sharing");
                org.McpWrite = c.Yes("mcpWrite");
                return new();
            }

            case "preferences":
            {
                var u = db.Users.Find(s.User);
                u.Cursors = c.Yes("cursors");
                u.Ai = c.Yes("ai");
                return new();
            }

            case "team":
            {
                Data.Check(org.Plan != "Free", "Team ownership requires Growth or higher.", 403);
                var t = c.Id == "" ? new Team() : org.Teams.Find(c.Id);
                t.Name = c.Required("name");
                t.Members = Data.Parts(c.V("members"));
                Data.Check(t.Members.All(u => org.Seats.Any(m => m.User == u)), "Unknown member.");
                if (c.Id == "")
                    org.Teams.Add(t);
                return new(t.Id);
            }

            case "visit":
            {
                var item = c.Required("item");
                Data.Check(g.Diagrams.Any(x => x.Id == item) || g.Flows.Any(x => x.Id == item), "Unknown visit target.");
                l.Visits.Add(new(s.User, item, DateTimeOffset.UtcNow, s.Version));
                Repository.Log(org, s.User, "Viewed " + g.Label(item), l.Id, s.Source);
                return new();
            }

            case "comment":
            {
                var diagram = g.Diagrams.Find(c.Required("diagram"));
                var note = new Discussion
                {
                    Name = c.Required("name"),
                    Type = Rules.Choice(c.V("type", "Question"), "Question", "Inaccuracy", "Idea"),
                    Diagram = diagram.Id,
                    // Only an explicit link can identify which decision the author wants reviewers to consult.
                    Decision = c.V("decision") == "" ? null : g.Decisions.Find(c.V("decision")).Id,
                    Author = s.User,
                    X = double.TryParse(c.V("x"), out var x) ? x : 0,
                    Y = double.TryParse(c.V("y"), out var y) ? y : 0
                };
                l.Comments.Add(note);
                return new(note.Id);
            }

            case "reply":
            {
                var note = l.Comments.Find(c.Required("comment"));
                note.Replies.Add(new(s.User, c.Required("text"), DateTimeOffset.UtcNow));
                return new(note.Id);
            }

            case "resolve":
            {
                var note = l.Comments.Find(c.Id);
                note.Resolved = !note.Resolved;
                return new(note.Id);
            }

            case "draft":
            {
                Data.Check(org.Plan != "Free" || l.Drafts.All(x => x.Status != "In progress"), "Free supports one active draft.");
                var d = new Draft
                {
                    Name = c.Required("name"),
                    Author = s.User,
                    Contributors = [s.User],
                    // A draft's discussions and team labels start with its branching point.
                    BriefContext = BriefContext.Capture(l, org),
                    Base = Data.Copy(g),
                    Model = Data.Copy(g)
                };
                l.Drafts.Add(d);
                return new(d.Id);
            }

            case "archive":
            {
                Data.Check(org.Plan is "Scale" or "Enterprise", "Archiving requires Scale.", 403);
                var d = l.Drafts.Find(c.Id);
                Data.Check(d.Status == "In progress", "Draft is closed.");
                d.Status = "Archived";
                l.EditorHistory.RemoveAll(h => h.Version == d.Id);
                return new(d.Id);
            }

            case "merge":
            {
                var d = l.Drafts.Find(c.Id);
                Data.Check(d.Status == "In progress", "Draft is closed.");
                var merged = Merge(d.Base, d.Model, g);
                foreach (var e in g.Objects.Where(e => !Same(e, merged.Objects.FirstOrDefault(x => x.Id == e.Id))))
                    Data.Check(Rules.Editable(org, seat, e), "A changed object is owner locked.", 403);
                foreach (var e in g.Connections.Where(e => !Same(e, merged.Connections.FirstOrDefault(x => x.Id == e.Id))))
                    Data.Check(Rules.Editable(org, seat, g.Objects.Find(e.From)), "A changed connection is owner locked.", 403);
                // A merged draft must satisfy the same graph rules as a direct edit.
                Rules.Validate(merged);
                DiagramActivity.Record(l,s,g,merged);
                ObjectActivity.Record(org, l, s, g, merged, "merge", edits);
                Events.Queue(org, l, g, merged);
                l.Model = merged;
                l.Revision++;
                d.Status = "Merged";
                l.EditorHistory.RemoveAll(h => h.Version == d.Id);
                return new(SaveVersion(l, org, "Merged " + d.Name, c.V("notes")).Id);
            }

            case "snapshot":
            {
                Data.Check(org.Plan != "Free" || l.Versions.Count < 3, "Free version limit reached.");
                return new(SaveVersion(l, org, c.Required("name"), c.Required("notes")).Id);
            }

            case "revert":
            {
                Data.Check(org.Plan != "Free", "Revert requires Growth.", 403);
                Data.Check(c.Yes("confirm"), "Confirm version revert.");
                var v = l.Versions.Find(c.Required("version"));
                SaveVersion(l, org, "Before revert", c.Required("notes"));
                l.Model = Data.Copy(v.Model);
                l.EditorHistory.RemoveAll(h => h.Version == "latest");
                l.Revision++;
                DiagramActivity.Record(l,s,g,l.Model);
                ObjectActivity.Record(org, l, s, g, l.Model, "revert", edits);
                Events.Queue(org, l, g, l.Model);
                return new(v.Id);
            }

            case "schedule":
                Data.Check(org.Plan != "Free", "Scheduling requires Growth.", 403);
                l.Weekly = c.Yes("weekly");
                return new();
            case "share":
            {
                var ver = c.V("version", "latest");
                Data.Check(ver == "latest" || org.Plan != "Free", "Snapshot sharing requires Growth.", 403);
                var model = ver == "latest" ? g : l.Versions.Find(ver).Model;
                var d = model.Diagrams.Find(c.Required("diagram"));
                var link = new Share
                {
                    Id = Data.Token(),
                    Name = d.Name,
                    Diagram = d.Id,
                    Version = ver,
                    Flow = c.V("flow"),
                    Step = int.TryParse(c.V("step"), out var st) ? Math.Max(0, st) : 0,
                    Selection = c.V("selection"),
                    Tags = c.V("tags"),
                    Zoom = double.TryParse(c.V("zoom"), out var z) ? Math.Clamp(z, .4, 3) : 1,
                    Limited = c.Yes("limited"),
                    Protection = Rules.Choice(c.V("protection", "Public"), "Public", "Password", "Organization sign-in", "Single sign-on")
                };
                Data.Check(link.Flow == "" || model.Flows.Find(link.Flow).Diagram == d.Id, "Flow belongs to another diagram.");
                Data.Check(org.Sharing, "Organization sharing is disabled.", 403);
                Data.Check(link.Protection == "Public" || org.Plan != "Free", "Protected links require Growth.", 403);
                if (link.Protection == "Password")
                    link.Password = Data.Passwords.HashPassword(link.Id, c.Required("password"));
                l.Shares.Add(link);
                return new(link.Id, "Read-only link created", "/share/" + link.Id);
            }

            case "revoke-share":
                l.Shares.Remove(l.Shares.Find(c.Id));
                return new();
            case "key":
            {
                Data.Check(org.Plan != "Free", "Programmatic access requires Growth.", 403);
                var token = Data.Token();
                var key = new Credential
                {
                    Name = c.Required("name"),
                    Hash = Data.Hash(token),
                    Land = l.Id,
                    User = s.User,
                    Write = c.Yes("write")
                };
                org.Keys.Add(key);
                return new(key.Id, "Copy this key now", token);
            }

            case "revoke-key":
                org.Keys.Remove(org.Keys.Find(c.Id));
                return new();
            case "hook":
            {
                Data.Check(org.Plan is "Scale" or "Enterprise", "Webhooks require Scale.", 403);
                var url = c.Required("url");
                Data.Check(Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.UserInfo == "", "Use a public HTTPS endpoint.");
                var h = new Hook
                {
                    Name = c.Required("name"),
                    Url = url,
                    Secret = Data.Token()
                };
                org.Hooks.Add(h);
                return new(h.Id, "Copy this signing secret now", h.Secret);
            }

            case "revoke-hook":
                org.Hooks.Remove(org.Hooks.Find(c.Id));
                org.Deliveries.RemoveAll(x => x.Hook == c.Id);
                return new();
            case "retry-delivery":
            {
                // Replay is a deliberate administrator action and retains the delivery ID for receiver deduplication.
                var delivery = org.Deliveries.Find(c.Id);
                Data.Check(delivery.Status is "Failed" or "Exhausted", "Only failed or exhausted deliveries can be replayed.", 409);
                delivery.Status = "Pending";
                delivery.Failure = "";
                delivery.Attempts = 0;
                delivery.Created = delivery.Next = DateTimeOffset.UtcNow;
                return new(delivery.Id, "Delivery queued for replay");
            }
            case "import":
            {
                var before = Data.Copy(g);
                ImportFile.Apply(g, c.V("payload"), c.Yes("prune"));
                // Imports and interactive edits use the same structural checks.
                Rules.Validate(g);
                DiagramActivity.Record(l,s,before,g);
                ObjectActivity.Record(org, l, s, before, g, "import", edits);
                Events.Queue(org, l, before, g);
                l.Revision++;
                return new(l.Id, "Import complete");
            }

            default:
                return null;
        }
    }

    public static void CheckSeat(Organization org, string role, string member = "")
    {
        Data.Check(org.Plan != "Free" || role == "Viewer" || !org.Seats.Any(s => s.Role != "Viewer" && s.User != member), "Free supports one editing seat.", 409);
    }

    static string Role(Command c) => Rules.Choice(c.V("role", "Viewer"), "Admin", "Editor", "Viewer");
    static string[] Scopes(Organization org, Command c)
    {
        var ids = Data.Parts(c.V("landscapes"));
        Data.Check(ids.All(id => org.Landscapes.Any(l => l.Id == id)), "Unknown landscape.");
        return ids;
    }

    // All snapshot producers capture the same publication context, including merges and scheduled saves.
    public static Snapshot SaveVersion(Landscape l, Organization org, string name, string notes)
    {
        var v = new Snapshot
        {
            Name = name,
            Notes = notes,
            BriefContext = BriefContext.Capture(l, org),
            Model = Data.Copy(l.Model)
        };
        l.Versions.Add(v);
        return v;
    }

    static bool Same<T>(T a, T b) => JsonSerializer.Serialize(a, Data.Json) == JsonSerializer.Serialize(b, Data.Json);
    public static Graph Merge(Graph basis, Graph draft, Graph current)
    {
        var m = Data.Copy(current);
        void MergeItems<T>(List<T> old, List<T> changes, List<T> into)
            where T : Item
        {
            foreach (var id in old.Concat(changes).Select(x => x.Id).Distinct())
            {
                var b = old.FirstOrDefault(x => x.Id == id);
                var d = changes.FirstOrDefault(x => x.Id == id);
                if (Same(b, d))
                    continue;
                var live = into.FirstOrDefault(x => x.Id == id);
                Data.Check(Same(b, live) || Same(d, live), "Merge conflict: " + (d?.Name ?? b?.Name), 409);
                into.RemoveAll(x => x.Id == id);
                if (d != null)
                    into.Add(Data.Copy(d));
            }
        }

        MergeItems(basis.TagGroups, draft.TagGroups, m.TagGroups);
        MergeItems(basis.Domains, draft.Domains, m.Domains);
        MergeItems(basis.Objects, draft.Objects, m.Objects);
        MergeItems(basis.Connections, draft.Connections, m.Connections);
        MergeItems(basis.DiagramGroups, draft.DiagramGroups, m.DiagramGroups);
        MergeItems(basis.Diagrams, draft.Diagrams, m.Diagrams);
        MergeItems(basis.Flows, draft.Flows, m.Flows);
        MergeItems(basis.Taxonomy, draft.Taxonomy, m.Taxonomy);
        MergeItems(basis.Decisions, draft.Decisions, m.Decisions);
        return m;
    }
}
