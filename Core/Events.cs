using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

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
                        Administrative.SaveVersion(l, "Weekly snapshot", "Automatic Friday snapshot");
                        l.LastWeekly = now.ToString("yyyy-MM-dd");
                        Repository.Log(org, "scheduler", "Weekly snapshot", l.Id, "Scheduler");
                    }

                return true;
            });
        var pending = store.Read(db => db.Organizations.SelectMany(o => o.Deliveries.Where(d => d.Next <= now && d.Attempts < 8).Select(d => (Org: o.Id, D: d, H: o.Hooks.FirstOrDefault(h => h.Id == d.Hook)))).Where(x => x.H != null).Take(20).ToArray());
        var allowed = Data.Parts(config["WebhookHosts"] ?? "");
        foreach (var item in pending)
        {
            var h = item.H!;
            if (!allowed.Contains(new Uri(h.Url).DnsSafeHost, StringComparer.OrdinalIgnoreCase))
                continue;
            var stamp = now.ToUnixTimeSeconds().ToString();
            using var req = new HttpRequestMessage(HttpMethod.Post, h.Url)
            {
                Content = new StringContent(item.D.Payload, Encoding.UTF8, "application/json")
            };
            req.Headers.Add("X-IcePanel-Timestamp", stamp);
            req.Headers.Add("X-IcePanel-Signature", Events.Signature(h.Secret, stamp, item.D.Payload));
            bool ok = false;
            try
            {
                using var response = await clients.CreateClient("outbound").SendAsync(req, cancel);
                ok = response.IsSuccessStatusCode;
            }
            catch (HttpRequestException)
            {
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
                    job.Next = DateTimeOffset.UtcNow.AddSeconds(Math.Pow(2, job.Attempts));
                }

                return true;
            });
        }
    }
}
