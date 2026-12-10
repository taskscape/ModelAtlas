using System.Collections.Concurrent;
using System.Threading.Channels;

namespace ModelAtlas.Core;

public record LoginTicket(string User, DateTimeOffset Active);
// Keep notifications independently of the connection so a later storage change cannot hide a conflict.
public record GitNotice(string Org, string User, string Branch, string Remote);
public sealed class GitBinding
{
    public string Remote { get; set; } = "";
    public string Main { get; set; } = "main";
    public string Published { get; set; } = "";
    public List<GitBranch> Branches { get; set; } = [];
    // A branch can create a landscape before publication. Its share and monitoring records remain local.
    public Dictionary<string, LocalLandscape> PrivateLandscapes { get; set; } = [];
}
public record LocalLandscape(List<Share> Shares, Dictionary<string, SourceCheck> Checks, Dictionary<string, SourceWatch> Watches);
public sealed class GitBranch
{
    public string Name { get; set; } = "atlas/session-" + Data.Id();
    public string Login { get; set; } = "";
    public string User { get; set; } = "";
    public string Base { get; set; } = "";
    public string Head { get; set; } = "";
    public string Pushed { get; set; } = "";
    public string Candidate { get; set; } = "";
    // A service branch can gain a new commit while an earlier squash is in flight.
    public string CandidateHead { get; set; } = "";
    public bool Closing { get; set; }

    public string Error { get; set; } = "";
    public long Revision { get; set; }
    public Dictionary<string, string> Files { get; set; } = [];
}

public sealed partial class Repository
{
    readonly string[] allowedRemotes;
    readonly string mainBranch;
    readonly ConcurrentDictionary<string, GitTransport> transports = new();
    readonly ConcurrentDictionary<string, object> networkGates = new();
    internal readonly Channel<bool> GitWake = Channel.CreateBounded<bool>(1);
    public const string LoginClaim = "atlas-login";
    static readonly TimeSpan LoginLifetime = TimeSpan.FromHours(10);
    GitTransport Git(string org) => transports.GetOrAdd(org, id =>
        new GitTransport(Path.Combine(Path.GetDirectoryName(file)!, "git", Data.Hash(id))));
    object NetworkGate(string org) => networkGates.GetOrAdd(org, _ => new object());
    void Wake() => GitWake.Writer.TryWrite(true);

    public string StartLogin(string user) => Transaction(next => {
        var id = Data.Id();
        next.Logins.Add(id, new(user, DateTimeOffset.UtcNow));
        return id;
    }, false);
    static bool Active(Database data, string login, string user) =>
        data.Logins.TryGetValue(login, out var ticket) && ticket.User == user && ticket.Active + LoginLifetime > DateTimeOffset.UtcNow;
    public bool IsActive(string login, string user) => Read(data => Active(data, login, user));
    public void Touch(string login, string user)
    {
        // Only user activity renews the ticket. Background renders and synchronization never keep a login alive.
        if (Read(data => Active(data, login, user) && data.Logins[login].Active.AddMinutes(1) < DateTimeOffset.UtcNow))
            Transaction(data => {
                if (Active(data, login, user)) data.Logins[login] = new(user, DateTimeOffset.UtcNow);
                return true;
            }, false);
    }

    public void EndLogin(string login)
    {
        if (login.Length == 0) return;
        Transaction(data => {
            data.Logins.Remove(login);
            foreach (var b in data.GitStores.Values.SelectMany(c => c.Branches).Where(b => b.Login == login))
                b.Closing = true;
            return true;
        });
        Wake();
    }

    static void CheckLogin(Database data, string login, string user) =>
        Data.Check(Active(data, login, user), "Your session has ended. Sign in again.", 401);

