# Model Atlas implementation and verification

9 December 2026 · C# / Blazor · File-backed architecture workspace

**108 distinct application and component checks passed. Seventeen additional Chromium scenarios were discovered but could not start on this host.** All 67 baseline requirements are mapped below. The successful assertions provide evidence for specific behaviors. End-to-end browser parity remains unconfirmed.

| Execution | Result | What was exercised |
| --- | --- | --- |
| .NET 8 compatibility build | 108 passed, 0 failed | Production command handlers, actual ASP.NET Core requests, server-rendered Blazor screens, component event dispatch, native exports and restart persistence. The framework JavaScript was also served successfully. |
| .NET 10 offline build | Same 108 passed, 0 failed | The default target compiled using the locally available runtime. The offline build disabled the unavailable NuGet Blazor client-assets dependency. A normal connected build restores those assets. |
| Chromium end-to-end suite | 17 authored, 0 executed | Kestrel received a permission-denied error opening its listening socket. The supplied continuous integration workflow installs Chromium, launches the real server and runs this suite. |
| External integrations | Configurations and local contracts exercised | A recording HTTP transport received webhook and AI requests. Federation was exercised at the trusted-gateway boundary. Live SAML identity-provider, SMTP relay and AI-provider exchanges require configured external services. |

The signed-in IcePanel recheck confirmed the diagram-level parent selectors and independent display/detailed description filters. The sample data is fictional. [Observation record](research.md)

## Requirements and evidence

T identifiers refer to executed checks. B identifiers refer to unexecuted Chromium scenarios. The test index provides exact file names and test titles. A row can include model-level evidence while the associated gesture still needs a browser run.

### Accounts, landscapes and domains

| ID | Requirement | Evidence | Implementation and verification scope |
| --- | --- | --- | --- |
| W01 | Organization administration | T001, T012, T013, T014, T015, T016, T017, T018, T033, T037, T100, B01, B17 | Organization isolation, plan settings, paid quotas and tier enforcement. The self-hosted plan selector has no payment processor. |
| W02 | Invitation and access | T001, T032, T033, B16 | Scoped grants, acceptance, revocation and membership changes. SMTP delivery needs a configured relay. |
| W03 | Identity and onboarding | T002, T028, T029, T037, T038, B01 | Password authentication and domain join approval are exercised. The federated test supplies a verified gateway identity. A real SAML assertion exchange remains unverified. |
| W04 | Workspace lifecycle | T060, B17 | A deep copy receives new landscape identity and independent model state. Browser test switches between original and copy. |
| W05 | Overview and activity | T003, T087, B01 | Pins, personal visits and the overview are exercised. Recent edits use diagram and flow timestamps. |
| W06 | Cross-domain references | T060, B17 | The contract checks cross-domain reuse and a cascading domain change. The moved-item preview has a browser scenario. |

### Model objects and lifecycle

| ID | Requirement | Evidence | Implementation and verification scope |
| --- | --- | --- | --- |
| M01 | Containment and type | T061, T062, T063, T064, T065, T066, T067, T068, T069 | Six object types, legal parents and illegal combinations have positive and negative cases. |
| M02 | Scoped uniqueness | T070, B03 | Case-insensitive sibling and ancestor collisions are rejected. An independent system can reuse the name. |
| M03 | Object documentation | T020, T071, B03 | Short and detailed descriptions, links, internal/external status, and persistence are covered. The inspector supplies usage links. |
| M04 | Architectural status | T071, B03 | Status is validated by the model. Combined status/description filtering has a browser scenario. |
| M05 | Reuse and synchronization | T060, B04 | Placements refer to one shared identity. The browser scenario covers cross-session label updates. |
| M06 | Remove from one view | T072, B04 | Removing a placement cleans its diagram references, preserves the object, and allows it to be placed again. |
| M07 | Delete from the model | T073, B04 | Confirmed deletion removes owned diagrams, descendants and incident edges. Preview and cancel have a browser scenario. |

### Diagram authoring and relationships

