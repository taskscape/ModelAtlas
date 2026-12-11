using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Net;

namespace ModelAtlas.Core;
public static class Events
{
    public static void Queue(Organization org, Landscape l, Graph before, Graph after)
    {
        if (org.Hooks.Count == 0)
            return;
        void Record<T>(string kind, List<T> old, List<T> current)
            where T : Item
        {
            foreach (var id in old.Concat(current).Select(i => i.Id).Distinct())
            {
                var prev = old.FirstOrDefault(x => x.Id == id);
                var next = current.FirstOrDefault(x => x.Id == id);
                if (JsonSerializer.Serialize(prev) == JsonSerializer.Serialize(next))
                    continue;
                foreach (var hook in org.Hooks)
                {
                    var payload = JsonSerializer.Serialize(new { collection = kind, operation = prev == null ? "created" : next == null ? "deleted" : "updated", organizationId = org.Id, landscapeId = l.Id, subscriptionId = hook.Id, resourceId = id, before = prev, after = next }, Data.Json);
                    org.Deliveries.Add(new() { Hook = hook.Id, Payload = payload });
                }
            }
        }

        Record("model-object", before.Objects, after.Objects);
        Record("model-connection", before.Connections, after.Connections);
    }

    public static string Signature(string secret, string time, string payload) => Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(time + "." + payload))).ToLowerInvariant();
}

