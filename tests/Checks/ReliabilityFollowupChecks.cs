using System.Text.Json;
using System.Text.Json.Nodes;
using System.Net;
using Microsoft.Extensions.Logging;
using ModelAtlas.Core;
using ModelAtlas.Web;
using Microsoft.Extensions.Logging.Abstractions;

internal static partial class ReliabilityChecks
{
    // Real Git objects/refs expose both the unchanged-session gap and the lost-publication-acknowledgement recovery gap.
    static void GitInvalidPublication(string directory, bool recovery, bool brokenReference)
    {
        var remote = Path.Combine(directory, "remote.git");
        _ = new GitTransport(remote);
        var config = Config(("GitRepositories", remote));
        var dataPath = Path.Combine(directory, "data");
        bool loseAcknowledgement = false;
        Repository Open() => new(dataPath, config, (source, target) => File.Move(source, target, true), path =>
            new AfterPushGit(new GitTransport(path), () => {
                if (!loseAcknowledgement) return;
                loseAcknowledgement = false;
                throw new IOException("Injected lost publication acknowledgement");
            }));
        var store = Open();
        try
        {
            var session = Setup(store);
            var otherUser = store.Register("Other organization", "other@example.test", "Test-password-123", "Other organization");
            var other = store.Read(db => new Session(otherUser, db.Organizations[1].Id, db.Organizations[1].Landscapes[0].Id));
            session = session with { Login = store.StartLogin(session.User) };
            store.Connect(session, remote);
            store.OpenGit(session.Org, session.Login, session.User);
            store.Synchronize();
            if (recovery)
            {
                store.Execute(session, new("object", new() { ["name"] = "Saved candidate" }, "customer"));
                store.Synchronize();
            }
            store.EndLogin(session.Login);
            if (recovery)
            {
                loseAcknowledgement = true;
                store.Synchronize();
                Check(store.Read(db => db.GitStores[session.Org].Branches.Single().Candidate) != "", "Recovery did not retain the published candidate");
            }
            var published = store.Read(db => db.GitStores[session.Org].Published);
            var originalBranch = Data.Copy(store.Read(db => db.GitStores[session.Org].Branches.Single()));
            var editor = new GitTransport(Path.Combine(directory, "external-editor"));
            var head = editor.Fetch(remote, "main")!;
            var good = editor.Read(head);
            var bad = new Dictionary<string, string>(good);
            var row = bad.Keys.Single(k => k.EndsWith("/objects/id-commerce.json", StringComparison.Ordinal));
            if (brokenReference)
            {
                var record = JsonNode.Parse(bad[row])!;
                record["parent"] = "missing-parent";
                bad[row] = record.ToJsonString(Data.Json);
            }
            else bad[row] = "null\n";
            var invalid = editor.Commit("refs/heads/edit", head, good, bad, "Invalid external record");
            editor.Push(remote, invalid, "main");

            // Rejection must preserve local authority and the branch, rather than misclassifying invalid main as a merge conflict.
            void AssertRejected()
            {
                store.Synchronize();
                store.Read(db => {
                    var binding = db.GitStores[session.Org];
                    var branch = binding.Branches.Single();
                    Check(binding.Published == published && branch.Head == originalBranch.Head && branch.Candidate == originalBranch.Candidate,
                        "Invalid publication advanced authority or discarded recovery state");
                    Check(branch.Error.Contains("Published Git records are invalid") && db.GitNotices.Count == 0, "Invalid data was not exposed as a retryable repository error");
                    // Check graph integrity independently of the organization's settings.
                    Rules.Validate(db.Organizations.Find(session.Org).Landscapes[0].Model);
                    return true;
                });
                store.Execute(other, new("object", new() { ["name"] = "Unrelated change" }, "customer"));
                var persisted = JsonSerializer.Deserialize<Database>(File.ReadAllText(Path.Combine(dataPath, "workspace.json")), Data.Json)!;
                Rules.Validate(persisted.Organizations.Find(session.Org).Landscapes[0].Model);
            }
            AssertRejected();
            store.Dispose();
            store = Open();
            AssertRejected();

            // Repair the remote as an ordinary descendant; the same durable branch must finish without user data loss.
            var repaired = editor.Commit("refs/heads/edit", invalid, bad, good, "Repair external record");
            editor.Push(remote, repaired, "main");
            store.Synchronize();
            Check(store.Read(db => db.GitStores[session.Org].Published == repaired && db.GitStores[session.Org].Branches.Count == 0), "Repaired publication did not resume");
            Check(store.Read(db => db.Organizations.Find(session.Org).Landscapes[0].Model.Objects.Find("customer").Name) ==
                (recovery ? "Saved candidate" : "Customer"), "Recovery lost the session's published changes");
        }
        finally { store.Dispose(); }
    }