| ID | Requirement | Evidence | Implementation and verification scope |
| --- | --- | --- | --- |
| D01 | Diagram type and scope | T074, T075, T076, T077, T078, T079, T080, B02 | Server tests cover every parent category. Form switching across the three levels has a browser scenario. |
| D02 | Object palette | T072, B04 | Reusable objects retain identity. The editor offers level-specific creation choices and a searchable existing-object form. |
| D03 | Diagram navigation | T081, B05 | Contracts validate per-placement zoom destinations. A browser scenario drills down to the selected view. |
| D04 | Named connections | T082, B15 | Empty names are rejected and reuse keeps one relationship. Drawing and selecting an existing edge are covered by a browser scenario. |
| D05 | Direction and appearance | T082, T102 | Saved direction, route and label position are covered. A rendered diagram is checked for its direction marker. |
| D06 | Lower connections and intermediaries | T082 | A higher view can display a child relationship. The command tests exercise an intermediary and ancestor projection. |
| D07 | Change an endpoint | T083, B15 | Both retarget modes are exercised against the model, with the original documentation and identity checked. Endpoint dragging needs a browser run. |

### Search, inventories and dependencies

| ID | Requirement | Evidence | Implementation and verification scope |
| --- | --- | --- | --- |
| Q01 | Global search | B06 | The keyboard shortcut, search and navigation are an authored Chromium case. This behavior has no passing browser result in this handoff. |
| Q02 | Object and connection tables | T089, T090, B03, B06 | The server-rendered catalog includes counts and endpoint columns. Expanding, searching and combined filtering have browser scenarios. |
| Q03 | Read-only graph layout | T091, B05 | The generated viewer renders objects and relationships independently of an authored view. Browser tests select a focus and inspect its contents. |
| Q04 | Dependency investigation | T093, T104, B06 | A deep link selects the focus. Two direct edges to the same peer produce different relationship and peer counts. |
| Q05 | Catalog and activity | T003, T088, T092, B07 | Diagram and flow catalogs render their level, step and activity columns. Pin/open operations record visits. |
| Q06 | Tags and combined filters | T084, B03 | Taxonomy assignments are exercised in the model. Combined inventory filters and cleared selections require Chromium for end-to-end verification. |
| Q07 | Technology catalog | T084, T097, T102 | Contracts verify assignments and icon selection. The canvas renders a technology label. Vendor technology artwork is outside the package. |
| Q08 | Group boundaries | T084, T102 | Multiple group assignment is exercised. A server-rendered group boundary expands after a member moves. |

### Flows and interactive playback

| ID | Requirement | Evidence | Implementation and verification scope |
| --- | --- | --- | --- |
| F01 | Create and edit a flow | T085, T107, B07 | Reordering, duplicating, deletion and resulting step order are checked. |
| F02 | Message versus process | T085, T107, B07 | Request/response direction is scenario-specific. Tests check that invalid off-diagram steps are rejected. |
| F03 | Step context | T085, B14 | Introduction, information, process, conclusion and narration are exercised in real scenarios. |
| F04 | Branching and composition | T086, T106, B14 | Model tests cover alternate and parallel groups. In-process Blazor events choose a path, enter a linked flow and return to the originating step. |
| F05 | Playback and positioning | T103, T106, T107, B07, B14 | Blazor events verify next/back/restart, active relationship and current diagram. A Chromium case covers jump selection and visual focus. |
| F06 | Export a scenario | T048, T049, T050, T105, B07 | Plain text, Mermaid and PlantUML outputs are checked for ordering and reversed endpoints. External sequence renderers were not executed. |

### Collaboration, sharing and embedding

| ID | Requirement | Evidence | Implementation and verification scope |
| --- | --- | --- | --- |
| C01 | Concurrent editing | T004, T035, B08 | Stale form revisions fail without overwriting peer changes. Cross-page refresh, cursors and drag rendering require a browser host. |
| C02 | Comment and mention | T005, T108, B09 | A viewer can post and reply. The workspace discussion inventory exposes cross-diagram mentions. SMTP invitations are a separate integration. |
| C03 | Comment lifecycle | T005, T108, B09 | Tests resolve and reopen threads. Open, resolved, authored and mentioned filters have a browser scenario. |
| C04 | Read-only links | T054, T103, B10 | The public view renders the stored flow step and hides internal discussion. It supports initial object, tags, scale and diagram restriction. |
| C05 | Protection and revocation | T029, T054, B10 | Tests cover local password and federated gates, revocation and organization-wide sharing disablement. Real identity-provider login is external. |
| C06 | Versioned embeds | T031, T054, B10 | Live and snapshot views render different content after an edit, and the HTTP response permits configured frame parents. Third-party browser cookies remain environment dependent. |
| C07 | Member export rights | T005, T053, B16 | Viewer export is exercised through authenticated HTTP. Model mutation and administrative audit export are denied. |

