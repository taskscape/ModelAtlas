# IcePanel research and the signed-in recheck

The baseline is the functional specification dated 9 December 2026. Its 67 requirements and acceptance scenarios are included verbatim in `requirements.json`. The identifiers below resolve the source codes in that file. Public demos illustrate flow and diagram behavior. Reviews provide qualitative user experience evidence. Entitlement rules in this implementation are grounded in the specification and product documentation.

## What the authenticated interface clarified

| IcePanel interaction | Observation | Model Atlas implementation |
| --- | --- | --- |
| Open Create diagram from Overview and select Context | The selector offers Context, App and Component. A context diagram starts in Default domain. | The creation form starts at context level and selects a domain. |
| Switch the new diagram to App or Component | An app diagram requests a system. The component-diagram guidance identifies an app or store as the parent. | The eligible parent options change with the level. The command service also rejects incompatible parents. |
| Open Model objects and inspect Filter | The filters cover technology, status, ownership, groups, tags, type, diagram and details. Displayed and detailed descriptions have independent presence criteria. | The object inventory combines these criteria. Each description can be set independently to present, missing or unrestricted. |

The inspection used the existing signed-in session and returned to Overview. No private model, credential, email address, screenshot or customer landscape identifier was copied into the sample application. Permission-sensitive operations were exercised against fictional data in Model Atlas. The product inspection did not establish the account's plan, private implementation, billing behavior or an identity-provider configuration.

## Evidence references