    // A malformed schema must leave both imported records and manually authored dependent content untouched.
    static void ImportCollectionShapes(string directory)
    {
        using var store = new Repository(directory);
        var session = Setup(store) with { CredentialId = "review-key" };
        store.Write(db => { db.Organizations[0].Keys.Add(new Credential { Id = "review-key", Write = true }); return true; });
        const string payload = """
            {"namespace":"review","tagGroups":[{"id":"group","name":"Review group"}],"tags":[{"id":"tag","name":"Review tag","groupId":"group"}],
             "modelObjects":[{"id":"a","name":"Imported","type":"system","tagIds":["tag"],"technologyIds":["runtime"]}],"modelConnections":[]}
            """;
        store.Execute(session, new("import", new() { ["payload"] = payload }));
        var parent = store.Read(db => Repository.Resolve(db, session).Graph.Objects.Single(o => o.Name == "Imported").Id);
        store.Execute(session, new("object", new() { ["name"] = "Manual child", ["type"] = "App", ["parent"] = parent }));
        store.Execute(session, new("diagram", new() { ["name"] = "Manual view", ["parent"] = parent, ["level"] = "App" }));
        string GraphJson() => store.Read(db => JsonSerializer.Serialize(Repository.Resolve(db, session).Graph, Data.Json));
        var before = GraphJson();
        var malformed = new List<string>();
        foreach (var collection in new[] { "modelObjects", "modelConnections", "tags", "tagGroups" })
            foreach (var value in new[] { "{}", "1", "null", "[null]", "[1]" })
            {
                var root = JsonNode.Parse(payload)!;
                root[collection] = JsonNode.Parse(value);
                malformed.Add(root.ToJsonString());
            }
        foreach (var field in new[] { "tagIds", "technologyIds", "groupIds" })
            foreach (var value in new[] { "{}", "1", "null", "[null]", "[1]", "[{}]" })
            {
                var root = JsonNode.Parse(payload)!;
                root["modelObjects"]![0]![field] = JsonNode.Parse(value);
                malformed.Add(root.ToJsonString());
            }
        foreach (var invalid in malformed)
            foreach (var prune in new[] { false, true })
            {
                try { store.Execute(session, new("import", new() { ["payload"] = invalid, ["prune"] = prune.ToString() })); throw new InvalidOperationException("Malformed import succeeded"); }
                catch (Fault error) when (error.Code == 400) { }
                Check(GraphJson() == before, "Malformed import changed imported or dependent authored content");
                var copy = store.Read(db => Data.Copy(Repository.Resolve(db, session).Graph));
                try { ImportFile.Apply(copy, invalid, prune); throw new InvalidOperationException("Malformed direct import succeeded"); }
                catch (Fault error) when (error.Code == 400) { }
                Check(JsonSerializer.Serialize(copy, Data.Json) == before, "Schema validation occurred after graph mutation");
            }
        using var jobs = new ImportJobs(store, NullLogger<ImportJobs>.Instance);
        var badJob = jobs.Enqueue(session, new("import", new() { ["payload"] = malformed[0], ["prune"] = "true" }));
        var goodJob = jobs.Enqueue(session, new("import", new() { ["payload"] = "{\"modelObjects\":[]}" }));
        jobs.ProcessNext(CancellationToken.None);
        jobs.ProcessNext(CancellationToken.None);
        Check(jobs.Get(session, badJob.Id) is { Status: "failed", Input: null } && jobs.Get(session, goodJob.Id).Status == "completed",
            "Malformed pruning blocked the next queued import");
        Check(GraphJson() == before, "Rejected queued import changed the graph");
        // Explicit empty arrays remain a supported destructive instruction when the caller deliberately requests pruning.
        // Remove the authored child first: otherwise normal reference validation correctly rejects deletion of its parent.
        var child = store.Read(db => Repository.Resolve(db, session).Graph.Objects.Single(o => o.Name == "Manual child").Id);
        store.Execute(session, new("remove-object", new() { ["confirm"] = "true" }, child));
        store.Execute(session, new("import", new() { ["payload"] = "{\"namespace\":\"review\",\"modelObjects\":[]}", ["prune"] = "true" }));
        Check(!store.Read(db => Repository.Resolve(db, session).Graph.Objects.Any(o => o.Id == parent || o.Name == "Manual child")), "Explicit empty pruning no longer deletes intended records");
    }

