using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.JSInterop;
using ModelAtlas.Core;

namespace ModelAtlas.Components;
public partial class Workspace
{
    [Inject]
    Repository Store { get; set; } = null!;

    [Inject]
    AuthenticationStateProvider Auth { get; set; } = null!;

    [Inject]
    NavigationManager Nav { get; set; } = null!;

    [Inject]
    IJSRuntime JS { get; set; } = null!;

    [Inject]
    Presence Presence { get; set; } = null!;

    [Inject]
    IConfiguration Config { get; set; } = null!;

    [Inject]
    IHttpClientFactory Clients { get; set; } = null!;

    // Recoverable editor errors need server diagnostics without terminating the interactive circuit.
    [Inject] ILogger<Workspace> Logger { get; set; } = null!;
    readonly CancellationTokenSource lifetime = new();

    [SupplyParameterFromQuery(Name = "org")]
    public string? OrgParam { get; set; }

    [SupplyParameterFromQuery(Name = "land")]
    public string? LandParam { get; set; }

    [SupplyParameterFromQuery(Name = "v")]
    public string? VersionParam { get; set; }

    [SupplyParameterFromQuery(Name = "tab")]
    public string? TabParam { get; set; }

    [SupplyParameterFromQuery(Name = "item")]
    public string? ItemParam { get; set; }

    // A question link must keep its target across prerendering and interactive navigation.
    [SupplyParameterFromQuery(Name = "thread")]
    public string? ThreadParam { get; set; }
    string? pendingThreadFocus;

    // Review links identify a message by its stable ID so reordered and alternate-path steps remain addressable.
    [SupplyParameterFromQuery(Name = "step")]
    public string? StepParam { get; set; }

    [SupplyParameterFromQuery(Name = "expanded")]
    public string[]? ExpandedParam { get; set; }

    [SupplyParameterFromQuery(Name = "levels")]
    public string? ViewerLevels { get; set; }
    Canvas? workspaceCanvas;
    void NewTag(string group) => Open("taxonomy","New tag",pre:new(){["kind"]="Tag",["group"]=group});
    ModelViewer? viewer;
    List<DiagramReview> draftDiagramChanges = [];
    string viewerRoute = "";
    string ViewerUrl(string focus = "", bool flat = false) => Url("Model viewer",focus) + (flat ? "&levels=all" : "");
    void ViewerFocus(string id) => Nav.NavigateTo(ViewerUrl(id));
    void SelectCanvasItem(string id)
    {
        Inspect(id);
        if (viewer?.Routes.ContainsKey(id)==true) viewerRoute=id;
    }

    List<Organization> Joinable = [];
    Dictionary<string, string> Applicants = [];
    int HistoryPage, PlayIndex;
    void ResetHistoryPage() => HistoryPage = 0;
    string CommentFilter = "Open", InsightMode = "detailed";
    HashSet<string> InsightIds = [];
    (string From, string To, string Edge)? Gesture;
    string user = "", lastRoute = "", Problem = "", Notice = "", Secret = "", SecretLabel = "", Query = "", Search = "", Selection = "", SortColumn = "", Domain = "", Focus = "", Active = "", PlaybackDiagram = "", AiText = "";
    string playbackFlow = "", dependencySearch = "";
    string FStatus = "", FType = "", FTag = "", FTech = "", FOwner = "", FGroup = "", FUsage = "", FDisplayed = "", FDetailed = "", ExportScope = "landscape", Orientation = "Portrait";
    string FormAction = "", FormTitle = "", FormId = "", FormKey = "";
    long FormRevision;
    Dictionary<string, string> FormValues = [];
    bool Ready, Filters, Descending, SearchOpen;
    string? visitedDiagramUrl;
    readonly string circuit = Data.Id();
    DotNetObjectReference<Workspace>? self;
    bool disposed;
    HashSet<string> Expanded = [];
    Organization Org = null!;
    Landscape Land = null!;
    Seat Seat = null!;
    Account Me = null!;
    Graph G = null!;
    Session S = null!;
    string login = "";
    (string Remote, string Branch, bool Pending, string Error) gitStatus;
    List<(string Branch, string Url)> gitConflicts = [];
    List<Organization> Orgs = [];
    Dictionary<string, string> People = [];
    static readonly Dictionary<string, string[]> NavGroups = new()
    {
        ["Workspace"] = ["Overview", "Diagrams", "Model objects", "Model viewer", "Model connections", "Flows", "Dependencies", "Comments"],
        ["Governance"] = ["Drafts", "Versions", "Decision records", "Ownership teams", "Technologies", "History"],
        ["Organization"] = ["Settings", "Audit log", "Export"]
    };
    string Section => TabParam ?? "Overview";

    bool Admin => Seat.Role == "Admin";

    Draft? Draft => Land.Drafts.FirstOrDefault(x => x.Id == S.Version);

    bool Editable => Seat.Role != "Viewer" && (S.Version == "latest" || Draft?.Status == "In progress");

    IEnumerable<Landscape> Accessible => Org.Landscapes.Where(x => Admin || Seat.Landscapes.Length == 0 || Seat.Landscapes.Contains(x.Id));