- **01** · [Architecture data model](https://developer.icepanel.io/core-concepts/overview)
- **02** · [Organizations](https://docs.icepanel.io/core-features/organizations)
- **03** · [Roles and permissions](https://docs.icepanel.io/collaboration/collaboration)
- **04** · [Landscapes and overview](https://docs.icepanel.io/core-features/landscape)
- **05** · [Domains](https://docs.icepanel.io/core-features/domains.md)
- **06** · [Object modelling](https://docs.icepanel.io/core-features/modelling)
- **07** · [Diagram authoring](https://docs.icepanel.io/core-features/diagramming)
- **08** · [Diagram catalog](https://docs.icepanel.io/core-features/diagramming/diagrams-section)
- **09** · [Model objects table](https://docs.icepanel.io/core-features/modelling/model-objects-view)
- **10** · [Connections list](https://docs.icepanel.io/core-features/modelling/connections-list)
- **11** · [Model viewer](https://docs.icepanel.io/core-features/model-viewer)
- **12** · [Dependencies](https://docs.icepanel.io/core-features/dependencies-view)
- **13** · [Search](https://docs.icepanel.io/core-features/global-search)
- **14** · [Tags](https://docs.icepanel.io/visual-storytelling/perspective-tags)
- **15** · [Technology choices](https://docs.icepanel.io/visual-storytelling/technology-choices)
- **16** · [Flows and step types](https://docs.icepanel.io/visual-storytelling/flows)
- **17** · [Flow catalog](https://docs.icepanel.io/visual-storytelling/flows/flows-section)
- **18** · [Flow presentation walkthrough](https://icepanel.io/academy/product/communicate-stories-with-flows-and-tags)
- **19** · [MonitorMe deployment walkthrough](https://icepanel.io/academy/how-to-diagram/create-deployment-diagrams)
- **20** · [Comments](https://docs.icepanel.io/collaboration/commenting)
- **21** · [Share links and embeds](https://docs.icepanel.io/collaboration/sharing)
- **22** · [Ownership teams](https://docs.icepanel.io/collaboration/ownership-teams.md)
- **23** · [Drafts and merges](https://docs.icepanel.io/future-state-design/drafts)
- **24** · [Versioning](https://docs.icepanel.io/future-state-design/versioning)
- **25** · [Decision records](https://docs.icepanel.io/core-features/decision-records)
- **26** · [Decision record API](https://developer.icepanel.io/api-reference/adrs/update)
- **27** · [Audit logs](https://docs.icepanel.io/security/audit-logs)
- **28** · [Imports](https://docs.icepanel.io/core-features/model-imports)
- **29** · [Import API](https://developer.icepanel.io/api-reference/landscapes/import/create)
- **30** · [Exports](https://docs.icepanel.io/core-features/export.md)
- **31** · [Developer export guide](https://developer.icepanel.io/developer-guide/how-to-guides/export-objects-and-relationships)
- **32** · [API and monthly allowances](https://docs.icepanel.io/integrations/rest-api.md)
- **33** · [Model Context Protocol server](https://docs.icepanel.io/integrations/mcp-server)
- **34** · [Webhooks](https://docs.icepanel.io/integrations/webhooks)
- **35** · [AI features](https://docs.icepanel.io/other-information/ai-in-icepanel)
- **36** · [Agent integrations](https://docs.icepanel.io/integrations/agent-skills)
- **37** · [Current plan comparison](https://icepanel.io/pricing)
- **38** · [December and November release notes](https://feedback.icepanel.io/changelog)
- **39** · [G2 customer reviews](https://www.g2.com/products/icepanel/reviews)
- **40** · [Practitioner discussion of C4 tools](https://www.reddit.com/r/softwarearchitecture/comments/1cwhe7g/tools_for_c4_model/)
- **41** · [Security Assertion Markup Language sign-in](https://docs.icepanel.io/other-information/sso-saml.md)
- **42** · [Model groups](https://docs.icepanel.io/core-features/modelling/groups)
- **43** · [Version API and reverts](https://developer.icepanel.io/core-concepts/versions)
- **44** · [Developer API introduction](https://developer.icepanel.io/developer-guide/getting-started/introduction)
- **45** · [Diagram types](https://developer.icepanel.io/core-concepts/diagrams)
- **46** · [Integrations directory](https://icepanel.io/integrations)
- **P** · [Public IcePanel.io Application diagram and flows](https://s.icepanel.io/poAqz4n9S6fOW3/c2sv/landscape/diagrams/viewer?diagram=7xmqw7WN4a&model=kmqK0BWX6w&overlay_tab=tags)

**U** identifies authenticated observations in the supplied landscape.

## Diagram and connection workflow review, 9 December 2026

The signed-in IcePanel context editor showed a camera with a zoom percentage and a single Add menu with model search and the System, Actor and Group creation tools. Product documentation also describes canvas placement, lower-level relationship reuse, diagram duplication, flow duplication and batch connection editing. The priorities below reflect how often an architect needs each workflow while building a second view of an existing system.

| Priority | Workflow | ModelAtlas after this review |
| --- | --- | --- |
| 1 | Build another view from the shared model | Open **Add or find objects**, double-click blank canvas, or drag an entry from the picker. New objects inherit the diagram scope. Choosing a placed object focuses it. |
| 2 | Navigate and connect a large diagram | Pan the background, zoom at the pointer or fit the diagram. A connection gesture offers direct and lower-level relationships between the displayed endpoints. |
| 3 | Reuse a diagram or flow as a starting point | Duplicate from the catalog or open view. A diagram copy shares model objects and connections and has independent placements. Authors can include its flows. Copied flows have independent steps and branch identifiers. |
| 4 | Maintain a landscape’s connection inventory | Combine sender, receiver, status, tag, technology, usage and description filters. Apply status, line shape, tags and technologies to selected visible rows in one revision-checked operation. |
| 5 | Recover an individual diagram edit | Undo and Redo keep up to 50 edits per author, diagram and working version across reloads. A move of several objects is one edit. An overlapping model change prevents replay. |
| 6 | Select and edit diagram objects together | Shift-click toggles objects. Shift-drag selects objects in a rectangle. The Select objects tool supports the same gestures without a modifier key. A selection can move together, change status, join groups, gain ownership teams or receive tags and technologies. Team assignment uses the same ownership checks as the single-object editor. |
| 7 | Duplicate objects and C4 branches | Duplicate a catalog object or canvas selection. Including descendants also copies owned diagrams and their flows with independent identities. A diagram copy of an object keeps the existing layout and finds space for the new selection. |
| 8 | Check architecture accuracy | Object inspectors can check public GitHub repository and file links on demand or hourly. The diagram and overview count open inaccuracy reports and distinct confirmed missing or moved links. Unverifiable responses retain the last confirmed outcome. |

Product references: [Diagram editor](https://docs.icepanel.io/core-features/diagramming) · [Diagram catalog](https://docs.icepanel.io/core-features/diagramming/diagrams-section) · [Flows](https://docs.icepanel.io/visual-storytelling/flows) · [Connections list](https://docs.icepanel.io/core-features/modelling/connections-list) · [Hotkeys](https://docs.icepanel.io/other-information/hotkeys) · [Model objects view](https://docs.icepanel.io/core-features/modelling/model-objects-view) · [Accuracy score](https://docs.icepanel.io/other-information/glossary).

## Contextual editing review, 9 December 2026

IcePanel's catalog offered **Duplicate object** on a system's context menu. Its object inspector included **Details**, **Connections**, and **History**. Its documentation describes filtering and editing connections, inspecting direct and lower-level dependencies around an object, and authoring flow steps from participants or a relationship.

| Author task | ModelAtlas interaction |
| --- | --- |
| Edit an existing model object | Select it on the canvas or in the catalog and choose **Edit object**. The inspector links to its connections, dependencies and views. Its history records subsequent edits with author, version and changed fields. |
| Edit a relationship | Select a line or its label, edit the connection catalog row, or choose **Edit connection** from the dependency view. Shift selects a range in the connection catalog. Command-click or Control-click toggles individual connections. |
| Work with dependencies | Start from **View dependencies** in the object inspector, search, inspect the peer, or create an incoming or outgoing connection with one endpoint filled in. Dependencies derive from the shared model and include relationships through descendants. |
| Create or edit a flow | Start a flow under **View actions** on its diagram. Add a message from a selected connection, or a process from a selected participant. The step editor offers sender and receiver filters and selects a single matching relationship. Edit the active step during playback. Drag the step grip before another step to adopt its path, or to the end of the flow. Up and Down also work from the keyboard. |
| Remove a relationship or flow | The connection inspector offers separate actions for the current placement and the model connection. Both show the impact on message steps. Deleting a flow removes references to it from calling flows. |
| Preserve existing views | Shared edits retain identities, coordinates and flow references. A retargeted relationship uses the nearest visible C4 ancestor. If neither endpoint nor ancestor is visible, the editor places the missing endpoint in free space. Parallel edges, self-connections and opposite directions have separate routes. |

Provider checks currently cover public GitHub repositories, files and folders. A private or inaccessible repository is marked unverified. Historical object activity starts when the application records an edit.

References include [Dependencies view](https://docs.icepanel.io/core-features/dependencies-view), [Connections list](https://docs.icepanel.io/core-features/modelling/connections-list) and [Flows](https://docs.icepanel.io/visual-storytelling/flows).

## Exploring and reviewing a landscape, 9 December 2026

The signed-in IcePanel model viewer exposed a zoom control and filters for technology, status, ownership, groups, tags, type, diagram and details. Its documentation describes exploring populated objects and tracing the lower-level connections that contribute to a relationship. Three discrepancies affected routine reviews in ModelAtlas.

| Priority | Observed gap | Implemented workflow |
| --- | --- | --- |
| 1 | The generated view mixed all C4 levels, including internal details of unrelated systems. | Start with the landscape. Expand a system or app to see its immediate children and connected peers. Select a line to inspect its direct and lower-level connections and open the diagrams using them. The hierarchy, browser Back button and **Show all levels** provide return paths. |
| 2 | A tag filter dimmed objects but gave reviewers little control over which relationships appeared. | Open **Tags** in an authored diagram or flow, select a group, highlight or pin colors, focus on one tag with immediate neighbors, or hide tagged objects and connections. Shared links can open with pinned tags. |
| 3 | Creating a draft from a diagram lost the current view. The catalog could miss a diagram affected by a shared connection or flow edit. | Stay on the same diagram in the new draft, review changed placements, properties, connections and flows, and open the read-only starting diagram alongside the working view. The draft inspector links to affected diagrams. |

[Model viewer](https://docs.icepanel.io/core-features/model-viewer) · [Perspective tags](https://docs.icepanel.io/visual-storytelling/perspective-tags) · [Drafts](https://docs.icepanel.io/future-state-design/drafts)

## Diagram catalog groups and activity periods, 9 December 2026

The signed-in IcePanel catalog showed diagram name, domain, C4 level, contributors, last edit, views and edits. IcePanel documents period-based sorting and a separate diagram-group resource. Its diagram schema provides one optional group identifier alongside the C4 parent. [Diagram catalog](https://docs.icepanel.io/core-features/diagramming/diagrams-section) · [Diagram groups](https://developer.icepanel.io/api-reference/diagrams/groups/create) · [Diagram fields](https://developer.icepanel.io/api-reference/diagrams/create)

ModelAtlas now supports catalog groups, collapsible sections, group filtering and contextual assignment. Group membership is versioned independently of the placement coordinates and C4 parent. The activity period applies to the views and edits columns, including numeric sorting. ModelAtlas also supports a custom inclusive range in the browser’s time zone. Existing dated visits are retained, and new per-diagram edit records identify the version, contributor and time of each effective change.