public sealed class Maintenance(Repository store, IConfiguration config, IHttpClientFactory clients, ILogger<Maintenance> log) : BackgroundService
{
    // Receivers can recover from a sustained outage; exhausted jobs remain visible for explicit replay after 24 hours.
    internal static readonly TimeSpan RetryHorizon = TimeSpan.FromHours(24);
    public static bool Due(Landscape l, DateTimeOffset date) => l.Weekly && date.DayOfWeek == DayOfWeek.Friday && l.LastWeekly != date.ToString("yyyy-MM-dd");
    protected override async Task ExecuteAsync(CancellationToken cancel)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        while (await timer.WaitForNextTickAsync(cancel))
        {
            try
            {
                await Tick(cancel);
            }
            catch (Exception e)when (!cancel.IsCancellationRequested)
            {
                log.LogWarning("Maintenance run failed ({Type})", e.GetType().Name);
            }
        }
    }

    public async Task Tick(CancellationToken cancel)
    {
        var now = DateTimeOffset.UtcNow;
        if (store.Read(db => db.Organizations.Any(o => o.Landscapes.Any(l => Due(l, now)))))
            store.Write(db =>
            {
                foreach (var org in db.Organizations)
                    foreach (var l in org.Landscapes.Where(x => Due(x, now)))
                    {
                        // Scheduled briefs need the owner labels in effect at the time of capture.
                        Administrative.SaveVersion(l, org, "Weekly snapshot", "Automatic Friday snapshot");
                        l.LastWeekly = now.ToString("yyyy-MM-dd");
                        Repository.Log(org, "scheduler", "Weekly snapshot", l.Id, "Scheduler");
                    }

                return true;
            });
        var allowed = Data.Parts(config["WebhookHosts"] ?? "");
        bool Allowed(Hook? h) => h != null && Uri.TryCreate(h.Url, UriKind.Absolute, out var u) &&
            u.Scheme == "https" && allowed.Contains(u.DnsSafeHost, StringComparer.OrdinalIgnoreCase);
        // Classify blocked/expired work before batching, so it cannot consume a healthy destination's slot.
        var changes = store.Read(db => (from org in db.Organizations from d in org.Deliveries
            where d.Status is "Pending" or "Blocked"
            let status = !Allowed(org.Hooks.FirstOrDefault(h => h.Id == d.Hook)) ? "Blocked" :
                d.Created + RetryHorizon <= now ? "Exhausted" : "Pending"
            where d.Status != status select (Org: org.Id, d.Id, Status: status)).ToArray());
        if (changes.Length > 0) store.Write(db =>
        {
            foreach (var change in changes)
            {
                var job = db.Organizations.Find(change.Org).Deliveries.FirstOrDefault(d => d.Id == change.Id);
                if (job == null || job.Status is not ("Pending" or "Blocked")) continue;
                job.Status = change.Status;
                job.Failure = change.Status == "Blocked" ? "Destination is not allowed by this deployment." :
                    change.Status == "Exhausted" ? "Retry horizon exceeded." : "";
                if (change.Status == "Exhausted") log.LogWarning("Webhook {Delivery} exhausted its retry horizon in {Organization}", job.Id, change.Org);
            }
            return true;
        });
        // Interleave organizations before applying the batch limit instead of always draining the first tenant.
        var pending = store.Read(db => db.Organizations.SelectMany(o => o.Deliveries
            .Where(d => d.Status == "Pending" && d.Next <= now)
            .OrderBy(d => d.Next).Select((d, rank) => (Org: o.Id, D: d, H: o.Hooks.FirstOrDefault(h => h.Id == d.Hook), Rank: rank)))
            .Where(x => Allowed(x.H)).OrderBy(x => x.Rank).ThenBy(x => x.D.Next).Take(20).ToArray());
        foreach (var item in pending)
        {
            cancel.ThrowIfCancellationRequested();
            var h = item.H!;
            var stamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
            using var req = new HttpRequestMessage(HttpMethod.Post, h.Url)
            {
                Content = new StringContent(item.D.Payload, Encoding.UTF8, "application/json")
            };
            req.Headers.Add("X-IcePanel-Timestamp", stamp);
            req.Headers.Add("X-IcePanel-Signature", Events.Signature(h.Secret, stamp, item.D.Payload));
            // The same identifier survives retries and replay so receivers can deduplicate ambiguous acknowledgements.
            req.Headers.Add("X-Atlas-Delivery-Id", item.D.Id);
            bool ok = false;
            bool retry = true;
            string failure = "";
            TimeSpan retryAfter = TimeSpan.Zero;
            try
            {
                using var response = await clients.CreateClient("outbound").SendAsync(req, cancel);
                ok = response.IsSuccessStatusCode;
                retry = (int)response.StatusCode >= 500 || response.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests;
                failure = "HTTP " + (int)response.StatusCode;
                var header = response.Headers.RetryAfter;
                retryAfter = header?.Delta ?? (header?.Date - DateTimeOffset.UtcNow) ?? TimeSpan.Zero;
            }
            catch (HttpRequestException)
            {
                failure = "Network error";
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                // HttpClient timeouts are delivery failures; actual worker cancellation must still stop promptly.
                failure = "Timeout";
            }

            store.Write(db =>
            {
                var list = db.Organizations.Find(item.Org).Deliveries;
                var job = list.FirstOrDefault(x => x.Id == item.D.Id);
                if (job == null)
                    return false;
                if (ok)
                    list.Remove(job);
                else
                {
                    job.Attempts++;
                    job.Failure = failure;
                    job.Status = retry ? "Pending" : "Failed";
                    var delay = Reliability.Backoff(job.Attempts);
                    // Receiver metadata must not overflow date arithmetic or postpone work beyond its explicit retry horizon.
                    // Clamping before addition also keeps failure accounting durable and lets the rest of the batch continue.
                    var attempted = DateTimeOffset.UtcNow;
                    var remaining = job.Created + RetryHorizon - attempted;
                    if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;
                    if (retryAfter > delay) delay = retryAfter;
                    if (delay > remaining) delay = remaining;
                    job.Next = attempted + delay;
                    if (retry && remaining == TimeSpan.Zero) job.Status = "Exhausted";
                    log.LogWarning("Webhook {Delivery} attempt {Attempt} in {Organization}: {Failure}; {Status}",
                        job.Id, job.Attempts, item.Org, failure, job.Status);
                }

                return true;
            });
        }
    }
}
