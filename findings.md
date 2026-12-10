# ModelAtlas reliability findings

## Current review — 2026-12-10

Reviewed commit `ea8a4bcdc421f6048db4edf3f487bbf5ad805d4c`. This review covers persistence, Git publication, import validation, outbound delivery, background monitoring, and command error handling. **All six findings R9–R14 are addressed, with the two P1 fixes implemented and verified first.** P1 identifies data loss or application-wide write failure; P2 identifies a functional reliability defect. The finding descriptions and original line numbers below refer to the reviewed commit; the remediation and validation sections describe the current changes. The earlier R1–R8 remediation record remains historical context.

| ID | Priority | Finding | Evidence |
| --- | --- | --- | --- |
| R9 | P1 | Closing an unchanged Git session can persist invalid remote records and break writes across organizations | Reproduced with real local Git commits, including after restart |
| R10 | P1 | Malformed import collections are treated as empty and can delete data when pruning | Reproduced through the production command service |
| R11 | P2 | An unbounded `Retry-After` date can overflow scheduling and block later webhook deliveries | Corrected reproduction confirmed against the committed dispatcher and the fix |
| R12 | P2 | Notification exceptions escape after a successful durable commit | Reproduced with an injected throwing subscriber |
| R13 | P2 | Null rows inside JSON sketches bypass command validation and return HTTP 500 | Reproduced through real Kestrel and the command service |
| R14 | P2 | Background monitoring silently removes watches for unpublished Git objects | Reproduced with the production repository and a scripted Git transport |

## Remediation of R9–R14

Every changed behavior includes comments explaining its recovery or validation boundary. Regression cases use the existing production test host, with shared C# checks in `tests/Checks/ReliabilityFollowupChecks.cs` and public REST coverage in `tests/e2e/reliability.contract.spec.cjs`.

| ID | Status and implemented fix | Regression coverage |
| --- | --- | --- |
| R9 | **Fixed.** `Core/GitSessions.cs` validates the final remote tree on detached state before advancing publication or discarding a closing branch. Invalid publication is distinguished from a merge conflict: the last valid model, branch head, and recovery candidate remain durable, with an actionable retry error. Repairing the remote resumes the original branch. | `git-invalid-close-null`, `git-invalid-close-reference`, `git-invalid-recovery-null`, `git-invalid-recovery-reference`: actual local Git commits/refs, unchanged sessions, lost push acknowledgements, invalid descendants, another organization's writes, restart, and recovery after repair. |
| R10 | **Fixed.** `Core/ImportFile.cs` validates supplied collection types, object rows, and reference arrays before mutating the graph. Objects, scalars, explicit nulls, and malformed reference members fail as schema errors. Omitted collections retain existing semantics, and explicit empty arrays still support deliberate pruning. | `import-collection-shapes`: malformed collection/reference matrix with pruning on/off, direct graph and transaction atomicity, preservation of authored dependent content, terminal queued rejection followed by a valid import, and intentional empty pruning. |
| R11 | **Fixed.** `Core/Events.cs` bounds the next attempt to the remaining 24-hour retry horizon before date arithmetic. Past or unsupported headers fall back to normal backoff; failure accounting persists and healthy work continues. | `webhook-retry-metadata`: ten typed/wire-header cases covering supported long deltas, maximum absolute date, normal/past dates, malformed and oversized numeric headers, same-pass healthy delivery, restart, and visible exhaustion. |
| R12 | **Fixed.** `Core/Repository.cs` isolates each notification subscriber after commit. Failures produce sanitized operation/type warnings without affecting the command result or later subscribers. Logging-provider failures are also contained. `Program.cs` supplies the host logger; Git connect, disconnect, and synchronization use the same notification boundary. | `notification-isolation`: exactly one durable mutation, healthy subscriber continuation, a failing logger, no subscriber secrets in diagnostics, and write/connect/synchronize/disconnect notifications. The existing reentrant Git-notification regression also passes. |
| R13 | **Fixed.** `Core/DiagramSource.cs` validates all node/link rows and required members, then resolves aliases before constructing graph state. Invalid sketches return HTTP 400 through the domain-error path. | `REST rejects malformed sketch rows and accepts a valid sketch afterward`: null rows, missing/null/empty node and link members, unknown aliases, unchanged graph/history, and a subsequent successful valid sketch. |
| R14 | **Fixed.** `Core/RepositoryLinks.cs` records watch branch ownership and checks the owning active branch, including branch-only landscapes. Closing/expired branches and unresolved unpublished conflicts defer checks without renewing logins or deleting watches. Watches transfer to published state after publication; confirmed deletion and revoked membership still remove them. | `watch-private-publication`, `watch-conflict-recovery`, `watch-deletion-revocation`: real Git publication, new private objects/landscapes, branch-only links, closing branches, restart, manual conflict resolution, deletion, abandoned objects, revoked access, and legacy watch records. |

