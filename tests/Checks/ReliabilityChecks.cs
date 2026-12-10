using System.Net;
using System.Net.Mail;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using ModelAtlas.Core;
using ModelAtlas.Web;

// Keep follow-up regression cases in a separate partial file while sharing the existing production test boundaries.
internal static partial class ReliabilityChecks
{
    // Run production failure paths in disposable stores; no live application data or network services are involved.
    internal static async Task<bool> Run(string scenario)
    {
        var directory = Path.Combine(Path.GetTempPath(), "atlas-reliability-" + Data.Id());
        Directory.CreateDirectory(directory);
        try
        {
            switch (scenario)
            {
                case "import-commit": await ImportRecovery(directory, false); break;
                case "import-rejection": await ImportRecovery(directory, true); break;
                case "import-malformed": ImportMalformed(directory); break;
                case "import-depth": await ImportDepth(directory, false); break;
                case "import-depth-rejection-write": await ImportDepth(directory, true); break;
                // Cover both P1 data-integrity failures before the follow-up transient/UI cases.
                case "import-collection-shapes": ImportCollectionShapes(directory); break;
                case "git-invalid-close-null": GitInvalidPublication(directory, false, false); break;
                case "git-invalid-close-reference": GitInvalidPublication(directory, false, true); break;
                case "git-invalid-recovery-null": GitInvalidPublication(directory, true, false); break;
                case "git-invalid-recovery-reference": GitInvalidPublication(directory, true, true); break;
                // Follow-up transient and monitoring regressions exercise durable recovery, not just helper outputs.
                case "webhook-retry-metadata": await WebhookRetryMetadata(directory); break;
                case "notification-isolation": NotificationIsolation(directory); break;
                case "watch-private-publication": await WatchPrivatePublication(directory); break;
                case "watch-conflict-recovery": await WatchConflictRecovery(directory); break;
                case "watch-deletion-revocation": await WatchDeletionRevocation(directory); break;
                case "git-connect": await GitIsolation(directory, false); break;
                case "git-disconnect": await GitIsolation(directory, true); break;
                case "git-stale": await GitIsolation(directory, false, true); break;
                case "git-disconnect-stale": await GitIsolation(directory, true, true); break;
                case "git-cancel": await GitCancellation(directory); break;
                case "git-notification": await GitNotification(directory); break;
                case "git-init-stale": GitInitializationRecovery(directory, "stale"); break;
                case "git-init-restart": GitInitializationRecovery(directory, "restart"); break;
                case "git-init-ack": GitInitializationRecovery(directory, "ack"); break;
                case "git-init-external": GitInitializationRecovery(directory, "external"); break;
                case "git-init-journal-write": GitInitializationRecovery(directory, "journal"); break;
                case "git-init-real-restart": GitInitializationRealRestart(directory); break;
                case "webhook-timeout": await WebhookTimeout(directory, false); break;
                case "webhook-cancel": await WebhookTimeout(directory, true); break;
                case "webhook-blocked": await WebhookBlocked(directory); break;
                case "webhook-replay": await WebhookReplay(directory); break;
                case "mail-permanent": await MailPermanent(directory); break;
                case "mail-restart": await MailRestart(directory); break;
                case "mail-cancel": await MailCancellation(directory); break;
                case "editor-storage": await EditorRecoveryChecks.Run(directory, false); break;
                case "editor-boundary": await EditorRecoveryChecks.Run(directory, true); break;
                case "delivery-paging": await EditorRecoveryChecks.Run(directory, false, true); break;
                default: throw new InvalidOperationException("Unknown reliability scenario: " + scenario);
            }
            return true;
        }
        finally
        {
            // Git marks object files read-only on Windows. Clear that bit only inside this verified disposable test root.
            var resolved = Path.GetFullPath(directory);
            Check(string.Equals(Path.GetDirectoryName(resolved), Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())), StringComparison.OrdinalIgnoreCase) &&
                Path.GetFileName(resolved).StartsWith("atlas-reliability-", StringComparison.Ordinal), "Refusing cleanup outside the test directory");
            foreach (var file in Directory.EnumerateFiles(resolved, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
            Directory.Delete(resolved, true);
        }
    }

