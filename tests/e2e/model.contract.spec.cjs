const {test,expect}=require('./fixture.cjs');
const by=(list,id)=>list.find(x=>x.id===id);
test('W04 W06 M05 • independent copies and shared cross-domain identity',async({atlas:a})=>{
 const s=await a.setup(), copy=await a.cmd(s,'landscape',{name:'Copy',duplicate:'true'});
 const domain=await a.cmd(s,'domain',{name:'Operations'}),view=await a.cmd(s,'diagram',{name:'Operations context',domain:domain.id});
 await a.cmd(s,'place',{diagram:view.id,object:'commerce'});await a.cmd(s,'object',{name:'Commerce renamed',domain:domain.id},'commerce');
 const g=await a.graph(s);expect(by(g.diagrams,view.id).places[0].object).toBe('commerce');expect(by(g.objects,'web').domain).toBe(domain.id);
 expect(by(g.diagrams,'apps').domain).toBe(domain.id);expect(by((await a.graph({...s,land:copy.id})).objects,'commerce').name).toBe('Commerce platform');
});
for(const [type,parent,allowed] of [['Actor','',true],['Group','',true],['System','',true],['App','commerce',true],['Store','commerce',true],['Component','db',true],['App','db',false],['Component','commerce',false],['System','web',false]]){
 test('M01 • '+type+' under '+(parent||'domain')+' '+allowed,async({atlas:a})=>{
  const s=await a.setup(),before=await a.graph(s);const r=await a.denied(s,'object',{name:'New child',type,parent});
  expect(r.ok).toBe(allowed);expect((await a.graph(s)).objects.length).toBe(before.objects.length+Number(allowed));
 });
}
test('M02 • sibling/ancestor conflicts roll back and other system can reuse name',async({atlas:a})=>{
 const s=await a.setup();for(const name of ['storefront','Commerce platform'])expect((await a.denied(s,'object',{name,type:'App',parent:'commerce'})).status).toBe(409);
 const e=await a.cmd(s,'object',{name:'Storefront',type:'App',parent:'payments'});expect(by((await a.graph(s)).objects,e.id).parent).toBe('payments');
});
test('M03 M04 • separate descriptions, source link, status and identity persist over restart',async({atlas:a})=>{
 const s=await a.setup();await a.cmd(s,'object',{name:'ERP',summary:'Short',description:'Detailed rationale',external:'true',link:'https://example.test/erp',status:'Deprecated'},'payments');
 expect((await a.denied(s,'object',{name:'bad',status:'Unrecognized'},'payments')).ok).toBe(false);await a.restart();
 expect(by((await a.graph(s)).objects,'payments')).toMatchObject({name:'ERP',summary:'Short',description:'Detailed rationale',external:true,status:'Deprecated',link:'https://example.test/erp'});
});
test('M06 D02 • removing only a placement preserves model and permits reuse',async({atlas:a})=>{
 const s=await a.setup();await a.cmd(s,'unplace',{object:'payments',diagram:'context'});
 let g=await a.graph(s);expect(by(g.objects,'payments')).toBeTruthy();expect(by(g.diagrams,'context').edges).not.toContain('pay');
 await a.cmd(s,'place',{object:'payments',diagram:'context',x:'123',y:'145'});await a.cmd(s,'reuse-connection',{diagram:'context',connection:'pay'});
 g=await a.graph(s);expect(g.objects).toHaveLength(6);expect(by(g.diagrams,'context').places).toContainEqual({object:'payments',x:123,y:145,zoom:''});
});
test('M07 • deletion confirmation, descendants, owned diagrams and incident edges',async({atlas:a})=>{
 const s=await a.setup();expect((await a.denied(s,'remove-object',{},'commerce')).ok).toBe(false);expect((await a.graph(s)).objects).toHaveLength(6);
 await a.cmd(s,'remove-object',{confirm:'true'},'commerce');const g=await a.graph(s);expect(g.objects.map(x=>x.id).sort()).toEqual(['customer','payments']);expect(g.connections).toHaveLength(0);expect(g.diagrams.map(x=>x.id)).toEqual(['context']);expect(g.flows).toHaveLength(0);
});
for(const [level,parent,valid] of [['Context','',true],['Context','db',false],['App','commerce',true],['App','',false],['Component','web',true],['Component','db',true],['Component','customer',false]]){
 test('D01 • '+level+' view under '+(parent||'domain')+' '+valid,async({atlas:a})=>{const s=await a.setup();expect((await a.denied(s,'diagram',{name:'Alternate view',level,parent})).ok).toBe(valid);});
}
test('D03 • placement-specific zoom accepts children and rejects unrelated scope',async({atlas:a})=>{
 const s=await a.setup(), d=await a.cmd(s,'diagram',{name:'Alternate',level:'App',parent:'commerce'});
 await a.cmd(s,'move',{object:'commerce',diagram:'context',zoom:d.id});expect((await a.denied(s,'move',{object:'customer',diagram:'context',zoom:d.id})).ok).toBe(false);
 expect(by((await a.graph(s)).diagrams,'context').places.find(p=>p.object==='commerce').zoom).toBe(d.id);
});
test('D04 D05 D06 • named edges, lower-level projection, intermediary and presentation',async({atlas:a})=>{
 const s=await a.setup();const fields={from:'web',to:'payments',via:'orders',direction:'Bidirectional',shape:'Square',labelPosition:'End',diagram:'context'};
 expect((await a.denied(s,'connection',{...fields,name:' '})).ok).toBe(false);
 const e=await a.cmd(s,'connection',{...fields,name:'Billing handoff'});await a.cmd(s,'reuse-connection',{diagram:'context',connection:e.id});
 const g=await a.graph(s);expect(by(g.connections,e.id)).toMatchObject({via:'orders',direction:'Bidirectional',shape:'Square',labelPosition:'End'});expect(by(g.diagrams,'context').edges.filter(x=>x===e.id)).toHaveLength(1);
});
test('D07 • retarget original vs create a distinct connection',async({atlas:a})=>{
 const s=await a.setup();await a.cmd(s,'connection',{name:'Pay',from:'commerce',to:'payments',description:'Contract terms'},'pay');
 const second=await a.cmd(s,'connection',{name:'Pay',from:'customer',to:'payments',mode:'New connection'},'pay');
 await a.cmd(s,'connection',{name:'Pay',from:'commerce',to:'customer'},'pay');const g=await a.graph(s);
 expect(by(g.connections,'pay')).toMatchObject({description:'Contract terms',to:'customer'});expect(by(g.connections,second.id)).toMatchObject({description:'',to:'payments'});
});
test('Q06 Q07 Q08 G01 • multiple groups and ownership, tags, technology and icon',async({atlas:a})=>{
 const s=await a.setup();const t=await a.cmd(s,'taxonomy',{name:'PostgreSQL',kind:'Technology',website:'https://postgresql.org',description:'Relational store'}),risk=await a.cmd(s,'taxonomy',{name:'Critical',kind:'Tag',color:'#cc3344',group:'Risk'});
 const groups=[];for(const name of ['Cluster','Zone'])groups.push((await a.cmd(s,'object',{name,type:'Group'})).id);
 const team=await a.cmd(s,'team',{name:'Platform',members:s.user});await a.cmd(s,'object',{name:'Orders database',groups:groups.join(','),tags:risk.id,tech:t.id,icon:t.id,teams:team.id},'db');
 expect(by((await a.graph(s)).objects,'db')).toMatchObject({groups,tags:[risk.id],tech:[t.id],icon:t.id,teams:[team.id]});
});
test('F01 F02 F03 • reordered and duplicated steps, narration and reversed reply',async({atlas:a})=>{
 const s=await a.setup(),f=(await a.cmd(s,'flow',{name:'Responses',diagram:'apps'})).id;
 for(const [name,type,ref] of [['Start','Introduction',''],['Request','Message','submit'],['Response','Message','submit'],['Reason','Information',''],['Worker','Process','orders'],['Done','Conclusion','']])await a.cmd(s,'step',{name,type,ref,flow:f,detail:'Narrative',reverse:String(name==='Response')});
 let steps=by((await a.graph(s)).flows,f).steps;const reply=steps[2].id;await a.cmd(s,'step-operation',{flow:f,step:reply,operation:'Up'});await a.cmd(s,'step-operation',{flow:f,step:reply,operation:'Duplicate'});
 steps=by((await a.graph(s)).flows,f).steps;expect(steps.slice(1,4).map(x=>x.name)).toEqual(['Response','Response','Request']);expect(steps[1].reverse).toBe(true);
 await a.cmd(s,'step-operation',{flow:f,step:steps[2].id,operation:'Remove'});expect(by((await a.graph(s)).flows,f).steps).toHaveLength(6);expect((await a.denied(s,'step',{name:'Invalid',type:'Message',ref:'pay',flow:f})).ok).toBe(false);
});
test('F04 • alternate and parallel paths and cross-flow composition',async({atlas:a})=>{
 const s=await a.setup(),f=(await a.cmd(s,'flow',{name:'Fallback',diagram:'apps'})).id;
 for(const type of ['Alternate','Parallel']){const group=await a.cmd(s,'step',{flow:f,name:type,type});await a.cmd(s,'step',{flow:f,name:'Other checkout',type:'Go to flow',ref:'checkout',branch:group.id,path:'Success'});}
 expect((await a.denied(s,'step',{flow:f,name:'Invalid',type:'Go to flow',ref:f})).ok).toBe(false);expect(by((await a.graph(s)).flows,f).steps.filter(x=>x.path==='Success')).toHaveLength(2);
});

