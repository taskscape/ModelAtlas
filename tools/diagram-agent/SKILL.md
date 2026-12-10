---
name: create-architecture-diagram
description: Create a Model Atlas architecture diagram from a Mermaid C4 definition or a domain-driven design sketch.
---

Use the supplied C4 text directly when it follows the supported grammar. Otherwise translate the design into a JSON sketch. Keep bounded contexts as systems, services as apps, persisted aggregates as stores, and participants as actors. Give every element a unique alias. App and store nodes need a system parent. Verify names and dependencies against the user's source. Present unresolved domain questions to the author.

Send a POST to `/v1/landscapes/{landscape}/versions/latest/commands` with the authorized key in the Bearer header. Use action `diagram-from-source`, an empty id and fields `name`, `format` (Mermaid or Sketch), and `source` (the complete text). A successful response contains the authored diagram ID. Retrieve diagrams and check its placements and connections. Each call creates a new diagram. Check existing diagrams before retrying an ambiguous network result.

Mermaid supports C4Context, C4Container and C4Component declarations, title, Person, System, System_Ext, Container, ContainerDb, Component, System_Boundary, Container_Boundary, and Rel. Close each boundary on a separate line. Unsupported directives are reported. Put an app or store inside its system boundary and a component inside its app boundary. Example sketch:

```json
{"name":"Fulfilment","nodes":[{"id":"warehouse","name":"Warehouse","type":"System"},{"id":"picking","name":"Picking","type":"App","parent":"warehouse"},{"id":"operator","name":"Operator","type":"Actor"}],"links":[{"from":"operator","to":"picking","name":"Assigns pick list"}]}
```