    Diagram? Diagram => G.Diagrams.FirstOrDefault(x => x.Id == ItemParam);

    Flow? Playing => G.Flows.FirstOrDefault(x => x.Id == ItemParam);

    Item? Selected => G.Objects.Cast<Item>().Concat(G.Connections).Concat(G.Decisions).Concat(Land.Drafts).Concat(Land.Versions).Concat(Org.Teams).Concat(G.Taxonomy).FirstOrDefault(x => x.Id == Selection);

    IEnumerable<Element> VisibleObjects => G.Objects.Where(x => Domain == "" || x.Domain == Domain);

    IEnumerable<Edge> VisibleEdges => G.Connections.Where(x => Domain == "" || VisibleObjects.Any(o => o.Id == x.From || o.Id == x.To));

    IEnumerable<Diagram> VisibleDiagrams => G.Diagrams.Where(x => Domain == "" || x.Domain == Domain);

    IEnumerable<Flow> VisibleFlows => G.Flows.Where(x => VisibleDiagrams.Any(d => d.Id == x.Diagram));

    static string Str(ChangeEventArgs e) => e.Value?.ToString() ?? "";
    static string Flag(bool b) => b ? "true" : "false";
    static string Initials(string n) => string.Concat(n.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(s => char.ToUpper(s[0])));
    string UserName(string id) => People.GetValueOrDefault(id, id);
    static string Glyph(string t) => t switch
    {
        "Overview" => "◈",
        "Diagrams" => "▧",
        "Model objects" => "◇",
        "Model connections" => "⇄",
        "Model viewer" => "▦",
        "Flows" => "▷",
        "Dependencies" => "⇢",
        "Drafts" => "✎",
        "Versions" => "◷",
        "Decision records" => "▤",
        "Ownership teams" => "◎",
        "Technologies" => "⬡",
        "History" => "↺",
        "Settings" => "⚙",
        "Audit log" => "≡",
        _ => "↓"
    };
    protected override async Task OnInitializedAsync()
    {
        // Scope session reads and downloads to the authenticated login shared by this browser's tabs.
        var principal = (await Auth.GetAuthenticationStateAsync()).User;
        user = principal.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
        login = principal.FindFirstValue(Repository.LoginClaim) ?? "";
        Store.Changed += Changed;
        Presence.Changed += PresenceChanged;
    }

    protected override void OnParametersSet()
    {
        var r = Section == "Model objects"
            ? Nav.GetUriWithQueryParameter("expanded", (string?)null)
            : Section=="Diagrams" ? Nav.GetUriWithQueryParameters(new Dictionary<string,object?> { ["group"]=null,["grouped"]=null,["period"]=null,["from"]=null,["through"]=null })
            : Nav.Uri;
        bool routeChanged = lastRoute != r;
        if (routeChanged)
        {
            Selection = FormAction = Query = Focus = Active = PlaybackDiagram = playbackFlow = dependencySearch = SortColumn = "";
            viewerRoute = "";
            HistoryPage = 0;
            Gesture = null;
            Expanded.Clear();
            foldedDiagramGroups.Clear();
            connectionAnchor="";
            SelectedConnections.Clear();
            InsightIds.Clear();
            AiText = "";
            lastObjectFilter = null;
            ClearFilters();
            lastRoute = r;
        }

        Load();
        // A bookmarked thread should open in the right filter even if its status has changed since review.
        if (routeChanged)
        {
            var thread = Ready && Problem == "" && Section == "Diagram" && S.Version == "latest" && ThreadParam != null
                ? Land.Comments.FirstOrDefault(c => c.Diagram == ItemParam && c.Id == ThreadParam) : null;
            pendingThreadFocus = thread?.Id;
            if (thread != null) CommentFilter = thread.Resolved ? "Resolved" : "Open";
        }
        // Open the draft-specific evidence in its normal inspector, including a draft reached from a review link.
        if (routeChanged && Ready && Problem == "" && ItemParam != null && Section is "Decision records" or "Ownership teams" or "Drafts")
            Selection = ItemParam;
        if (Ready && Problem == "" && Section == "Model objects")
        {
            Expanded = (ExpandedParam ?? []).ToHashSet();
            if (routeChanged && ItemParam != null && Expanded.Count == 0)
                RevealParents(ItemParam);
        }
        if (Ready && Problem == "" && Focus == "" && Section == "Dependencies")
            Focus = (ItemParam != null && G.Objects.Any(x => x.Id == ItemParam) ? ItemParam : null) ?? G.Objects.OrderByDescending(o => o.Type == "System" && !o.External).ThenByDescending(o => G.Connections.Count(e => e.From == o.Id || e.To == o.Id)).ThenBy(o => o.Name).FirstOrDefault()?.Id ?? "";
    }

