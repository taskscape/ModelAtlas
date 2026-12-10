const {test, expect} = require('./fixture.cjs');
const {login} = require('./http.cjs');
const columns = ['name','group','domain','level','contributors','lastEdit','views','edits'];

async function catalog(a,s,filters={},headers) {
  const page=await a.http('GET','/?'+new URLSearchParams({org:s.org,land:s.land,v:s.version,tab:'Diagrams',...filters}),
    '',headers??await login(a));
  expect(page.status).toBe(200);
  return page.text;
}

function readRow(html,name) {
  const rows=[...html.matchAll(/<tr\b[^>]*>([\s\S]*?)<\/tr>/g)];
  const cells=rows.map(r=>[...r[1].matchAll(/<td\b[^>]*>([\s\S]*?)<\/td>/g)].map(c=>c[1].replace(/<[^>]+>/g,'').trim()));
  const row=cells.find(c=>c[0]===name);
  return row && Object.fromEntries(columns.map((key,i)=>[key,row[i]]));
}

test('Catalog groups survive copies, snapshots and restarts, support rename and ungroup, and preserve the canvas',async({atlas:a})=>{
  const s=await a.setup();
  const original=await a.graph(s);
  const gid=(await a.cmd(s,'diagram-group',{name:'Commerce architecture'})).id;
  await a.cmd(s,'assign-diagram-group',{groupId:gid},'apps');
  const copy=await a.cmd(s,'duplicate-diagram',{name:'Order processing alternate'},'apps');
  const snap=await a.cmd(s,'snapshot',{name:'Grouped catalog',notes:'Before renaming'});
  await a.cmd(s,'diagram-group',{name:'Checkout architecture'},gid);
  await a.restart();
  let g=await a.graph(s);
  expect(g.diagrams.find(d=>d.id===copy.id).groupId).toBe(gid);
  expect(g.diagrams.find(d=>d.id==='apps').places).toEqual(original.diagrams.find(d=>d.id==='apps').places);
  expect(g.diagramGroups).toEqual([{id:gid,name:'Checkout architecture'}]);
  const headers=await login(a);
  const exportGroup=async diagram=>{
    const report=await a.http('GET','/download/'+s.org+'/'+s.land+'/latest/json?scope='+diagram,'',headers);
    expect(report.status).toBe(200);
    return JSON.parse(report.text).diagramGroups;
  };
  expect(await exportGroup('apps')).toEqual(g.diagramGroups);
  expect(await exportGroup('context')).toEqual([]);
  const filtered=await catalog(a,s,{group:gid});
  expect(readRow(filtered,'Order processing').group).toBe('Checkout architecture');
  expect(readRow(filtered,'Commerce context')).toBeUndefined();
  expect(await catalog(a,s,{grouped:'1'})).toContain('catalog-group-heading');
  await a.cmd(s,'assign-diagram-group',{groupId:''},copy.id);
  const empty=await catalog(a,s,{group:'ungrouped'});
  expect(readRow(empty,'Order processing alternate').group).toBe('Ungrouped');
  expect(readRow(empty,'Order processing')).toBeUndefined();
  expect((await a.denied(s,'remove-diagram-group',{},gid)).ok).toBe(false);
  await a.cmd(s,'remove-diagram-group',{confirm:'true'},gid);
  g=await a.graph(s);
  expect(g.diagramGroups).toEqual([]);
  expect(g.diagrams.find(d=>d.id==='apps')).toEqual(original.diagrams.find(d=>d.id==='apps'));
  expect(g.flows).toEqual(original.flows);
  expect((await a.graph({...s,version:snap.id})).diagramGroups[0].name).toBe('Commerce architecture');
});

test('Contextual group creation is atomic, scoped and subject to normal editing permissions',async({atlas:a})=>{
  const s=await a.setup(), viewer=await a.participant(s);
  const existing=await a.cmd(s,'diagram-group',{name:'Service maps'});
  const before=await a.graph(s);
  for (const fields of [{groupId:'nonexistent'},{groupId:'new',groupName:' service MAPS '},{groupId:'new',groupName:' '}]) {
    expect((await a.denied(s,'assign-diagram-group',fields,'context')).ok).toBe(false);
  }
  expect((await a.denied(viewer,'assign-diagram-group',{groupId:existing.id},'context')).status).toBe(403);
  expect(await a.graph(s)).toEqual(before);
  const branch=await a.cmd(s,'draft',{name:'Draft organization'}), draft={...s,version:branch.id};
  await a.cmd(draft,'assign-diagram-group',{groupId:'new',groupName:'Proposed systems'},'context');
  expect((await a.graph(s)).diagramGroups).toEqual(before.diagramGroups);
  await a.cmd(s,'merge',{},branch.id);
  const merged=await a.graph(s);
  expect(merged.diagrams.find(d=>d.id==='context').groupId).toBe(merged.diagramGroups.find(g=>g.name==='Proposed systems').id);
  expect((await catalog(a,viewer,{},await login(a,'viewer@example.test')))).not.toContain('Organize Commerce context');
});

