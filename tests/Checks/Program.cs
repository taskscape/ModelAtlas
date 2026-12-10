using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelAtlas.Core;

// Test-only host. Runs the production ASP.NET Core pipeline over standard input/output.
// Requests still pass through routing, cookie authentication, antiforgery and authorization.
var repoRoot = Environment.CurrentDirectory;
var directory = Environment.GetEnvironmentVariable("ATLAS_TEST_DATA") ?? throw new InvalidOperationException("Set ATLAS_TEST_DATA to a disposable directory.");
var server = new PipeServer();
var sink = new RecordingHandler();
var sourceProbe = new RecordingHandler();
var app = AtlasHost.Build(["--DataDirectory", directory, "--DefaultPlan", Environment.GetEnvironmentVariable("ATLAS_TEST_PLAN") ?? "Scale"], b =>
{
    // Every test host gets a distinct target branch, including opted-in runs against the shared GitHub fixture.
    b.Configuration["GitRepositories"] = Environment.GetEnvironmentVariable("ATLAS_GIT_TEST_REMOTE") ?? Path.Combine(directory, "remote.git");
    b.Configuration["GitMainBranch"] = "atlas-test/" + Path.GetFileName(directory);
    b.Configuration["AiEndpoint"] = "https://ai.example.test/generate";
    b.Configuration["WebhookHosts"] = "hook.example.test";
    b.Configuration["SamlGatewaySecret"] = "fixture-only-gateway-secret-32-characters";
    b.Services.AddHttpClient("outbound").ConfigurePrimaryHttpMessageHandler(() => sink);
    b.Services.AddHttpClient("source-links").ConfigurePrimaryHttpMessageHandler(() => sourceProbe);
    b.Logging.ClearProviders();
    b.Services.AddSingleton<IServer>(server);
});
await app.StartAsync();
var store = app.Services.GetRequiredService<Repository>();
Console.WriteLine("{\"ready\":true}");
while (await Console.In.ReadLineAsync()is string line)
{
    try
    {
        var q = JsonNode.Parse(line)!.AsObject();
        string Get(string k, string d = "") => q[k]?.ToString() ?? d;
        object? result;
        switch (Get("op"))
        {
            // Run isolated production failure regressions through the existing contract runner.
            case "reliability":
                result = await ReliabilityChecks.Run(Get("scenario"));
                break;
            case "http":
                result = await server.Request(Get("method", "GET"), Get("url", "/"), Get("body"), q["headers"] as JsonObject);
                break;
            case "register":
            {
                var id = store.Register(Get("name", "Test Architect"), Get("email"), Get("password", "Test-password-123"), Get("org", "Example organization"), Get("invite"));
                if (Get("invite") == "")
                    store.Write(db =>
                    {
                        db.Organizations.Last().Plan = Get("plan", "Scale");
                        return true;
                    });
                result = id;
                break;
            }

            // Test bridge drives the production ticket, persistence and synchronization paths without exposing test endpoints.
            case "git-info":
                result = new { remote = app.Configuration["GitRepositories"], branch = app.Configuration["GitMainBranch"] };
                break;
            case "git-login":
                result = store.StartLogin(Get("user"));
                break;
            case "git-connect":
                store.Connect(q["session"]!.Deserialize<Session>(Data.Json)!, app.Configuration["GitRepositories"]!);
                result = true;
                break;
            case "git-open":
            case "git-status":
            {
                var s = q["session"]!.Deserialize<Session>(Data.Json)!;
                if (Get("op") == "git-open") store.OpenGit(s.Org, s.Login, s.User);
                var state = store.GitStatus(s);
                result = new { state.Branch, state.Pending, state.Error, conflicts = store.GitConflicts(s.User).Select(c => c.Branch) };
                break;
            }
            case "git-disconnect":
                store.Disconnect(q["session"]!.Deserialize<Session>(Data.Json)!);
                result = true;
                break;
            case "git-end":
                store.EndLogin(Get("login"));
                result = true;
                break;
            case "session":
                result = store.Read(db =>
                {
                    var user = db.Users.Single(x => x.Email == Get("email"));
                    var org = db.Organizations.First(o => o.Seats.Any(s => s.User == user.Id));
                    return new Session(user.Id, org.Id, org.Landscapes.First().Id);
                });
                break;
            case "command":
                result = store.Execute(q["session"]!.Deserialize<Session>(Data.Json)!, q["command"]!.Deserialize<Command>(Data.Json)!, q["expected"]?.GetValue<long>(), q["historyDiagram"]?.GetValue<string>() ?? "");
                break;
            case "calendar-period":
            {
                var zone=TimeZoneInfo.FindSystemTimeZoneById(Get("zone"));
                var window=ActivityPeriod.For(Get("period"),DateOnly.Parse(Get("today")),Get("from"),Get("through"));
                result=new { window.Valid, window.From, window.Through, matches=q["instants"]!.Deserialize<DateTimeOffset[]>()!.Select(t=>window.Includes(t,zone)).ToArray() };
                break;
            }
            case "graph":
                var graphSession = q["session"]!.Deserialize<Session>(Data.Json)!;
                result = store.ReadSession(graphSession, db => Repository.Resolve(db, graphSession).Graph);
                break;
            case "meta":
                result = store.Read(db =>
                {
                    var(o, m, l, g) = Repository.Resolve(db, q["session"]!.Deserialize<Session>(Data.Json)!);
                    return new
                    {
                        l.Drafts,
                        l.Versions,
                        l.Comments,
                        l.Visits,
                        l.DiagramEdits,
                        l.EditorHistory,
                        l.SourceChecks,
                        l.SourceWatches,
                        l.Revision,
                        l.Weekly,
                        o.Audit,
                        o.Deliveries,
                        m.Role
                    };
                });
                break;
            case "ai":
            {
                var session = q["session"]!.Deserialize<Session>(Data.Json)!;
                var(account, graph) = store.Read(db => (db.Users.Find(session.User), Repository.Resolve(db, session).Graph));
                result = await AiDescriptions.Generate(app.Configuration, app.Services.GetRequiredService<IHttpClientFactory>(), account, graph, q["ids"]!.Deserialize<string[]>()!, Get("mode", "detailed"));
                break;
            }

            case "source-response":
                sourceProbe.Responses[Get("url")] = (HttpStatusCode)q["status"]!.GetValue<int>();
                result = true;
                break;
            case "source-requests":
                result = sourceProbe.Requests.ToArray();
                break;
            case "check-links":
                await app.Services.GetRequiredService<RepositoryLinks>().Refresh(q["session"]!.Deserialize<Session>(Data.Json)!, Get("id"));
                result = true;
                break;
            case "watch-links":
                app.Services.GetRequiredService<RepositoryLinks>().Monitor(q["session"]!.Deserialize<Session>(Data.Json)!, Get("id"), q["enable"]!.GetValue<bool>());
                result = true;
                break;
            case "check-due":
                await app.Services.GetRequiredService<RepositoryLinks>().CheckDue(CancellationToken.None);
                result = true;
                break;
            case "object-timeline":
                var timelineSession = q["session"]!.Deserialize<Session>(Data.Json)!;
                result = store.Read(db => ObjectActivity.For(Repository.Resolve(db,timelineSession).Land,timelineSession.Version,Get("id")).ToArray());
                break;
            case "outgoing":
                result = sink.Requests.ToArray();
                break;
            case "tick":
            {
                var worker = app.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<Maintenance>().Single();
                await worker.Tick(CancellationToken.None);
                result = true;
                break;
            }

            case "due":
            {
                var session = q["session"]!.Deserialize<Session>(Data.Json)!;
                result = store.Read(db => Maintenance.Due(Repository.Resolve(db, session).Land, DateTimeOffset.Parse(Get("date"))));
                break;
            }

            case "tags":
            case "play":
            {
                var session = q["session"]!.Deserialize<Session>(Data.Json)!;
                var graph = store.Read(db => Repository.Resolve(db, session).Graph);
                using var scope = app.Services.CreateScope();
                await using var renderer = new InteractiveChecks(scope.ServiceProvider, app.Services.GetRequiredService<ILoggerFactory>());
                var actions = q["actions"]!.Deserialize<string[]>()!;
                result = Get("op") == "tags" ? await renderer.Tags(graph, Get("diagram"), actions) : await renderer.Play(graph, Get("flow"), actions);
                break;
            }

            case "quit":
                await app.StopAsync();
                await app.DisposeAsync();
                return;
            default:
                throw new Fault("Unknown harness operation.");
        }

        Console.WriteLine(JsonSerializer.Serialize(new { ok = true, value = result }, new JsonSerializerOptions(Data.Json) { WriteIndented = false }));
    }
    catch (Exception e)
    {
        Console.WriteLine(JsonSerializer.Serialize(new { ok = false, error = e.Message, status = e is Fault f ? f.Code : 500 }));
    }
}