    void Load()
    {
        Ready = user != "";
        if (!Ready)
            return;
        try
        {
            // Open from published main once per login. Subsequent refreshes use the same local branch.
            var selected = OrgParam ?? Store.Read(db => db.Organizations.FirstOrDefault(o => o.Seats.Any(s => s.User == user))?.Id)
                ?? throw new Fault("No organization access.");
            Store.OpenGit(selected, login, user, lifetime.Token);
            Store.ReadSession(new Session(user, selected, "", Login: login), db =>
            {
                Me = db.Users.Find(user);
                Joinable = db.Organizations.Where(o => o.JoinDomain != "" && Me.Email.EndsWith("@" + o.JoinDomain, StringComparison.OrdinalIgnoreCase) && !o.Seats.Any(m => m.User == user)).ToList();
                Orgs = db.Organizations.Where(o => o.Seats.Any(s => s.User == user)).ToList();
                Org = OrgParam == null ? Orgs.FirstOrDefault() ?? throw new Fault("No organization access.") : Orgs.Find(OrgParam);
                Seat = Org.Seats.Single(s => s.User == user);
                var land = LandParam ?? Accessible.FirstOrDefault()?.Id ?? throw new Fault("No accessible landscapes.");
                S = new(user, Org.Id, land, VersionParam ?? "latest", Login: login);
                (_, _, Land, G) = Repository.Resolve(db, S);
                Applicants = Org.Requests.ToDictionary(r => r.User, r => db.Users.Find(r.User).Email);
                People = Org.Seats.ToDictionary(m => m.User, m => db.Users.Find(m.User).Name);
                return true;
            });
            draftDiagramChanges = Section=="Diagram" && Draft is {} working ? DraftReview.Diagrams(working) : [];
            viewer = Section == "Model viewer" ? new ModelViewer(G,ItemParam,ViewerLevels=="all") : null;
            gitStatus = Store.GitStatus(S);
            gitConflicts = Store.GitConflicts(user);
            Problem = "";
            if (ItemParam != null && Section is "Model objects" or "Model connections" && Selection == "")
                Selection = ItemParam;
        }
        catch (Fault ex)
        {
            Problem = ex.Message;
            if (ex.Code == 401) Ready = false;
        }
        catch (Exception error) when (Reliability.StorageFailure(error))
        {
            Problem = Reliability.EditorError(error, Logger);
        }
    }

    void Changed()
    {
        if (!disposed)
            _ = InvokeAsync(() =>
            {
                // A notification queued before disposal must not reopen storage using a disposed lifetime token.
                if (disposed) return;
                Load();
                StateHasChanged();
            });
    }

    void PresenceChanged()
    {
        if (!disposed && Ready && Problem == "" && Section == "Diagram")
            _ = InvokeAsync(StateHasChanged);
    }

    protected override async Task OnAfterRenderAsync(bool first)
    {
        // Focus once after the thread exists so later updates and replies do not move the reader's scroll position.
        if (pendingThreadFocus is {} thread)
        {
            pendingThreadFocus = null;
            await JS.InvokeVoidAsync("atlas.focusThread", thread);
        }
        var diagramUrl = Ready && Problem == "" && Section == "Diagram" && Diagram != null
            ? Url("Diagram", Diagram.Id) : null;
        if (diagramUrl != visitedDiagramUrl)
        {
            visitedDiagramUrl = diagramUrl;
            if (diagramUrl != null)
                Safe(() => Store.Execute(S, new("visit", new() { ["item"] = Diagram!.Id })));
        }
        if (first)
        {
            self = DotNetObjectReference.Create(this);
            await JS.InvokeVoidAsync("atlas.keys", self);
            await ReadCatalogTimeZone();
        }
        if (Ready && Problem == "" && EditingFlow != null && Editable && FlowOrder.Context != null)
            await JS.InvokeVoidAsync("atlas.flowOrder", FlowOrder, self);
    }

    [JSInvokable]
    public Task Shortcut()
    {
        OpenSearch();
        return InvokeAsync(StateHasChanged);
    }

    [JSInvokable]
    public Task Escape()
    {
        Selection = FormAction = "";
        SearchOpen = false;
        return InvokeAsync(StateHasChanged);
    }

    void OpenSearch()
    {
        if (!Ready || Problem != "")
            return;
        SearchOpen = true;
        Search = "";
        _ = JS.InvokeVoidAsync("atlas.focusSearch");
    }

    string Url(string t, string id = "", string? ver = null) => "/?org=" + Org.Id + "&land=" + Land.Id + "&v=" + (ver ?? S.Version) + "&tab=" + Uri.EscapeDataString(t) + (id == "" ? "" : "&item=" + Uri.EscapeDataString(id));
    void Go(string tab, string id = "")
    {
        if (tab == "Flow" && id != "" && S.Version == "latest")
            Safe(() => Store.Execute(S, new("visit", new() { ["item"] = id })));
        Nav.NavigateTo(Url(tab, id));
    }

    void SwitchOrg(string id)
    {
        Secret = Notice = "";
        Nav.NavigateTo("/?org=" + id);
    }

    void SwitchLand(string id) => Nav.NavigateTo("/?org=" + Org.Id + "&land=" + id);
    void SwitchVersion(string id) => Nav.NavigateTo(Url("Overview", ver: id));
    void OpenDiagram(string id) => Go("Diagram", id);
    void OpenCopy(string action, string title, Item source)
    {
        var name = source.Name[..Math.Min(source.Name.Length, 993)] + " (copy)";
        Open(action, title, pre: new() { ["name"] = name }, id: source.Id);
    }