    public void Connect(Session s, string remote)
    {
        // Only an exact deployment-approved URL (or a trusted local bare repository) can use server credentials.
        Data.Check(allowedRemotes.Contains(remote, StringComparer.Ordinal) &&
            (Path.IsPathFullyQualified(remote) || Uri.TryCreate(remote, UriKind.Absolute, out var uri) &&
             uri.Scheme == "https" && uri.UserInfo == "" && uri.Query == "" && uri.Fragment == ""), "Choose a repository approved in GitRepositories.");
        lock (NetworkGate(s.Org))
        {
            Transaction(data => {
                CheckLogin(data, s.Login, s.User);
                var (org, seat, _, _) = Resolve(data, s);
                Data.Check(seat.Role == "Admin" && s.Version == "latest", "A live organization administrator is required.", 403);
                Data.Check(!data.GitStores.ContainsKey(org.Id), "Git storage is already connected.");
                var git = Git(org.Id);
                var main = git.Fetch(remote, mainBranch);
                var files = main == null ? [] : git.Read(main);
                if (files.Count == 0)
                {
                    var initial = GitRecords.Encode(org);
                    main = git.Commit("refs/atlas/initialize", main, files, initial, "Initialize ModelAtlas organization");
                    git.Push(remote, main, mainBranch);
                }
                else RestoreValidated(org, files, org.Landscapes.Max(l => l.Revision) + 1);
                data.GitStores.Add(org.Id, new() { Remote = remote, Main = mainBranch, Published = main! });
                return true;
            });
        }
    }

    public void Disconnect(Session s)
    {
        // Return to local storage only after publication. Conflict branches and notices remain available.
        lock (NetworkGate(s.Org))
        {
            Transaction(data => {
                CheckLogin(data, s.Login, s.User);
                var org = data.Organizations.Find(s.Org);
                Data.Check(s.Version == "latest" && org.Seats.Any(seat => seat.User == s.User && seat.Role == "Admin"),
                    "A live organization administrator is required.", 403);
                Data.Check(data.GitStores.TryGetValue(s.Org, out var c), "This organization already uses local storage.");
                Data.Check(c!.Branches.All(b => b.Base == b.Head && b.Head == b.Pushed),
                    "Finish pending pushes and sign out sessions with edits before switching storage.", 409);
                var git = Git(s.Org);
                var main = git.Fetch(c.Remote, c.Main) ?? throw new Fault("The publication branch is missing.", 503);
                RestoreValidated(org, git.Read(main), org.Landscapes.Max(l => l.Revision) + 1);
                PrivateFields(c, org, false);
                data.GitStores.Remove(s.Org);
                return true;
            });
        }
    }

    static void RestoreValidated(Organization org, Dictionary<string, string> files, long revision)
    {
        try { GitRecords.Restore(org, files, revision, true); }
        catch (Exception e) when (e is not Fault && e is not OutOfMemoryException)
        { throw new Fault("Invalid ModelAtlas records in Git.", 409); }
    }

    public void OpenGit(string orgId, string login, string user)
    {
        bool NeedsBranch() => Read(data => {
            CheckLogin(data, login, user);
            Data.Check(data.Organizations.Find(orgId).Seats.Any(s => s.User == user), "Access denied.", 403);
            return data.GitStores.TryGetValue(orgId, out var c) && !c.Branches.Any(b => b.Login == login);
        });
        if (!NeedsBranch()) return;
        lock (NetworkGate(orgId))
        {
            if (!NeedsBranch()) return;
            var connection = Read(data => data.GitStores[orgId]);
            var git = Git(orgId);
            var main = git.Fetch(connection.Remote, connection.Main) ?? throw new Fault("The configured Git branch is missing.", 503);
            var files = git.Read(main);
            Transaction(data => {
                CheckLogin(data, login, user);
                var org = data.Organizations.Find(orgId);
                Data.Check(org.Seats.Any(s => s.User == user), "Access denied.", 403);
                var c = data.GitStores[orgId];
                var copy = Data.Copy(org);
                RestoreValidated(copy, files, 0);
                PublishMain(org, c, main, files);
                var branch = new GitBranch { User = user, Login = login, Base = main, Head = main, Files = files };
                git.StartBranch(branch.Name, main);
                c.Branches.Add(branch);
                return true;
            }, false);
            Wake();
        }
    }

    static void PrivateFields(GitBinding c, Organization org, bool save)
    {
        foreach (var l in org.Landscapes)
        {
            if (save) c.PrivateLandscapes[l.Id] = new(l.Shares, l.SourceChecks, l.SourceWatches);
            else if (c.PrivateLandscapes.TryGetValue(l.Id, out var local))
                (l.Shares, l.SourceChecks, l.SourceWatches) = (local.Shares, local.Checks, local.Watches);
        }
    }