test('Diagram copies share model identities and independently remap optional flows and branches', async ({atlas}) => {
  const s = await atlas.setup();
  const extra = await atlas.cmd(s, 'flow', {name:'Alternate checkout', diagram:'apps'});
  const branch = await atlas.cmd(s, 'step', {flow:extra.id, name:'Outcome', type:'Alternate'});
  await atlas.cmd(s, 'step', {flow:extra.id, name:'Pay', type:'Go to flow', ref:'checkout', branch:branch.id, path:'OK'});
  const before = await atlas.graph(s);
  const duplicate = await atlas.cmd(s, 'duplicate-diagram', {name:'Order review', flows:'true'}, 'apps');
  const g = await atlas.graph(s);
  const source = by(g.diagrams, 'apps'), copy = by(g.diagrams, duplicate.id);
  expect(copy).toMatchObject({name:'Order review', level:source.level, parent:source.parent, places:source.places, edges:source.edges, pinned:false});
  expect(g.objects).toEqual(before.objects);
  expect(g.connections).toEqual(before.connections);
  const flows = g.flows.filter(f => f.diagram === copy.id);
  const alt = flows.find(f => f.name === 'Alternate checkout');
  expect(alt.steps[0].id).not.toBe(branch.id);
  expect(alt.steps[1]).toMatchObject({branch:alt.steps[0].id, ref:flows.find(f => f.name === 'Checkout').id});
  await atlas.cmd(s, 'move', {diagram:copy.id, object:'web', x:'999'});
  expect(by((await atlas.graph(s)).diagrams,'apps').places).toEqual(source.places);
  const standalone = await atlas.cmd(s, 'duplicate-flow', {name:'Alternate copy'}, extra.id);
  const standaloneSteps = by((await atlas.graph(s)).flows,standalone.id).steps;
  expect(standaloneSteps[1]).toMatchObject({branch:standaloneSteps[0].id, ref:'checkout'});

  const draft = await atlas.cmd(s,'draft',{name:'Review draft'});
  const draftSession = {...s,version:draft.id};
  const empty = await atlas.cmd(draftSession,'duplicate-diagram',{name:'Draft layout'},'apps');
  expect((await atlas.graph(draftSession)).flows.filter(f=>f.diagram===empty.id)).toHaveLength(0);
  expect(by((await atlas.graph(s)).diagrams,empty.id)).toBeUndefined();
  const viewer = await atlas.participant(s);
  expect((await atlas.denied(viewer,'duplicate-diagram',{name:'Restricted'},'apps')).status).toBe(403);
  expect((await atlas.denied(viewer,'duplicate-flow',{name:'Restricted'},'checkout')).status).toBe(403);
});

