using System.Threading.Channels;
using ModelAtlas.Core;

namespace ModelAtlas.Web;
public sealed class ImportJobs(Repository repo) : BackgroundService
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
        while (!stoppingToken.IsCancellationRequested)
        {
            var next = repo.Read(db => db.Imports.FirstOrDefault(j => j.Status == "queued"));
            if (next == null)
            {
                await wake.Reader.ReadAsync(stoppingToken);
                continue;
            }

            try
            {
                repo.Write(db =>
                {
                    var j = db.Imports.Single(x => x.Id == next.Id);
                    var(o, _, _, _) = Repository.Resolve(db, j.Session);
                    Data.Check(o.Keys.Any(k => k.Id == j.Session.CredentialId && k.Write), "Import credential was revoked.", 403);
                    Repository.Apply(db, j.Session, j.Input!);
                    db.Imports[db.Imports.IndexOf(j)] = j with
                    {
                        Status = "completed",
                        Input = null
                    };
                    return true;
                });
            }
            catch (Exception ex)
            {
                repo.Write(db =>
                {
                    int i = db.Imports.FindIndex(x => x.Id == next.Id);
                    db.Imports[i] = next with
                    {
                        Status = "failed",
                        Input = null,
                        Error = ex is Fault ? ex.Message : "Invalid import data."
                    };
                    return true;
                });
            }
        }
    }
}