No manual storage migration is required: the new watch `branch` property defaults to an empty string for existing records, preserving their published-model behavior. A watch waiting on a preserved conflict branch resumes when its resolved publication is loaded; users can disable monitoring to stop waiting. Operational recovery and pruning semantics are documented in `README.md`.

## Remediation validation

- `dotnet build tests/Checks/Checks.csproj -c Release --nologo`: **passed with zero warnings and zero errors**, using SDK **10.0.303**.
- P1 fixes were verified first: **four real-Git publication/recovery cases plus the import schema matrix passed** before the P2 implementation was completed.
- Full verification: `npx playwright test --reporter=line` with `ATLAS_TEST_CONFIGURATION=Release` and `CHROME_BIN=C:\Program Files\Google\Chrome\Application\chrome.exe`: **214 passed (183 contract + 31 browser)** in **2.1 minutes**. All **39 reliability checks**, including **11 new regressions**, passed in this run.
- A separate temporary comparison compiled the committed `Core/Events.cs` alongside the fixed dispatcher. With a supported maximum absolute retry date, the committed dispatcher threw `ArgumentOutOfRangeException`, left **0 attempts**, and sent **0 healthy requests**; the fixed dispatcher persisted **1 attempt** and sent **1 healthy request**. The unsupported-numeric-header correction is recorded under R11 below.
- `git diff --check`: passed. Git and restart tests used disposable stores and actual local bare repositories; HTTP/notification failures used controlled boundaries. No existing application data or live SMTP, AI, GitHub, or external Git service was modified.

### R9 — Validate every remote tree before publishing it locally

**Locations:** `Core/GitSessions.cs:420–442`, especially the conditional validation at lines 424–431; unchecked restore at `Core/GitSessions.cs:339–347`. The subsequent failure path is `CaptureServiceChanges` → `GitRecords.Encode` → `GitRecords.Items`.

`SyncBranch` validates a merged candidate only when the session contains changes requiring a squash. Closing an unchanged session skips that block, reads the latest remote `main`, and passes it to `PublishMain`. That method calls `GitRecords.Restore` with validation disabled and commits the result to `workspace.json`. The recovered-candidate path can similarly load an externally modified descendant without validating that final tree.

A malformed external model record can therefore become durable application state. In particular, a JSON `null` object row is accepted by the unchecked restore. Thereafter, even a write to an unrelated organization fails: `Repository.Write` encodes every Git-connected organization, and encoding the null item throws `NullReferenceException`. Restart reloads the same poisoned workspace and does not restore availability.

**Reproduction:** connect organization A to a disposable local bare repository, open an unchanged login branch, and synchronize its initial push. From a separate clone, replace `model-atlas/landscapes/<land>/model/objects/id-commerce.json` with `null`, commit, and push to `main`. End the login and synchronize again. The local persisted model contains one null object row. An ordinary object command in organization B throws `NullReferenceException`; a write after disposing and reopening the repository throws the same exception. A separate probe also persisted an object with a nonexistent parent.

**Recommended change:** validate the exact fetched tree against a detached organization before every local publication, including unchanged branches and lost-acknowledgement recovery. Keep the last valid published state if validation fails, preserve recoverable branch information, and expose an actionable repository error. Validation must complete before recording the new publication head or discarding the closing branch.

**Regression check:** publish null rows, broken references, and invalid remote descendants during both unchanged-session closure and candidate recovery. Verify rejection, unchanged durable local state, continued writes in another organization, and the same behavior after restart.

### R10 — Reject malformed collection types before applying a pruning import

**Locations:** `Core/ImportFile.cs:38–40` and `146–154`; related reference-array coercion at lines 51–52.

`Rows` returns an empty array whenever a supplied collection is not a JSON array. The document check only requires a recognized property name. Consequently, `{"namespace":"review","modelObjects":{}}` passes validation and acts like an intentional empty import. With `prune=true`, previously imported entities in that namespace are deleted. Object deletion also removes incident relationships and owned diagrams. This is a schema mistake being interpreted as a destructive instruction. A manually authored child outside the pruned namespace instead causes normal reference validation to reject deletion of its parent; the regression checks preserve that behavior.