await app.StopAsync();
await app.DisposeAsync();
sealed class PipeServer : IServer
{
    Func<IFeatureCollection, Task>? process;
    public IFeatureCollection Features { get; } = new FeatureCollection();

    public PipeServer()
    {
        Features.Set<IServerAddressesFeature>(new ServerAddressesFeature());
    }

    public Task StartAsync<TContext>(IHttpApplication<TContext> app, CancellationToken cancel)
        where TContext : notnull
    {
        process = async features =>
        {
            var context = app.CreateContext(features);
            Exception? error = null;
            try
            {
                await app.ProcessRequestAsync(context);
                await ((ResponseFeature)features.Get<IHttpResponseFeature>()!).Finish();
            }
            catch (Exception e)
            {
                error = e;
                throw;
            }
            finally
            {
                app.DisposeContext(context, error);
            }
        };
        return Task.CompletedTask;
    }

    public async Task<object> Request(string method, string url, string body, JsonObject? pairs)
    {
        var uri = new Uri(new Uri("http://localhost"), url);
        var bytes = Encoding.UTF8.GetBytes(body);
        var headers = new HeaderDictionary();
        headers["Host"] = "localhost";
        if (body != "")
            headers.ContentLength = bytes.Length;
        if (pairs != null)
            foreach (var p in pairs)
                headers[p.Key] = p.Value?.ToString();
        var input = new HttpRequestFeature
        {
            Method = method,
            Scheme = "http",
            Path = uri.AbsolutePath,
            QueryString = uri.Query,
            RawTarget = uri.PathAndQuery,
            Protocol = "HTTP/1.1",
            Headers = headers,
            Body = new MemoryStream(bytes)
        };
        var output = new MemoryStream();
        var response = new ResponseFeature();
        var features = new FeatureCollection();
        features.Set<IHttpRequestFeature>(input);
        features.Set<IHttpRequestBodyDetectionFeature>(new BodyDetection(bytes.Length > 0));
        features.Set<IHttpResponseFeature>(response);
        features.Set<IHttpResponseBodyFeature>(new StreamResponseBodyFeature(output));
        features.Set<IHttpConnectionFeature>(new HttpConnectionFeature { RemoteIpAddress = IPAddress.Loopback });
        await process!(features);
        return new
        {
            status = response.StatusCode,
            headers = response.Headers.ToDictionary(p => p.Key, p => p.Value.ToArray(), StringComparer.OrdinalIgnoreCase),
            body = Convert.ToBase64String(output.ToArray())
        };
    }

