const {test, expect} = require('./fixture.cjs');

const diagram = 'context';
const edit = (a, s, action, fields, id='', scope=diagram) =>
  a.ok({op:'command',session:s,historyDiagram:scope,command:{action,fields,id}});
const history = async (a, s, scope=diagram) =>
  (await a.meta(s)).editorHistory.find(h=>h.diagram===scope && h.user===s.user && h.version===s.version);
const positions = async (a, s) => (await a.graph(s)).diagrams.find(d=>d.id===diagram).places;
const move = (origins, dx, dy) => ({diagram,origins:JSON.stringify(origins),dx:String(dx),dy:String(dy)});

test('Moving a selection creates one durable edit and preserves independent changes on the same diagram', async ({atlas:a})=>{
  const s=await a.setup(), peer=await a.participant(s,'Editor');
  const originals=await positions(a,s), pair=originals.slice(0,2);
  await edit(a,s,'move-selection',move(pair,50,-10));
  const h=await history(a,s), id=h.entries[0].id;
  expect(h.position).toBe(1);
  expect(h.entries[0].changes.map(c=>c.kind)).toEqual(['placement','placement']);
  await a.cmd(peer,'move-selection',move([originals[2]],9,0));
  const moved=await positions(a,s);
  expect(moved.map(p=>p.x)).toEqual([95,350,564]);
  expect(moved[1].zoom).toBe('apps');
  await a.restart();
  await a.cmd(s,'undo-edit',{diagram},id);
  expect(await positions(a,s)).toEqual([...pair,moved[2]]);
  await a.cmd(s,'redo-edit',{diagram},id);
  expect(await positions(a,s)).toEqual(moved);
  expect((await a.denied(peer,'undo-edit',{diagram},id)).status).toBe(409);
  expect((await a.denied(s,'undo-edit',{diagram:'apps'},id)).status).toBe(409);
  expect((await a.denied(await a.participant(s),'undo-edit',{diagram},id)).status).toBe(403);
});

test('A stale drag or overlapping undo rolls back all placements and retains the history cursor', async ({atlas:a})=>{
  const s=await a.setup(), peer=await a.participant(s,'Editor');
  const original=await positions(a,s);
  await edit(a,s,'move-selection',move(original.slice(0,2),80,30));
  const moved=await positions(a,s), id=(await history(a,s)).entries[0].id;
  await a.cmd(peer,'move-selection',move([moved[1]],20,0));
  const changed=await positions(a,s);
  expect((await a.denied(s,'undo-edit',{diagram},id)).status).toBe(409);
  expect((await a.denied(s,'move-selection',move(moved.slice(0,2),100,12))).status).toBe(409);
  expect(await positions(a,s)).toEqual(changed);
  expect((await history(a,s)).position).toBe(1);
  await a.cmd(s,'move-selection',move(changed,20000,-20000));
  const limited=await positions(a,s);
  expect(Math.max(...limited.map(p=>p.x))).toBe(10000);
  expect(Math.min(...limited.map(p=>p.y))).toBe(-10000);
  expect(limited[1].x-limited[0].x).toBe(changed[1].x-changed[0].x);
});

test('Undo restores removed flow steps and attached edges; a new edit replaces the redo branch',async ({atlas:a})=>{
  const s=await a.setup(), scope='apps', original=await a.graph(s);
  await edit(a,s,'unplace',{object:'orders',diagram:scope},'',scope);
  const id=(await history(a,s,scope)).entries[0].id;
  expect((await a.graph(s)).flows[0].steps).toHaveLength(2);
  await a.cmd(s,'undo-edit',{diagram:scope},id);
  const restored=await a.graph(s);
  expect(restored.flows).toEqual(original.flows);
  expect(restored.diagrams[1].places).toEqual(original.diagrams[1].places);
  expect(restored.diagrams[1].edges).toEqual(original.diagrams[1].edges);
  const obj=await edit(a,s,'object',{name:'Gateway',diagram:scope,type:'App',parent:'commerce'},'',scope);
  const added=(await history(a,s,scope)).entries[0].id;
  expect((await a.denied(s,'redo-edit',{diagram:scope},id)).status).toBe(409);
  await a.cmd(s,'undo-edit',{diagram:scope},added);
  expect((await a.graph(s)).objects.some(o=>o.id===obj.id)).toBe(false);
  await a.cmd(s,'redo-edit',{diagram:scope},added);
  expect((await a.graph(s)).diagrams[1].places.some(p=>p.object===obj.id)).toBe(true);
});