**Reproduction:** first import `{"namespace":"review","modelObjects":[{"id":"a","name":"Imported","type":"system"}]}`. Then import `{"namespace":"review","modelObjects":{}}` with pruning enabled. Both commands succeed; the second reports `Import complete`, and the imported-object count changes from **1 to 0**. The same collection helper processes connections, tags, and tag groups. The reference helper also silently converts wrongly typed reference collections to empty arrays, which can clear assignments.

**Recommended change:** validate every supplied collection and reference field before mutating the graph. Reject objects, scalars, and explicit nulls where arrays are required. Preserve the supported behavior for omitted fields and deliberate empty arrays, with an explicit pruning contract.

**Regression check:** send object, scalar, and null collection values with pruning both enabled and disabled. Require a client/schema error and an unchanged graph, including dependent authored content. A queued malformed import should fail terminally and allow the next valid job to run.

### R11 — Bound receiver-supplied retry delays before updating delivery state

**Locations:** `Core/Events.cs:124–125` and `147–151`.

The dispatcher converts an absolute `Retry-After` date into a duration when the response arrives, then adds it to a new `DateTimeOffset.UtcNow` sample inside the repository transaction. That moves the requested deadline forward by the time between parsing and committing. At the maximum supported date this overflows, aborting the transaction and delivery batch. The failed job retains its original attempts and due time, and healthy jobs behind it are skipped. Supported long numeric delays also schedule work beyond the configured 24-hour retry horizon unless they are bounded explicitly.

**Corrected reproduction:** queue a failing receiver before a healthy receiver and inject HTTP 503 with `new RetryConditionHeaderValue(DateTimeOffset.MaxValue)`. Running the committed dispatcher leaves **0 attempts** and sends **0 healthy requests** after `ArgumentOutOfRangeException`; the fixed dispatcher records the failure and continues. This is an edge case involving a far-future date; ordinary retry delays do not overflow. The typed probe retains full timestamp precision; HTTP wire dates have second precision and require enough intervening delay to cross the supported date limit.

**Correction to the original review:** the earlier `315537897600`-second numeric probe threw inside the test handler's header constructor, before returning a response. .NET limits numeric retry deltas to `2147483647` seconds, and its wire parser ignores unsupported numeric values. That earlier probe did not establish the reported dispatcher overflow. The new comparison above establishes the absolute-date scheduling failure, and the regression separates accepted long deltas/dates from malformed wire values.

**Recommended change:** normalize negative delays and cap large delays to the remaining retry horizon before date arithmetic. Persist a safe failure classification and next state, and contain invalid receiver metadata per delivery so other destinations continue.

**Regression check:** cover oversized deltas, past dates, delays beyond the retry horizon, and normal deltas; verify durable attempt accounting and same-pass progress for a healthy delivery.

### R12 — Separate committed writes from notification failures

**Locations:** `Core/Repository.cs:63–74`; additional direct notification calls at `Core/GitSessions.cs:161`, `202`, and `395`.

`Transaction` replaces the durable file and updates `db`, then synchronously invokes the multicast `Changed` event without isolating subscriber failures. If a subscriber throws, the caller receives an exception although its mutation has already committed. Later subscribers are skipped. A transient failure in notification or UI infrastructure is thus reported as a save failure, creating an ambiguous mutation outcome and a risk of duplicate non-idempotent operations when callers retry.

**Reproduction:** subscribe a handler that throws `IOException`, followed by a handler that records notification. Execute an ordinary object-create command. The command throws `IOException`, the second subscriber is never called, and the newly created object is present in the committed repository.

**Recommended change:** preserve a successful transaction result after commit. Dispatch notifications through a boundary that isolates and logs each subscriber failure, or enqueue invalidations outside the mutation result. Apply the same rule to Git connect, disconnect, and synchronization notifications. Include safe operation context without exposing subscriber secrets.

**Regression check:** inject a failing subscriber before a healthy subscriber and verify exactly one durable mutation, a successful command result, notification of healthy subscribers, and an observable notification error.

### R13 — Validate rows inside JSON sketches, not just their arrays

**Locations:** `Core/DiagramSource.cs:28–32` and `58–64`; exposed through `Web/Endpoints.cs:148–156`.