// Exercise the authoring, import and reload paths that used to reject otherwise valid self-hosted models.
test('Free workspaces can document checkout variants and grow beyond every former model cap', async ({atlas}) => {
  const s = await atlas.setup('Free');
  await atlas.cmd(s,'duplicate-flow',{name:'Checkout declined'},'checkout');
  await atlas.cmd(s,'flow',{name:'Checkout retry',diagram:'apps'});
  await atlas.cmd(s,'domain',{name:'Fulfilment'});
  for (const name of ['Retry policy','Receipt delivery','Reservation expiry','Stock allocation'])
    await atlas.cmd(s,'decision',{name});
  for (const group of ['Data','Lifecycle','Risk'])
    await atlas.cmd(s,'taxonomy',{name:group,kind:'Tag',group});
  const modelObjects = Array.from({length:101}, (_, i) => ({id:'service-'+i, name:'Service '+i, type:'system'}));
  await atlas.cmd(s,'import',{payload:JSON.stringify({modelObjects})});
  // An organization can return to Free with this model, and invalid containment still rolls back atomically.
  await atlas.cmd(s,'settings',{name:'Self-hosted team',plan:'Growth'});
  await atlas.cmd(s,'settings',{name:'Self-hosted team',plan:'Free'});
  expect((await atlas.denied(s,'object',{name:'Invalid child',type:'App',parent:'db'})).ok).toBe(false);
  await atlas.restart();
  const g = await atlas.graph(s);
  expect(g.flows.filter(f => f.diagram === 'apps').map(f => f.name)).toEqual(['Checkout','Checkout declined','Checkout retry']);
  expect(g.domains.map(d => d.name)).toContain('Fulfilment');
  expect(g.decisions.length).toBeGreaterThan(3);
  expect(new Set(g.taxonomy.filter(t => t.kind === 'Tag').map(t => t.group)).size).toBeGreaterThan(2);
  expect(g.objects.filter(o => o.name.startsWith('Service '))).toHaveLength(101);
  expect(g.objects.some(o => o.name === 'Invalid child')).toBe(false);
});

