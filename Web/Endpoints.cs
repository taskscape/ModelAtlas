using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using ModelAtlas.Core;

namespace ModelAtlas.Web;
public static class Endpoints
{
    public static string User(HttpContext c) => c.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw new Fault("Sign in first.", 401);
    static async Task SignIn(HttpContext c, string id, string method = "password")
    {
        // A fresh opaque ticket distinguishes simultaneous logins while letting tabs share their branch.
        var login = c.RequestServices.GetRequiredService<Repository>().StartLogin(id);
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id), new Claim(ClaimTypes.AuthenticationMethod, method),
            new Claim(Repository.LoginClaim, login)], CookieAuthenticationDefaults.AuthenticationScheme);
        await c.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
    }

    public static void Map(WebApplication app)
    {
        app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
        // A same-origin activity signal renews active browser sessions without treating idle SignalR traffic as use.
        app.MapPost("/account/activity", (HttpContext c, Repository store) => {
            if (c.Request.Headers["X-Atlas-Activity"] != "1") return Results.BadRequest();
            store.Touch(c.User.FindFirstValue(Repository.LoginClaim) ?? "", User(c));
            return Results.NoContent();
        }).RequireAuthorization();
        app.MapPost("/account/{operation}", async (string operation, HttpContext c, Repository store, IAntiforgery anti, IConfiguration config) =>
        {
            await anti.ValidateRequestAsync(c);
            var f = await c.Request.ReadFormAsync();
            var invite = f["invitation"].ToString();
            string back = operation == "register" ? "/register" : "/signin";
            if (invite != "")
                back = "/join/" + Uri.EscapeDataString(invite) + (operation == "register" ? "?mode=register" : "");
            try
            {
                if (operation == "logout")
                {
                    // Close all branches owned by this login, even when the final push must wait for connectivity.
                    store.EndLogin(c.User.FindFirstValue(Repository.LoginClaim) ?? "");
                    await c.SignOutAsync();
                    return Results.LocalRedirect("/signin");
                }

                if (operation == "unlock")
                {
                    var token = f["token"].ToString();
                    var password = f["password"].ToString();
                    var share = store.Read(db => db.Organizations.Where(o => o.Sharing).SelectMany(o => o.Landscapes).SelectMany(l => l.Shares).FirstOrDefault(s => s.Id == token));
                    Data.Check(share != null && share.Protection == "Password" && Data.Passwords.VerifyHashedPassword(token, share.Password, password) != PasswordVerificationResult.Failed, "Incorrect link password.", 403);
                    var protector = c.RequestServices.GetRequiredService<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>().CreateProtector("share-grant");
                    var ticket = Convert.ToBase64String(protector.Protect(Encoding.UTF8.GetBytes(token)));
                    c.Response.Cookies.Append("Share." + token, ticket, new() { HttpOnly = true, SameSite = SameSiteMode.Lax, Secure = c.Request.IsHttps, MaxAge = TimeSpan.FromHours(4) });
                    return Results.LocalRedirect("/share/" + token);
                }

                Data.Check(operation is "register" or "login", "Unknown account operation.", 404);
                var id = operation == "register" ? store.Register(f["name"].ToString(), f["email"].ToString(), f["password"].ToString(), f["organization"].ToString(), invite) : store.Login(f["email"].ToString(), f["password"].ToString());
                if (operation == "login" && invite != "")
                    store.Write(db =>
                    {
                        Repository.Accept(db, db.Users.Find(id), invite);
                        return true;
                    });
                if (operation == "register" && invite == "" && config["DefaultPlan"] is string plan)
                    store.Write(db =>
                    {
                        db.Organizations.Last(o => o.Seats.Any(s => s.User == id)).Plan = Rules.Choice(plan, "Free", "Growth", "Scale", "Enterprise");
                        return true;
                    });
                var target = f["returnUrl"].ToString();
                await SignIn(c, id);
                return Results.LocalRedirect(target.StartsWith("/share/") ? target : "/");
            }
            catch (Fault e)
            {
                if (operation == "unlock")
                    return Results.LocalRedirect("/share/" + Uri.EscapeDataString(f["token"].ToString()) + "?error=Incorrect+password");
                return Results.LocalRedirect(back + (back.Contains('?') ? "&" : "?") + "error=" + Uri.EscapeDataString(e.Message));
            }
        }).RequireRateLimiting("accounts");
        app.MapGet("/account/federated", async (HttpContext c, Repository repo, IConfiguration config) =>
        {
            var secret = config["SamlGatewaySecret"];
            var actual = c.Request.Headers["X-Atlas-Gateway"].ToString();
            Data.Check(secret?.Length >= 32 && CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(secret)), SHA256.HashData(Encoding.UTF8.GetBytes(actual))), "A configured SAML gateway is required.", 403);
            var email = Repository.Email(c.Request.Headers["X-Atlas-Verified-Email"].ToString());
            var user = repo.Read(db => db.Users.SingleOrDefault(x => x.Email == email));
            Data.Check(user != null, "Enroll this account first.", 403);
            var allowed = repo.Read(db => db.Organizations.Any(o => o.Plan != "Free" && o.FederatedDomains.Contains(email.Split('@').Last()) && o.Seats.Any(s => s.User == user!.Id)));
            Data.Check(allowed, "Configure this email domain for federated membership.", 403);
            await SignIn(c, user!.Id, "saml");
            return Results.LocalRedirect("/");
        });
        app.MapGet("/download/{org}/{land}/{version}/{format}", (string org, string land, string version, string format, string? scope, string? orientation, string? domain, HttpContext c, Repository repo) =>
        {
            // Browser exports must read exactly the branch displayed in the workspace.
            var session = new Session(User(c), org, land, version, Login: c.User.FindFirstValue(Repository.LoginClaim) ?? "");
            // A disconnected download must not leave a remote fetch running for its full timeout.
            repo.OpenGit(org, session.Login, session.User, c.RequestAborted);
            return repo.ReadSession(session, db =>
            {
                var(o, seat, l, g) = Repository.Resolve(db, session);
                Download f;
                if (format == "history.csv" || format == "audit.csv")
                {
                    Data.Check(format != "audit.csv" || seat.Role == "Admin" && o.Plan is "Scale" or "Enterprise", "Audit access denied.", 403);
                    var entries = format == "history.csv"
                        ? ObjectActivity.History(o, l).Select(item => item.Entry with { Action = item.Action, Domain = item.Domain })
                        : o.Audit.AsEnumerable();
                    entries = entries.Where(e => string.IsNullOrEmpty(domain) || e.Domain == domain);
                    var csv = Exports.Csv(new[] { new[] { "Date", "User", "Action", "Landscape", "Source", "Domain" } }.Concat(entries.Select(e => new[] { e.Time.ToString("O"), db.Users.FirstOrDefault(u => u.Id == e.User)?.Name ?? e.User, e.Action, e.Land, e.Source, e.Domain })));
                    f = new(Encoding.UTF8.GetBytes(csv), "text/csv", format);
                }
                else if (format is "mermaid" or "plantuml" or "text")
                {
                    f = new(Encoding.UTF8.GetBytes(Exports.Sequence(g, g.Flows.Find(scope ?? ""), format)), "text/plain", "flow." + (format == "mermaid" ? "mmd" : format == "plantuml" ? "puml" : "txt"));
                }
                else
                {
                    var what = scope ?? "landscape";
                    Data.Check(o.Plan != "Free" || what == "landscape" || g.Diagrams.Any(x => x.Id == what), "Scoped exports require Growth.", 403);
                    // Resolve the authenticated session's graph first so a historical brief cannot pick up live model edits.
                    f = format == "system-brief" ? SystemBrief.File(g, l, o, version, what)
                        : Exports.File(g, format, what, orientation ?? "Portrait", o.Teams);
                }

                return Results.File(f.Bytes, f.Type, f.Name);
            });
        });
        app.MapGet("/v1/landscapes/{land}/versions/{version}/{resource}", (string land, string version, string resource, HttpContext c, Repository repo) =>
        {
            var s = ApiSession(c, repo, land, version, false, resource == "export" ? "export" : "read");
            return repo.Read(db =>
            {
                var(org, _, _, g) = Repository.Resolve(db, s);
                if (resource == "export")
                {
                    var f = Exports.File(g, "json", "landscape", teams: org.Teams);
                    return Results.File(f.Bytes, f.Type, f.Name);
                }

                return Results.Json(Resource(g, resource));
            });
        });
        // Inspect the same source mapping as the editor without committing a graph, audit event or import job.
        app.MapPost("/v1/landscapes/{land}/versions/{version}/diagram-source/preview", (string land, string version, Command command, HttpContext c, Repository repo) =>
        {
            command.Validate();
            var session = ApiSession(c,repo,land,version,false,"read");
            return repo.Read(db =>
            {
                var (org, seat, _, graph) = Repository.Resolve(db,session);
                return Results.Json(DiagramSource.Preview(graph,command,org,seat));
            });
        });
        app.MapPost("/v1/landscapes/{land}/versions/{version}/commands", (string land, string version, Command command, HttpContext c, Repository repo) =>
        {
            // Reject invalid JSON shapes as client errors before quota metering or model execution.
            command.Validate();
            var s = ApiSession(c, repo, land, version, true, "write");
            Data.Check(ModelWrite.Contains(command.Action), "Use a model operation.", 403);
            return Results.Json(repo.Execute(s, command));
        });
        app.MapPost("/v1/landscapes/{land}/versions/{version}/import", async (string land, string version, bool? prune, HttpContext c, Repository repo, ImportJobs jobs) =>
        {
            var s = ApiSession(c, repo, land, version, true, "import");
            Data.Check(version == "latest", "Import into latest.");
            Data.Check(Repository.Resolve(repo.Read(db => db), s).Seat.Role == "Admin", "Administrator access required.", 403);
            using var r = new StreamReader(c.Request.Body);
            var raw = await r.ReadToEndAsync();
            Data.Check(raw.Length <= 2_000_000, "Import exceeds two megabytes.");
            var job = jobs.Enqueue(s, new("import", new() { ["payload"] = raw, ["prune"] = (prune == true).ToString() }));
            return Results.Accepted($"/v1/landscapes/{land}/versions/{version}/import/{job.Id}", new { id = job.Id, status = job.Status });
        });
        app.MapGet("/v1/landscapes/{land}/versions/{version}/import/{id}", (string land, string version, string id, HttpContext c, Repository repo, ImportJobs jobs) =>
        {
            var j = jobs.Get(ApiSession(c, repo, land, version, false, "read"), id);
            return Results.Ok(new { j.Id, j.Status, j.Error });
        });
        app.MapPost("/mcp", (HttpContext c, Repository r) => Mcp.Handle(c, r));
        app.MapGet("/v1/openapi.json", () => Results.File(Path.Combine(app.Environment.ContentRootPath, "docs", "openapi.json"), "application/json"));
    }

    public static readonly string[] ModelWrite = ["diagram-group", "assign-diagram-group", "remove-diagram-group", "diagram-from-source", "domain", "object", "remove-object", "duplicate-objects", "detach-connection", "remove-connection", "remove-flow", "diagram", "duplicate-diagram", "duplicate-flow", "move", "place", "unplace", "connection", "reuse-connection", "batch-connections", "taxonomy", "flow", "step", "step-operation", "decision", "pin"];
    public static object Resource(Graph g, string name) => name switch
    {
        "objects" => g.Objects,
        "connections" => g.Connections,
        "diagrams" => g.Diagrams,
        "diagram-groups" => g.DiagramGroups,
        "flows" => g.Flows,
        // API readers need the same predecessor identity as the workspace and published brief.
        "decisions" => g.Decisions.Select(d => new { d.Id, d.Name, d.Summary, d.Description, d.Context, d.Choice, d.Consequences, d.Related, d.Supersedes, d.Created, status = d.Status switch
        {
            "Approved" => "accepted",
            "Rejected" => "rejected",
            _ => "draft"
        } }),
        "domains" => g.Domains,
        "taxonomy" => g.Taxonomy,
        _ => throw new Fault("Resource not found.", 404)};
    public static Session ApiSession(HttpContext c, Repository repo, string? land, string version, bool write, string meter, bool mcp = false)
    {
        var bearer = c.Request.Headers.Authorization.ToString();
        var raw = bearer.StartsWith("Bearer ") ? bearer[7..] : c.Request.Headers["X-API-Key"].ToString();
        Data.Check(raw != "", "API credential required.", 401);
        return repo.Write(db =>
        {
            var hash = Data.Hash(raw);
            var o = db.Organizations.FirstOrDefault(org => org.Keys.Any(k => k.Hash == hash)) ?? throw new Fault("Invalid credential.", 401);
            var k = o.Keys.Single(k => k.Hash == hash);
            Data.Check(o.Plan != "Free" && (!write || k.Write) && (!mcp || !write || o.McpWrite), "Credential lacks this permission.", 403);
            Data.Check(land == null || k.Land == land, "Credential belongs to a different landscape.", 403);
            var s = new Session(k.User, o.Id, k.Land, version, mcp ? "MCP" : "API", k.Id);
            Repository.Resolve(db, s);
            var month = DateTime.UtcNow.ToString("yyyy-MM") + "-" + meter;
            var max = (o.Plan, meter) switch
            {
                ("Growth", "read") => 10000,
                ("Growth", "write") => 1000,
                ("Growth", "import" or "export") => 5,
                ("Scale", "import" or "export") => 500,
                _ => int.MaxValue
            };
            int count = o.Usage.GetValueOrDefault(month);
            Data.Check(count < max, "Monthly " + meter + " quota reached.", 429);
            o.Usage[month] = count + 1;
            return s;
        });
    }
}
