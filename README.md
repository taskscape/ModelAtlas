# Model Atlas

Trace a checkout request across C4 diagrams, review the decisions behind it, and publish a versioned system brief your team can read offline. Model Atlas starts with a fictional commerce system you can explore and change in an isolated draft.

## Start the application

Install the .NET 10 SDK. From the directory containing `ModelAtlas.csproj`, run:

```sh
dotnet run -- --urls http://localhost:5187
```

Open [the application](http://localhost:5187), choose **Create an account**, enter an organization and sign in. The first member administers the new organization. Open **Commerce context** from the overview. Double-click **Commerce platform** to open its container diagram. In **Flows**, open **Checkout** to play its request sequence. **Settings → Organization settings** controls the local plan, sharing and membership policies.

Normal first-time builds restore NuGet packages, including the .NET 10 Blazor client assets. The project also supports `-p:AtlasTarget=net8.0` for compatibility testing. Use the supported .NET 10 target for a new deployment.

## Edit a model in context

Select a diagram object or connection to open its inspector. Use **Edit object** or **Edit connection** to update the shared model. **View dependencies** opens the selected object's incoming and outgoing relationships. You can inspect the other endpoint or edit the relationship there.

From a diagram, use **View actions → New flow** to describe a scenario. Select a connection during playback to add a message step, or a participant to add a process step. Use **Edit current step**, drag a step grip, or use **Up** and **Down** to revise the sequence. To remove an item, the inspector distinguishes removing a relationship from this view and deleting it from the model. The removal dialog lists the affected views and message count.

Mermaid and PlantUML sequence downloads render alternate and parallel paths, including nested groups. If branches are interleaved or incomplete, the flow screen explains the grouping issue and offers an annotated text download.

## Explore and review architecture

Start a review in **Overview → Open questions**. In the commerce example, open “Which container calls the payment provider to authorize a payment?” to read or resolve the discussion on **Commerce context**. Follow **Delegate payment authorization** to see what the team has already decided. When adding a question to a diagram, choose **Related decision** if a decision provides context. The domain filter narrows the list to questions on that domain’s diagrams. Drafts and snapshots show the questions captured when they were created.

Open **Model viewer** to start with the landscape. Use the magnifier on a system or app to explore its contents. Select a line to see the model connections it represents and follow links to authored diagrams. **Show all levels** displays the full inventory together.

On an authored diagram or flow, open **Tags** and select a tag group. Pin a color to label matching objects and connections, choose **Focus** to keep matches and their immediate neighbors, or **Hide** to remove matches from the presentation. **Clear perspective** restores the whole view. Pin tags before creating a share link to open the shared diagram with those colors.

Use **New draft** on a diagram to stay on that diagram in the new draft. **Review diagram changes** lists edits to that view and its model objects, connections and flows. **View starting diagram** opens the read-only baseline for comparison.

<!-- Explain where relationship impact comes from and how to follow a changed call in its draft. -->
Select a draft in **Drafts** for the whole review, or open **Review diagram changes** on a draft diagram for that view. **Relationship impact** compares each changed connection with the draft’s starting version. For example, reversing **Persists order** shows the old and proposed endpoints and links to **Order processing**, **Checkout · Step 3 · Write order**, the persistence decision, and the owning team. Owners come from teams assigned to the sender, receiver and any intermediary. Decisions must explicitly reference the connection. References used only in the starting version remain visible. **Layout edits** groups box moves, line routing and label placement separately.

<!-- Explain how a reader can obtain the same self-contained artifact for the live model or a frozen publication. -->
## Publish a versioned C4 system brief

[Open the exported commerce example](docs/examples/commerce-system-brief.html). Download the HTML file and open it locally to follow Checkout from Storefront to Orders database, read the approved persistence decision, and find the unanswered payment integration question. The diagrams, direction keys and links between sections work offline.

To publish your own copy, open **Versions → Create version**, enter a name and notes, and select the saved snapshot in **Working version**. In **Export**, set **Contents** to **Commerce platform** and choose **Download C4 system brief (HTML)**. Choosing **Latest** produces a brief of the current revision. System briefs use the existing system-scoped export entitlement (Growth and above).

Choose **System context** and a **System in focus** when authoring a view of one system. Choose **System landscape** for an overview of several systems. Container and component views retain their parent. Export previews the exact context and container diagrams in the selected system brief. Older context views use their drill-downs or single internal system until an author sets the focus. Figures and inventory entries show lifecycle status.

In a decision, use **Find a target** and **Add related target** to cite an object, connection, diagram, flow or individual step. Add external evidence with **Add web link**. **Supersede decision** starts a new record linked to the approved predecessor. Once approved, the replacement appears in the current brief. A replacement with no targets inherits its predecessor's publication scope. Archived editions use the decision chain recorded at that revision. Questions link directly to their decisions when those decisions are included. Open questions come from unresolved **Question** discussions on the included diagrams. The export includes question text, without replies or author details. New snapshots capture open questions and assigned owner names. Drafts capture these details when created. Earlier versions identify unavailable historical information. Existing commerce workspaces export their own records. Newly created organizations include example decisions, an ownership team and questions about payment authorization and failed order writes.

## Import C4 diagram source

Under **Diagrams → Import diagram source**, paste a supported Mermaid C4 declaration or JSON sketch and choose **Preview import**. Check the resolved level, focus, reused entities and any omitted fields before saving. Supply the source alias of the focal system or container when several are possible. A container boundary supplies the parent of a container view. Unsupported statements are reported before the model changes.

For repeat updates, supply a **source namespace** shared across related imports and a **stable view key** for each diagram. Reuse object aliases across views. A Sketch link can carry an explicit `id`, including for parallel calls or for an interaction whose endpoints may change. Otherwise its source and target aliases identify it within that namespace. Reimporting updates supplied names, descriptions and technologies and retains local placements, flows and decision references. Omitted entities are retained. The API accepts the same command body at `POST /v1/landscapes/{land}/versions/{version}/diagram-source/preview` before applying `diagram-from-source`. [Supported source dialect](tools/diagram-agent/SKILL.md)

## Organize diagrams and review activity

Every organization plan can model checkout success and failure as separate flows on the same diagram. Model validation checks structure and references across all plans. Objects, domains, flows per diagram, decisions and tag groups have no plan-based count limits.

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

### Contributor reference

The original IcePanel parity work is documented in the [functional specification and acceptance scenarios](docs/requirements.json), [signed-in research](docs/research.md), [verification and requirement coverage](docs/verification.md) and [recorded test results](docs/test-results.json). These describe the original baseline, including its commercial model limits. The [C4 product review](docs/c4-product-review.md) explains the shift toward architecture documentation and review.

## Data and deployment

The default data directory is `Data/` under the application's content root. Set `DataDirectory` to an absolute path on durable storage to override it for the whole application. Keep that directory outside the web root and give the service account exclusive write access.

<!-- Explain the shared storage boundary so operators can locate organization data and understand the scope of backups. -->
### Organization storage layout

By default, organizations share one `workspace.json` file. Each organization is an entry in its `organizations` array, identified by `id` and labeled by `name`. Membership and landscape authorization enforce access within the application. An organization can also connect a Git repository as described below.

```text
Data/                              (or the configured DataDirectory)
├── workspace.json                 All organizations, accounts and import jobs
├── writer.lock                    Exclusive writer lock held by the application
├── keys/                          Shared data-protection key ring
├── git/                           Local Git objects for connected organizations
└── workspace.json.<random-id>.tmp   Temporary file used during a write
```

The process creates `workspace.json` on the first successful write. A temporary file contains the entire updated database and is flushed before replacing `workspace.json`; it is cleaned up when the write completes. The key ring supports application data protection, including authentication cookies, and is shared across organizations.

Inside `workspace.json`, JSON property names use camel case:

| JSON location | Stored data |
| --- | --- |
| `format` | Storage format version, currently `1`. |
| `users[]` | Global accounts: IDs, names, email addresses, salted password hashes and personal preferences. An account can belong to several organizations. |
| `organizations[]` | Each organization's ID, name, plan, sharing and MCP write policies, federated domains, join policy and usage counters. |
| `organizations[].seats[]` | Memberships linking `user` to an ID in `users[]`, with role, billing permission and optional landscape restrictions. |
| `organizations[].invitations`, `.teams`, `.requests`, `.mail` | Invitations, teams, join requests and queued invitation emails belonging to that organization. |
| `organizations[].keys`, `.hooks`, `.deliveries`, `.audit` | API credential hashes, webhook configuration and secrets, pending webhook deliveries and audit entries. |
| `organizations[].landscapes[]` | Each landscape's live `model`, revision, `drafts`, saved snapshot `versions`, share links, discussions in `comments`, snapshot schedule, activity records, source-link checks and editor history. |
| `organizations[].landscapes[].model` | Model objects, connections, domains, diagrams and their groups, flows, taxonomy, tag groups and decisions. Each draft stores its own `model` and starting `base`; each snapshot stores its own `model` in the same JSON file. |
| `imports[]` | Global import-job queue. Each job's `session.org`, `session.land` and `session.user` identify its organization, landscape and submitting account. |
| `logins`, `gitStores`, `gitNotices` | Local session tickets, repository bindings, branch state and outstanding conflict notifications. |
| `gitInitializations` | Unfinished repository initialization: approved destination, original remote base, durable candidate commit and its model records. Retained until the local repository binding commits successfully. |

For example, two organizations appear as two entries under `organizations` in the same file, and their members refer back to the shared `users` array. Filesystem copies and restores therefore operate on the whole application store. Copying an organization's JSON entry alone does not include its referenced accounts or queued import jobs. The persisted structure is defined in [Core/Model.cs](Core/Model.cs), file writes in [Core/Repository.cs](Core/Repository.cs), and the data-directory configuration in [Program.cs](Program.cs).

### Store an organization in Git

An organization administrator can select **Settings → Organization storage → Connect Git repository**. Each login then edits its own branch. The published organization lives on `main`.

1. Install Git with support for `git merge-tree --write-tree --merge-base` on the application server. Configure the service account's noninteractive Git credentials with read and push access to the repository, including permission to update the publication branch.
2. Set `GitRepositories` in the deployment configuration to the exact approved HTTPS repository URL. Use a comma-separated list for several repositories. Supply credentials through the service account's Git credential helper. A trusted absolute path to a local bare repository also works.
3. Enter that URL in **Connect Git repository**. ModelAtlas initializes the `model-atlas/` directory on the publication branch from the current organization if the directory is absent. If it already contains ModelAtlas data, the application validates and loads it. The stored organization ID must match. Other files in the repository are preserved. The publication branch defaults to `main` and can be overridden deployment-wide with `GitMainBranch`.

**What goes into Git.** `model-atlas/organization.json` holds the organization ID and settings. Each landscape has its own directory. Model objects, relationships, diagrams, flows, discussions, history entries and activity records each have their own JSON files. Drafts and snapshots have separate directories for their model records. Entity filenames derive from their stable IDs, so renaming an object updates the same file. Contributor fields use opaque account IDs, which the application resolves locally. Commits use the ModelAtlas service identity.

Accounts, usernames, passwords, seats, roles, team membership, API credentials, share grants, invitation links, webhook secrets and delivery queues stay in the local store. Text entered into model descriptions and discussions is part of the published content. Use a repository whose readers are allowed to see the organization's architecture and its history.

**During a session.** The first time a login opens the organization, ModelAtlas fetches the published branch and creates an `atlas/session-…` branch at that commit. Tabs using the same login share that branch. Another login gets a separate branch, even for the same account. Each architecture save creates a durable local Git commit and schedules an immediate push. The UI displays the saved branch data. If a push fails, **Pending push** stays visible with a retry message. The worker retries automatically and resumes after restart. Refreshing an open session keeps its branch and its unpublished edits. New sessions see the latest published state.

**At logout.** Explicit sign-out or ten hours of inactivity closes the login. Once its session branch is fully pushed, the worker attempts a single squash commit onto the current publication branch. Independent record edits can merge. If both sides changed the same record since the session started, or the combined model fails validation, ModelAtlas preserves the remote session branch. The next sign-in shows the branch name and repository link so the user can resolve and merge it in their Git tools. Git ancestry and changed files determine the result. Activity dates are for display. API writes, imports and scheduled changes use short-lived service sessions, with conflict notices shown to organization administrators.

**Recovery and switching back.** Back up the entire `DataDirectory`, including `workspace.json`, `keys/` and the bare Git caches under `git/`. The remote contains published data and pushed branches. The local backup also contains pending commits, identities, delivery state and the mapping to the repository. To return to filesystem storage, finish pushes and sign out sessions with edits, then choose **Switch to local storage**. This loads the published state and preserves the remote branches.

<!-- Explain initialization recovery so an administrator can retry a partial connect without replacing newer local saves. -->
Connecting an empty repository records initialization before publishing. If a push acknowledgement or the local binding write fails, retry the same repository connection. Recovery includes local edits saved in the meantime, even after an application restart. If the publication branch changed outside that initialization history, ModelAtlas preserves the local model and requests repository resolution instead of overwriting either side.

<!-- Explain recovery from invalid external records without encouraging operators to discard pending session branches. -->
If the publication branch contains invalid ModelAtlas records, synchronization keeps the last valid local model and retains the pending session branch. Repair the records in Git; the worker retries automatically, including after an application restart.

**Testing.** The contract suite exercises session isolation, remote pushes, record conflicts, offline saves, inactivity and recovery against disposable local Git repositories. To repeat the branch lifecycle against the shared GitHub fixture, use an authenticated Git installation and run the following PowerShell commands after building the test host:

```powershell
$env:ATLAS_GIT_TEST_REMOTE = 'https://github.com/taskscape/ModelAtlasTest.git'
npx playwright test --project=contract git-storage --grep 'session branches'
Remove-Item Env:ATLAS_GIT_TEST_REMOTE
```

The live test uses a unique publication branch and deletes its own remote refs in cleanup. If the repository is empty, the test creates an empty default `main` commit so GitHub permits deletion of all temporary branches.

### Writes, backups and deployment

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

Supply secrets through the deployment’s configuration provider or environment. The repository contains synthetic test credentials only. Each organization's entry in `workspace.json` records its assigned billing entitlement in `plan`. Payment processing, managed regional hosting and commercial subscription provisioning require external services.

<!-- Document the durable recovery controls so operators can resolve failed deliveries without editing workspace.json. -->
### Delivery recovery

**Settings → Webhook deliveries** lists pending, blocked, failed and exhausted deliveries. Use **Previous**/**Next** to browse the whole retained queue, or choose **Failed or exhausted** under **Delivery status** to reach jobs ready for replay without paging past blocked work. Blocked destinations resume when their host is approved in `WebhookHosts`. Network failures, timeouts, HTTP 408/429 and server errors retry with backoff for up to 24 hours; `Retry-After` can postpone the next attempt. Other HTTP failures stop immediately. Administrators can select **Replay delivery** for failed or exhausted jobs after fixing the receiver. Verify `X-Atlas-Delivery-Id` at the receiver to deduplicate retries and replays; the identifier stays the same when delivery acknowledgement is lost.

<!-- Document the bounded scheduling contract so long receiver delays cannot imply an unlimited recovery period. -->
Receiver retry delays are capped at the delivery's remaining 24-hour retry horizon. Malformed or past retry headers use the normal backoff schedule; exhausted jobs remain available for administrator replay.

**Settings → Invitation deliveries** lists retry and terminal mail states. Transient relay failures retry up to eight times, with the schedule preserved across restarts. Permanent rejection and expired invitations stop consuming queue slots. Create a new invitation to resend a failed or expired invitation.

Imports remain queued during storage or Git infrastructure failures and resume with the original payload after recovery. An import that parses but cannot be serialized into the workspace, including excessively nested metadata, fails with an explanation and allows later imports to proceed. Interactive storage failures keep the editor open with an error message. Refresh before repeating an unconfirmed change.

<!-- Make pruning and branch-aware monitoring behavior explicit because both affect the durability of user work. -->
Supplied import collections must be arrays of object rows; supplied reference lists must contain nonempty string IDs. Malformed collections fail before changing the model. With pruning enabled, imported entities omitted from the document are removed; an explicit empty array remains a supported way to remove imported records from that namespace.

Hourly repository-link checks follow the Git branch where monitoring was enabled, including new objects and landscapes. Checks wait while that branch closes or an unpublished object awaits conflict resolution. Once the resolved publication is loaded, monitoring resumes against published state. Actual object deletion or revoked access removes the watch. Existing watches without branch information continue to check published state; no manual storage migration is required.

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