Top-level command validation and sketch-array checks do not validate array members. JSON can deserialize `nodes:[null]` or `links:[null]` despite the C# annotations. The loops then dereference `n.Id` or `l.Name` and throw `NullReferenceException`. The JSON catch and domain-error middleware do not handle that exception as invalid input, so an authorized client receives HTTP 500 for a deterministic schema error. The transaction rolls back model changes, but the request has already consumed API write quota.

**Reproduction:** POST a valid `diagram-from-source` command with fields `format=Sketch`, `name=Review diagram`, and source `{"nodes":[null],"links":[]}`. Real Kestrel returns **500**. A valid node followed by `links:[null]` also throws `NullReferenceException` through the command service.

**Recommended change:** validate every node/link row and its required members before constructing model objects. Return a specific `Fault` with a client-error code instead of broadly translating unrelated exceptions into input errors.

**Regression check:** submit null node/link rows and missing/null required row fields. Require stable HTTP 400 responses and no model/history mutation; retain successful valid-sketch coverage.

### R14 — Preserve watches whose objects exist on a private Git branch

**Locations:** `Core/RepositoryLinks.cs:121–134`; shared local monitoring state at `Core/GitSessions.cs:246–252`.

`Monitor` correctly resolves the editor's Git session and saves the watch in local monitoring state. `CheckDue`, however, recreates the session without a login and checks the published model. A newly created object on an active private branch is absent from that model, producing 404. The catch permanently removes its watch. Local monitoring state is shared back into the editor branch, so the hourly-check setting silently switches off before the object is published. A temporary difference between branch and published state is treated as permanent deletion.

**Reproduction:** connect and open a Git login, create a private System object with a GitHub resource link, enable monitoring, and call `CheckDue`. The editor's watch exists before the scan and is absent afterward, while the object still exists on its active branch. The probe used the real repository/monitoring code and a scripted Git transport; no GitHub request was needed to trigger the removal.

**Recommended change:** define branch ownership for watches, or defer a published-model miss while the object exists in an active branch. Remove a watch only after confirming deletion or revoked access in the appropriate model. Preserve watches across publication and conflict recovery.

**Regression check:** cover new private objects, branch-only link edits, publication, abandoned/conflicted branches, actual deletion, and revoked membership. A background scan must not silently disable monitoring for an accessible unpublished object.

## Review baseline validation and limits (before remediation)

- `dotnet build tests/Checks/Checks.csproj -c Release --nologo`: **passed, zero warnings and zero errors**, SDK **10.0.303**.
- With `ATLAS_TEST_CONFIGURATION=Release`, `npx playwright test --project=contract --reporter=line`: **172 passed** in **1.1 minutes**. This includes the existing reliability regressions; it does not establish coverage for R9–R14.
- A separate temporary C# probe project exercised the findings against production code using disposable stores. R9 also used an actual local bare Git repository, a separate clone, and a restart. R13 also ran over real Kestrel. The original R11 numeric probe was subsequently corrected as described above; R12 used an injected subscriber and R14 a scripted Git transport.
- Browser tests, live SMTP, external Git outages, and live AI/GitHub services were not exercised in this review. Application source and committed tests were not changed; the review probes are temporary experiments, not regression coverage.
- At the original review boundary, `git diff --check` passed and only `findings.md` was changed. The remediation now also changes application code, tests, and operational documentation.
- Existing workspace data and live external services were not modified. Findings below this section describe the earlier reviewed commit and its recorded remediation, not newly reproduced failures in the current version.

---

## Historical review and remediation

Reviewed on 2026-12-10 against commit `4a8d16ad21a03270433468f5957800abf19a6b8c`.

Scope: persistence, Git synchronization, background imports, webhook and invitation delivery, HTTP command validation, and Blazor error handling. P1 means a high-impact availability failure; P2 means a functional reliability defect that should be scheduled for correction. The original findings and locations below describe the reviewed commit; the remediation section records the subsequent fixes.

## Follow-up review fixes

The follow-up review reproduced three gaps in the initial remediation. All three are addressed, with the P1 fixes implemented first. Nine additional regression cases exercise the reproduced failures and their recovery boundaries.

