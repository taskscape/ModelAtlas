using System.Security.Claims;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using ModelAtlas.Components;
using ModelAtlas.Core;

#pragma warning disable BL0006 // Inspect component frames to dispatch production canvas and inspector events.

internal static class EditorRecoveryChecks
{
    // Keep the actual rendered editor alive across failures rather than testing only a detached exception helper.
    internal static async Task Run(string directory, bool boundaryOnly, bool deliveries = false)
    {
        bool fail = false;
        using var store = new Repository(directory, null, (source, target) =>
        {
            if (fail) throw new IOException("Injected editor storage outage");
            File.Move(source, target, true);
        });
        var user = store.Register("Editor", "editor@example.test", "Test-password-123", "Editor recovery");
        var session = store.Read(db => new Session(user, db.Organizations[0].Id, db.Organizations[0].Landscapes[0].Id));
        var login = store.StartLogin(user);
        store.Execute(session, new Command("object", new() { ["name"] = "Commerce platform", ["link"] = "https://github.com/dotnet/runtime" }, "commerce"));
        if (deliveries) store.Write(db =>
        {
            // Reproduce the inaccessible recovery control: fifty blocked jobs precede a later exhausted delivery.
            var org = db.Organizations[0];
            org.Hooks = [new Hook { Id = "blocked", Name = "Blocked destination", Url = "https://blocked.test/hook" },
                new Hook { Id = "healthy", Name = "Recovered destination", Url = "https://healthy.test/hook" }];
            for (int i = 0; i < 51; i++) org.Deliveries.Add(new Delivery { Id = i == 50 ? "later-failure" : "blocked-" + i,
                Hook = i == 50 ? "healthy" : "blocked", Status = i == 50 ? "Exhausted" : "Blocked",
                Created = DateTimeOffset.UtcNow.AddMinutes(i - 100), Payload = "{}" });
            return true;
        });
        var navigation = new FixedNavigation($"http://localhost/?org={session.Org}&land={session.Land}&tab={(deliveries ? "Settings" : "Diagram")}&item=context");
        await using var app = AtlasHost.Build(["--DataDirectory", directory], b =>
        {
            b.Logging.ClearProviders();
            b.Services.AddSingleton(store);
            b.Services.AddScoped<AuthenticationStateProvider>(_ => new FixedAuth(user, login));
            b.Services.AddSingleton<NavigationManager>(navigation);
            b.Services.AddSingleton<IJSRuntime, NoopJs>();
            b.Services.AddHttpClient("source-links").ConfigurePrimaryHttpMessageHandler(() => new SourceHandler());
        });
        using var scope = app.Services.CreateScope();
        await using var renderer = new RecoveryRenderer(scope.ServiceProvider, app.Services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            if (boundaryOnly)
            {
                await renderer.Render(typeof(EditorBoundary), new Dictionary<string, object?>
                {
                    ["ChildContent"] = (RenderFragment)(builder => { builder.OpenComponent<ThrowingChild>(0); builder.CloseComponent(); })
                });
                await renderer.Click("Throw");
                Require(renderer.Text.Contains("The view could not be displayed"), "Unexpected event exception escaped the interactive boundary");
                Require(renderer.Errors.Count == 0, "Boundary faulted the circuit renderer");
                await renderer.Click("Reload workspace");
                Require(navigation.LastNavigationForced, "Boundary recovery reused the failed route subtree");
                return;
            }
            // The test renderer supplies the interactive tree directly; render-mode endpoint markers belong to Kestrel.
            await renderer.Render(typeof(EditorBoundary), new Dictionary<string, object?>
            {
                ["ChildContent"] = (RenderFragment)(builder => { builder.OpenComponent<Workspace>(0); builder.CloseComponent(); })
            });
            var editor = renderer.Component<Workspace>();
            if (deliveries)
            {
                Require(!renderer.Text.Contains("later-failure"), "Initial page was not bounded");
                await renderer.Click("Next delivery page");
                Require(renderer.Text.Contains("later-failure"), "Pagination hid the 51st delivery");
                await renderer.Change("Delivery status", "replay");
                Require(renderer.Text.Contains("later-failure") && !renderer.Text.Contains("blocked-0"), "Failure filtering did not reach later retained work");
                // Use the real administrator action; replay removes this row from the filtered result and clamps the page.
                await renderer.Click("Replay delivery");
                Require(store.Read(db => db.Organizations[0].Deliveries.Single(d => d.Id == "later-failure").Status) == "Pending", "Replay did not persist");
                Require(!renderer.Text.Contains("later-failure"), "Replayed delivery remained in the failed-only filter");
                await renderer.Change("Delivery status", "");
                await renderer.Click("Next delivery page");
                Require(renderer.Text.Contains("later-failure"), "All-status pagination lost a replayed job");
                store.Write(db => { db.Organizations[0].Deliveries.RemoveAll(d => d.Status == "Blocked"); return true; });
                Require(renderer.Text.Contains("later-failure"), "Background queue shrink left the editor on an empty page");
                Require(renderer.Errors.Count == 0 && ReferenceEquals(editor, renderer.Component<Workspace>()), "Delivery recovery replaced or faulted the editor");
                return;
            }
            var origin = store.Read(db => db.Organizations[0].Landscapes[0].Model.Diagrams.Find("context").Places[0]);
            fail = true;
            await renderer.Component<Canvas>().MoveSelection([origin], 10, 0);
            Require(renderer.Text.Contains("Storage is temporarily unavailable"), "Canvas storage failure was not shown in place");
            Require(store.Read(db => db.Organizations[0].Landscapes[0].Model.Diagrams.Find("context").Places[0].X) == origin.X, "Failed drag changed persisted coordinates");
            fail = false;
            await renderer.Component<Canvas>().MoveSelection([origin], 10, 0);
            var moved = store.Read(db => db.Organizations[0].Landscapes[0].Model.Diagrams.Find("context").Places[0]);
            Require(moved.X == origin.X + 10, "Same editor could not save after storage recovered");
            // Dispatch the production undo button; failed undo must retain its history position for a later retry.
            fail = true;
            await renderer.Click("Undo");
            Require(store.Read(db => db.Organizations[0].Landscapes[0].Model.Diagrams.Find("context").Places[0].X) == moved.X, "Failed undo changed the model");
            fail = false;
            await renderer.Click("Undo");
            Require(store.Read(db => db.Organizations[0].Landscapes[0].Model.Diagrams.Find("context").Places[0].X) == origin.X, "Undo did not recover");
            await renderer.Component<Canvas>().InspectItem("commerce");
            fail = true;
            await renderer.Change("Check hourly", true);
            await renderer.Click("Check GitHub links");
            Require(renderer.Text.Contains("Storage is temporarily unavailable"), "Inspector storage error was not shown");
            fail = false;
            await renderer.Change("Check hourly", true);
            await renderer.Click("Check GitHub links");
            Require(store.Read(db => db.Organizations[0].Landscapes[0].SourceWatches.ContainsKey("commerce")), "Monitoring did not recover");
            Require(ReferenceEquals(editor, renderer.Component<Workspace>()) && renderer.Errors.Count == 0, "Storage failure replaced or faulted the editor");
        });
    }

    static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    sealed class FixedAuth(string user, string login) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(new ClaimsPrincipal(
            new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user), new Claim(Repository.LoginClaim, login)], "test"))));
    }
    sealed class FixedNavigation : NavigationManager
    {
        internal bool LastNavigationForced { get; private set; }
        internal FixedNavigation(string uri) => Initialize("http://localhost/", uri);
        protected override void NavigateToCore(string uri, bool forceLoad) { LastNavigationForced = forceLoad; Uri = ToAbsoluteUri(uri).ToString(); NotifyLocationChanged(false); }
    }
    sealed class NoopJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => InvokeAsync<T>(identifier, CancellationToken.None, args);
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancel, object?[]? args) => ValueTask.FromResult(identifier == "atlas.timeZone" ? (T)(object)"UTC" : default!);
    }
    sealed class SourceHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken cancel) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK));
    }
    sealed class ThrowingChild : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "button");
            builder.AddAttribute(1, "onclick", EventCallback.Factory.Create(this, () => throw new InvalidOperationException("Injected unexpected event failure")));
            builder.AddContent(2, "Throw"); builder.CloseElement();
        }
    }

    sealed class RecoveryRenderer(IServiceProvider services, ILoggerFactory logger) : Renderer(services, logger)
    {
        internal List<Exception> Errors { get; } = [];
        int root;
        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();
        protected override Task UpdateDisplayAsync(in RenderBatch batch) => Task.CompletedTask;
        protected override void HandleException(Exception error) => Errors.Add(error);
        internal Task Render(Type type, Dictionary<string, object?>? parameters = null)
        {
            root = AssignRootComponentId(InstantiateComponent(type));
            return RenderRootComponentAsync(root, ParameterView.FromDictionary(parameters ?? []));
        }
        IEnumerable<RenderTreeFrame> Frames(int id)
        {
            var frames = GetCurrentRenderTreeFrames(id);
            foreach (var frame in frames.Array.Take(frames.Count))
            {
                yield return frame;
                if (frame.FrameType == RenderTreeFrameType.Component)
                    foreach (var child in Frames(frame.ComponentId)) yield return child;
            }
        }
        internal T Component<T>() where T : IComponent => Frames(root).Where(f => f.FrameType == RenderTreeFrameType.Component).Select(f => f.Component).OfType<T>().First();
        internal string Text => string.Join(" ", Frames(root).Where(f => f.FrameType is RenderTreeFrameType.Text or RenderTreeFrameType.Markup)
            .Select(f => f.FrameType == RenderTreeFrameType.Text ? f.TextContent : f.MarkupContent));
        internal Task Click(string label) => Event("button", "onclick", label, new MouseEventArgs());
        internal Task Change(string label, object value) => Event("label", "onchange", label, new ChangeEventArgs { Value = value });
        Task Event(string element, string eventName, string label, EventArgs args)
        {
            foreach (var component in Frames(root).Where(f => f.FrameType == RenderTreeFrameType.Component).Select(f => f.ComponentId).Prepend(root).Distinct())
            {
                var frames = GetCurrentRenderTreeFrames(component);
                for (int i = 0; i < frames.Count; i++)
                {
                    var frame = frames.Array[i];
                    if (frame.FrameType != RenderTreeFrameType.Element || frame.ElementName != element) continue;
                    var subtree = frames.Array.Skip(i + 1).Take(frame.ElementSubtreeLength - 1).ToArray();
                    var text = string.Concat(subtree.Where(f => f.FrameType == RenderTreeFrameType.Text).Select(f => f.TextContent));
                    var aria = subtree.FirstOrDefault(f => f.FrameType == RenderTreeFrameType.Attribute && f.AttributeName == "aria-label").AttributeValue?.ToString();
                    var title = subtree.FirstOrDefault(f => f.FrameType == RenderTreeFrameType.Attribute && f.AttributeName == "title").AttributeValue?.ToString();
                    if (text != label && aria != label && title != label) continue;
                    var handler = subtree.FirstOrDefault(f => f.FrameType == RenderTreeFrameType.Attribute && f.AttributeName == eventName).AttributeEventHandlerId;
                    if (handler != 0) return DispatchEventAsync(handler, null, args);
                }
            }
            throw new InvalidOperationException("Editor event was unavailable: " + label + "; renderer errors: " + string.Join(";", Errors));
        }
    }
}