test('Batch connection edits preserve metadata and roll back every change when one sender is locked', async ({atlas}) => {
  const s = await atlas.setup(), editor = await atlas.participant(s,'Editor');
  const team = await atlas.cmd(s,'team',{name:'Commerce owners',members:s.user});
  await atlas.cmd(s,'object',{name:'Commerce platform',teams:team.id,locked:'true'},'commerce');
  const tag = await atlas.cmd(s,'taxonomy',{name:'Payments',kind:'Tag',color:'#227788'});
  const other = await atlas.cmd(s,'taxonomy',{name:'Existing',kind:'Tag',color:'#778899'});
  await atlas.cmd(s,'batch-connections',{connections:'shop',addTags:other.id});
  const fields = {connections:'shop,pay',status:'Future',shape:'Square',addTags:tag.id};
  expect((await atlas.denied(editor,'batch-connections',fields)).status).toBe(403);
  expect(by((await atlas.graph(s)).connections,'shop')).toMatchObject({shape:'Straight',status:'Live',tags:[other.id]});
  await atlas.cmd(s,'batch-connections',fields);
  await atlas.cmd(s,'batch-connections',fields);
  const g = await atlas.graph(s);
  expect(by(g.connections,'shop')).toMatchObject({shape:'Square',status:'Future',tags:[other.id,tag.id]});
  expect(by(g.connections,'pay')).toMatchObject({shape:'Square',status:'Future',tags:[tag.id]});
  expect((await atlas.denied(s,'batch-connections',{connections:'shop',status:'Unknown'})).ok).toBe(false);
  expect(by((await atlas.graph(s)).connections,'shop').status).toBe('Future');
});