| Follow-up | Priority | Reproduced failure | Implemented fix and regression coverage |
| --- | --- | --- | --- |
| F1 / R2 | P1 | Initialization published an old snapshot, then rejected a concurrent local edit with 409. Retrying the connection loaded the old snapshot and discarded that saved edit. | `Core/GitSessions.cs` now persists a `gitInitializations` journal before pushing. Retries append newer local state to the recorded candidate; local state stays authoritative until binding commits. The journal survives restart and lost acknowledgements. External commits outside the initialization chain cause a safe conflict. Tests: `git-init-stale`, `git-init-restart`, `git-init-ack`, `git-init-external`, `git-init-journal-write`, and `git-init-real-restart` (actual local Git objects and remote refs). |
| F2 / R1 | P1 | A valid JSON import with 56 nested metadata objects parsed successfully but failed database serialization. Retrying it indefinitely blocked every later import. | `Web/ImportJobs.cs` treats deterministic `JsonException` failures as terminal input failures, with a safe explanation, while preserving infrastructure retries. Tests: `import-depth` verifies rejection and same-worker completion of the next valid job; `import-depth-rejection-write` also fails rejection-state persistence, verifies the payload is retained, and checks recovery without restarting the worker. |
| F3 / R8 | P2 | Fifty blocked deliveries hid an exhausted job at position 51, leaving no replay control for that job. | `Components/DeliveryQueue.razor` provides bounded pages over the whole retained queue and a **Failed or exhausted** filter. `delivery-paging` dispatches actual rendered pagination/filter/replay events, verifies the 51st job is replayed through the real administrator command, and checks that filtering and queue shrink cannot leave an inaccessible page. |

The initialization journal is local operational state and defaults to empty for existing stores. Backups must continue to include both `workspace.json` and the Git cache. An administrator retries the same connection to resume initialization; external-history conflicts require repository resolution. No storage format change or manual migration is required.

## Follow-up validation

- `dotnet build tests/Checks/Checks.csproj -c Release --nologo`: passed with **zero warnings and zero errors**.
- Focused reliability suite: **28 passed**, including the nine new follow-up regressions and all 19 existing cases.
- Full verification: `npx playwright test --reporter=line` passed **all 203 tests** (**172 contract + 31 browser**) in 1.6 minutes, with `ATLAS_TEST_CONFIGURATION=Release` and the installed Chrome selected through `CHROME_BIN`.
- `git diff --check`: passed. Failure injection used disposable stores; actual Git recovery used a disposable local bare repository. No application data or live external services were modified.

## Remediation

All eight findings have implementation changes and regression coverage in `tests/e2e/reliability.contract.spec.cjs`, backed by `tests/Checks/ReliabilityChecks.cs` and `tests/Checks/EditorRecoveryChecks.cs`. The P1 changes were implemented and verified first. Every changed behavior includes explanatory code comments.

| ID | Implemented recovery | Regression cases |
| --- | --- | --- |
| R1 | Infrastructure failures retain queued import payloads; a guarded retry loop also contains rejection-state persistence failures. Known malformed input remains terminal. | `import-commit`, `import-rejection`, `import-malformed`: outage, same-worker recovery, malformed YAML/rows/references, subsequent valid import, graceful cancellation. |
| R2 | Remote operations run outside the global transaction; state/permissions are rechecked, organization gates and remote subprocesses accept cancellation, fetch does not lock local commits, and notifications run after network gates are released. | `git-connect`, `git-disconnect`, `git-stale`, `git-disconnect-stale`, `git-cancel`, `git-notification`; existing real-Git contract/browser lifecycle tests. |
| R3 | Timeouts update attempt/backoff state and allow healthy deliveries to continue; shutdown cancellation propagates without consuming an attempt. | `webhook-timeout`, `webhook-cancel`. |
| R4 | Blocked destinations receive a visible state before batching; organization work is interleaved, and approving a host resumes its original jobs. | `webhook-blocked`: 20 blocked jobs, healthy backlog, another organization, host reapproval. |
| R5 | Mail jobs persist attempt counts, retry times and terminal states. Permanent SMTP errors and expired invitations stop consuming slots; the dispatcher has a transport deadline and worker-level failure guard. | `mail-permanent`, `mail-restart`, `mail-cancel`: 30 permanent rejections followed by a valid recipient, expiry, durable backoff, recovery, cancellation. |
| R6 | Storage failures leave the editor/form/inspector usable with a logged retry message. An ancestor boundary inside the interactive root contains unexpected child errors. | `editor-storage`: actual rendered drag, undo, link check and monitoring events fail and recover in the same editor instance; `editor-boundary`: unexpected event reaches fallback without escaping the renderer, and recovery forces a full reload. |
| R7 | REST, MCP and internal command execution validate null/missing members; malformed JSON gets a safe client/protocol error. | REST/MCP null/malformed command matrix verifies client errors and an unchanged model. |
| R8 | Transient webhook errors retry for up to 24 hours, honor `Retry-After`, and expose exhausted/failed jobs in Settings with administrator replay. A stable delivery ID supports receiver deduplication. | `webhook-replay`: retry beyond eight attempts, receiver backoff, visible exhaustion, viewer denial, permanent HTTP error, successful replay, unchanged delivery ID. |

