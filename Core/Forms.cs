namespace ModelAtlas.Core;
public record FormField(string Key, string Label, string Kind, bool Required, IEnumerable<Item> Options, string Default = "");
public static class Forms
{
    public static IEnumerable<FormField> For(string op, Graph g, Organization org, Landscape l, Dictionary<string, string> people, Dictionary<string, string> values)
    {
        FormField Txt(string k, string title, bool required = false, string kind = "text", string d = "") => new(k, title, kind, required, [], d);
        FormField List(string k, string title, IEnumerable<Item> options, bool required = false, string d = "", bool many = false) => new(k, title, many ? "multi" : "select", required, options.ToArray(), d);
        IEnumerable<Item> Options(params string[] o) => o.Select(x => new Item { Id = x, Name = x });
        FormField Pick(string k, string title, string[] o, string d) => List(k, title, Options(o), true, d);
        FormField Bool(string k, string name, bool d = false) => Txt(k, name, false, "bool", d ? "true" : "false");
        var name = Txt("name", "Name", true);
        var desc = Txt("description", "Detailed description", false, "area");
        var diagram = List("diagram", "Diagram", g.Diagrams, true);
        var flow = List("flow", "Flow", g.Flows, true);
        var selected = g.Flows.FirstOrDefault(x => x.Id == values.GetValueOrDefault("flow"));
        var diagId = op == "step" ? selected?.Diagram : values.GetValueOrDefault("diagram");
        var diag = g.Diagrams.FirstOrDefault(x => x.Id == diagId);
        var users = people.Select(x => new Item { Id = x.Key, Name = x.Value });
        var domain = List("domain", "Domain", g.Domains, true, "default");
        var domains = g.Domains;
        var level = values.GetValueOrDefault("level", "Context");
        var type = values.GetValueOrDefault("type", "System");
        var kind = values.GetValueOrDefault("type", "Message");
        var obj = List("object", "Object", g.Objects, true);
        var tags = List("tags", "Tags", g.Taxonomy.Where(t => t.Kind == "Tag"), many: true);
        var tech = List("tech", "Technologies", g.Taxonomy.Where(t => t.Kind == "Technology"), many: true);
        return op switch
        {
            "organization" or "domain" or "draft" or "diagram-group" => [name],
            // The server supplies Git credentials independently of organization records.
            "git-storage" => [Txt("repository", "Git repository URL", true)],
            "landscape" => [name, Bool("duplicate", "Duplicate current landscape")],
            "invite" or "seat" => [..(op == "invite" ? new[]
            {
                Txt("email", "Email address", true, "email")
            }

            : []), Pick("role", "Seat", ["Viewer", "Editor", "Admin"], "Viewer"), List("landscapes", "Landscape access (empty grants all)", org.Landscapes, many: true), Bool("billing", "Billing access"), ..(op == "invite" ? new[]
            {
                Bool("deliver", "Send invitation by configured email relay")
            }

            : [])],
            "settings" => [name, Pick("plan", "Organization plan", ["Free", "Growth", "Scale", "Enterprise"], org.Plan), Txt("joinDomain", "Email domain for membership requests"), Txt("ssoDomains", "Federated email domains (comma-separated)"), Bool("sharing", "Allow share links", true), Bool("mcpWrite", "Allow MCP writes")],
            "preferences" => [Bool("cursors", "Show live cursors", true), Bool("ai", "Enable AI assistance")],
            "team" => [name, List("members", "Members", users, many: true)],
            "object" => [name, Pick("type", "Object type", !values.ContainsKey("id") && diag != null ? Rules.NewObjectTypes(diag.Level) : Rules.Types, type), ..(type is "App" or "Store" or "Component" ? new[]
            {
                List("parent", "Belongs to", g.Objects.Where(x => type == "Component" ? x.Type is "App" or "Store" : x.Type == "System"), true)
            }

            : []), domain, Pick("status", "Status", Rules.Statuses, values.GetValueOrDefault("status", "Live")), Txt("summary", "Displayed description"), desc, Txt("link", "Resource link", false, "url"), Txt("resources", "Additional resource links (comma-separated)"), Bool("external", "External object"), tags, tech, List("icon", "Technology icon", g.Taxonomy.Where(x => x.Kind == "Technology")), List("groups", "Groups", g.Objects.Where(x => x.Type == "Group"), many: true), List("teams", "Owner teams", org.Teams, many: true), Bool("locked", "Owners only")],
            "remove-object" => [Bool("confirm", "Permanently delete from the model")],
            "remove-diagram-group" => [Bool("confirm", "Remove this group and keep its diagrams")],
            "assign-diagram-group" => [List("groupId", "Diagram group", g.DiagramGroups.OrderBy(x=>x.Name).Append(new Item { Id="new",Name="Create a new group…" })),
                ..(values.GetValueOrDefault("groupId")=="new" ? new[] { Txt("groupName","New group name",true) } : [])],
            // Display C4 names while retaining the existing wire values for container and component views.
            "diagram" => [name, List("level", "Diagram type", new[] {"Context","Landscape","App","Component"}
                .Select(k => new Item { Id = k, Name = Rules.DiagramLabel(k) }), true, "Context"),
                ..(level == "Context" ? new[] { List("focus", "System in focus", g.Objects.Where(o => o.Type == "System"), true) } : []),
                ..(level is "Context" or "Landscape" ? new[]
            {
                domain
            }

            : new[]
            {
                List("parent", "Belongs to", g.Objects.Where(x => level == "App" ? x.Type == "System" : x.Type is "App" or "Store"), true)
            }

            ), List("groupId","Diagram group",g.DiagramGroups.OrderBy(x=>x.Name))],
            "place" or "move" => [diagram, obj, Txt("x", "Canvas X", false, "number"), Txt("y", "Canvas Y", false, "number"), List("zoom", "Zoom destination", g.Diagrams.Where(d => d.Parent == values.GetValueOrDefault("object")))],
            "connection" => [name, Pick("status", "Status", Rules.Statuses, values.GetValueOrDefault("status", "Live")), List("from", "Sender", g.Objects, true), List("to", "Receiver", g.Objects, true), List("via", "Via", g.Objects), Pick("direction", "Direction", ["One-way", "Bidirectional", "Undirected"], "One-way"), Pick("shape", "Line shape", ["Straight", "Square", "Curved"], "Straight"), Pick("labelPosition", "Label position", ["Start", "Middle", "End"], "Middle"), desc, tags, tech, List("diagram", "Show in diagram", g.Diagrams), Pick("mode", "Endpoint change", ["Change model", "New connection"], "Change model")],
            "reuse-connection" => [diagram, List("connection", "Existing relationship", g.Connections.Where(e => diag != null && !diag.Edges.Contains(e.Id) && Rules.VisibleEndpoint(g, diag, e.From) != "" && Rules.VisibleEndpoint(g, diag, e.To) != ""), true)],
            "detach-connection" or "remove-connection" or "remove-flow" => [Bool("confirm", "Confirm removal")],
            "duplicate-objects" => [
                ..(Data.Parts(values.GetValueOrDefault("objects", "")).Length == 1 ? new[] { name } : []),
                Bool("nested", "Include contained objects, their diagrams and flows")],
            "duplicate-diagram" => [name, Bool("flows", "Include flows from this diagram")],
            "duplicate-flow" => [name],
            "batch-objects" => [
                List("addOwners", "Assign ownership teams", org.Teams, many:true),
                List("status", "Set status", Options(Rules.Statuses)),
                List("addGroups", "Add to groups", g.Objects.Where(o => o.Type == "Group" && !Data.Parts(values.GetValueOrDefault("objects", "")).Contains(o.Id)), many:true),
                List("addTags", "Add tags", g.Taxonomy.Where(t => t.Kind == "Tag"), many:true),
                List("addTech", "Add technologies", g.Taxonomy.Where(t => t.Kind == "Technology"), many:true)
            ],
            "batch-connections" => [
                List("status", "Set status", Options(Rules.Statuses)),
                List("shape", "Set line shape", Options("Straight", "Square", "Curved")),
                List("addTags", "Add tags", g.Taxonomy.Where(t => t.Kind == "Tag"), many:true),
                List("addTech", "Add technologies", g.Taxonomy.Where(t => t.Kind == "Technology"), many:true)
            ],
            "taxonomy" => [name, Pick("kind", "Kind", ["Tag", "Technology"], "Tag"), Txt("group", "Tag group"), Txt("color", "Color", false, "color", "#277989"), desc, Txt("website", "Website", false, "url")],
            "flow" => [name, diagram],
            "step" => [
                ..(values.GetValueOrDefault("scopeFlow") == "true" || values.ContainsKey("id") ? Array.Empty<FormField>() : [flow]),
                name, Pick("type", "Step type", Rules.StepTypes, "Message"),
                ..StepReferences(),
                ..(kind == "Message" ? new[] { Bool("reverse", "Reverse message direction") } : []),
                Txt("detail", "Step details", false, "area"), List("branch", "Path group", selected?.Steps.TakeWhile(st => st.Id != values.GetValueOrDefault("id")).Where(s => s.Type is "Parallel" or "Alternate") ?? []), Txt("path", "Path name")],
            "decision" => [name, Txt("summary", "Summary"), desc, Txt("context", "Context", false, "area"), Txt("choice", "Decision", false, "area"), Txt("consequences", "Consequences", false, "area"), Pick("status", "Decision status", ["In progress", "Approved", "Rejected"], "In progress"), List("supersedes", "Supersedes decision", g.Decisions.Where(d => d.Status == "Approved" && d.Id != values.GetValueOrDefault("id"))), Txt("related", "Related architecture and links", kind:"targets")],
            // A discussion can point reviewers to the relevant decision even when several decisions cover the same diagram.
            "comment" => [Txt("name", "Comment", true, "area"), diagram, Pick("type", "Comment type", ["Question", "Inaccuracy", "Idea"], "Question"), List("decision", "Related decision", g.Decisions), Txt("x", "Canvas X", false, "number"), Txt("y", "Canvas Y", false, "number")],
            "reply" => [List("comment", "Thread", l.Comments, true), Txt("text", "Reply", true, "area")],
            "snapshot" => [name, Txt("notes", "Version notes", true, "area")],
            "merge" => [Txt("notes", "Merge notes", false, "area")],
            "revert" => [List("version", "Version", l.Versions, true), Txt("notes", "Reason for revert", true, "area"), Bool("confirm", "Confirm version revert")],
            "schedule" => [Bool("weekly", "Create a snapshot every Friday (UTC)")],
            "share" => [diagram, List("version", "Version", new[] { new Item { Id = "latest", Name = "Latest" } }.Concat(l.Versions), true, "latest"), List("flow", "Open flow", g.Flows.Where(x => x.Diagram == values.GetValueOrDefault("diagram"))), Txt("step", "Start step (zero based)", false, "number", "0"), List("selection", "Selected object", g.Objects.Where(o => diag?.Places.Any(p => p.Object == o.Id) == true)), tags, Txt("zoom", "Zoom factor", false, "number", "1"), Bool("limited", "Limit to this diagram", true), Pick("protection", "Access", ["Public", "Password", "Organization sign-in", "Single sign-on"], "Public"), ..(values.GetValueOrDefault("protection") == "Password" ? new[]
            {
                Txt("password", "Link password", true, "password")
            }

            : [])],
            "key" => [name, Bool("write", "Allow model writes")],
            "hook" => [name, Txt("url", "HTTPS destination", true, "url")],
            // A stable source namespace allows separate authored views to share imported model identities.
            "diagram-from-source" => [name, domain, Pick("format", "Source format", ["Mermaid", "Sketch"], "Mermaid"),
                Txt("namespace", "Source namespace (for repeat imports)"), Txt("viewKey", "Stable view key (required with namespace)"),
                Txt("focusAlias", "Focus alias (for ambiguous sources)"), Txt("source", "Diagram source", true, "area")],
            "import" => [Txt("payload", "Import JSON or YAML", true, "area"), Bool("prune", "Prune missing entities in this namespace")],
            _ => []
        };
        IEnumerable<FormField> StepReferences()
        {
            if (kind == "Process") yield return List("ref","Participant",g.Objects.Where(o=>diag?.Places.Any(p=>p.Object==o.Id)==true),true);
            if (kind == "Go to flow") yield return List("ref","Linked flow",g.Flows.Where(f=>f.Id!=selected?.Id),true);
            if (kind != "Message") yield break;
            var routes = g.Connections.Where(e => diag?.Edges.Contains(e.Id)==true).ToArray();
            var sender = values.GetValueOrDefault("stepSender", "");
            var receiver = values.GetValueOrDefault("stepReceiver", "");
            yield return List("stepSender","Filter by sender",g.Objects.Where(o=>routes.Any(e=>e.From==o.Id)));
            var outgoing=routes.Where(e=>sender=="" || e.From==sender).ToArray();
            yield return List("stepReceiver","Filter by receiver",g.Objects.Where(o=>outgoing.Any(e=>e.To==o.Id)));
            yield return List("ref","Relationship",outgoing.Where(e=>receiver=="" || e.To==receiver)
                .Select(e=>new Item { Id=e.Id,Name=$"{e.Name} · {g.Label(e.From)} → {g.Label(e.To)}" }),true);
        }

    }
}