test('A successful command counts once for each affected diagram, including shared changes, and excludes failed edits and visits',async({atlas:a})=>{
  const s=await a.setup();
  await a.cmd(s,'visit',{item:'context'});
  await a.cmd(s,'visit',{item:'checkout'});
  await a.cmd(s,'object',{name:'Storefront'},'web');
  expect((await a.meta(s)).diagramEdits).toHaveLength(0);
  await a.cmd(s,'place',{diagram:'context',object:'web',x:'160',y:'340'});
  await a.cmd(s,'object',{name:'Updated storefront'},'web');
  await a.cmd(s,'batch-connections',{connections:'submit,save',shape:'Square'});
  expect((await a.denied(s,'assign-diagram-group',{groupId:'unknown'},'context')).ok).toBe(false);
  const draft=await a.cmd(s,'draft',{name:'Proposed checkout'}), branch={...s,version:draft.id};
  await a.cmd(branch,'object',{name:'Proposed storefront'},'web');
  await a.cmd(branch,'visit',{item:'context'});
  const live=await catalog(a,s), isolated=await catalog(a,branch);
  expect(readRow(live,'Commerce context')).toMatchObject({views:'1',edits:'2',contributors:'Test Architect'});
  expect(readRow(live,'Order processing')).toMatchObject({views:'0',edits:'2'});
  expect(readRow(isolated,'Commerce context')).toMatchObject({views:'1',edits:'1'});
  const snapshot=await a.cmd(s,'snapshot',{name:'Read only',notes:'Check visit'});
  await a.cmd({...s,version:snapshot.id},'visit',{item:'apps'});
  const captured=await catalog(a,{...s,version:snapshot.id});
  expect(readRow(captured,'Order processing')).toMatchObject({views:'1',edits:'0'});
});

test('Earlier workspaces retain dated visits and authored diagrams and can filter a range across midnight',async({atlas:a})=>{
  const s=await a.setup();
  await a.restart(db=>{
    const land=db.organizations[0].landscapes[0]; delete land.model.diagramGroups; delete land.diagramEdits;
    land.visits=['2024-12-01T23:59:59Z','2024-12-02T00:00:00Z','2024-12-02T23:59:59Z','2024-12-03T00:00:00Z'].map(at=>({user:s.user,item:'context',at}));
  });
  const all=await catalog(a,s);
  expect(readRow(all,'Commerce context')).toMatchObject({views:'4',edits:'0',group:'Ungrouped'});
  const filters={period:'Custom range',from:'2024-12-02',through:'2024-12-02'};
  expect(readRow(await catalog(a,s,filters),'Commerce context')).toMatchObject({views:'2',edits:'0'});
  const invalid=await catalog(a,s,{...filters,through:'2024-12-01'});
  expect(invalid).toContain('Choose both dates');
});

test('Calendar presets use local dates and Monday weeks, including both daylight-saving transitions',async({atlas:a})=>{
  const window=(period,today,instants)=>a.ok({op:'calendar-period',period,today,zone:'Europe/Warsaw',instants});
  expect(await window('Yesterday','2026-03-30',['2026-03-28T22:59:59Z','2026-03-28T23:00:00Z','2026-03-29T21:59:59Z','2026-03-29T22:00:00Z']))
    .toMatchObject({matches:[false,true,true,false]});
  expect(await window('Today','2026-10-25',['2026-10-25T00:30:00Z','2026-10-25T01:30:00Z','2026-10-25T23:00:00Z']))
    .toMatchObject({matches:[true,true,false]});
  expect(await window('This week','2027-01-03',[])).toMatchObject({from:'2026-12-28',through:'2027-01-03'});
  expect(await window('This month','2026-12-09',[])).toMatchObject({from:'2026-12-01',through:'2026-12-09'});
});
