using ModelAtlas.Components;
using ModelAtlas.Core;
using ModelAtlas.Web;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;

var app = AtlasHost.Build(args);
app.Run();
public partial class Program
{
}

public static class AtlasHost
{
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ApplicationName = typeof(AtlasHost).Assembly.GetName().Name });
        // A source build also needs the framework assets when launched without a Development profile.
        builder.WebHost.UseStaticWebAssets();
        var directory = Path.GetFullPath(builder.Configuration["DataDirectory"] ?? Path.Combine(builder.Environment.ContentRootPath, "Data"));
        // The repository owns the durable Git queue. Its worker resumes pending pushes after restarts.
        // Notification failures stay observable without being reported to callers as failed durable saves.
        builder.Services.AddSingleton(p => new Repository(directory, builder.Configuration, p.GetRequiredService<ILogger<Repository>>()));
        builder.Services.AddHostedService<GitSessionWorker>();
        builder.Services.AddDataProtection().SetApplicationName("ModelAtlas").PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(directory, "keys")));
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
        {
            o.Cookie.Name = "Atlas.Session";
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Lax;
            o.LoginPath = "/signin";
            // The server ticket enforces ten hours of inactivity for HTTP and long-lived Blazor circuits.
            o.ExpireTimeSpan = TimeSpan.FromHours(10);
            o.Events.OnValidatePrincipal = ctx => {
                var store = ctx.HttpContext.RequestServices.GetRequiredService<Repository>();
                var principal = ctx.Principal;
                if (!store.IsActive(principal?.FindFirst(Repository.LoginClaim)?.Value ?? "",
                    principal?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "")) ctx.RejectPrincipal();
                return Task.CompletedTask;
            };
            o.Events.OnRedirectToLogin = ctx =>
            {
                if (ctx.Request.Path.StartsWithSegments("/api"))
                    ctx.Response.StatusCode = 401;
                else
                    ctx.Response.Redirect(ctx.RedirectUri);
                return Task.CompletedTask;
            };
        });
        builder.Services.AddAuthorization();
        builder.Services.AddCascadingAuthenticationState();
        builder.Services.AddRazorComponents().AddInteractiveServerComponents().AddHubOptions(o => o.MaximumReceiveMessageSize = 2_500_000);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddHttpClient("outbound", c => c.Timeout = TimeSpan.FromSeconds(15)).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        builder.Services.AddHttpClient("source-links", c => {
            c.Timeout = TimeSpan.FromSeconds(8);
            c.DefaultRequestHeaders.UserAgent.ParseAdd("ModelAtlas/1.0");
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        builder.Services.AddSingleton<RepositoryLinks>();
        builder.Services.AddHostedService(p => p.GetRequiredService<RepositoryLinks>());
        builder.Services.AddHostedService<Maintenance>();
        // The sender owns SMTP transport; the hosted dispatcher owns durable retry and terminal states.
        builder.Services.AddSingleton<IInvitationSender, SmtpInvitationSender>();
        builder.Services.AddHostedService<InvitationMail>();
        builder.Services.AddSingleton<Presence>();
        builder.Services.AddSingleton<ImportJobs>();
        builder.Services.AddHostedService(p => p.GetRequiredService<ImportJobs>());
        builder.Services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = 429;
            o.AddPolicy("accounts", c => RateLimitPartition.GetFixedWindowLimiter(c.Connection.RemoteIpAddress?.ToString() ?? "local", _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1) }));
        });
        builder.Services.Configure<FormOptions>(o => o.ValueLengthLimit = 2_100_000);
        configure?.Invoke(builder);
        var app = builder.Build();
        app.Use(async (ctx, next) =>
        {
            try
            {
                await next();
            }
            catch (Microsoft.AspNetCore.Antiforgery.AntiforgeryValidationException)when (!ctx.Response.HasStarted)
            {
                ctx.Response.StatusCode = 400;
                await ctx.Response.WriteAsJsonAsync(new { error = "Invalid form token. Reload the page and retry." });
            }
            catch (Fault e)when (!ctx.Response.HasStarted)
            {
                ctx.Response.StatusCode = e.Code;
                await ctx.Response.WriteAsJsonAsync(new { error = e.Message });
            }
            // Manual JSON readers (for example MCP) need the same safe 400 response as bound REST inputs.
            catch (System.Text.Json.JsonException) when (!ctx.Response.HasStarted)
            {
                ctx.Response.StatusCode = 400;
                await ctx.Response.WriteAsJsonAsync(new { error = "Invalid JSON request." });
            }
        });
        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Path.StartsWithSegments("/share"))
            {
                ctx.Response.OnStarting(() =>
                {
                    ctx.Response.Headers.Remove("X-Frame-Options");
                    var policy = ctx.Response.Headers.ContentSecurityPolicy.ToString().Split(';', StringSplitOptions.RemoveEmptyEntries).Where(x => !x.TrimStart().StartsWith("frame-ancestors", StringComparison.OrdinalIgnoreCase));
                    ctx.Response.Headers.ContentSecurityPolicy = string.Join("; ", policy.Append("frame-ancestors " + (app.Configuration["EmbedAncestors"] ?? "'self' https:")));
                    return Task.CompletedTask;
                });
            }

            await next();
        });
        app.UseStaticFiles();
        app.UseRouting();
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseAntiforgery();
#if NET10_0_OR_GREATER
app.MapStaticAssets();
#endif
        Endpoints.Map(app);
#if NET10_0_OR_GREATER
app.MapRazorComponents<App>().AddInteractiveServerRenderMode(o=>o.DisableWebSocketCompression=true);
#else
        app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
#endif
        return app;
    }
}
