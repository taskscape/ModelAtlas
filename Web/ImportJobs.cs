using System.Threading.Channels;
using System.Text.Json;
using ModelAtlas.Core;

namespace ModelAtlas.Web;
public sealed class ImportJobs(Repository repo, ILogger<ImportJobs> log) : BackgroundService
{
    readonly Channel<bool> wake = Channel.CreateBounded<bool>(1);
    public PendingImport Enqueue(Session session, Command input)
    {
        var job = repo.Write(db =>
        {
            Data.Check(db.Imports.Count(j => j.Status == "queued") < 100, "Import queue is full.", 429);
            var j = new PendingImport(Data.Id(), session, input, "queued");
            db.Imports.Add(j);
            return j;
        });
        wake.Writer.TryWrite(true);
        return job;
    }

    public PendingImport Get(Session s, string id) => repo.Read(db => db.Imports.FirstOrDefault(j => j.Id == id && j.Session.Org == s.Org && j.Session.Land == s.Land) ?? throw new Fault("Job not found.", 404));
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        int failures = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!ProcessNext(stoppingToken)) await wake.Reader.ReadAsync(stoppingToken);
                failures = 0;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                // This guard also contains failures while persisting a rejected job; queued payloads remain durable.
                log.LogWarning(error, "Import processing deferred; queued payloads were preserved");
                try { await Task.Delay(Reliability.Backoff(++failures), stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            }
        }
    }

    internal bool ProcessNext(CancellationToken cancel)
    {
        var next = repo.Read(db => db.Imports.FirstOrDefault(j => j.Status == "queued"));
        if (next == null) return false;
        cancel.ThrowIfCancellationRequested();
        try
        {
            repo.Write(db =>
            {
                var j = db.Imports.Single(x => x.Id == next.Id);
                var(o, _, _, _) = Repository.Resolve(db, j.Session);
                Data.Check(o.Keys.Any(k => k.Id == j.Session.CredentialId && k.Write), "Import credential was revoked.", 403);
                Repository.Apply(db, j.Session, j.Input!);
                // Cancellation before commit must leave the original job available for recovery.
                cancel.ThrowIfCancellationRequested();
                db.Imports[db.Imports.IndexOf(j)] = j with { Status = "completed", Input = null };
                return true;
            });
        }
        catch (Exception error) when (error is Fault { Code: < 500 } or JsonException)
        {
            // Valid JSON can exceed the serializer's depth once wrapped in the database model. That deterministic failure
            // must reject this job rather than repeatedly selecting it ahead of all later imports. I/O failures still retry.
            var message = error is Fault ? error.Message : "Import data cannot be stored. Reduce nested metadata and retry.";
            log.LogWarning("Import {Job} rejected ({Type})", next.Id, error.GetType().Name);
            repo.Write(db =>
            {
                int i = db.Imports.FindIndex(x => x.Id == next.Id && x.Status == "queued");
                if (i >= 0) db.Imports[i] = next with { Status = "failed", Input = null, Error = message };
                return true;
            });
        }
        catch (Exception error) when (error is not OutOfMemoryException && !cancel.IsCancellationRequested)
        {
            // Include the durable job identity while leaving its payload untouched for the outer recovery loop.
            log.LogWarning("Import {Job} deferred ({Type})", next.Id, error.GetType().Name);
            throw;
        }
        return true;
    }
}
