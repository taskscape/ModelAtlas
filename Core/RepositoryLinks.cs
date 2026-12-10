using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;

namespace ModelAtlas.Core;

public record SourceCheck(DateTimeOffset Attempted, string Result, string Confirmed = "", DateTimeOffset? ConfirmedAt = null)
{
    public bool Flagged => Confirmed is "Missing" or "Moved";
}
public record SourceWatch(string User, DateTimeOffset Next);

public sealed class RepositoryLinks(Repository store, IHttpClientFactory clients, ILogger<RepositoryLinks> log) : BackgroundService
{
    // Fragments identify lines, while the repository, branch and path identify the checked resource.
    public static string? Canonical(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var u) || u.Scheme != "https" ||
            u.Host != "github.com" || !u.IsDefaultPort || u.UserInfo.Length != 0) return null;
        var path = u.AbsolutePath.TrimEnd('/');
        var parts = path.Split('/');
        if (parts.Length < 3 || !Regex.IsMatch(parts[1], "^[A-Za-z0-9-]+$") ||
            !Regex.IsMatch(parts[2], "^[A-Za-z0-9_.-]+$")) return null;
        if (parts.Length > 3 && !(parts[3] == "tree" && parts.Length >= 5 || parts[3] == "blob" && parts.Length >= 6)) return null;
        return $"https://github.com/{parts[1].ToLowerInvariant()}/{parts[2].ToLowerInvariant()}" +
            (parts.Length > 3 ? "/" + string.Join('/', parts.Skip(3)) : "");
    }

    public static string[] Links(Element o) => o.Resources.Prepend(o.Link).Select(Canonical).OfType<string>().Distinct().ToArray();

    static (Landscape Land, Element Object) Authorize(Database db, Session s, string id)
    {
        var (org, seat, land, graph) = Repository.Resolve(db, s);
        var obj = graph.Objects.Find(id);
        Data.Check(s.Version == "latest" && Rules.Editable(org, seat, obj), "An editor of this live object is required.", 403);
        return (land, obj);
    }

    // Resolve links against the same model version the editor sees on their session branch.
    public void Monitor(Session s, string id, bool enable) => store.WriteSession(s, db =>
    {
        var (land, obj) = Authorize(db, s, id);
        if (enable)
        {
            Data.Check(Links(obj).Length > 0, "Add a GitHub repository, branch, folder or file link first.");
            land.SourceWatches[id] = new(s.User, DateTimeOffset.UtcNow);
        }
        else land.SourceWatches.Remove(id);
        return true;
    });

    public async Task Refresh(Session s, string id, CancellationToken cancel = default, SourceWatch? watch = null)
    {
        var started = DateTimeOffset.UtcNow;
        var links = store.ReadSession(s, db =>
        {
            var (land, obj) = Authorize(db, s, id);
            if (watch != null && land.SourceWatches.GetValueOrDefault(id) != watch) return [];
            return Links(obj);
        });
        if (watch == null) Data.Check(links.Length > 0, "No supported repository links on this object.");
        var results = new ConcurrentDictionary<string, string>();
        using var client = clients.CreateClient("source-links");
        await Parallel.ForEachAsync(links, new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = 3 }, async (url, token) =>
            results[url] = await Probe(client, url, token));
        store.WriteSession(s, db =>
        {
            var (land, obj) = Authorize(db, s, id);
            if (watch != null && land.SourceWatches.GetValueOrDefault(id) != watch) return false;
            foreach (var url in Links(obj))
            {
                if (!results.TryGetValue(url, out var result)) continue;
                var prev = land.SourceChecks.GetValueOrDefault(url);
                if (prev != null && prev.Attempted > started) continue;
                bool known = result is "Available" or "Moved" or "Missing";
                land.SourceChecks[url] = new(started, result, known ? result : prev?.Confirmed ?? "", known ? started : prev?.ConfirmedAt);
            }
            if (land.SourceWatches.TryGetValue(id, out var active))
            {
                if (Links(obj).Length == 0) land.SourceWatches.Remove(id);
                else land.SourceWatches[id] = active with { Next = DateTimeOffset.UtcNow.AddHours(1) };
            }
            return true;
        });
    }

    static async Task<string> Probe(HttpClient client, string url, CancellationToken token)
    {
        var uri = new Uri(url);
        var parts = uri.AbsolutePath.Split('/');
        var repo = new Uri($"https://api.github.com/repos/{parts[1]}/{parts[2]}");
        try
        {
            using var metadata = await client.GetAsync(repo, HttpCompletionOption.ResponseHeadersRead, token);
            if (metadata.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.PermanentRedirect) return "Moved";
            if (metadata.StatusCode != HttpStatusCode.OK) return "Unverified";
            if (parts.Length == 3) return "Available";
            using var request = new HttpRequestMessage(HttpMethod.Head, uri);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            return response.StatusCode switch {
                HttpStatusCode.OK => "Available",
                HttpStatusCode.NotFound or HttpStatusCode.Gone => "Missing",
                HttpStatusCode.MovedPermanently or HttpStatusCode.PermanentRedirect => "Moved",
                _ => "Unverified"
            };
        }
        catch (HttpRequestException) { return "Unverified"; }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return "Unverified"; }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await CheckDue(stoppingToken); }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested) { log.LogWarning("Repository link checks failed ({Type})", ex.GetType().Name); }
        }
    }

    public async Task CheckDue(CancellationToken token)
    {
        var due = store.Read(db => (from org in db.Organizations from land in org.Landscapes
            from entry in land.SourceWatches where entry.Value.Next <= DateTimeOffset.UtcNow orderby entry.Value.Next
            select (Session: new Session(entry.Value.User, org.Id, land.Id), Object: entry.Key, Watch: entry.Value)).Take(20).ToArray());
        foreach (var item in due)
        {
            try { await Refresh(item.Session, item.Object, token, item.Watch); }
            catch (Fault error) when (error.Code is 403 or 404)
            {
                store.Write(db => {
                    var land = db.Organizations.FirstOrDefault(o => o.Id == item.Session.Org)?.Landscapes.FirstOrDefault(l => l.Id == item.Session.Land);
                    if (land?.SourceWatches.GetValueOrDefault(item.Object) == item.Watch) land.SourceWatches.Remove(item.Object);
                    return true;
                });
            }
        }
    }
}
