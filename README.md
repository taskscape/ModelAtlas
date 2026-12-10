# Model Atlas

Model Atlas is a C# and Blazor Server implementation of the IcePanel functional specification. It starts with a fictional commerce landscape. A user can model a system once, place it on several diagrams, follow a checkout flow, and review a proposed change in an isolated draft. Accounts and architecture data persist in local files.

## Start the application

Install the .NET 10 SDK. From the directory containing `ModelAtlas.csproj`, run:

```sh
dotnet run -- --urls http://localhost:5187
```

Open [the application](http://localhost:5187), choose **Create an account**, enter an organization and sign in. The first member administers the new organization. Open **Commerce context** from the overview. Double-click **Commerce platform** to open its app diagram. In **Flows**, open **Checkout** to play its request sequence. **Settings → Organization settings** controls the local plan, sharing and membership policies.

Normal first-time builds restore NuGet packages, including the .NET 10 Blazor client assets. The project also supports `-p:AtlasTarget=net8.0` for compatibility testing. Use the supported .NET 10 target for a new deployment.

## Edit a model in context

Select a diagram object or connection to open its inspector. Use **Edit object** or **Edit connection** to update the shared model. **View dependencies** opens the selected object's incoming and outgoing relationships. You can inspect the other endpoint or edit the relationship there.

From a diagram, use **View actions → New flow** to describe a scenario. Select a connection during playback to add a message step, or a participant to add a process step. Use **Edit current step**, drag a step grip, or use **Up** and **Down** to revise the sequence. To remove an item, the inspector distinguishes removing a relationship from this view and deleting it from the model. The removal dialog lists the affected views and message count.

## Explore and review architecture

Open **Model viewer** to start with the landscape. Use the magnifier on a system or app to explore its contents. Select a line to see the model connections it represents and follow links to authored diagrams. **Show all levels** displays the full inventory together.

On an authored diagram or flow, open **Tags** and select a tag group. Pin a color to label matching objects and connections, choose **Focus** to keep matches and their immediate neighbors, or **Hide** to remove matches from the presentation. **Clear perspective** restores the whole view. Pin tags before creating a share link to open the shared diagram with those colors.

Use **New draft** on a diagram to stay on that diagram in the new draft. **Review diagram changes** lists edits to that view and its model objects, connections and flows. **View starting diagram** opens the read-only baseline for comparison.

## Organize diagrams and review activity

In **Diagrams**, choose **Organize** on a row to assign it to an existing group, create a group, or return it to **Ungrouped**. **Group rows** shows collapsible sections. Select a group in the catalog filter to rename or remove it. Removing a group returns its diagrams to **Ungrouped**, preserving their layouts, C4 parents and flows. Groups belong to the working version and follow diagrams into copies, drafts and snapshots.

**Activity period** controls the sortable **Views** and **Edits** columns. Choose a calendar preset or an inclusive custom date range. Dates use the browser’s time zone, and weeks start on Monday. Opening a diagram in the workspace records one view. A successful change to placements, diagram properties, catalog membership, placed objects, displayed connections or flows counts once for each affected diagram. Opening a flow has its own visit count. Live, draft and snapshot visits are recorded separately. Existing workspaces retain their dated visits. Edit totals begin when the tracking feature is installed.

## Tests and verification

```sh
dotnet build tests/Checks/Checks.csproj
npm install
npx playwright install chromium
npm test
```

The `contract` project uses the Playwright test runner and starts an isolated copy of the real application for each test. The tests exercise HTTP requests, the command service, JSON persistence and actual Blazor flow-player events. The HTTP transport runs inside the server process. The `chromium` project launches a real browser against Kestrel on port 5197 and exercises the application through its controls. Both projects use disposable stores with fictional accounts. The included continuous integration workflow runs both suites on Linux.

Run `npm run test:contract` or `npm run test:browser` separately. Set `CHROME_BIN` to an installed Chromium-compatible browser executable to select it explicitly. An alternate .NET target must be set consistently during the build and test runs, for example `AtlasTarget=net8.0 npm test` on macOS or Linux.

[Verification and requirement coverage](docs/verification.md) · [Test results](docs/test-results.json) · [Specification and acceptance scenarios](docs/requirements.json) · [Research and signed-in recheck](docs/research.md)

## Data and deployment

The process creates `Data/workspace.json` on the first write. It stores accounts, salted password hashes, seats, invitations, landscape models, discussions, drafts, snapshots, credentials, import jobs, pending deliveries and audit entries. The ASP.NET Core data-protection key ring lives under `Data/keys/`. Set `DataDirectory` to an absolute path on durable storage. Keep that directory outside the web root and give the service account exclusive write access.

One running application owns the directory. Each command validates its changes against a private copy and replaces the JSON file atomically after flushing it. Editors use revision checks to detect stale forms. Independent draft changes can merge, while conflicting changes to the same entity require review. The event outbox and queued imports survive restarts. Stop the application and back up the entire data directory, including its key ring. The supported deployment topology is one application process per data directory.

To publish a release, run `dotnet publish ModelAtlas.csproj -c Release -o ../atlas-publish`. Run the published application from that directory behind an HTTPS reverse proxy with WebSocket support for Blazor circuits. Users must be able to reconnect to the process holding their interactive session.

## Optional integrations

| Configuration | Behavior |
| --- | --- |
| `DefaultPlan` | Initial organization entitlement for registration. Accepted values are Free, Growth, Scale and Enterprise. The default is Growth. Plan changes are local administrative actions. |
| `PublicUrl`, `SmtpHost`, `SmtpPort`, `SmtpFrom`, `SmtpUser`, `SmtpPassword` | Enables invitation delivery through a Simple Mail Transfer Protocol (SMTP) relay using Transport Layer Security. Invitations also provide a single-use link for manual delivery. |
| `SamlGatewaySecret` | Connects a Security Assertion Markup Language (SAML) 2.0 identity proxy. Set a random deployment secret of at least 32 characters. Configure federated domains in the organization and enroll the account. The proxy validates the assertion, including issuer, signature, audience and expiry, strips inbound identity headers, and forwards the verified identity to `/account/federated` with `X-Atlas-Gateway` and `X-Atlas-Verified-Email`. Restrict access to that route to the proxy. The application does not implement its own SAML assertion processor. |
| `WebhookHosts` | Comma-separated HTTPS destination hostnames the deployment accepts for webhook delivery. Register the URL under **Settings → Webhooks**. Verify the hexadecimal HMAC-SHA256 signature across the timestamp, a period and the exact UTF-8 request body using the one-time signing secret. |
| `AiEndpoint`, `AiModel`, `AiKey` | Connects an OpenAI-compatible chat-completions endpoint. After personal opt-in, an author can request a short or detailed description, or summarize selected objects. The provider receives documentation and relationship context for the selection. |
| `EmbedAncestors` | Configures the Content Security Policy frame-parent allowlist on share pages. The default permits the same origin and HTTPS parents. Password or organization-protected embeds also depend on browser cookie policy. |

Supply secrets through the deployment’s configuration provider or environment. The repository contains synthetic test credentials only. The membership file records the assigned billing entitlement. Payment processing, managed regional hosting and commercial subscription provisioning require external services.

## Architecture and interfaces

| Directory | Responsibility |
| --- | --- |
| `Components/` | Blazor workspace, diagram canvas, catalog views, editing forms, account screens, share gates and flow playback. |
| `Core/` | File persistence, authorization, containment, commands, three-way draft merge, snapshots, import validation and export generation. |
| `Web/` | Cookie account routes, scoped REST interface, durable import worker and Model Context Protocol (MCP) endpoint. |
| `clients/` | Small TypeScript and Java clients for this application's REST interface. |
| `tools/diagram-agent/` | Instructions and supported grammar for generating an authored diagram from Mermaid C4 or a structured domain-driven design sketch. |
| `tests/` | In-process test host, Playwright contracts and Chromium end-to-end scenarios. |

An administrator creates a landscape-scoped key under **Settings → API credentials**. A key grants read access and may also allow writes. The read interface accepts `Authorization: Bearer …` or `X-API-Key`. Its resource path is `/v1/landscapes/{landscape}/versions/{version}/{resource}`. The REST [OpenAPI document](docs/openapi.json) is also served at `/v1/openapi.json`. The MCP endpoint at `/mcp` supports tool discovery, model reads and authorized changes. Organization settings must separately enable MCP writes.

Full interchange data uses JSON. The separate JSON or YAML import schema reconciles named model objects, connections, tags and tag groups within a namespace. A regular import leaves authored diagrams intact. The diagram-agent command creates a model and view in one transaction. See the [diagram-agent instructions](tools/diagram-agent/SKILL.md) for a working sketch and the supported Mermaid constructs.

Model Atlas uses its own implementation, API surface, artwork and sample data. The verification report identifies where an IcePanel-specific convention, external dependency or unexecuted browser interaction affects portability.