    static GitBranch? Branch(Database data, Session s)
    {
        if (s.Login == "") return null;
        CheckLogin(data, s.Login, s.User);
        if (!data.GitStores.TryGetValue(s.Org, out var c)) return null;
        return c.Branches.SingleOrDefault(b => b.Login == s.Login && b.User == s.User && !b.Closing)
            ?? throw new Fault("Open the organization again to start its Git session.", 409);
    }

    public T ReadSession<T>(Session s, Func<Database, T> read) => Read(data => {
        if (Branch(data, s) is not {} branch) return read(data);
        var org = Data.Copy(data.Organizations.Find(s.Org));
        GitRecords.Restore(org, branch.Files, branch.Revision);
        PrivateFields(data.GitStores[s.Org], org, false);
        return read(new Database { Users = data.Users, Imports = data.Imports,
            Organizations = data.Organizations.Select(o => o.Id == org.Id ? org : o).ToList() });
    });

    public T WriteSession<T>(Session s, Func<Database, T> write)
    {
        if (s.Login == "") return Write(write);
        var result = Transaction(next => {
            var branch = Branch(next, s);
            if (branch == null)
            {
                var value = write(next);
                CaptureServiceChanges(db, next);
                return value;
            }
            var org = next.Organizations.Find(s.Org);
            var c = next.GitStores[s.Org];
            var published = GitRecords.Encode(org);
            var revision = org.Landscapes.Max(l => l.Revision);
            GitRecords.Restore(org, branch.Files, branch.Revision);
            PrivateFields(c, org, false);
            var before = GitRecords.Encode(org);
            var outcome = write(next);
            var after = GitRecords.Encode(org);
            RecordChange(s.Org, branch, before, after);
            PrivateFields(c, org, true);
            GitRecords.Restore(org, published, revision);
            PrivateFields(c, org, false);
            return outcome;
        });
        Wake();
        return result;
    }

    void RecordChange(string org, GitBranch branch, Dictionary<string,string> before, Dictionary<string,string> after)
    {
        var removed = before.Keys.Except(after.Keys).ToArray();
        var changed = after.Where(p => before.GetValueOrDefault(p.Key) != p.Value).ToList();
        if (removed.Length == 0 && changed.Count == 0) return;
        var files = new Dictionary<string, string>(branch.Files);
        foreach (var path in removed) files.Remove(path);
        foreach (var (path, value) in changed) files[path] = value;
        // The local commit is complete before workspace.json atomically records its head and visible state.
        branch.Head = Git(org).Commit("refs/heads/" + branch.Name, branch.Head, branch.Files, files, "Save ModelAtlas change");
        branch.Files = files;
        branch.Revision++;
    }

    void CaptureServiceChanges(Database original, Database next)
    {
        foreach (var (id, c) in next.GitStores)
        {
            var before = GitRecords.Encode(original.Organizations.Find(id));
            var org = next.Organizations.Find(id);
            var after = GitRecords.Encode(org);
            PrivateFields(c, org, true);
            if (before.Count == after.Count && before.All(p => after.GetValueOrDefault(p.Key) == p.Value)) continue;
            // Jobs and API clients have no browser login. Their changes use a short-lived service branch.
            var b = c.Branches.FirstOrDefault(b => b.Login == "");
            if (b == null)
            {
                b = new() { Base = c.Published, Head = c.Published, Files = before, Closing = true };
                c.Branches.Add(b);
            }
            RecordChange(id, b, before, after);
            Wake();
        }
    }

    static void PublishMain(Organization org, GitBinding c, string sha, Dictionary<string,string> files)
    {
        if (!c.Branches.Any(b => b.Login == ""))
        {
            var revision = org.Landscapes.Select(l => l.Revision).DefaultIfEmpty().Max();
            GitRecords.Restore(org, files, revision + (c.Published == sha ? 0 : 1));
            PrivateFields(c, org, false);
        }
        c.Published = sha;
    }

    public (string Remote, string Branch, bool Pending, string Error) GitStatus(Session s) => Read(data => {
        if (!data.GitStores.TryGetValue(s.Org, out var c)) return ("", "", false, "");
        var b = c.Branches.FirstOrDefault(b => b.Login == s.Login && b.User == s.User);
        return (c.Remote, b?.Name ?? "", b != null && b.Head != b.Pushed, b?.Error ?? "");
    });

