# ModelAtlas operator guide

Configure deployment storage, connect a Git repository, and recover published and pending work.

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

The process creates `workspace.json` on the first successful write. It flushes the entire updated database to a temporary file before replacing `workspace.json` and cleans up the temporary file when the write completes. The key ring supports application data protection, including authentication cookies, and is shared across organizations.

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
| `organizations[].landscapes[].model` | Model objects, connections, domains, diagrams and their groups, flows, taxonomy, tag groups and decisions. Each draft stores its own `model` and starting `base` in the same JSON file as the snapshot models. |
| `imports[]` | Global import-job queue. Each job's `session.org`, `session.land` and `session.user` identify its organization, landscape and submitting account. |
| `logins`, `gitStores`, `gitNotices` | Local session tickets, repository bindings, branch state and outstanding conflict notifications. |
| `gitInitializations` | Unfinished repository initialization: approved destination, original remote base, durable candidate commit and its model records. Retained until the local repository binding commits successfully. |

For example, two organizations appear as two entries under `organizations` in the same file, and their members refer back to the shared `users` array. Filesystem copies and restores therefore operate on the whole application store. Copying an organization's JSON entry alone does not include its referenced accounts or queued import jobs. The persisted structure is defined in [Core/Model.cs](../Core/Model.cs), file writes in [Core/Repository.cs](../Core/Repository.cs), and the data-directory configuration in [Program.cs](../Program.cs).

### Store an organization in Git

An organization administrator can select **Settings → Organization storage → Connect Git repository**. Each login then edits its own branch. The published organization lives on `main`.

1. Install Git with support for `git merge-tree --write-tree --merge-base` on the application server. Configure the service account's noninteractive Git credentials with read and push access to the repository, including permission to update the publication branch.
2. Set `GitRepositories` in the deployment configuration to the exact approved HTTPS repository URL. Use a comma-separated list for several repositories. Supply credentials through the service account's Git credential helper. A trusted absolute path to a local bare repository also works.
3. Enter that URL in **Connect Git repository**. ModelAtlas initializes the `model-atlas/` directory on the publication branch from the current organization if the directory is absent. If it already contains ModelAtlas data, the application validates and loads it. The stored organization ID must match. Other files in the repository are preserved. The publication branch defaults to `main` and can be overridden deployment-wide with `GitMainBranch`.

**What goes into Git.** `model-atlas/organization.json` holds the organization ID and settings. Each landscape has its own directory. Model objects, relationships, diagrams, flows, discussions, history entries and activity records each have their own JSON files. Drafts and snapshots have separate directories for their model records. Entity filenames derive from their stable IDs, so renaming an object updates the same file. Contributor fields use opaque account IDs, which the application resolves locally. Commits use the ModelAtlas service identity.

Accounts, usernames, passwords, seats, roles, team membership, API credentials, share grants, invitation links, webhook secrets and delivery queues stay in the local store. Text entered into model descriptions and discussions is part of the published content. Use a repository whose readers are allowed to see the organization's architecture and its history.

**During a session.** The first time a login opens the organization, ModelAtlas fetches the published branch and creates an `atlas/session-…` branch at that commit. Tabs using the same login share that branch. Another login gets a separate branch, even for the same account. Each architecture save creates a durable local Git commit and schedules an immediate push. The UI displays the saved branch data. If a push fails, **Pending push** stays visible with a retry message. The worker retries automatically and resumes after restart. Refreshing an open session keeps its branch and its unpublished edits. New sessions see the latest published state.

**At logout.** Explicit sign-out or ten hours of inactivity closes the login. Once its session branch is fully pushed, the worker attempts a single squash commit onto the current publication branch. Independent record edits can merge. If both sides changed the same record since the session started, or the combined model fails validation, ModelAtlas preserves the remote session branch. The next sign-in shows the branch name and repository link so the user can resolve and merge it in their Git tools. Git ancestry and changed files determine the result. Activity dates are for display. API writes, imports and scheduled changes use short-lived service sessions, with conflict notices shown to organization administrators.

<!-- Explain where review ends an editing session and how approval stays tied to the inspected Git tree. -->
**Reviewed publication.** An administrator can enable **Require review of browser session commits** in **Settings → Organization storage**. Users can submit a branch from Settings or sign out. The worker pushes the branch and waits for review. An administrator compares the displayed base and head in Git, then selects **Approve and publish this commit**. Approval records the reviewer and source commit. If the publication branch advanced, ModelAtlas preserves the proposed branch for resolution in Git. Further edits start on a fresh branch. API writes and scheduled jobs continue using service-branch publication.

**Recovery and switching back.** Back up the entire `DataDirectory`, including `workspace.json`, `keys/` and the bare Git caches under `git/`. The remote contains published data and pushed branches. The local backup also contains pending commits, identities, delivery state and the mapping to the repository. To return to filesystem storage, finish pushes and sign out sessions with edits, then choose **Switch to local storage**. This loads the published state and preserves the remote branches.

<!-- Explain initialization recovery so an administrator can retry a partial connect without replacing newer local saves. -->
Connecting an empty repository records initialization before publishing. If a push acknowledgement or the local binding write fails, retry the same repository connection. Recovery includes local edits saved in the meantime, even after an application restart. If the publication branch changed outside that initialization history, ModelAtlas preserves the local model and requests repository resolution instead of overwriting either side.

<!-- Explain recovery from invalid external records without encouraging operators to discard pending session branches. -->
If the publication branch contains invalid ModelAtlas records, synchronization keeps the last valid local model and retains the pending session branch. Repair the records in Git. The worker retries automatically, including after an application restart.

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