    // Treat receiver metadata as bounded scheduling input; an invalid/oversized value cannot roll back attempt accounting.
    static async Task WebhookRetryMetadata(string directory)
    {
        var headers = new[] { "2147483647", "172800", "120", "-1", "not-a-date", "999999999999999999999999999999999999",
            DateTimeOffset.UtcNow.AddDays(-1).ToString("R"), DateTimeOffset.UtcNow.AddMinutes(2).ToString("R"), "315537897600", DateTimeOffset.MaxValue.ToString("R") };
        for (int i = 0; i < headers.Length; i++)
        {
            var path = Path.Combine(directory, "case-" + i);
            DateTimeOffset next;
            using (var store = new Repository(path))
            {
                Setup(store);
                QueueHooks(store, ("slow", "https://slow.test/hook"), ("good", "https://good.test/hook"));
                var handler = new HttpProbe((request, _) => {
                    var response = new HttpResponseMessage(request.RequestUri!.Host == "good.test" ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable);
                    // Absolute dates are supported up to MaxValue; preserve full precision to exercise overflow at the later commit time.
                    // Oversized numeric wire values are instead rejected by .NET's parser and must fall back to ordinary backoff.
                    if (i == 9) response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(DateTimeOffset.MaxValue);
                    else response.Headers.TryAddWithoutValidation("Retry-After", headers[i]);
                    return Task.FromResult(response);
                });
                var worker = Dispatcher(store, handler);
                var started = DateTimeOffset.UtcNow;
                await worker.Tick(CancellationToken.None);
                var job = store.Read(db => db.Organizations[0].Deliveries.Single());
                next = job.Next;
                Check(job.Id == "slow" && job.Attempts == 1 && job.Status == "Pending" && job.Failure == "HTTP 503", "Retry metadata lost durable failure accounting");
                Check(job.Next > started && job.Next <= job.Created + Maintenance.RetryHorizon, "Retry metadata escaped its horizon");
                if (i <= 1 || i == 9) Check(job.Next == job.Created + Maintenance.RetryHorizon, "Long delay was not capped to the remaining horizon");
                if (i == 2 || i == 7) Check(job.Next > started.AddSeconds(115) && job.Next < started.AddSeconds(125), "Normal Retry-After scheduling changed");
                Check(handler.Requests.Count == 2 && handler.Hosts.Contains("good.test"), "Receiver metadata blocked a healthy delivery");
                await worker.Tick(CancellationToken.None);
                Check(handler.Requests.Count == 2, "Receiver was retried before its bounded due time");
            }
            using (var restarted = new Repository(path))
            {
                Check(restarted.Read(db => db.Organizations[0].Deliveries.Single().Next) == next, "Restart lost bounded retry scheduling");
                restarted.Write(db => { db.Organizations[0].Deliveries.Single().Created = DateTimeOffset.UtcNow.AddDays(-2); return true; });
                var handler = new HttpProbe((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
                await Dispatcher(restarted, handler).Tick(CancellationToken.None);
                Check(restarted.Read(db => db.Organizations[0].Deliveries.Single().Status) == "Exhausted" && handler.Requests.Count == 0, "Bounded retry did not transition to visible exhaustion");
            }
        }
    }

    // Observer and logger failures happen after persistence; they must never change a successful mutation's outcome.
    static void NotificationIsolation(string directory)
    {
        var remote = Path.Combine(directory, "remote.git");
        var logger = new NotificationLogger();
        using var store = new Repository(directory, Config(("GitRepositories", remote)),
            (source, target) => File.Move(source, target, true), _ => new BlockingGit(), logger);
        var session = Setup(store);
        int notifications = 0;
        store.Changed += () => throw new IOException("secret-subscriber-detail");
        store.Changed += () => notifications++;
        var result = store.Execute(session, new("object", new() { ["name"] = "Exactly once" }));
        Check(store.Read(db => Repository.Resolve(db, session).Graph.Objects.Count(o => o.Id == result.Id)) == 1 && notifications == 1,
            "Subscriber failure changed a committed result or skipped a healthy subscriber");
        var persisted = JsonSerializer.Deserialize<Database>(File.ReadAllText(Path.Combine(directory, "workspace.json")), Data.Json)!;
        Check(persisted.Organizations[0].Landscapes[0].Model.Objects.Count(o => o.Id == result.Id) == 1, "Notification test did not verify durable state");
        logger.Throw = true;
        store.Execute(session, new("object", new() { ["name"] = "Logger unavailable" }));
        Check(notifications == 2, "A failing diagnostic provider escaped after commit");
        logger.Throw = false;
        session = session with { Login = store.StartLogin(session.User) };
        store.Connect(session, remote);
        store.OpenGit(session.Org, session.Login, session.User);
        store.Synchronize();
        store.EndLogin(session.Login);
        store.Synchronize();
        store.Disconnect(session with { Login = store.StartLogin(session.User) });
        foreach (var operation in new[] { "write", "Git connect", "Git synchronization", "Git disconnect" })
            Check(logger.Messages.Any(m => m.Contains(operation) && m.Contains("IOException")), "Missing notification diagnostics for " + operation);
        Check(logger.Messages.All(m => !m.Contains("secret-subscriber-detail")) && !logger.ReceivedException,
            "Notification diagnostics exposed subscriber secrets");
    }

    // Use real Git publication for monitoring tests so branch ownership and transfer cannot be faked by fixture behavior.
    static (Repository Store, Session Session, GitTransport Editor, string Remote) WatchStore(string directory)
    {
        var remote = Path.Combine(directory, "remote.git");
        _ = new GitTransport(remote);
        var store = new Repository(Path.Combine(directory, "data"), Config(("GitRepositories", remote)));
        var session = Setup(store);
        store.Execute(session, new("object", new() { ["name"] = "Customer", ["link"] = "https://github.com/example/published" }, "customer"));
        session = session with { Login = store.StartLogin(session.User) };
        store.Connect(session, remote);
        store.OpenGit(session.Org, session.Login, session.User);
        return (store, session, new GitTransport(Path.Combine(directory, "external-editor")), remote);
    }

    static Dictionary<string, SourceWatch>? WatchDictionary(Database db, Session session) =>
        db.Organizations.Find(session.Org).Landscapes.FirstOrDefault(l => l.Id == session.Land)?.SourceWatches ??
        db.GitStores.GetValueOrDefault(session.Org)?.PrivateLandscapes.GetValueOrDefault(session.Land)?.Watches;
    static SourceWatch? WatchState(Repository store, Session session, string id) => store.Read(db => WatchDictionary(db, session)?.GetValueOrDefault(id));
    static void WatchDue(Repository store, Session session, string id) => store.Write(db => {
        var watches = WatchDictionary(db, session)!;
        watches[id] = watches[id] with { Next = DateTimeOffset.MinValue };
        return true;
    });
    static RepositoryLinks WatchWorker(Repository store, SourceProbe probe) => new(store, new ClientFactory(probe), NullLogger<RepositoryLinks>.Instance);

    static async Task WatchPrivatePublication(string directory)
    {
        var fixture = WatchStore(directory);
        var store = fixture.Store;
        try
        {
            var session = fixture.Session;
            var probe = new SourceProbe();
            using var worker = WatchWorker(store, probe);
            var item = store.Execute(session, new("object", new() { ["name"] = "Private object", ["link"] = "https://github.com/example/private" })).Id;
            worker.Monitor(session, item, true);
            store.Execute(session, new("object", new() { ["name"] = "Customer", ["link"] = "https://github.com/example/branch" }, "customer"));
            worker.Monitor(session, "customer", true);
            var landscape = store.Execute(session, new("landscape", new() { ["name"] = "Private landscape" })).Id;
            var privateSession = session with { Land = landscape };
            var privateItem = store.Execute(privateSession, new("object", new() { ["name"] = "Private landscape object", ["link"] = "https://github.com/example/branch-landscape" })).Id;
            worker.Monitor(privateSession, privateItem, true);
            var active = store.Read(db => db.Logins[session.Login].Active);
            await worker.CheckDue(CancellationToken.None);
            foreach (var repo in new[] { "private", "branch", "branch-landscape" })
                Check(probe.Requests.Contains("https://api.github.com/repos/example/" + repo), "Monitoring ignored a branch link or private landscape: " + repo);
            Check(!probe.Requests.Contains("https://api.github.com/repos/example/published") && store.Read(db => db.Logins[session.Login].Active) == active,
                "Monitoring checked stale published links or renewed the user login");
            Check(WatchState(store, session, item) is { Branch.Length: > 0 } && WatchState(store, privateSession, privateItem)?.Next > DateTimeOffset.UtcNow,
                "Monitoring lost private watch ownership or scheduling");
            foreach (var (target, id) in new[] { (session, item), (session, "customer"), (privateSession, privateItem) }) WatchDue(store, target, id);
            store.EndLogin(session.Login);
            int before = probe.Requests.Count;
            await worker.CheckDue(CancellationToken.None);
            Check(probe.Requests.Count == before && WatchState(store, session, item)?.Next > DateTimeOffset.UtcNow,
                "Closing branch monitoring was deleted or ran before publication");
            store.Synchronize();
            store.Synchronize();
            Check(store.Read(db => db.GitStores[session.Org].Branches.Count) == 0, "Watch test did not publish its branch");
            foreach (var (target, id) in new[] { (session, item), (session, "customer"), (privateSession, privateItem) }) WatchDue(store, target, id);
            await worker.CheckDue(CancellationToken.None);
            Check(WatchState(store, session, item)?.Branch == "" && WatchState(store, privateSession, privateItem)?.Branch == "",
                "Published watches did not transfer to published state");
            store.Dispose();
            store = new Repository(Path.Combine(directory, "data"), Config(("GitRepositories", fixture.Remote)));
            Check(WatchState(store, session, item) is { Branch: "" } && WatchState(store, session, item)?.Next > DateTimeOffset.UtcNow,
                "Restart lost published watch ownership/scheduling");
        }
        finally { store.Dispose(); }
    }

    static async Task WatchConflictRecovery(string directory)
    {
        var fixture = WatchStore(directory);
        var store = fixture.Store;
        try
        {
            var session = fixture.Session;
            var probe = new SourceProbe();
            using (var worker = WatchWorker(store, probe))
            {
                var item = store.Execute(session, new("object", new() { ["name"] = "Conflict object", ["link"] = "https://github.com/example/conflict" })).Id;
                worker.Monitor(session, item, true);
                store.Execute(session, new("object", new() { ["name"] = "Local customer" }, "customer"));
                store.Synchronize();
                var branch = store.Read(db => Data.Copy(db.GitStores[session.Org].Branches.Single()));
                var head = fixture.Editor.Fetch(fixture.Remote, "main")!;
                var files = fixture.Editor.Read(head);
                var external = new Dictionary<string, string>(files);
                var row = files.Keys.Single(k => k.EndsWith("/objects/id-customer.json", StringComparison.Ordinal));
                var record = JsonNode.Parse(external[row])!;
                record["name"] = "Remote customer";
                external[row] = record.ToJsonString(Data.Json);
                var externalHead = fixture.Editor.Commit("refs/heads/edit", head, files, external, "Conflicting external edit");
                fixture.Editor.Push(fixture.Remote, externalHead, "main");
                store.EndLogin(session.Login);
                await worker.CheckDue(CancellationToken.None);
                Check(WatchState(store, session, item) != null && probe.Requests.Count == 0, "Closing unpublished watch was discarded");
                store.Synchronize();
                Check(store.GitConflicts(session.User).Any(n => n.Branch == branch.Name), "Expected real Git conflict was not recorded");
                store.Dispose();
                store = new Repository(Path.Combine(directory, "data"), Config(("GitRepositories", fixture.Remote)));
                using var restartedWorker = WatchWorker(store, probe);
                WatchDue(store, session, item);
                await restartedWorker.CheckDue(CancellationToken.None);
                Check(WatchState(store, session, item)?.Branch == branch.Name && probe.Requests.Count == 0, "Conflict/restart silently abandoned a watch");

                // Simulate ordinary manual resolution on the preserved remote branch, then refresh published state with a new login.
                var resolved = new Dictionary<string, string>(branch.Files) { [row] = external[row] };
                var resolvedHead = fixture.Editor.Commit("refs/heads/edit", externalHead, external, resolved, "Resolve preserved branch");
                fixture.Editor.Push(fixture.Remote, resolvedHead, "main");
                var next = session with { Login = store.StartLogin(session.User) };
                store.OpenGit(next.Org, next.Login, next.User);
                WatchDue(store, next, item);
                await restartedWorker.CheckDue(CancellationToken.None);
                Check(WatchState(store, next, item)?.Branch == "" && probe.Requests.Contains("https://api.github.com/repos/example/conflict"),
                    "Manually published watch did not recover");
            }
        }
        finally { store.Dispose(); }
    }

    static async Task WatchDeletionRevocation(string directory)
    {
        var fixture = WatchStore(directory);
        using var store = fixture.Store;
        var session = fixture.Session;
        var probe = new SourceProbe();
        using var worker = WatchWorker(store, probe);
        var item = store.Execute(session, new("object", new() { ["name"] = "Deleted private object", ["link"] = "https://github.com/example/deleted" })).Id;
        worker.Monitor(session, item, true);
        store.Execute(session, new("remove-object", new() { ["confirm"] = "true" }, item));
        await worker.CheckDue(CancellationToken.None);
        Check(WatchState(store, session, item) == null && probe.Requests.Count == 0, "Confirmed deletion retained or contacted a stale private watch");

        // Legacy records have no branch field and must continue checking published resources after an upgrade.
        var legacy = JsonSerializer.Deserialize<SourceWatch>(JsonSerializer.Serialize(new { user = session.User, next = DateTimeOffset.MinValue }), Data.Json)!;
        store.Write(db => { WatchDictionary(db, session)!["customer"] = legacy; return true; });
        await worker.CheckDue(CancellationToken.None);
        Check(WatchState(store, session, "customer")?.Branch == "" && probe.Requests.Contains("https://api.github.com/repos/example/published"), "Legacy published watch stopped working");
        var other = store.Register("Monitored member", "watcher@example.test", "Test-password-123", "Other workspace");
        store.Write(db => { db.Organizations.Find(session.Org).Seats.Add(new Seat { User = other, Role = "Editor" }); return true; });
        var member = session with { User = other, Login = store.StartLogin(other) };
        store.OpenGit(member.Org, member.Login, member.User);
        worker.Monitor(member, "customer", true);
        store.Write(db => { db.Organizations.Find(session.Org).Seats.RemoveAll(s => s.User == other); return true; });
        int requests = probe.Requests.Count;
        await worker.CheckDue(CancellationToken.None);
        Check(WatchState(store, session, "customer") == null && probe.Requests.Count == requests, "Revoked membership retained or contacted its watch");

        // A watch for an object removed before logout is cleaned up once the branch publishes its confirmed absence.
        var abandoned = store.Execute(session, new("object", new() { ["name"] = "Abandoned private object", ["link"] = "https://github.com/example/abandoned" })).Id;
        worker.Monitor(session, abandoned, true);
        store.Execute(session, new("remove-object", new() { ["confirm"] = "true" }, abandoned));
        store.EndLogin(session.Login);
        store.Synchronize(); store.Synchronize();
        WatchDue(store, session, abandoned);
        await worker.CheckDue(CancellationToken.None);
        Check(WatchState(store, session, abandoned) == null, "Published deletion retained an abandoned private watch");
    }

    // Source probes deliberately avoid webhook headers and return immediately; tests never contact GitHub.
    sealed class SourceProbe : HttpMessageHandler
    {
        internal List<string> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests.Add(request.RequestUri!.AbsoluteUri);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    sealed class NotificationLogger : ILogger<Repository>
    {
        internal List<string> Messages { get; } = [];
        internal bool Throw, ReceivedException;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ReceivedException |= exception != null;
            Messages.Add(formatter(state, exception));
            if (Throw) throw new IOException("Injected diagnostic sink outage");
        }
    }
}