### Drafts, versions and recovery

| ID | Requirement | Evidence | Implementation and verification scope |
| --- | --- | --- | --- |
| V01 | Isolated proposals | T006, B11 | Draft changes use an isolated graph and appear on latest only after a successful merge. |
| V02 | Change scope | T006, B11 | Draft edits enforce fixed parent and type, with independent model and diagram changes. |
| V03 | Review and merge | T006, T007, B11 | Clean merges create versions. A same-entity conflict blocks commit and leaves latest intact. Manual reconciliation is an implementation choice. |
| V04 | Draft inventory | T008, T095 | Catalog fields include status, contributors, timestamps, change count and affected diagrams. An archived draft becomes read-only. |
| V05 | Immutable snapshot | T009, T096, B11 | A saved snapshot remains immutable across edits to latest. The implementation uses administrator-only manual snapshots. |
| V06 | Scheduled snapshots and reversion | T009, T030 | Contracts exercise revert confirmation, pre-revert backup, the weekly setting and the Friday UTC eligibility rule. |

### Ownership, decisions and activity history

| ID | Requirement | Evidence | Implementation and verification scope |
| --- | --- | --- | --- |
| G01 | Team administration | T010, T084, T098 | Teams, memberships, multiple assignments and lists of owned objects are represented in the workspace. |
| G02 | Owner-restricted edits | T010 | Tests deny nonowner edits and outgoing relationship changes, allow independent child edits, and grant access after team membership changes. |
| G03 | Decision register | T011, T020, T099, B12 | Decision records have a title, summary, context, decision and consequences. The catalog searches records and orders by creation time. |
| G04 | Decision lifecycle | T011, T036, B12 | Approved records are finalized. API status names map to the register lifecycle and back. |
| G05 | Decision evidence | T011, B12 | Related records, diagrams, drafts and external evidence URLs are validated and retained. |
| G06 | Landscape history | T019, T051, T094 | Landscape history records time, user, action, domain and source. Server-rendered history and CSV downloads are exercised. |
| G07 | Organizational audit | T019, T052, T053, B16 | Sign-in and view activity enter the organization audit. The authorized export succeeds and viewer access is rejected. |

### File import and export

| ID | Requirement | Evidence | Implementation and verification scope |
| --- | --- | --- | --- |
| X01 | Structured file input | T034, T056, B13 | Contracts ingest JSON and YAML, hierarchy, database/store, tags and technologies. Optional vendor fields have limited semantic mapping. |
| X02 | Import result | T056, B13 | Standard imports update model identities and leave the count of authored diagrams unchanged. The generated viewer reads the model directly. |
| X03 | Data export | T034, T039, T040, T041, B13 | JSON and separate object and connection CSV inventories are inspected via authenticated HTTP. |
| X04 | Diagram graphics | T045, T046 | The graphics endpoints produce SVG and a PNG file with its native signature. The export renderer has its own styling. |
| X05 | Human- and machine-readable summaries | T042, T043, T044, T047, T101 | Download tests inspect PDF bytes and Markdown, HTML and LLMs.txt content. The export panel supports scoped and oriented outputs. |
| X06 | Import/export compatibility | T056 | A model export submitted as an import is rejected. An invalid parent rolls back ingestion. |

### Developer interfaces and automation