test('Bulk object edits respect ownership and version scope and undo as a single operation',async ({atlas:a})=>{
  const s=await a.setup(), peer=await a.participant(s,'Editor');
  const tag=await a.cmd(s,'taxonomy',{name:'Critical',kind:'Tag',color:'#227788'});
  const team=await a.cmd(s,'team',{name:'Owners',members:s.user});
  await a.cmd(s,'object',{name:'Commerce platform',teams:team.id,locked:'true'},'commerce');
  const fields={diagram,objects:'customer,commerce',status:'Future',addTags:tag.id};
  expect((await a.denied(peer,'batch-objects',fields)).status).toBe(403);
  const draft=await a.cmd(s,'draft',{name:'Draft layout'}), branch={...s,version:draft.id};
  await edit(a,branch,'batch-objects',fields);
  const id=(await history(a,branch)).entries[0].id;
  expect((await a.graph(s)).objects[0].status).toBe('Live');
  expect((await a.graph(branch)).objects.slice(0,2).map(o=>o.tags)).toEqual([[tag.id],[tag.id]]);
  expect((await a.denied(s,'undo-edit',{diagram},id)).status).toBe(409);
  await a.cmd(branch,'undo-edit',{diagram},id);
  expect((await a.graph(branch)).objects[0].tags).toEqual([]);
  await a.cmd(s,'archive',{},draft.id);
  expect((await a.denied(branch,'redo-edit',{diagram},id)).status).toBe(403);
});

test('Assigning owners to a selection uses the same authorization as a single object',async ({atlas:a})=>{
  const s=await a.setup(), editor=await a.participant(s,'Editor');
  const owners=await a.cmd(s,'team',{name:'Platform architects',members:s.user});
  const fields={diagram,objects:'commerce,payments',addOwners:owners.id};
  // Adding a team must preserve existing ownership, including the commerce starter's team, across undo and redo.
  const teams=async()=> (await a.graph(s)).objects.filter(o=>['commerce','payments'].includes(o.id)).map(o=>o.teams);
  const before=await teams(), after=before.map(existing=>[...existing,owners.id]);
  expect((await a.denied(editor,'batch-objects',fields)).status).toBe(403);
  await edit(a,s,'batch-objects',fields);
  expect(await teams()).toEqual(after);
  const id=(await history(a,s)).entries[0].id;
  await a.cmd(s,'undo-edit',{diagram},id);
  expect(await teams()).toEqual(before);
  await a.cmd(s,'redo-edit',{diagram},id);
  expect(await teams()).toEqual(after);
});

test('Undoing creation preserves new references and cancels all dependent removals',async ({atlas:a})=>{
  const s=await a.setup(), peer=await a.participant(s,'Editor');
  const obj=await edit(a,s,'object',{name:'Delivery partner',diagram,type:'System'});
  await a.cmd(peer,'connection',{name:'Dispatch',from:'commerce',to:obj.id,diagram});
  const id=(await history(a,s)).entries[0].id;
  expect((await a.denied(s,'undo-edit',{diagram},id)).status).toBe(409);
  expect((await history(a,s)).position).toBe(1);
  expect((await positions(a,s)).some(p=>p.object===obj.id)).toBe(true);
  expect((await a.graph(s)).connections.some(e=>e.to===obj.id)).toBe(true);
});