Operators can recover webhook and mail failures through the Settings controls documented under **Delivery recovery** in `README.md`. Old queue records use defaults for the added fields; no manual JSON migration is required. Webhook delivery remains at least once, so receivers should deduplicate `X-Atlas-Delivery-Id`.

Existing browser tests were also corrected to use current accessible labels and relative history-row selectors, target a scaled node body when dragging, wait for drawers/uploads/canvas wiring, close inspectors before interacting beneath them, and select **New flow** from the opened action menu. Canvas wiring exposes a readiness attribute, and form selects have stable explicit accessible labels independent of nested option text.

## Initial remediation validation

- Release build: `dotnet build tests/Checks/Checks.csproj -c Release --nologo` passed with **zero warnings and zero errors**.
- **163 contract tests passed**, including **19 new reliability regression cases**, in the combined Playwright run.
- Final browser verification: `npx playwright test --project=chromium --reporter=line` passed **all 31 tests** in 32.0 seconds, using the installed Chrome through `CHROME_BIN` and `ATLAS_TEST_CONFIGURATION=Release`.
- `git diff --check` passed. No application data or live SMTP/external Git services were used for failure injection; transport failures are deterministic, and Git lifecycle checks use disposable local repositories.

## Prioritized findings

| ID | Priority | Finding | Evidence |
| --- | --- | --- | --- |
| R1 | P1 | A storage failure can escape the import worker and stop the host | Failure reproduced |
| R2 | P1 | Remote Git operations hold the application-wide repository lock | Static call-path analysis |
| R3 | P2 | Webhook timeouts bypass backoff and block subsequent deliveries | Failure reproduced |
| R4 | P2 | Disallowed webhook destinations can permanently occupy the entire dispatch batch | Failure reproduced |
| R5 | P2 | Permanent invitation failures monopolize the mail queue | Static call-path analysis |
| R6 | P2 | Recoverable storage errors escape interactive editing handlers | Static call-path analysis |
| R7 | P2 | Null command fields turn invalid requests into HTTP 500 responses | Failure reproduced over Kestrel |
| R8 | P2 | Webhook delivery silently stops after a short transient outage | Failure reproduced |

### R1 — Keep imports queued when infrastructure fails, and contain failures in the worker

**Locations:** `Web/ImportJobs.cs:33–61`; `Core/Repository.cs:39–61`; worker registration at `Program.cs:66–67`.

The import worker catches every exception from `repo.Write` and immediately performs another `repo.Write` to mark the job failed. A continuing disk, filesystem permission, or file-sharing failure also breaks that second write. There is no enclosing recovery loop, so the exception faults `ExecuteAsync`. The application does not override the hosted-service exception policy; the default StopHost behavior turns this into an application availability failure. Even if that policy were changed to ignore failures, this worker would remain stopped.

If the second write succeeds, the catch still treats infrastructure errors as invalid input, clears the original payload, and permanently fails a potentially valid import. It does not log the original exception.

**Reproduction:** enqueue a valid empty import in a disposable store, open its `workspace.json` with `FileShare.Read` to prevent replacement, then start `ImportJobs`. Its execution task faults with `UnauthorizedAccessException`; the durable job remains `queued`. The same failure path applies when both writes encounter an ongoing storage outage.

**Recommended change:** distinguish invalid input/authorization failures from retryable infrastructure failures. Preserve the payload and queue state for infrastructure failures, use bounded backoff, and guard failure-state persistence so it cannot terminate the processing loop. Log a sanitized exception with the job ID. Handle shutdown cancellation separately.

**Regression check:** inject failures in both the import commit and the failure-state commit, restore storage, and verify that the same worker completes the queued import without restarting the application.

### R2 — Move remote Git I/O outside the global repository transaction

**Locations:** `Core/GitSessions.cs:90–109` and `116–131`; `Core/Repository.cs:26–29,39–45`; `Core/GitTransport.cs:38–56,67–76`.