    public Task StopAsync(CancellationToken cancel) => Task.CompletedTask;
    public void Dispose()
    {
    }
}

sealed class ResponseFeature : IHttpResponseFeature
{
    public int StatusCode { get; set; } = 200;
    public string? ReasonPhrase { get; set; }
    public IHeaderDictionary Headers { get; set; } = new HeaderDictionary();
    public Stream Body { get; set; } = Stream.Null;
    public bool HasStarted { get; private set; }

    readonly Stack<(Func<object, Task> Fn, object State)> starting = new(), completed = new();
    public void OnStarting(Func<object, Task> f, object s) => starting.Push((f, s));
    public void OnCompleted(Func<object, Task> f, object s) => completed.Push((f, s));
    public async Task Finish()
    {
        foreach (var p in starting)
            await p.Fn(p.State);
        HasStarted = true;
        foreach (var p in completed)
            await p.Fn(p.State);
    }
}

sealed record BodyDetection(bool CanHaveBody) : IHttpRequestBodyDetectionFeature;
sealed class RecordingHandler : HttpMessageHandler
{
    public System.Collections.Concurrent.ConcurrentQueue<object> Requests { get; } = new();

    public System.Collections.Concurrent.ConcurrentDictionary<string, HttpStatusCode> Responses { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken cancel)
    {
        var body = req.Content == null ? "" : await req.Content.ReadAsStringAsync(cancel);
        Requests.Enqueue(new { url = req.RequestUri!.ToString(), headers = req.Headers.ToDictionary(p => p.Key, p => p.Value.First()), body });
        return new HttpResponseMessage(Responses.GetValueOrDefault(req.RequestUri!.AbsoluteUri, HttpStatusCode.OK))
        {
            Content = new StringContent("{\"choices\":[{\"message\":{\"content\":\"Generated fixture description\"}}]}", Encoding.UTF8, "application/json")
        };
    }
}
