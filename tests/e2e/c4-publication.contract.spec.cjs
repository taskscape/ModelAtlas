const {test, expect} = require('./fixture.cjs');
const {login} = require('./http.cjs');

// Read through the authenticated publication route to catch differences between the model and the reader's artifact.
function download(atlas, session, headers, format, scope, version = 'latest') {
  return atlas.http('GET', `/download/${session.org}/${session.land}/${version}/${format}?scope=${scope}`, '', headers);
}

test('Sequence downloads preserve nested alternate and parallel paths and identify interleaved steps', async ({atlas}) => {
  const s = await atlas.setup(), headers = await login(atlas);
  const flow = (await atlas.cmd(s,'flow',{name:'Write result', diagram:'apps'})).id;
  const step = (type,name,fields = {}) => atlas.cmd(s,'step',{flow,type,name,...fields});
  const result = await step('Alternate','Persistence');
  await step('Process','Confirm order',{ref:'web',branch:result.id,path:'Success'});
  const retry = await step('Parallel','Recover',{branch:result.id,path:'Failure'});
  await step('Message','Retry',{ref:'submit',branch:retry.id,path:'Retry order'});
  await step('Process','Notify',{ref:'web',branch:retry.id,path:'Notify owner'});
  for (const fmt of ['mermaid','plantuml']) {
    const response = await download(atlas,s,headers,fmt,flow);
    expect(response.status).toBe(200);
    expect(response.text).toContain('alt Persistence / Success');
    expect(response.text).toContain('else Failure\npar Recover / Retry order');
    expect(response.text).toContain((fmt === 'mermaid' ? 'and' : 'else')+' Notify owner');
    expect(response.text).toContain('end\nend');
  }
  await step('Conclusion','Finish');
  await step('Process','Late success step',{ref:'web',branch:result.id,path:'Success'});
  expect((await download(atlas,s,headers,'mermaid',flow)).status).toBe(400);
  expect((await download(atlas,s,headers,'text',flow)).text).toContain('[Persistence / Success] Late success step');
});

test('A context with two internal systems belongs to its chosen brief and a landscape belongs to neither', async ({atlas}) => {
  const s = await atlas.setup(), headers = await login(atlas);
  const other = await atlas.cmd(s,'object',{name:'Inventory',type:'System'});
  const context = await atlas.cmd(s,'diagram',{name:'Supply boundary',level:'Context',focus:'commerce'});
  await atlas.cmd(s,'place',{diagram:context.id,object:other.id});
  const landscape = await atlas.cmd(s,'diagram',{name:'Portfolio map',level:'Landscape'});
  await atlas.cmd(s,'place',{diagram:landscape.id,object:'commerce'});
  const before = await atlas.cmd(s,'snapshot',{name:'Original boundary',notes:'Before refocus'});
  const brief = (system,version) => download(atlas,s,headers,'system-brief',system,version);
  expect((await brief('commerce')).text).toContain('Supply boundary');
  expect((await brief(other.id)).text).not.toContain('Supply boundary');
  expect((await brief('commerce')).text).not.toContain('Portfolio map');
  await atlas.cmd(s,'diagram',{name:'Supply boundary',focus:other.id},context.id);
  expect((await brief(other.id)).text).toContain('Supply boundary');
  expect((await brief('commerce')).text).not.toContain('Supply boundary');
  expect((await brief('commerce',before.id)).text).toContain('Supply boundary');
  // Simulate an existing installation with a pre-focus context. Keep it publishable until the author sets a focus.
  await atlas.restart(db => { delete db.organizations[0].landscapes[0].model.diagrams.find(d=>d.id==='context').focus; });
  expect((await brief('commerce')).text).toContain('Commerce context');
});