`Connect` and `Disconnect` call `git.Fetch`, and connecting an uninitialized repository also calls `git.Push`, from inside `Transaction`. `Transaction` holds the singleton repository's `gate` while invoking that callback. All repository reads and writes for every organization require the same gate.

A slow or unreachable approved remote therefore blocks unrelated organizations' model reads, saves, authentication validation, and background processing. Each Git subprocess can wait 45 seconds; a successful but slow multi-command fetch/connect can occupy the lock longer. These synchronous operations do not accept request cancellation.

**Evidence:** static lock and call-path analysis. No external remote was stalled during this review.

**Recommended change:** capture the required state under the repository lock, perform cancellable remote I/O under the organization-specific network gate, then enter a short transaction that revalidates the observed state before committing the binding or restored model.

**Regression check:** hold organization A's Git fetch open and verify that organization B can still read, authenticate, and save; also verify cancellation and concurrent binding changes.

### R3 — Account for HTTP timeouts per webhook instead of abandoning the batch

**Locations:** `Core/Events.cs:85–106`; HTTP timeout configuration at `Program.cs:56`.

The dispatcher catches `HttpRequestException` but not timeout cancellation from `HttpClient`. A timeout escapes `Tick` before the failed delivery's `Attempts` and `Next` values are updated. The outer maintenance loop catches it, but the next run selects the same overdue delivery again and again. Each timeout also prevents later entries in that batch from being processed, including deliveries for unrelated organizations.

**Reproduction:** queue a timing-out destination followed by a healthy destination, use an HTTP handler that waits for cancellation, and call `Tick` twice with an uncancelled worker token. The slow host receives both requests, the healthy host receives none, both jobs remain queued, and the first job still has `Attempts == 0`. The probe shortened the client timeout to 50 ms; production configures 15 seconds.

**Recommended change:** catch timeout cancellation only when the worker token was not cancelled, persist that delivery's failure/backoff, and continue the batch. Propagate actual shutdown cancellation. Add jitter and record a safe failure category.

**Regression check:** distinguish client timeout from shutdown cancellation and verify that a healthy job behind a timeout is delivered during the same run.

### R4 — Exclude blocked webhook destinations before limiting the dispatch batch

**Location:** `Core/Events.cs:71–77`.

The dispatcher takes the first 20 eligible deliveries before checking `WebhookHosts`. A delivery whose host was removed from the deployment allowlist is then skipped without being removed, deferred, or marked blocked. Twenty such deliveries occupy all 20 slots forever. Healthy deliveries later in the same organization's queue, or in later organizations, never reach dispatch.

**Reproduction:** queue 20 deliveries for a disallowed host followed by one for an allowed healthy host. After two `Tick` calls there are zero HTTP requests and all 21 deliveries remain queued.

**Recommended change:** apply destination eligibility before `Take(20)`, give blocked deliveries an explicit operator-visible state, and select work fairly across organizations. Preserve the destination allowlist checks.

**Regression check:** remove a previously allowed host and verify that existing blocked jobs do not prevent another allowed subscription from delivering.

### R5 — Bound and schedule invitation retries so permanent failures cannot starve the queue

**Locations:** `Core/InvitationMail.cs:12–33`; `MailJob` at `Core/Model.cs:93`.

Each run selects the first 30 mail jobs. On every exception, including permanent SMTP recipient rejection, the worker logs only the exception type and leaves the job at the front of the queue. `MailJob` has no attempt count, next-attempt time, or terminal state. Once 30 recipients are permanently rejected, later valid invitations never get attempted. Expired invitations are also not removed from this queue automatically.

**Evidence:** static analysis of selection and failure paths. A real SMTP relay was not contacted.

**Recommended change:** persist retry metadata, distinguish transient SMTP/network failures from permanent recipient failures, back off transient failures, and move permanent/expired jobs to a visible terminal state. Include job identity and a sanitized failure classification in logs.

**Regression check:** simulate 30 permanent recipient rejections followed by a valid recipient; verify the valid message is attempted and transient failures retain their scheduled retry across restart.

### R6 — Contain recoverable storage failures in Blazor event handlers

**Locations:** `Components/Workspace.razor.cs:454–458,792–809`; `Components/SourceLinks.razor:37–50`; `Components/Routes.razor:1`.