| ID | Requirement | Evidence | Implementation and verification scope |
| --- | --- | --- | --- |
| A01 | Programmatic access | T036, T055 | Version-scoped REST collections, permissions and mutations are exercised with real HTTP handlers. |
| A02 | Credentials and tooling | T021, T055 | OpenAPI 3.1, scoped keys and revocation are exercised. Java and TypeScript client source is included. Their native toolchains were unavailable here. |
| A03 | Import reconciliation | T056, T057 | A durable queue accepts imports, records success or failure, reconciles namespace-local IDs and prunes missing entities. |
| A04 | Webhook delivery | T022, T058 | A recording HTTP receiver verifies the exact transmitted HMAC, object/connection changes and persisted delivery. A public HTTPS receiver was not contacted. |
| A05 | Assistant access | T059 | MCP tool discovery, reads and writes run through the HTTP endpoint. This implementation authenticates clients using scoped bearer keys. |
| A06 | Generated descriptions and insights | T023, T024, T025 | Tests verify opt-in, prompts, selected model context and returned content using a recording provider. A live model service was not contacted. |
| A07 | Agent-assisted diagram creation | T026, T027 | The REST command atomically converts the documented Mermaid C4 subset or a structured design sketch into objects, edges and an authored diagram. |

## Reproduce the checks

From the source directory, run the following commands on a machine that permits a local web server and Chromium. Each test receives disposable data. A failed test retains its trace when available.

```sh
dotnet build tests/Checks/Checks.csproj
npm install
npx playwright install chromium
npm test
```

## Test index

### Executed application and component checks