test('An offline reader follows a question to its decision and replacement in the correct edition', async ({atlas}) => {
  const s = await atlas.setup(), headers = await login(atlas);
  const version = await atlas.cmd(s,'snapshot',{name:'Original payment design',notes:'Before replacement'});
  const replacement = await atlas.cmd(s,'decision',{name:'New authorization policy',status:'Approved',supersedes:'payment-authorization'});
  await atlas.cmd(s,'connection',{name:'Persists order',from:'orders',to:'db',status:'Future'},'save');
  await atlas.cmd(s,'object',{name:'Storefront',status:'Deprecated'},'web');
  const current = (await download(atlas,s,headers,'system-brief','commerce')).text;
  const questions = current.slice(current.indexOf('<h2>Open questions'));
  expect(questions).toMatch(/href="#([^"]+)">Delegate payment authorization<\/a>/);
  expect(current).toContain('Superseded by · ');
  expect(current).toContain('New authorization policy');
  expect(current).toContain('Future');
  expect(current).toContain('Deprecated');
  expect((await download(atlas,s,headers,'system-brief','commerce',version.id)).text).not.toContain('New authorization policy');
  expect((await atlas.denied(s,'decision',{name:'Conflicting replacement',status:'Approved',supersedes:'payment-authorization'})).ok).toBe(false);
  expect((await atlas.graph(s)).decisions.find(d=>d.id===replacement.id).supersedes).toBe('payment-authorization');
});

test('Two source views reuse a service and retain a local flow and rationale through a protocol change', async ({atlas}) => {
  const s = await atlas.setup();
  const key = await atlas.cmd(s,'key',{name:'Review import'});
  const source = 'C4Container\nSystem_Boundary(warehouse, "Warehouse") {\nContainer(worker, "Picker", "Go", "Picks stock")\nContainerDb(stock, "Stock", "SQL")\n}\nRel(worker, stock, "Writes", "TCP")';
  const fields = {name:'Picking',namespace:'warehouse-docs',viewKey:'picking',format:'Mermaid',source};
  const preview = (fields) => atlas.http('POST',`/v1/landscapes/${s.land}/versions/latest/diagram-source/preview`,
    JSON.stringify({action:'diagram-from-source',fields}),{'X-API-Key':key.secret,'Content-Type':'application/json'});
  const before = await atlas.graph(s);
  const lossy = {...fields,source:source.replace('"Writes", "TCP"','"Writes", "TCP", "unused"')};
  const response = await preview(lossy);
  expect(response.status).toBe(200);
  expect(JSON.parse(response.text)).toMatchObject({level:'Container',focus:'Warehouse',newObjects:3,warnings:[expect.stringContaining('Writes')]});
  expect((await atlas.denied(s,'diagram-from-source',lossy)).ok).toBe(false);
  expect(await atlas.graph(s)).toEqual(before);
  const first = await atlas.cmd(s,'diagram-from-source',fields);
  await atlas.cmd(s,'diagram-from-source',{...fields,name:'Support view',viewKey:'support'});
  const graph = await atlas.graph(s), view = graph.diagrams.find(d=>d.id===first.id);
  const service = graph.objects.find(o=>o.name==='Picker');
  expect(view).toMatchObject({level:'App',parent:service.parent});
  const flow = await atlas.cmd(s,'flow',{name:'Local walkthrough',diagram:first.id});
  const step = await atlas.cmd(s,'step',{name:'Save',flow:flow.id,type:'Message',ref:view.edges[0]});
  const decision = await atlas.cmd(s,'decision',{name:'Local reasoning',related:view.edges[0]});
  const updated = await atlas.cmd(s,'diagram-from-source',{...fields,source:source.replace('"TCP"','"HTTPS"')});
  expect(updated.id).toBe(first.id);
  const after = await atlas.graph(s);
  expect(after.objects.filter(o=>o.name==='Picker').map(o=>o.id)).toEqual([service.id]);
  expect(after.connections.filter(e=>e.name==='Writes')).toHaveLength(1);
  const edge = after.connections.find(e=>e.id===view.edges[0]);
  expect(edge.tech.map(id=>after.taxonomy.find(t=>t.id===id).name)).toEqual(['HTTPS']);
  expect(after.flows.find(f=>f.id===flow.id).steps[0]).toMatchObject({id:step.id,ref:edge.id});
  expect(after.decisions.find(d=>d.id===decision.id).related).toEqual([edge.id]);
});