Commands such as moving a selection, undoing an edit, and removing a placement go through `Run`/`Safe`, which catches only `Fault`. Repository persistence can instead throw `IOException` or `UnauthorizedAccessException`. These escape the interactive event handler. Source-link check/monitor handlers have the same limitation around repository writes. There is no interactive error boundary in the route tree.

A temporary storage problem can consequently terminate a user's Blazor Server circuit, forcing a reload and losing transient editor state, instead of leaving the editor available with a retry message. The broad catch in `EditorForm.Submit` only protects operations submitted through that form; it does not cover these commands. HTTP middleware cannot contain later circuit event failures.

**Evidence:** static call-path analysis; filesystem replacement failures were reproduced in R1. Browser circuit termination was not exercised.

**Recommended change:** consistently translate expected infrastructure failures into a logged, actionable editor error while preserving editor state. Add an appropriate interactive error boundary for unexpected component failures. Avoid automatically retrying mutations whose commit outcome is unknown.

**Regression check:** inject a failed file replacement during drag, undo, and source-link monitoring, then restore storage and verify that the same circuit remains usable and can retry.

### R7 — Validate deserialized command dictionaries and values before execution

**Locations:** `Core/Model.cs:316–326`; `Web/Endpoints.cs:149–154`; `Web/Mcp.cs:84–86`; `Program.cs:76–92`.

`Command.V` assumes both `Fields` and its values are non-null and immediately calls `.Trim()`. Those C# annotations do not stop JSON clients from submitting null values. The command boundary does not explicitly reject them, and the middleware handles only `Fault` and antiforgery exceptions.

**Reproduction:** with a valid writable API key, POST `{"action":"object","fields":{"name":null}}` to `/v1/landscapes/{land}/versions/latest/commands`. The production application running on Kestrel returns HTTP 500. Direct deserialization followed by `Required("name")` produces `NullReferenceException`. The request should be rejected as invalid client input, with a useful 400 response.

**Recommended change:** validate required command members, the dictionary itself, and dictionary values at both REST and MCP boundaries. Make helper methods reject invalid input through the existing domain error mechanism instead of dereferencing null. Preserve safe server-side diagnostics for unexpected errors.

**Regression check:** submit missing/null `fields`, null individual values, and malformed MCP command arguments; require a stable client-error response and no model mutation.

### R8 — Make exhausted webhook delivery visible and recoverable

**Locations:** `Core/Events.cs:71,88–106`; delivery state at `Core/Model.cs:83–89`.

Every non-success response consumes one of eight attempts, including transient 429/503 responses. The exponential delays are only 2 through 256 seconds, so a modest receiver outage can exhaust the budget in roughly ten minutes under the normal maintenance cadence. `Retry-After` is ignored. Once `Attempts` reaches eight, selection permanently excludes the delivery even if the receiver recovers. No terminal-state transition, exhaustion log, alert, or operator replay operation is provided in the reviewed application.

**Reproduction:** return HTTP 503 for eight dispatches, advancing the stored due time between calls, then switch the receiver to HTTP 200 and dispatch again. The handler is called only eight times in total; the delivery remains stored with `Attempts == 8` and is never retried after recovery.

**Recommended change:** classify response statuses, honor applicable `Retry-After` values, choose an explicit retry horizon, and expose exhausted deliveries with enough context for investigation and safe replay. A bounded retry policy needs a visible recovery path. Include a stable delivery identifier in outbound requests to support receiver deduplication during replay or ambiguous acknowledgements.

**Regression check:** simulate an outage longer than the retry horizon, then recovery; verify either successful scheduled recovery or an observable terminal failure that an operator can replay.

## Original review validation and limits

- `dotnet build tests/Checks/Checks.csproj -c Release --nologo`: passed with zero warnings and zero errors, using SDK 10.0.303.
- With `ATLAS_TEST_CONFIGURATION=Release`, `npx playwright test --project=contract --reporter=line`: **144 passed**, in 50.2 seconds.
- An isolated temporary C# probe project exercised the production repository, maintenance worker, import worker, and real Kestrel command endpoint. It reproduced R1, R3, R4, R7, and R8 using disposable data directories and fake outbound HTTP handlers. These probes are review experiments, not committed regression tests.
- R2, R5, and R6 are source-backed findings whose indicated integration regressions were not run. Browser tests, live SMTP delivery, and external Git outage injection were not run. Existing workspace data and external services were not used for failure injection.
- Passing contract tests establish the current baseline; they do not cover the injected failure cases above. Remediation should add those focused regressions alongside explanatory code comments, as required by the repository instructions.