    static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    static async Task Until(Func<bool> condition)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        while (!condition()) await Task.Delay(20, limit.Token);
    }
    static IConfiguration Config(params (string Key, string Value)[] values) => new ConfigurationBuilder()
        .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))).Build();
    static Session Setup(Repository store)
    {
        var user = store.Register("Reliability test", "author@example.test", "Test-password-123", "Reliability org");
        return store.Read(db => new Session(user, db.Organizations[0].Id, db.Organizations[0].Landscapes[0].Id));
    }

    static async Task ImportRecovery(string directory, bool invalid)
    {
        int unavailable = 0, failedReplacements = 0;
        using var store = new Repository(directory, null, (source, target) =>
        {
            if (Volatile.Read(ref unavailable) != 0)
            {
                Interlocked.Increment(ref failedReplacements);
                throw new IOException("Injected storage outage");
            }
            File.Move(source, target, true);
        });
        var session = Setup(store) with { CredentialId = "key" };
        store.Write(db => { db.Organizations[0].Keys.Add(new Credential { Id = "key", Write = true }); return true; });
        using var worker = new ImportJobs(store, NullLogger<ImportJobs>.Instance);
        var job = worker.Enqueue(session, new Command("import", new() { ["payload"] = invalid ? "{}" : "{\"modelObjects\":[]}" }));
        // Fail either the model commit or the rejection-state commit, then recover the same worker instance.
        Volatile.Write(ref unavailable, 1);
        await worker.StartAsync(CancellationToken.None);
        try
        {
            await Until(() => Volatile.Read(ref failedReplacements) > 0);
            Check(worker.ExecuteTask is { IsCompleted: false }, "A storage outage stopped the import worker");
            Check(worker.Get(session, job.Id) is { Status: "queued", Input: not null }, "A retryable failure discarded the import payload");
            Volatile.Write(ref unavailable, 0);
            await Until(() => worker.Get(session, job.Id).Status == (invalid ? "failed" : "completed"));
            var good = worker.Enqueue(session, new Command("import", new() { ["payload"] = "{\"modelObjects\":[]}" }));
            await Until(() => worker.Get(session, good.Id).Status == "completed");
            Check(worker.ExecuteTask is { IsCompleted: false }, "Import worker did not survive recovery");
        }
        finally { await worker.StopAsync(CancellationToken.None); }
        Check(worker.ExecuteTask is { IsFaulted: false }, "Shutdown faulted the import worker");
    }

    static void ImportMalformed(string directory)
    {
        using var store = new Repository(directory);
        var session = Setup(store) with { CredentialId = "key" };
        store.Write(db => { db.Organizations[0].Keys.Add(new Credential { Id = "key", Write = true }); return true; });
        using var worker = new ImportJobs(store, NullLogger<ImportJobs>.Instance);
        // Invalid YAML roots, null references and duplicate domain IDs must not masquerade as retryable outages.
        foreach (var payload in new[] { "null", "", "[]",
            "{\"modelObjects\":[{\"id\":\"a\",\"name\":\"A\",\"type\":\"system\",\"tagIds\":[null]}]}",
            "{\"modelObjects\":[{\"id\":\"a\",\"type\":\"domain\"},{\"id\":\"a\",\"type\":\"domain\"}]}" })
        {
            var job = worker.Enqueue(session, new Command("import", new() { ["payload"] = payload }));
            worker.ProcessNext(CancellationToken.None);
            Check(worker.Get(session, job.Id) is { Status: "failed", Input: null }, "Malformed import entered infrastructure retry");
        }
        var good = worker.Enqueue(session, new Command("import", new() { ["payload"] = "{\"modelObjects\":[]}" }));
        worker.ProcessNext(CancellationToken.None);
        Check(worker.Get(session, good.Id).Status == "completed", "Malformed input blocked subsequent work");
    }

    static async Task GitIsolation(string directory, bool disconnect, bool stale = false)
    {
        var remote = Path.Combine(directory, "remote.git");
        var transport = new BlockingGit();
        using var store = new Repository(directory, Config(("GitRepositories", remote)),
            (source, target) => File.Move(source, target, true), _ => transport);
        var session = Setup(store);
        session = session with { Login = store.StartLogin(session.User) };
        if (disconnect)
        {
            store.Connect(session, remote);
            store.OpenGit(session.Org, session.Login, session.User);
            // Disconnect requires its unchanged session branch to have finished the initial push.
            store.Write(db => { foreach (var b in db.GitStores[session.Org].Branches) b.Pushed = b.Head; return true; });
        }
        transport.Block = true;
        var operation = Task.Run(() => { if (disconnect) store.Disconnect(session); else store.Connect(session, remote); });
        try
        {
            Check(transport.Entered.Wait(TimeSpan.FromSeconds(3)), "Git fetch was not reached");
            // These operations need the singleton repository lock and must finish while organization A's fetch waits.
            await Task.Run(() =>
            {
                store.Read(db => db.Users.Count);
                store.Register("Other organization", "other@example.test", "Test-password-123", "Other");
                store.Login("other@example.test", "Test-password-123");
                if (stale) store.Execute(session, new Command("object", new() { ["name"] = "Concurrent change" }, "customer"));
            }).WaitAsync(TimeSpan.FromSeconds(3));
        }
        finally { transport.Release.Set(); }
        if (stale)
        {
            try { await operation; throw new InvalidOperationException("Stale Git operation succeeded"); }
            catch (Fault error) when (error.Code == 409) { }
            Check(store.ReadSession(session, db => Repository.Resolve(db, session).Graph.Objects.Find("customer").Name) == "Concurrent change",
                "A stale Git operation overwrote the editor's concurrent change");
        }
        else await operation;
    }

    static async Task ImportDepth(string directory, bool failRejectionWrite)
    {
        int unavailable = 0, failedReplacements = 0;
        using var store = new Repository(directory, null, (source, target) =>
        {
            if (Volatile.Read(ref unavailable) != 0)
            {
                Interlocked.Increment(ref failedReplacements);
                throw new IOException("Injected rejection-state storage outage");
            }
            File.Move(source, target, true);
        });
        var session = Setup(store) with { CredentialId = "key" };
        store.Write(db => { db.Organizations[0].Keys.Add(new Credential { Id = "key", Write = true }); return true; });
        // This document parses within JSON's depth limit but cannot be serialized after adding the database/model wrappers.
        var metadata = "\"leaf\"";
        for (int i = 0; i < 56; i++) metadata = "{\"child\":" + metadata + "}";
        var payload = "{\"modelObjects\":[{\"id\":\"deep\",\"name\":\"Deep object\",\"type\":\"system\",\"extra\":" + metadata + "}]}";
        using var parsed = JsonDocument.Parse(payload);
        using var worker = new ImportJobs(store, NullLogger<ImportJobs>.Instance);
        var bad = worker.Enqueue(session, new Command("import", new() { ["payload"] = payload }));
        var good = worker.Enqueue(session, new Command("import", new() { ["payload"] = "{\"modelObjects\":[{\"id\":\"good\",\"name\":\"After deep import\",\"type\":\"system\"}]}" }));
        Volatile.Write(ref unavailable, failRejectionWrite ? 1 : 0);
        await worker.StartAsync(CancellationToken.None);
        try
        {
            if (failRejectionWrite)
            {
                await Until(() => Volatile.Read(ref failedReplacements) > 0);
                Check(worker.Get(session, bad.Id) is { Status: "queued", Input: not null }, "Failed rejection write discarded the durable job");
                Check(worker.ExecuteTask is { IsCompleted: false }, "Rejection persistence faulted the worker");
                Volatile.Write(ref unavailable, 0);
            }
            await Until(() => worker.Get(session, good.Id).Status == "completed");
            Check(worker.Get(session, bad.Id) is { Status: "failed", Input: null, Error: not null }, "Deep import remained a poison job");
            Check(store.Read(db => db.Organizations[0].Landscapes[0].Model.Objects.Any(o => o.Name == "After deep import")), "A later valid import did not commit");
            Check(!store.Read(db => db.Organizations[0].Landscapes[0].Model.Objects.Any(o => o.Name == "Deep object")), "Rejected import partially changed the model");
        }
        finally { await worker.StopAsync(CancellationToken.None); }
    }

    static void GitInitializationRecovery(string directory, string failure)
    {
        var remote = Path.Combine(directory, "remote.git");
        var config = Config(("GitRepositories", remote));
        var git = new InitializationGit();
        int failReplacement = 0;
        Repository Open() => new(directory, config, (source, target) =>
        {
            if (Interlocked.Exchange(ref failReplacement, 0) != 0) throw new IOException("Injected initialization storage outage");
            File.Move(source, target, true);
        }, _ => git);
        var store = Open();
        try
        {
            var session = Setup(store);
            session = session with { Login = store.StartLogin(session.User) };
            // Reproduce the exact post-push window: an edit, failed local commit, or lost acknowledgement follows publication.
            git.AfterPush = failure switch
            {
                "restart" => () => Volatile.Write(ref failReplacement, 1),
                "ack" => () => throw new Fault("Injected lost push acknowledgement", 503),
                _ => () => store.Execute(session, new Command("object", new() { ["name"] = "Saved during push" }, "customer"))
            };
            if (failure == "journal") Volatile.Write(ref failReplacement, 1);
            try { store.Connect(session, remote); throw new InvalidOperationException("Injected initialization failure was ignored"); }
            catch (IOException) when (failure is "restart" or "journal") { }
            catch (Fault error) when (error.Code == (failure == "ack" ? 503 : 409)) { }
            Check(store.Read(db => db.GitStores.Count) == 0, "Failed initialization installed a binding");
            if (failure == "journal")
            {
                Check(git.Published == null, "Initialization pushed before its journal was durable");
                git.AfterPush = null;
            }
            else Check(store.Read(db => db.GitInitializations.Count) == 1, "Initialization recovery state was lost");

            // Reopen the persisted database with the same durable Git cache/remote, then save more unconnected local edits.
            store.Dispose();
            store = Open();
            store.Execute(session, new Command("object", new() { ["name"] = "Saved before retry" }, "customer"));
            if (failure == "external")
            {
                git.PublishExternal();
                var published = git.Published;
                try { store.Connect(session, remote); throw new InvalidOperationException("External publication was overwritten"); }
                catch (Fault error) when (error.Code == 409) { }
                Check(git.Published == published && store.Read(db => db.GitStores.Count) == 0, "External conflict changed storage authority");
            }
            else
            {
                store.Connect(session, remote);
                Check(store.Read(db => db.GitInitializations.Count) == 0, "Successful initialization left a pending journal");
                var publishedOrg = new Organization { Id = session.Org };
                GitRecords.Restore(publishedOrg, git.Read(git.Published!), 0, true);
                Check(publishedOrg.Landscapes[0].Model.Objects.Find("customer").Name == "Saved before retry", "Retry did not publish intervening local edits");
            }
            Check(store.Read(db => db.Organizations[0].Landscapes[0].Model.Objects.Find("customer").Name) == "Saved before retry", "Retry overwrote a saved local edit");
        }
        finally { store.Dispose(); }
    }

    static async Task GitCancellation(string directory)
    {
        var remote = Path.Combine(directory, "remote.git");
        var transport = new BlockingGit { Block = true };
        using var store = new Repository(directory, Config(("GitRepositories", remote)),
            (source, target) => File.Move(source, target, true), _ => transport);
        var session = Setup(store);
        session = session with { Login = store.StartLogin(session.User) };
        using var cancel = new CancellationTokenSource();
        var operation = Task.Run(() => store.Connect(session, remote, cancel.Token));
        Check(transport.Entered.Wait(TimeSpan.FromSeconds(3)), "Git fetch was not reached");
        // Cancellation must interrupt both an active fetch and a waiter for this organization's network gate.
        using var waiterCancel = new CancellationTokenSource();
        var waiter = Task.Run(() => store.Connect(session, remote, waiterCancel.Token));
        waiterCancel.Cancel();
        cancel.Cancel();
        foreach (var task in new[] { operation, waiter })
        {
            try { await task.WaitAsync(TimeSpan.FromSeconds(3)); throw new InvalidOperationException("Cancelled Git operation completed"); }
            catch (OperationCanceledException) { }
        }
        Check(store.Read(db => db.GitStores.Count) == 0, "Cancellation changed the Git binding");
    }

    static void GitInitializationRealRestart(string directory)
    {
        // Verify journal recovery against actual Git objects/refs, not only the deterministic transport's in-memory ancestry.
        var remote = Path.Combine(directory, "remote.git");
        _ = new GitTransport(remote);
        var config = Config(("GitRepositories", remote));
        bool loseAcknowledgement = true;
        Repository Open() => new(Path.Combine(directory, "data"), config, (source, target) => File.Move(source, target, true), path =>
            new AfterPushGit(new GitTransport(path), () =>
            {
                if (!loseAcknowledgement) return;
                loseAcknowledgement = false;
                throw new Fault("Injected lost acknowledgement after a real push", 503);
            }));
        Session session;
        using (var store = Open())
        {
            session = Setup(store);
            session = session with { Login = store.StartLogin(session.User) };
            try { store.Connect(session, remote); throw new InvalidOperationException("Acknowledgement failure was ignored"); }
            catch (Fault error) when (error.Code == 503) { }
            Check(store.Read(db => db.GitInitializations.Count) == 1, "Real push did not retain durable recovery state");
        }
        using (var store = Open())
        {
            store.Execute(session, new Command("object", new() { ["name"] = "Saved after restart" }, "customer"));
            store.Connect(session, remote);
            Check(store.Read(db => db.Organizations[0].Landscapes[0].Model.Objects.Find("customer").Name) == "Saved after restart", "Real Git retry lost local data");
            Check(store.Read(db => db.GitInitializations.Count) == 0, "Real Git retry did not complete initialization");
        }
        var verifier = new GitTransport(Path.Combine(directory, "verify"));
        var head = verifier.Fetch(remote, "main") ?? throw new InvalidOperationException("Publication is missing");
        var published = new Organization { Id = session.Org };
        GitRecords.Restore(published, verifier.Read(head), 0, true);
        Check(published.Landscapes[0].Model.Objects.Find("customer").Name == "Saved after restart", "Real remote did not contain the recovered save");
    }

    static async Task GitNotification(string directory)
    {
        var remote = Path.Combine(directory, "remote.git");
        using var store = new Repository(directory, Config(("GitRepositories", remote)),
            (source, target) => File.Move(source, target, true), _ => new BlockingGit());
        var session = Setup(store);
        session = session with { Login = store.StartLogin(session.User) };
        // Blazor can run this callback inline on the same thread that connects storage; it must not reenter a held gate.
        store.Changed += () => store.OpenGit(session.Org, session.Login, session.User);
        await Task.Run(() => store.Connect(session, remote)).WaitAsync(TimeSpan.FromSeconds(3));
        Check(store.GitStatus(session).Branch != "", "Connection notification did not open its session branch");
    }

    static void QueueHooks(Repository store, params (string Id, string Url)[] hooks) => store.Write(db =>
    {
        foreach (var h in hooks)
        {
            db.Organizations[0].Hooks.Add(new Hook { Id = h.Id, Url = h.Url, Secret = "test-secret" });
            db.Organizations[0].Deliveries.Add(new Delivery { Id = h.Id, Hook = h.Id, Payload = "{}" });
        }
        return true;
    });
    static Maintenance Dispatcher(Repository store, HttpMessageHandler handler, IConfiguration? config = null) => new(store,
        config ?? Config(("WebhookHosts", "slow.test,good.test")), new ClientFactory(handler), NullLogger<Maintenance>.Instance);

    static async Task WebhookTimeout(string directory, bool shutdown)
    {
        using var store = new Repository(directory);
        Setup(store);
        QueueHooks(store, ("slow", "https://slow.test/hook"), ("good", "https://good.test/hook"));
        using var cancel = new CancellationTokenSource();
        var handler = new HttpProbe(async (req, token) =>
        {
            if (req.RequestUri!.Host == "slow.test")
            {
                if (shutdown) cancel.Cancel();
                await Task.Delay(Timeout.Infinite, token);
            }
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var worker = Dispatcher(store, handler);
        // A genuine HttpClient timeout must account/back off only its delivery and continue to the healthy receiver.
        if (shutdown)
        {
            try { await worker.Tick(cancel.Token); throw new InvalidOperationException("Shutdown was swallowed"); }
            catch (OperationCanceledException) { }
            Check(store.Read(db => db.Organizations[0].Deliveries.All(d => d.Attempts == 0)), "Shutdown consumed an attempt");
        }
        else
        {
            await worker.Tick(cancel.Token);
            var pending = store.Read(db => db.Organizations[0].Deliveries.Single());
            Check(pending.Id == "slow" && pending.Attempts == 1 && pending.Next > DateTimeOffset.UtcNow && pending.Failure == "Timeout", "Timeout did not back off");
            Check(handler.Requests.Count == 2, "Timeout blocked the healthy delivery");
            await worker.Tick(cancel.Token);
            Check(handler.Requests.Count == 2, "Timeout was retried before its due time");
        }
    }

    static async Task WebhookBlocked(string directory)
    {
        using var store = new Repository(directory);
        Setup(store);
        store.Write(db =>
        {
            var first = db.Organizations[0];
            first.Hooks.Add(new Hook { Id = "blocked", Url = "https://blocked.test/hook" });
            first.Hooks.Add(new Hook { Id = "healthy", Url = "https://good.test/hook" });
            for (int i = 0; i < 20; i++) first.Deliveries.Add(new Delivery { Hook = "blocked" });
            for (int i = 0; i < 25; i++) first.Deliveries.Add(new Delivery { Hook = "healthy" });
            db.Organizations.Add(new Organization { Hooks = [new Hook { Id = "other", Url = "https://good.test/other" }], Deliveries = [new Delivery { Hook = "other" }] });
            return true;
        });
        var config = Config(("WebhookHosts", "good.test"));
        var handler = new HttpProbe((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        var worker = Dispatcher(store, handler, config);
        await worker.Tick(CancellationToken.None);
        Check(handler.Requests.Count == 20 && handler.Requests.Contains("/other"), "Blocked work or the first tenant monopolized the batch");
        Check(store.Read(db => db.Organizations[0].Deliveries.Count(d => d.Status == "Blocked")) == 20, "Blocked deliveries were not visible");
        Check(handler.Hosts.All(h => h == "good.test"), "A blocked host was contacted");
        // Reapproving a host resumes the original durable jobs, without requiring unsafe bypasses or replay.
        config["WebhookHosts"] = "good.test,blocked.test";
        await worker.Tick(CancellationToken.None);
        Check(handler.Hosts.Contains("blocked.test"), "Reapproved jobs did not resume");
    }

    static async Task WebhookReplay(string directory)
    {
        using var store = new Repository(directory);
        var session = Setup(store);
        QueueHooks(store, ("job", "https://good.test/hook"));
        store.Write(db => { db.Organizations[0].Deliveries[0].Attempts = 8; return true; });
        var status = HttpStatusCode.ServiceUnavailable;
        var handler = new HttpProbe((_, _) =>
        {
            var response = new HttpResponseMessage(status);
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromHours(1));
            return Task.FromResult(response);
        });
        var worker = Dispatcher(store, handler);
        await worker.Tick(CancellationToken.None);
        var job = store.Read(db => db.Organizations[0].Deliveries.Single());
        Check(job.Attempts == 9 && job.Status == "Pending" && job.Next > DateTimeOffset.UtcNow.AddMinutes(59), "Retry-After or recovery beyond eight attempts was lost");
        // A time-bounded retry policy must produce an observable terminal state with administrator-only replay.
        store.Write(db => { db.Organizations[0].Deliveries[0].Created = DateTimeOffset.UtcNow.AddDays(-2); return true; });
        await worker.Tick(CancellationToken.None);
        Check(store.Read(db => db.Organizations[0].Deliveries[0].Status) == "Exhausted" && handler.Requests.Count == 1, "Exhaustion was not observable");
        store.Write(db => { db.Organizations[0].Seats.Add(new Seat { User = "viewer", Role = "Viewer" }); return true; });
        try { store.Execute(session with { User = "viewer" }, new Command("retry-delivery", [], "job")); throw new InvalidOperationException("Viewer replayed a delivery"); }
        catch (Fault error) when (error.Code == 403) { }
        store.Execute(session, new Command("retry-delivery", [], "job"));
        status = HttpStatusCode.BadRequest;
        await worker.Tick(CancellationToken.None);
        Check(store.Read(db => db.Organizations[0].Deliveries[0].Status) == "Failed", "Permanent HTTP failure was retried");
        store.Execute(session, new Command("retry-delivery", [], "job"));
        status = HttpStatusCode.OK;
        await worker.Tick(CancellationToken.None);
        Check(store.Read(db => db.Organizations[0].Deliveries.Count) == 0, "Replay did not recover");
        Check(handler.DeliveryIds.Count == 3 && handler.DeliveryIds.All(id => id == "job"), "Replay changed the deduplication identifier");
    }

    static void QueueMail(Repository store, params string[] emails) => store.Write(db =>
    {
        foreach (var email in emails)
        {
            db.Organizations[0].Invitations.Add(new Invite { Email = email });
            db.Organizations[0].Mail.Add(new MailJob(email, email, "/join/test"));
        }
        return true;
    });
    static InvitationMail MailWorker(Repository store, IInvitationSender sender) => new(store,
        Config(("SmtpHost", "smtp.test"), ("PublicUrl", "https://atlas.test")), NullLogger<InvitationMail>.Instance, sender);

    static async Task MailPermanent(string directory)
    {
        using var store = new Repository(directory);
        Setup(store);
        QueueMail(store, Enumerable.Range(0, 30).Select(i => "bad" + i + "@test.example").Append("good@test.example").ToArray());
        var sender = new MailProbe((job, _) => job.Email.StartsWith("bad") ?
            Task.FromException(new SmtpFailedRecipientException(SmtpStatusCode.MailboxUnavailable, job.Email, "Rejected")) : Task.CompletedTask);
        var worker = MailWorker(store, sender);
        await worker.Tick(CancellationToken.None);
        await worker.Tick(CancellationToken.None);
        Check(sender.Sent.Contains("good@test.example"), "Permanent failures starved a valid invitation");
        Check(store.Read(db => db.Organizations[0].Mail.All(m => m.Status == "Failed" && m.Attempts == 1)), "Permanent SMTP errors did not terminate");
        var count = sender.Sent.Count;
        await worker.Tick(CancellationToken.None);
        Check(sender.Sent.Count == count, "Terminal mail was sent again");
    }

    static async Task MailRestart(string directory)
    {
        DateTimeOffset next;
        using (var store = new Repository(directory))
        {
            Setup(store);
            QueueMail(store, "retry@test.example", "expired@test.example");
            store.Write(db => { db.Organizations[0].Invitations.Single(i => i.Email.StartsWith("expired")).Expires = DateTimeOffset.UtcNow.AddDays(-1); return true; });
            await MailWorker(store, new MailProbe((_, _) => Task.FromException(new SmtpException(SmtpStatusCode.MailboxBusy)))).Tick(CancellationToken.None);
            next = store.Read(db => db.Organizations[0].Mail.Single(m => m.Id.StartsWith("retry")).Next);
            Check(store.Read(db => db.Organizations[0].Mail.Single(m => m.Id.StartsWith("expired")).Status) == "Expired", "Expired invitation still dispatched");
        }
        using (var store = new Repository(directory))
        {
            var sender = new MailProbe((_, _) => Task.CompletedTask);
            var worker = MailWorker(store, sender);
            await worker.Tick(CancellationToken.None);
            Check(sender.Sent.Count == 0 && store.Read(db => db.Organizations[0].Mail.Single(m => m.Id.StartsWith("retry")).Next) == next, "Restart lost the durable backoff");
            store.Write(db => { var list = db.Organizations[0].Mail; int i = list.FindIndex(m => m.Id.StartsWith("retry")); list[i] = list[i] with { Next = DateTimeOffset.MinValue }; return true; });
            await worker.Tick(CancellationToken.None);
            Check(sender.Sent.SequenceEqual(["retry@test.example"]), "Transient SMTP failure did not recover");
        }
    }

    static async Task MailCancellation(string directory)
    {
        using var store = new Repository(directory);
        Setup(store);
        QueueMail(store, "cancel@test.example");
        using var cancel = new CancellationTokenSource();
        var worker = MailWorker(store, new MailProbe((_, token) => { cancel.Cancel(); return Task.Delay(Timeout.Infinite, token); }));
        try { await worker.Tick(cancel.Token); throw new InvalidOperationException("SMTP shutdown was swallowed"); }
        catch (OperationCanceledException) { }
        Check(store.Read(db => db.Organizations[0].Mail[0].Attempts) == 0, "SMTP shutdown consumed an attempt");
    }

    sealed class MailProbe(Func<MailJob, CancellationToken, Task> send) : IInvitationSender
    {
        internal List<string> Sent { get; } = [];
        public Task Send(string organization, MailJob job, Uri origin, CancellationToken cancel) { Sent.Add(job.Email); return send(job, cancel); }
    }
    sealed class ClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, false) { Timeout = TimeSpan.FromMilliseconds(100) };
    }
    sealed class HttpProbe(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        internal List<string> Requests { get; } = [];
        internal List<string> Hosts { get; } = [];
        internal List<string> DeliveryIds { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
        {
            Requests.Add(req.RequestUri!.AbsolutePath); Hosts.Add(req.RequestUri.Host);
            DeliveryIds.Add(req.Headers.GetValues("X-Atlas-Delivery-Id").Single());
            return send(req, token);
        }
    }

    // Fail only after Git has really published, modeling a dropped acknowledgement without replacing transport behavior.
    sealed class AfterPushGit(IGitTransport inner, Action afterPush) : IGitTransport
    {
        public string? Fetch(string url, string branch, CancellationToken cancel = default) => inner.Fetch(url, branch, cancel);
        public Dictionary<string, string> Read(string commit, CancellationToken cancel = default) => inner.Read(commit, cancel);
        public string Commit(string localRef, string? parent, Dictionary<string, string> old, Dictionary<string, string> next, string message, CancellationToken cancel = default) => inner.Commit(localRef, parent, old, next, message, cancel);
        public void Push(string url, string commit, string branch, CancellationToken cancel = default) { inner.Push(url, commit, branch, cancel); afterPush(); }
        public void StartBranch(string name, string commit) => inner.StartBranch(name, commit);
        public bool Contains(string ancestor, string head) => inner.Contains(ancestor, head);
        public string Squash(string origin, string publishedBase, string main, string session, string branch) => inner.Squash(origin, publishedBase, main, session, branch);
    }

    // Keep local commits distinct from publication and track ancestry so recovery tests cannot accept unrelated remote changes.
    sealed class InitializationGit : IGitTransport
    {
        readonly Dictionary<string, (string? Parent, Dictionary<string, string> Files)> commits = [];
        internal string? Published;
        internal Action? AfterPush;
        public string? Fetch(string url, string branch, CancellationToken cancel = default) => Published;
        public Dictionary<string, string> Read(string commit, CancellationToken cancel = default) => new(commits[commit].Files);
        public string Commit(string localRef, string? parent, Dictionary<string, string> old, Dictionary<string, string> next, string message, CancellationToken cancel = default)
        {
            var head = "commit-" + commits.Count;
            commits.Add(head, (parent, new(next)));
            return head;
        }
        public void Push(string url, string commit, string branch, CancellationToken cancel = default)
        {
            Data.Check(Published == null || Contains(Published, commit), "Non-fast-forward", 503);
            Published = commit;
            var action = AfterPush;
            AfterPush = null;
            action?.Invoke();
        }
        public bool Contains(string ancestor, string head)
        {
            for (string? current = head; current != null; current = commits[current].Parent)
                if (current == ancestor) return true;
            return false;
        }
        internal void PublishExternal()
        {
            var files = Read(Published!);
            var path = files.Keys.Single(k => k.EndsWith("/objects/id-customer.json", StringComparison.Ordinal));
            var record = JsonNode.Parse(files[path])!;
            record["name"] = "Changed externally";
            files[path] = record.ToJsonString(Data.Json);
            Published = Commit("external", Published, Read(Published!), files, "External edit");
        }
        public void StartBranch(string name, string commit) { }
        public string Squash(string origin, string publishedBase, string main, string session, string branch) => throw new NotSupportedException();
    }

    sealed class BlockingGit : IGitTransport
    {
        internal bool Block;
        internal readonly ManualResetEventSlim Entered = new();
        internal readonly ManualResetEventSlim Release = new();
        readonly Dictionary<string, Dictionary<string, string>> commits = [];
        public string? Fetch(string url, string branch, CancellationToken cancel = default)
        {
            if (Block) { Entered.Set(); Release.Wait(cancel); }
            return commits.Count == 0 ? null : "main";
        }
        public Dictionary<string, string> Read(string commit, CancellationToken cancel = default) => new(commits[commit]);
        public string Commit(string localRef, string? parent, Dictionary<string, string> old, Dictionary<string, string> next, string message, CancellationToken cancel = default)
        {
            // Model distinct immutable commits so stale-disconnect checks exercise realistic branch ancestry/state.
            var sha = commits.Count == 0 ? "main" : "commit-" + commits.Count;
            commits.Add(sha, new(next));
            return sha;
        }
        public void Push(string url, string commit, string branch, CancellationToken cancel = default) { cancel.ThrowIfCancellationRequested(); }
        public void StartBranch(string name, string commit) { }
        public bool Contains(string ancestor, string head) => true;
        public string Squash(string origin, string publishedBase, string main, string session, string branch) => "main";
    }
}