    public List<(string Branch, string Url)> GitConflicts(string user) => Read(data =>
        (from n in data.GitNotices where data.Organizations.Find(n.Org).Seats.Any(s => s.User == user &&
            (n.User == user || n.User == "" && s.Role == "Admin"))
         select (n.Branch, n.Remote)).ToList());

    internal void Synchronize()
    {
        var expired = Read(data => data.Logins.Where(p => p.Value.Active + LoginLifetime <= DateTimeOffset.UtcNow).Select(p => p.Key).ToArray());
        foreach (var login in expired) EndLogin(login);
        var work = Read(data => (from c in data.GitStores from b in c.Value.Branches
            where b.Pushed != b.Head || b.Closing select (Org: c.Key, b.Name)).ToList());
        foreach (var (org, name) in work)
        {
            lock (NetworkGate(org))
            {
                var binding = Read(data => data.GitStores.GetValueOrDefault(org));
                if (binding == null) continue;
                var branch = binding.Branches.FirstOrDefault(b => b.Name == name);
                if (branch == null) continue;
                try { SyncBranch(org, binding, branch); }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    var conflict = ex is Fault { Code: 409 };
                    var message = conflict ? "Manual Git resolution required." :
                        branch.Pushed != branch.Head ? "Push failed. ModelAtlas will retry automatically." : "Merge delayed. ModelAtlas will retry automatically.";
                    if (branch.Error != message) UpdateBranch(org, branch, (c, current, data) => {
                        current.Error = message;
                        if (conflict)
                        {
                            data.GitNotices.Add(new(org, current.User, current.Name, c.Remote));
                            c.Branches.Remove(current);
                            if (current.Login == "")
                                PublishMain(data.Organizations.Find(org), c, c.Published, Git(org).Read(c.Published));
                        }
                    });
                }
            }
        }
    }

    bool UpdateBranch(string org, GitBranch observed, Action<GitBinding, GitBranch, Database> update)
    {
        return Transaction(data => {
            var c = data.GitStores[org];
            var current = c.Branches.SingleOrDefault(b => b.Name == observed.Name);
            if (current == null || current.Head != observed.Head) return false;
            update(c, current, data);
            return true;
        });
    }

    void SyncBranch(string org, GitBinding c, GitBranch b)
    {
        var git = Git(org);
        if (b.Pushed != b.Head)
        {
            git.Push(c.Remote, b.Head, b.Name);
            UpdateBranch(org, b, (_, current, _) => { current.Pushed = b.Head; current.Error = ""; });
            Wake();
            return;
        }
        if (!b.Closing) return;
        var main = git.Fetch(c.Remote, c.Main) ?? throw new Fault("The publication branch is missing.", 503);
        // Remember the candidate before its push. Recovery recognizes even a push whose acknowledgement was lost.
        var publishedCandidate = b.Candidate != "" && git.Contains(b.Candidate, main);
        if (b.Head != b.Base && !(publishedCandidate && b.CandidateHead == b.Head))
        {
            var remoteBranch = git.Fetch(c.Remote, b.Name);
            Data.Check(remoteBranch == b.Head, "The session branch was changed externally.", 409);
            var baseTree = publishedCandidate ? b.CandidateHead : b.Base;
            var candidate = git.Squash(baseTree, publishedCandidate ? b.Candidate : b.Base, main, b.Head, b.Name);
            try { RestoreValidated(new Organization { Id = org }, git.Read(candidate), 0); }
            catch (Fault) { throw new Fault("The merged records require manual resolution.", 409); }
            if (!UpdateBranch(org, b, (_, current, _) => {
                current.Candidate = candidate;
                current.CandidateHead = b.Head;
            })) return;
            git.Push(c.Remote, candidate, c.Main);
            main = candidate;
        }
        var files = git.Read(main);
        UpdateBranch(org, b, (binding, current, data) => {
            binding.Branches.Remove(current);
            PublishMain(data.Organizations.Find(org), binding, main, files);
        });
    }
}

// One worker orders publication. A periodic wake recovers pending work after a crash or network outage.
public sealed class GitSessionWorker(Repository store, ILogger<GitSessionWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { store.Synchronize(); }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested) { log.LogWarning("Git synchronization deferred ({Type}).", ex.GetType().Name); }
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            try { await store.GitWake.Reader.ReadAsync(timeout.Token); }
            catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested) { }
        }
    }
}