    void AddCanvasObject((bool Existing, string Value, double? X, double? Y) choice)
    {
        if (Section != "Diagram" || !Editable || Diagram == null) return;
        var fields = new Dictionary<string, string> { ["diagram"] = Diagram.Id, ["domain"] = Diagram.Domain };
        if (choice.X is {} x && choice.Y is {} y)
        {
            fields["x"] = x.ToString(System.Globalization.CultureInfo.InvariantCulture);
            fields["y"] = y.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        if (choice.Existing)
        {
            if (Diagram.Places.Any(p => p.Object == choice.Value)) return;
            fields["object"] = choice.Value;
            Safe(() => ExecuteEdit(new("place", fields), Draft?.Revision ?? Land.Revision));
        }
        else if (Rules.NewObjectTypes(Diagram.Level).Contains(choice.Value))
        {
            fields["type"] = choice.Value;
            fields["parent"] = choice.Value is "App" or "Store" or "Component" ? Diagram.Parent : "";
            Open("object", "New " + choice.Value.ToLowerInvariant(), pre: fields);
        }
    }

    void CreateChildDiagram(string objectId) => Safe(() =>
    {
        if (!Editable || Section != "Diagram" || Diagram?.Places.Any(p => p.Object == objectId) != true)
            return;
        var owner = G.Objects.Find(objectId);
        if (Rules.ChildDiagramLevel(owner.Type) is not string level)
            return;
        var siblings = G.Diagrams.Where(d => d.Parent == objectId).Select(d => d.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var number = 1;
        string name;
        do
        {
            // Match the author-facing C4 level even when the persisted level is App.
            var label = Rules.DiagramLabel(level);
            var suffix = number == 1 ? $" {label} Diagram" : $" {label} Diagram ({number})";
            name = owner.Name[..Math.Min(owner.Name.Length, 1000 - suffix.Length)] + suffix;
            number++;
        } while (siblings.Contains(name));
        var result = ExecuteEdit(new("diagram", new()
        {
            ["parent"] = owner.Id,
            ["level"] = level,
            ["name"] = name
        }), Draft?.Revision ?? Land.Revision);
        OpenDiagram(result.Id);
    });

    void ReceiveGesture((string From, string To, string Edge) g)
    {
        if (!Editable || Section != "Diagram")
            return;
        if (g.Edge != "")
        {
            var edge = G.Connections.Find(g.Edge);
            Open("connection", "Change endpoint", edge, new() { ["from"] = g.From, ["to"] = g.To, ["diagram"] = Diagram!.Id });
        }
        else
            Gesture = g;
    }

    void NewGestureEdge()
    {
        if (Gesture is not { } g)
            return;
        Gesture = null;
        Open("connection", "Name relationship", pre: new() { ["from"] = g.From, ["to"] = g.To });
    }

    void ReuseGesture(string edge)
    {
        Gesture = null;
        Run("reuse-connection", fields: new() { ["diagram"] = Diagram!.Id, ["connection"] = edge });
    }

    void Inspect(string id)
    {
        viewerRoute = "";
        Selection = id;
        AiText = "";
    }

    void Related(string id)
    {
        // A step citation opens the exact point in playback in the selected version.
        foreach (var flow in G.Flows)
            if (flow.Steps.FirstOrDefault(s => DecisionTargets.StepId(flow,s) == id) is {} step)
            { Nav.NavigateTo(Url("Flow",flow.Id) + "&step=" + Uri.EscapeDataString(step.Id)); return; }
        if (G.Diagrams.Any(x => x.Id == id))
            Go("Diagram", id);
        // A decision's scenario reference should open the flow player just like a link from the flow catalog.
        else if (G.Flows.Any(x => x.Id == id))
            Go("Flow", id);
        else
            Inspect(id);
    }

    string RelatedName(string id) => id.StartsWith("step/", StringComparison.Ordinal) ? DecisionTargets.Options(G,Land).FirstOrDefault(o=>o.Id==id)?.Name ?? id : Land.Drafts.FirstOrDefault(d => d.Id == id)?.Name ?? G.Label(id);
    void ShowDependencies(string id)
    {
        Go("Dependencies", id);
    }

    string Room => string.Join('/', Org.Id, Land.Id, S.Version, ItemParam);

    Cursor[] RemoteCursors => Me.Cursors ? Presence.Others(circuit, Room) : [];

    void MovePointer((double X, double Y) pos)
    {
        if (Me.Cursors && Section == "Diagram")
            Presence.Move(new(circuit, user, Me.Name, Room, pos.X, pos.Y, DateTimeOffset.UtcNow));
    }

    Outcome ExecuteEdit(Command c, long? expected = null) =>
        Store.Execute(S, c, expected, Section == "Diagram" ? Diagram?.Id ?? "" : EditingFlow?.Diagram ?? "");

    DiagramHistory? CurrentHistory => Section == "Diagram" && Diagram != null ? DiagramHistory.Find(Land, S, Diagram.Id) : null;
    DiagramEdit? UndoEntry => CurrentHistory is { Position: > 0 } h ? h.Entries[h.Position - 1] : null;
    DiagramEdit? RedoEntry => CurrentHistory is {} h && h.Position < h.Entries.Count ? h.Entries[h.Position] : null;
    void HistoryEdit((bool Redo, string Entry) request)
    {
        if (!Editable || Section != "Diagram" || Diagram == null) return;
        Run(request.Redo ? "redo-edit" : "undo-edit", request.Entry, new() { ["diagram"] = Diagram.Id });
    }

    void DuplicateObjects(string[] ids)
    {
        if (!Editable || Section is not ("Model objects" or "Diagram") || ids.Length == 0) return;
        var source = G.Objects.FirstOrDefault(o => o.Id == ids[0]);
        if (source == null) return;
        var fields = new Dictionary<string,string> { ["objects"] = string.Join(',', ids) };
        if (Section=="Diagram" && Diagram != null && !ids.All(id=>Diagram.Places.Any(p=>p.Object==id))) fields["diagram"]="";
        if (ids.Length == 1) fields["name"] = ObjectDuplication.SuggestName(G, source);
        Open("duplicate-objects", ids.Length == 1 ? "Duplicate object" : $"Duplicate {ids.Length} objects", pre: fields);
    }

    void EditObjects(string[] ids)
    {
        if (!Editable || Section != "Diagram" || Diagram == null || ids.Length == 0) return;
        Open("batch-objects", $"Edit selected objects ({ids.Length})", pre: new()
            { ["diagram"] = Diagram.Id, ["objects"] = string.Join(',', ids) });
    }

    void MoveSelection((Place[] Origins, double X, double Y) move)
    {
        if (!Editable || Section != "Diagram" || Diagram == null) return;
        Run("move-selection", fields: new() { ["diagram"] = Diagram.Id, ["origins"] = JsonSerializer.Serialize(move.Origins, Data.Json),
            ["dx"] = move.X.ToString(System.Globalization.CultureInfo.InvariantCulture), ["dy"] = move.Y.ToString(System.Globalization.CultureInfo.InvariantCulture) });
    }

    Dictionary<string, string> PlacementValues(string id)
    {
        var p = Diagram!.Places.First(x => x.Object == id);
        return new()
        {
            ["diagram"] = Diagram.Id,
            ["object"] = id,
            ["x"] = Exports.Coordinate(p.X),
            ["y"] = Exports.Coordinate(p.Y),
            ["zoom"] = p.Zoom
        };
    }

    void Unplace(string id)
    {
        Run("unplace", fields: new() { ["diagram"] = Diagram!.Id, ["object"] = id });
        Selection = "";
    }

    Flow? EditingFlow => Section == "Flow" ? G.Flows.FirstOrDefault(f=>f.Id==playbackFlow) ?? Playing : null;
    void OpenStep(Step? step = null, string type = "", string reference = "")
    {
        if (EditingFlow is not {} f || !Editable) return;
        var pre = new Dictionary<string,string> { ["flow"]=f.Id, ["diagram"]=f.Diagram, ["scopeFlow"]="true" };
        if (type != "") { pre["type"]=type; pre["ref"]=reference; pre["name"]=G.Label(reference); }
        Open("step", step == null ? "Add step" : "Edit step", step, pre);
    }

    ElementReference FlowOrder;
    [JSInvokable]
    public Task ReorderStep(string flow, string step, string before, long revision)
    {
        if (!Editable || flow != EditingFlow?.Id || step == before) return Task.CompletedTask;
        Safe(() => {
            var fields = new Dictionary<string,string> { ["flow"]=flow, ["step"]=step, ["operation"]="Move before", ["before"]=before };
            var outcome = ExecuteEdit(new("step-operation",fields), revision);
            Load(); Notice = outcome.Message;
        });
        return InvokeAsync(StateHasChanged);
    }
    void StepOp(Step st, string op) => Run("step-operation", fields: new() { ["flow"] = EditingFlow!.Id, ["step"] = st.Id, ["operation"] = op });
    void PlaybackChanged((string Diagram, string Active) next)
    {
        PlaybackDiagram = next.Diagram;
        Active = next.Active;
    }

    Diagram? ActualDiagram => Section switch
    {
        "Diagram" => Diagram,
        "Flow" => G.Diagrams.FirstOrDefault(d => d.Id == EditingFlow?.Diagram),
        "Model viewer" => viewer?.Diagram,
        _ => null
    };

    static string PeerCount(int count) => count == 1 ? "1 peer" : $"{count} peers";
    static string DirectCount(int n) => n == 1 ? "1 direct connection" : $"{n} direct connections";

    IEnumerable<(Edge Edge, string Peer, bool Direct)> Dependencies(bool incoming)
    {
        foreach (var e in G.Connections)
        {
            foreach (var(a, b)in Relationships(e))
            {
                var near = incoming ? b : a;
                var far = incoming ? a : b;
                if (G.Below(near, Focus) && !G.Below(far, Focus))
                    yield return (e, far, near == Focus);
            }
        }

        static IEnumerable<(string, string)> Relationships(Edge e)
        {
            IEnumerable<(string, string)> parts = e.Via == "" ? [(e.From, e.To)] : [(e.From, e.Via), (e.Via, e.To)];
            foreach (var p in parts)
            {
                yield return p;
                if (e.Direction is "Bidirectional" or "Undirected")
                    yield return (p.Item2, p.Item1);
            }
        }
    }

    void ClearFilters()
    {
        FStatus = FType = FTag = FTech = FOwner = FGroup = FUsage = FDisplayed = FDetailed = Domain = SenderFilter = ReceiverFilter = "";
        Filters = false;
    }

    bool Match(Element e)
    {
        return (FStatus == "" || e.Status == FStatus) && (FType == "" || e.Type == FType) && (FTag == "" || e.Tags.Contains(FTag)) && (FTech == "" || e.Tech.Contains(FTech)) && (FOwner == "" || e.Teams.Contains(FOwner)) && (FGroup == "" || e.Groups.Contains(FGroup)) && (FDisplayed == "" || (e.Summary != "") == (FDisplayed == "Present")) && (FDetailed == "" || (e.Description != "") == (FDetailed == "Present")) && (FUsage switch
        {
            "On a diagram" => G.Diagrams.Any(d => d.Places.Any(p => p.Object == e.Id)),
            "On no diagram" => !G.Diagrams.Any(d => d.Places.Any(p => p.Object == e.Id)),
            "In a flow" => G.Flows.Any(f => f.Steps.Any(st => st.Ref == e.Id || G.Connections.Any(c => c.Id == st.Ref && (c.From == e.Id || c.To == e.Id)))),
            _ => true
        });
    }

    HashSet<string>? MatchIds => Filters ? VisibleObjects.Where(Match).Select(e => e.Id).ToHashSet() : null;

    record Hit(string Id, string Name, string Tab, string Version = "");
    IEnumerable<Hit> Hits() => G.Objects.Select(x => new Hit(x.Id, x.Name, "Model objects")).Concat(G.Connections.Select(x => new Hit(x.Id, x.Name, "Model connections"))).Concat(G.Diagrams.Select(x => new Hit(x.Id, x.Name, "Diagram"))).Concat(G.Flows.Select(x => new Hit(x.Id, x.Name, "Flow"))).Concat(Land.Drafts.SelectMany(d => d.Model.Diagrams.Select(v => new Hit(v.Id, v.Name + " · " + d.Name, "Diagram", d.Id)))).Where(h => h.Name.Contains(Search, StringComparison.OrdinalIgnoreCase));
    void OpenHit(Hit h)
    {
        SearchOpen = false;
        if (h.Version != "")
            Nav.NavigateTo(Url(h.Tab, h.Id, h.Version));
        else if (h.Tab is "Diagram" or "Flow")
            Go(h.Tab, h.Id);
        else
        {
            Nav.NavigateTo(Url(h.Tab, h.Id));
            Inspect(h.Id);
        }
    }

    record Act(string Code, string Label, bool Primary = true);
    IEnumerable<Act> TopActions()
    {
        if (!Editable)
            return[];
        Act[] actions = Section switch
        {
            "Overview" => [new("diagram", "Create diagram"), ..(Admin ? new[]
            {
                new Act("import", "Import model", false)
            }

            : [])],
            // Architects can preview interchange losses from the same catalog used to author diagrams.
            "Diagrams" => [new("diagram", "Create diagram"), new("diagram-from-source", "Import diagram source", false)],
            "Diagram" => [new("draft", "New draft", false), new("share", "Share", false), new("pin", "Pin / unpin", false), new("flow", "New flow")],
            "Flow" => [new("pin", "Pin / unpin", false), new("share", "Share", false)],
            "Model objects" => [new("object", "New object"), ..(Admin ? new[]
            {
                new Act("import", "Import model", false)
            }

            : [])],
            "Model connections" => [new("connection", "New connection")],
            "Flows" => [new("flow", "New flow")],
            "Technologies" => [new("taxonomy", "Add entry")],
            "Versions" when Admin => [new("snapshot", "Create version"), new("schedule", "Schedule", false)],
            "Drafts" => [new("draft", "New draft")],
            "Decision records" => [new("decision", "New decision")],
            "Ownership teams" when Admin => [new("team", "Create team")],
            _ => []
        };
        return S.Version == "latest" ? actions : actions.Where(a => a.Code is not ("draft" or "share"));
    }

    bool Mentioned(Discussion c) => new[]
    {
        c.Name
    }.Concat(c.Replies.Select(r => r.Text)).Any(t => t.Contains("@" + Me.Email, StringComparison.OrdinalIgnoreCase) || t.Contains("@" + Me.Name, StringComparison.OrdinalIgnoreCase));
    bool ShowComment(Discussion c) => CommentFilter switch
    {
        "Resolved" => c.Resolved,
        "My comments" => c.Author == Me.Id,
        "Mentions" => Mentioned(c),
        _ => !c.Resolved
    };
    string FormSubmit => FormAction switch
    {
        "remove-object" => "Delete from model",
        "detach-connection" => "Remove from diagram",
        "remove-flow" => "Delete flow",
        "remove-diagram-group" => "Remove group",
        "remove-connection" => "Delete connection",
        "merge" => "Merge changes",
        "import" => "Import model",
        "share" => "Create link",
        "invite" => "Create invitation",
        _ => "Save"
    };

    string RemovalImpact()
    {
        var name = G.Label(FormId);
        if (FormAction == "remove-flow")
        {
            var links = G.Flows.Sum(f=>f.Steps.Count(st=>st.Type=="Go to flow" && st.Ref==FormId));
            return $"Delete “{name}”, its steps and {links} linked steps in other flows.";
        }
        var views = G.Diagrams.Where(d=>d.Edges.Contains(FormId) && (FormAction!="detach-connection" || d.Id==FormValues.GetValueOrDefault("diagram"))).ToArray();
        var ids = views.Select(d=>d.Id).ToHashSet();
        var messages = G.Flows.Where(f=>ids.Contains(f.Diagram)).Sum(f=>f.Steps.Count(st=>st.Type=="Message" && st.Ref==FormId));
        var where = views.Length == 0 ? "the model" : string.Join(", ",views.Select(d=>d.Name));
        return $"Remove “{name}” from {where} and remove {messages} message steps in those views." +
            (FormAction=="detach-connection" ? " The connection stays in the model." : " This deletes the model connection.");
    }
    string Impact => FormAction is "remove-flow" or "remove-connection" or "detach-connection" ? RemovalImpact() : FormAction == "merge" && Land.Drafts.Any(x => x.Id == FormId) ? string.Join("; ", Diff(Land.Drafts.Find(FormId))) : FormId == "" ? "" : string.Join(", ", G.Objects.Where(o => G.Below(o.Id, FormId)).Select(o => o.Name).Concat(G.Diagrams.Where(d => d.Parent == FormId || d.Places.Any(p => G.Below(p.Object, FormId))).Select(d => d.Name)).Concat(G.Connections.Where(e => G.Below(e.From, FormId) || G.Below(e.To, FormId)).Select(e => e.Name)));

    static IEnumerable<string> Diff(Draft d)
    {
        IEnumerable<Item> All(Graph g) => g.Objects.Cast<Item>().Concat(g.Connections).Concat(g.Diagrams).Concat(g.DiagramGroups).Concat(g.Flows).Concat(g.Taxonomy).Concat(g.Domains).Concat(g.Decisions);
        var old = All(d.Base).ToDictionary(x => x.Id);
        var now = All(d.Model).ToDictionary(x => x.Id);
        foreach (var id in old.Keys.Union(now.Keys))
        {
            var a = old.GetValueOrDefault(id);
            var b = now.GetValueOrDefault(id);
            if (JsonSerializer.Serialize<object?>(a) != JsonSerializer.Serialize<object?>(b))
                yield return (a == null ? "Added " : b == null ? "Removed " : "Changed ") + (b ?? a)!.Name;
        }
    }

    void Open(string action, string title, Item? item = null, Dictionary<string, string>? pre = null, string? id = null)
    {
        if (action == "pin")
        {
            Run(action, ItemParam ?? "");
            return;
        }

        FormAction = action;
        FormTitle = title;
        FormId = id ?? item?.Id ?? "";
        FormKey = Data.Id();
        FormRevision = Draft?.Revision ?? Land.Revision;
        FormValues = [];
        if (item != null)
            foreach (var prop in JsonSerializer.SerializeToElement(item, item.GetType(), Data.Json).EnumerateObject())
            {
                var v = prop.Value;
                FormValues[prop.Name] = v.ValueKind == JsonValueKind.Array ? string.Join(',', v.EnumerateArray().Where(a => a.ValueKind == JsonValueKind.String).Select(a => a.GetString())) : v.ValueKind == JsonValueKind.True ? "true" : v.ValueKind == JsonValueKind.False ? "false" : v.ToString();
            }

        // Offer the same unambiguous default that a legacy context currently uses for publication.
        if (action == "diagram" && item is Diagram { Level: "Context", Focus: null } legacy)
        {
            var candidates = G.Objects.Where(o => o.Type == "System" && SystemBrief.DiagramsFor(G,o.Id).Any(d => d.Id == legacy.Id)).ToArray();
            if (candidates.Length == 1) FormValues["focus"] = candidates[0].Id;
        }
        if (action is "object" or "connection" && item == null && Draft != null)
            FormValues["status"] = "Future";
        if (Section == "Diagram" && Diagram != null)
        {
            if (item is not Element && item is not Edge) FormValues["diagram"] = Diagram.Id;
            if (action == "share")
            {
                FormValues["selection"] = Selection;
                FormValues["tags"] = FTag;
            }

            if (action == "object" && item == null)
            {
                FormValues["type"] = Diagram.Level switch
                {
                    "App" => "App",
                    "Component" => "Component",
                    _ => "System"
                };
                FormValues["parent"] = Diagram.Parent;
            }
        }

        if (EditingFlow is {} activeFlow && item is not Element && item is not Edge)
        {
            FormValues["flow"] = activeFlow.Id;
            if (item is not Flow) FormValues["diagram"] = activeFlow.Diagram;
        }

        if (action=="diagram" && item==null && Section=="Diagrams" && ActiveGroup is {} group) FormValues["groupId"]=group.Id;
        if (action == "share" && workspaceCanvas?.PinnedTags.Any()==true) FormValues["tags"]=string.Join(',',workspaceCanvas.PinnedTags);
        if (action == "share" && Playing != null)
            FormValues["step"] = PlayIndex.ToString();
        if (action == "schedule")
            FormValues["weekly"] = Flag(Land.Weekly);
        if (Domain != "" && item == null)
            FormValues["domain"] = Domain;
        if (pre != null)
            foreach (var kv in pre)
                FormValues[kv.Key] = kv.Value;
    }

    void CloseForm() => FormAction = "";
    async Task SaveForm(Command c)
    {
        if (c.Action == "invite" && c.Yes("deliver"))
            Data.Check(!string.IsNullOrEmpty(Config["SmtpHost"]) && Uri.TryCreate(Config["PublicUrl"], UriKind.Absolute, out _), "Configure the email relay and public URL first.");
        if (c.Action == "hook")
        {
            var url = c.Required("url");
            Data.Check(Uri.TryCreate(url, UriKind.Absolute, out var uri) && Data.Parts(Config["WebhookHosts"] ?? "").Contains(uri.DnsSafeHost, StringComparer.OrdinalIgnoreCase), "The deployment administrator must allow this webhook host.");
        }

        // Connect only after validating the administrator and repository in the storage layer.
        if (c.Action == "git-storage")
        {
            Store.Connect(S, c.Required("repository"), lifetime.Token);
            FormAction = "";
            Load();
            return;
        }
        var r = ExecuteEdit(c, FormRevision);
        if (c.Action == "batch-connections") SelectedConnections.Clear();
        FormAction = "";
        Load();
        Notice = r.Message;
        if (r.Secret != "")
        {
            Secret = r.Secret.StartsWith('/') ? Nav.ToAbsoluteUri(r.Secret).ToString() : r.Secret;
            SecretLabel = r.Message;
        }

        if (c.Action is "duplicate-objects" or "object" or "connection") Inspect(r.Id);
        if (c.Action is "object" or "duplicate-objects" && Section == "Model objects")
        {
            RevealParents(r.Id);
            SaveExpandedBranches();
        }
        if (c.Action == "diagram-group") SelectGroup(r.Id);
        if (c.Action == "remove-diagram-group") SelectGroup(null);
        if (c.Action is "diagram" or "duplicate-diagram" or "diagram-from-source")
            Go("Diagram", r.Id);
        if (c.Action == "duplicate-flow" || c.Action == "flow" && EditingFlow?.Id != r.Id)
            Go("Flow", r.Id);
        if (c.Action == "draft")
            Nav.NavigateTo(Section=="Diagram" && Diagram is {} source ? Url("Diagram",source.Id,r.Id) : Url("Overview",ver:r.Id));
        if (c.Action == "organization")
            SwitchOrg(r.Id);
        if (c.Action == "landscape")
            SwitchLand(r.Id);
        if (c.Action == "remove-flow" && Section == "Flow" && ItemParam == c.Id) Go("Flows");
        if (c.Action is "remove-object" or "remove-connection" or "detach-connection")
            Selection = "";
        await Task.CompletedTask;
    }

    void Safe(Action a)
    {
        try
        {
            a();
        }
        catch (Fault f)
        {
            Notice = f.Message;
        }
        catch (Exception error) when (Reliability.StorageFailure(error))
        {
            // Keep selection/history and require an explicit refresh; an uncertain mutation must not be replayed automatically.
            Notice = Reliability.EditorError(error, Logger);
        }
    }

    void Run(string action, string id = "", Dictionary<string, string>? fields = null) => Safe(() =>
    {
        var r = ExecuteEdit(new(action, fields ?? [], id));
        Load();
        Notice = r.Message;
    });
    string EmbedCode => $"<iframe src=\"{System.Net.WebUtility.HtmlEncode(Secret)}\" title=\"Architecture diagram\" width=\"100%\" height=\"600\"></iframe>";

    async Task CopyFlow(string format)
    {
        if (EditingFlow is {} flow)
            await JS.InvokeVoidAsync("atlas.copy", Exports.Sequence(G, flow, format));
    }

    async Task CopySecret() => await JS.InvokeVoidAsync("atlas.copy", Secret);
    string DownloadUrl(string fmt, string scope) => $"/download/{S.Org}/{S.Land}/{S.Version}/{fmt}?scope={Uri.EscapeDataString(scope)}&orientation={Orientation}&domain={Uri.EscapeDataString(Domain)}";
    async Task Generate(string[] ids)
    {
        try
        {
            AiText = await AiDescriptions.Generate(Config, Clients, Me, G, ids, InsightMode);
        }
        catch (Exception ex)
        {
            Notice = ex is Fault ? ex.Message : "AI provider unavailable.";
        }
    }

    public async ValueTask DisposeAsync()
    {
        disposed = true;
        // Outstanding remote operations should not continue after the editor has been disposed.
        lifetime.Cancel();
        lifetime.Dispose();
        Store.Changed -= Changed;
        Presence.Changed -= PresenceChanged;
        Presence.Leave(circuit);
        if (self != null)
        {
            try
            {
                await JS.InvokeVoidAsync("atlas.unkeys");
            }
            catch (JSDisconnectedException)
            {
            }

            self.Dispose();
        }
    }
}