| ID | Test | Source |
| --- | --- | --- |
| T001 | workspace membership, landscape grants and revocation | governance.contract.spec.cjs · 2 |
| T002 | invitation binds email, is single use, and revoked token cannot register | governance.contract.spec.cjs · 8 |
| T003 | pin, personal visit and unpin | governance.contract.spec.cjs · 15 |
| T004 | stale revision rejected with no partial changes | governance.contract.spec.cjs · 19 |
| T005 | viewer comments, replies, resolves and reopens but cannot author | governance.contract.spec.cjs · 23 |
| T006 | isolated proposal, edit restrictions, independent live edit survives merge | governance.contract.spec.cjs · 28 |
| T007 | same entity conflict leaves proposal open and live version intact | governance.contract.spec.cjs · 35 |
| T008 | archiving closes further edits and preserves inspectable draft | governance.contract.spec.cjs · 40 |
| T009 | snapshot immutable, revert confirmation, pre-revert backup, weekly schedule | governance.contract.spec.cjs · 41 |
| T010 | owner lock on object and outgoing edge excludes nonowners and allows descendants | governance.contract.spec.cjs · 47 |
| T011 | decision evidence, rejected revision and approved finality | governance.contract.spec.cjs · 54 |
| T012 | Free entitlement denies domain | governance.contract.spec.cjs · 60 |
| T013 | Free entitlement denies landscape | governance.contract.spec.cjs · 60 |
| T014 | Free entitlement denies team | governance.contract.spec.cjs · 60 |
| T015 | Free entitlement denies key | governance.contract.spec.cjs · 60 |
| T016 | Free entitlement denies hook | governance.contract.spec.cjs · 60 |
| T017 | Free entitlement denies flow | governance.contract.spec.cjs · 60 |
| T018 | Free entitlement denies share | governance.contract.spec.cjs · 60 |
| T019 | chronological audit retains actor, source, action and domain | governance.contract.spec.cjs · 62 |
| T020 | multiple resource links and structured decision narrative survive edits | governance.contract.spec.cjs · 63 |
| T021 | OpenAPI describes actual auth, version scope, format and async import | integrations.contract.spec.cjs · 2 |
| T022 | real dispatcher signs exact transmitted payload and acknowledges delivery | integrations.contract.spec.cjs · 3 |
| T023 | opt-in display generation sends selected model context to configured provider | integrations.contract.spec.cjs · 7 |
| T024 | opt-in detailed generation sends selected model context to configured provider | integrations.contract.spec.cjs · 7 |
| T025 | opt-in summary generation sends selected model context to configured provider | integrations.contract.spec.cjs · 7 |
| T026 | authorized Mermaid creates model identities, containment, named connection and authored view | integrations.contract.spec.cjs · 15 |
| T027 | authorized Sketch creates model identities, containment, named connection and authored view | integrations.contract.spec.cjs · 15 |
| T028 | existing account requests matching-domain organization and admin admits it | integrations.contract.spec.cjs · 20 |
| T029 | trusted SAML gateway identity is distinct from password authentication | integrations.contract.spec.cjs · 25 |
| T030 | Friday UTC scheduler policy skips non-Friday and disabled schedules | integrations.contract.spec.cjs · 32 |
| T031 | embedding policy allows HTTPS parents and limited share omits unrelated objects | integrations.contract.spec.cjs · 35 |
| T032 | invite queued for mail remains revocable before delivery | integrations.contract.spec.cjs · 38 |
| T033 | Free seat limit and Growth import monthly boundary | integrations.contract.spec.cjs · 42 |
| T034 | database alias, namespace parent, named tag groups and technology mappings | integrations.contract.spec.cjs · 48 |
| T035 | saved JSON survives process recreation without plaintext passwords or API tokens | integrations.contract.spec.cjs · 52 |
| T036 | API decision lifecycle names map to the register and enforce finality | integrations.contract.spec.cjs · 56 |
| T037 | paid organization federated-domain limits are enforced | integrations.contract.spec.cjs · 60 |
| T038 | actual sign-in issues authenticated cookie and rejects missing CSRF | io.contract.spec.cjs · 2 |
| T039 | download json | io.contract.spec.cjs · 8 |
| T040 | download objects.csv | io.contract.spec.cjs · 8 |
| T041 | download connections.csv | io.contract.spec.cjs · 8 |
| T042 | download md | io.contract.spec.cjs · 8 |
| T043 | download html | io.contract.spec.cjs · 8 |
| T044 | download llms.txt | io.contract.spec.cjs · 8 |
| T045 | download svg | io.contract.spec.cjs · 8 |
| T046 | download png | io.contract.spec.cjs · 8 |
| T047 | download pdf | io.contract.spec.cjs · 8 |
| T048 | download text | io.contract.spec.cjs · 8 |
| T049 | download mermaid | io.contract.spec.cjs · 8 |
| T050 | download plantuml | io.contract.spec.cjs · 8 |
| T051 | download history.csv | io.contract.spec.cjs · 8 |
| T052 | download audit.csv | io.contract.spec.cjs · 8 |
| T053 | viewer exports inventory while audit and unauthenticated download denied | io.contract.spec.cjs · 12 |
| T054 | public and historical renders, protected gates and revocation | io.contract.spec.cjs · 16 |
| T055 | version scoped REST, writable vs read-only and key revocation | io.contract.spec.cjs · 24 |
| T056 | YAML ingestion, idempotent namespaces and prune isolation | io.contract.spec.cjs · 31 |
| T057 | HTTP background import returns job ID and exposes success or failure | io.contract.spec.cjs · 39 |
| T058 | persisted webhook outbox records create/update/delete with before and after | io.contract.spec.cjs · 45 |
| T059 | MCP discovery, reads and write control at organization and key | io.contract.spec.cjs · 49 |
| T060 | independent copies and shared cross-domain identity | model.contract.spec.cjs · 3 |
| T061 | Actor under domain true | model.contract.spec.cjs · 11 |
| T062 | Group under domain true | model.contract.spec.cjs · 11 |
| T063 | System under domain true | model.contract.spec.cjs · 11 |
| T064 | App under commerce true | model.contract.spec.cjs · 11 |
| T065 | Store under commerce true | model.contract.spec.cjs · 11 |
| T066 | Component under db true | model.contract.spec.cjs · 11 |
| T067 | App under db false | model.contract.spec.cjs · 11 |
| T068 | Component under commerce false | model.contract.spec.cjs · 11 |
| T069 | System under web false | model.contract.spec.cjs · 11 |
| T070 | sibling/ancestor conflicts roll back and other system can reuse name | model.contract.spec.cjs · 16 |
| T071 | separate descriptions, source link, status and identity persist over restart | model.contract.spec.cjs · 20 |
| T072 | removing only a placement preserves model and permits reuse | model.contract.spec.cjs · 25 |
| T073 | deletion confirmation, descendants, owned diagrams and incident edges | model.contract.spec.cjs · 31 |
| T074 | Context view under domain true | model.contract.spec.cjs · 36 |
| T075 | Context view under db false | model.contract.spec.cjs · 36 |
| T076 | App view under commerce true | model.contract.spec.cjs · 36 |
| T077 | App view under domain false | model.contract.spec.cjs · 36 |
| T078 | Component view under web true | model.contract.spec.cjs · 36 |
| T079 | Component view under db true | model.contract.spec.cjs · 36 |
| T080 | Component view under customer false | model.contract.spec.cjs · 36 |
| T081 | placement-specific zoom accepts children and rejects unrelated scope | model.contract.spec.cjs · 38 |
| T082 | named edges, lower-level projection, intermediary and presentation | model.contract.spec.cjs · 43 |
| T083 | retarget original vs create a distinct connection | model.contract.spec.cjs · 49 |
| T084 | multiple groups and ownership, tags, technology and icon | model.contract.spec.cjs · 55 |
| T085 | reordered and duplicated steps, narration and reversed reply | model.contract.spec.cjs · 61 |
| T086 | alternate and parallel paths and cross-flow composition | model.contract.spec.cjs · 68 |
| T087 | authenticated screen renders Overview | screens.contract.spec.cjs · 20 |
| T088 | authenticated screen renders Diagrams | screens.contract.spec.cjs · 20 |
| T089 | authenticated screen renders Model objects | screens.contract.spec.cjs · 20 |
| T090 | authenticated screen renders Model connections | screens.contract.spec.cjs · 20 |
| T091 | authenticated screen renders Model viewer | screens.contract.spec.cjs · 20 |
| T092 | authenticated screen renders Flows | screens.contract.spec.cjs · 20 |
| T093 | authenticated screen renders Dependencies | screens.contract.spec.cjs · 20 |
| T094 | authenticated screen renders History | screens.contract.spec.cjs · 20 |
| T095 | authenticated screen renders Drafts | screens.contract.spec.cjs · 20 |
| T096 | authenticated screen renders Versions | screens.contract.spec.cjs · 20 |
| T097 | authenticated screen renders Technologies | screens.contract.spec.cjs · 20 |
| T098 | authenticated screen renders Ownership teams | screens.contract.spec.cjs · 20 |
| T099 | authenticated screen renders Decision records | screens.contract.spec.cjs · 20 |
| T100 | authenticated screen renders Settings | screens.contract.spec.cjs · 20 |
| T101 | authenticated screen renders Export | screens.contract.spec.cjs · 20 |
| T102 | rendered nodes, technology label, dynamic group boundary and direction markers | screens.contract.spec.cjs · 23 |
| T103 | shared flow resumes at specified step with active relationship and read-only controls | screens.contract.spec.cjs · 29 |
| T104 | focus resolves from deep link, direct relationships and distinct peer counts differ | screens.contract.spec.cjs · 33 |
| T105 | sequence exports preserve ordered request and reverse reply endpoints | screens.contract.spec.cjs · 36 |
| T106 | actual Blazor events follow an alternate branch, enter a linked flow and return to the originating step | screens.contract.spec.cjs · 41 |
| T107 | actual Blazor events advance, reverse and restart the presented sequence | screens.contract.spec.cjs · 47 |
| T108 | workspace discussion inventory locates a thread from another diagram | screens.contract.spec.cjs · 50 |

### Chromium scenarios awaiting execution

| ID | Browser scenario |
| --- | --- |
| B01 | sign out and return with the same account |
| B02 | context/app/component changes the required parent and creates sibling app views |
| B03 | catalog creation, duplicate validation and combined description/status filters |
| B04 | remove a placement, re-add it, preview and cancel permanent deletion |
| B05 | drill down, change catalog, inspect the generated model viewer |
| B06 | keyboard search opens a connection, dependency view counts direct peers |
| B07 | flow catalog, playback, jump, reverse navigation and export |
| B08 | two browser pages synchronize edits and a refresh retains them |
| B09 | pin question, reply, resolve, search mentions and reopen |
| B10 | isolated password-protected share and immediate revocation |
| B11 | isolated draft changes appear on latest only after reviewed merge |
| B12 | decision register finalizes and exposes evidence |
| B13 | upload real JSON, inspect imported data and download the catalog |
| B14 | choose an alternate path, follow another flow, return and select the other path |
| B15 | draw an edge, reuse the existing relationship and drag its endpoint |
| B16 | invited viewer opens export, participates in discussions and cannot edit objects |
| B17 | duplicate a landscape, preview a domain move and preserve the original |
