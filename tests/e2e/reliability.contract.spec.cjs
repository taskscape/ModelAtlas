const {test, expect} = require('./fixture.cjs');

// Cover infrastructure failures with deterministic C# boundaries rather than live outages or OS-specific file locks.
// Reproduce malformed pruning and invalid external Git records against durable production state, including restart/recovery.
for (const scenario of ['import-collection-shapes', 'git-invalid-close-null', 'git-invalid-close-reference',
  'git-invalid-recovery-null', 'git-invalid-recovery-reference',
  // Verify bounded transient retry state, committed-save notifications and watch ownership across Git lifecycle changes.
  'webhook-retry-metadata', 'notification-isolation', 'watch-private-publication', 'watch-conflict-recovery', 'watch-deletion-revocation',
  'import-commit', 'import-rejection', 'import-malformed', 'import-depth', 'import-depth-rejection-write',
  'git-init-stale', 'git-init-restart', 'git-init-ack', 'git-init-external', 'git-init-journal-write', 'git-init-real-restart',
  'git-connect', 'git-disconnect', 'git-stale', 'git-disconnect-stale', 'git-cancel',
  'git-notification', 'webhook-timeout', 'webhook-cancel', 'webhook-blocked', 'webhook-replay', 'mail-permanent', 'mail-restart', 'mail-cancel',
  'editor-storage', 'editor-boundary', 'delivery-paging']) {
  test('Reliability recovery: ' + scenario, async ({atlas}) => {
    const result = await atlas.raw({op: 'reliability', scenario});
    expect(result, result.error).toMatchObject({ok: true, value: true});
  });
}

// Both public command transports must reject invalid shapes without mutating the model or returning server errors.
test('REST and MCP reject null and malformed command members', async ({atlas}) => {
  const s = await atlas.setup();
  const key = await atlas.cmd(s, 'key', {name: 'Validation', write: 'true'});
  await atlas.cmd(s, 'settings', {name: 'Reliability', mcpWrite: 'true', sharing: 'true'});
  const headers = {'X-API-Key': key.secret, 'Content-Type': 'application/json'};
  const before = await atlas.graph(s);
  for (const command of [
    {action: 'object'}, {action: 'object', fields: null}, {action: 'object', fields: {name: null}},
    {action: null, fields: {}}, {action: 'object', fields: {}, id: null}
  ]) {
    const rest = await atlas.http('POST', `/v1/landscapes/${s.land}/versions/latest/commands`, JSON.stringify(command), headers);
    expect(rest.status, rest.text).toBe(400);
    const mcp = await atlas.http('POST', '/mcp', JSON.stringify({jsonrpc: '2.0', id: 1, method: 'tools/call', params: {name: 'change_model', arguments: command}}), headers);
    expect(mcp.status).toBe(200);
    expect(JSON.parse(mcp.text).error.code).toBe(-32602);
  }
  const malformed = await atlas.http('POST', '/mcp', JSON.stringify({id: 2, method: 'tools/call', params: {name: 'change_model', arguments: {action: 'object', fields: {name: []}}}}), headers);
  expect(JSON.parse(malformed.text).error.code).toBe(-32602);
  expect(await atlas.graph(s)).toEqual(before);
});

// Nested sketch JSON must be validated before construction, with public client errors and no model/history side effects.
test('REST rejects malformed sketch rows and accepts a valid sketch afterward', async ({atlas}) => {
  const s = await atlas.setup();
  const key = await atlas.cmd(s, 'key', {name: 'Sketch validation', write: 'true'});
  const headers = {'X-API-Key': key.secret, 'Content-Type': 'application/json'};
  const before = await atlas.graph(s), meta = await atlas.meta(s);
  const node = {id: 'a', name: 'Sketch A', type: 'System'};
  const link = {from: 'a', to: 'b', name: 'Calls'};
  const invalid = [{nodes: [null], links: []}, {nodes: [node], links: [null]}];
  for (const field of ['id', 'name', 'type']) {
    for (const value of [null, '']) invalid.push({nodes: [{...node, [field]: value}], links: []});
    const missing = {...node}; delete missing[field]; invalid.push({nodes: [missing], links: []});
  }
  for (const field of ['from', 'to', 'name']) {
    for (const value of [null, '']) invalid.push({nodes: [node], links: [{...link, [field]: value}]});
    const missing = {...link}; delete missing[field]; invalid.push({nodes: [node], links: [missing]});
  }
  invalid.push({nodes: [node], links: [{...link, to: 'missing'}]});
  for (const sketch of invalid) {
    const response = await atlas.http('POST', `/v1/landscapes/${s.land}/versions/latest/commands`, JSON.stringify({
      action: 'diagram-from-source', fields: {format: 'Sketch', name: 'Sketch diagram', source: JSON.stringify(sketch)}
    }), headers);
    expect(response.status, response.text).toBe(400);
    expect(JSON.parse(response.text).error).toBeTruthy();
  }
  expect(await atlas.graph(s)).toEqual(before);
  expect(await atlas.meta(s)).toEqual(meta);
  const valid = {nodes: [node, {id: 'b', name: 'Sketch B', type: 'System'}], links: [link]};
  const response = await atlas.http('POST', `/v1/landscapes/${s.land}/versions/latest/commands`, JSON.stringify({
    action: 'diagram-from-source', fields: {format: 'Sketch', name: 'Sketch diagram', source: JSON.stringify(valid)}
  }), headers);
  expect(response.status, response.text).toBe(200);
  expect((await atlas.graph(s)).objects).toHaveLength(before.objects.length + 2);
});
