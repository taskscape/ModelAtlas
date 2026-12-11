const {test,expect}=require('./fixture.cjs');
test('W01 W02 • workspace membership, landscape grants and revocation',async({atlas:a})=>{
 const s=await a.setup(),second=await a.cmd(s,'landscape',{name:'Private'}),editor=await a.participant(s,'Editor',s.land);
 await a.cmd(editor,'object',{name:'Within scope'});expect((await a.raw({op:'graph',session:{...editor,land:second.id}})).status).toBe(403);
 const other=await a.cmd(s,'organization',{name:'Separate org'});expect((await a.raw({op:'graph',session:{...editor,org:other.id}})).status).toBe(403);
 await a.cmd(s,'remove-seat',{},editor.user);expect((await a.raw({op:'graph',session:editor})).status).toBe(403);
});
test('W03 • invitation binds email, is single use, and revoked token cannot register',async({atlas:a})=>{
 const s=await a.setup(),inv=await a.cmd(s,'invite',{email:'person@example.test',role:'Viewer'}),token=inv.secret.split('/').pop();
 expect((await a.raw({op:'register',email:'wrong@example.test',invite:token})).status).toBe(403);await a.ok({op:'register',email:'person@example.test',invite:token});
 expect((await a.raw({op:'register',email:'second@example.test',invite:token})).status).toBe(403);
 const rev=await a.cmd(s,'invite',{email:'late@example.test'});await a.cmd(s,'revoke-invite',{},rev.id);
 expect((await a.raw({op:'register',email:'late@example.test',invite:rev.secret.split('/').pop()})).status).toBe(403);
});
test('W05 Q05 • pin, personal visit and unpin',async({atlas:a})=>{
 const s=await a.setup();await a.cmd(s,'pin',{},'checkout');await a.cmd(s,'visit',{item:'checkout'});
 expect((await a.graph(s)).flows[0].pinned).toBe(true);expect((await a.meta(s)).visits.at(-1)).toMatchObject({user:s.user,item:'checkout'});await a.cmd(s,'pin',{},'checkout');expect((await a.graph(s)).flows[0].pinned).toBe(false);
});
test('C01 • stale revision rejected with no partial changes',async({atlas:a})=>{
 const s=await a.setup(),rev=(await a.meta(s)).revision, e=await a.participant(s,'Editor');await a.cmd(e,'object',{name:'Peer edit'},'payments');
 const r=await a.raw({op:'command',session:s,expected:rev,command:{action:'object',id:'payments',fields:{name:'Stale edit'}}});expect(r.status).toBe(409);expect((await a.graph(s)).objects.find(x=>x.id==='payments').name).toBe('Peer edit');
});
test('C02 C03 C07 • viewer comments, replies, resolves and reopens but cannot author',async({atlas:a})=>{
 const s=await a.setup(),v=await a.participant(s);expect((await a.denied(v,'object',{name:'Forbidden'})).status).toBe(403);
 const c=await a.cmd(v,'comment',{name:'@architect What is the boundary?',diagram:'context',type:'Question',x:'17',y:'48'});await a.cmd(s,'reply',{text:'The commerce boundary',comment:c.id});
 // Look up the discussion under test because the commerce example also has an open architecture question.
 await a.cmd(v,'resolve',{},c.id);expect((await a.meta(s)).comments.find(note=>note.id===c.id)).toMatchObject({resolved:true,x:17,y:48,replies:[{author:s.user,text:'The commerce boundary'}]});await a.cmd(s,'resolve',{},c.id);expect((await a.meta(v)).comments.find(note=>note.id===c.id).resolved).toBe(false);
});
test('V01 V02 V03 • isolated proposal, edit restrictions, independent live edit survives merge',async({atlas:a})=>{
 const s=await a.setup(),d=await a.cmd(s,'draft',{name:'Proposal'}),branch={...s,version:d.id};
 const child=await a.cmd(branch,'object',{name:'Next generation',parent:'commerce',type:'App'});await a.cmd(branch,'move',{object:'commerce',diagram:'context',x:'890'});
 expect((await a.graph(branch)).objects.find(x=>x.id===child.id).status).toBe('Future');expect((await a.graph(s)).objects.some(x=>x.id===child.id)).toBe(false);
 expect((await a.denied(branch,'object',{name:'Storefront',parent:'payments'},'web')).ok).toBe(false);await a.cmd(s,'object',{name:'Payment hub'},'payments');
 const snapshot=await a.cmd(s,'merge',{notes:'Reviewed'},d.id);const g=await a.graph({...s,version:snapshot.id});expect(g.objects.map(x=>x.name)).toEqual(expect.arrayContaining(['Payment hub','Next generation']));expect((await a.meta(s)).drafts[0].status).toBe('Merged');
});
test('V03 • same entity conflict leaves proposal open and live version intact',async({atlas:a})=>{
 const s=await a.setup(),d=await a.cmd(s,'draft',{name:'Conflicting'});
 await a.cmd({...s,version:d.id},'object',{name:'Proposed'},'payments');await a.cmd(s,'object',{name:'Already changed'},'payments');
 expect((await a.denied(s,'merge',{},d.id)).status).toBe(409);const m=await a.meta(s);expect(m.drafts[0].status).toBe('In progress');expect(m.versions).toHaveLength(0);
});
test('V04 • archiving closes further edits and preserves inspectable draft',async({atlas:a})=>{const s=await a.setup(),d=await a.cmd(s,'draft',{name:'Alternative'});await a.cmd(s,'archive',{},d.id);expect((await a.meta(s)).drafts[0].status).toBe('Archived');expect((await a.denied({...s,version:d.id},'object',{name:'Blocked'})).status).toBe(403);});
test('V05 V06 • snapshot immutable, revert confirmation, pre-revert backup, weekly schedule',async({atlas:a})=>{
 const s=await a.setup(),v=await a.cmd(s,'snapshot',{name:'Baseline',notes:'Before change'});await a.cmd(s,'object',{name:'Current state'},'commerce');
 expect((await a.denied({...s,version:v.id},'object',{name:'Disallowed'})).status).toBe(403);expect((await a.denied(s,'revert',{version:v.id,notes:'reason'})).ok).toBe(false);
 await a.cmd(s,'revert',{version:v.id,notes:'Rollback',confirm:'true'});expect((await a.graph(s)).objects.find(x=>x.id==='commerce').name).toBe('Commerce platform');await a.cmd(s,'schedule',{weekly:'true'});
 const meta=await a.meta(s);expect(meta.weekly).toBe(true);expect(meta.versions.at(-1).model.objects.find(x=>x.id==='commerce').name).toBe('Current state');
});
test('G01 G02 • owner lock on object and outgoing edge excludes nonowners and allows descendants',async({atlas:a})=>{
 const s=await a.setup(),e=await a.participant(s,'Editor');const team=await a.cmd(s,'team',{name:'Locked owners',members:s.user});
 await a.cmd(s,'object',{name:'Commerce platform',teams:team.id,locked:'true'},'commerce');
 for(const [op,id,f] of [['object','commerce',{name:'Fail'}],['remove-object','commerce',{confirm:'true'}],['connection','pay',{name:'Fail',from:'commerce',to:'payments'}]])expect((await a.denied(e,op,f,id)).status).toBe(403);
 await a.cmd(e,'object',{name:'Child still editable'},'web');await a.cmd(s,'team',{name:'Locked owners',members:s.user+','+e.user},team.id);await a.cmd(e,'object',{name:'Owner edit'},'commerce');
 expect((await a.graph(s)).objects.find(x=>x.id==='commerce').name).toBe('Owner edit');
});
test('G03 G04 G05 • decision evidence, rejected revision and approved finality',async({atlas:a})=>{
 const s=await a.setup(),d=await a.cmd(s,'draft',{name:'Trade-off'}),prior=await a.cmd(s,'decision',{name:'Earlier decision'});
 const related=[prior.id,'apps',d.id,'https://example.test/record'];const x=await a.cmd(s,'decision',{name:'Select database',summary:'Transactional',description:'Options and consequences',related:related.join(','),status:'Rejected'});
 expect((await a.graph(s)).decisions.at(-1).related).toEqual(related);await a.cmd(s,'decision',{name:'Select database',status:'Approved'},x.id);expect((await a.denied(s,'decision',{name:'Edit approved'},x.id)).status).toBe(409);
});
// These organization and sharing entitlements are independent of architecture model validation.
for(const [action,fields] of [['landscape',{name:'Extra'}],['team',{name:'Paid team'}],['key',{name:'API'}],['hook',{name:'Hook',url:'https://example.test/hook'}],['share',{diagram:'context',protection:'Password',password:'secret'}]]){
 test('W01 • Free entitlement denies '+action,async({atlas:a})=>{const s=await a.setup('Free');expect((await a.denied(s,action,fields)).ok).toBe(false);});
}
test('G06 G07 • chronological audit retains actor, source, action and domain',async({atlas:a})=>{const s=await a.setup();await a.cmd(s,'object',{name:'History record',domain:'default'});await a.cmd(s,'visit',{item:'context'});expect((await a.meta(s)).audit).toEqual(expect.arrayContaining([expect.objectContaining({user:s.user,land:s.land,domain:'default',source:'Browser',action:'object · History record'}),expect.objectContaining({action:'Viewed Commerce context'})]));});
test('M03 G03 • multiple resource links and structured decision narrative survive edits',async({atlas:a})=>{
 const s=await a.setup();await a.cmd(s,'object',{name:'Commerce platform',link:'https://example.test/repo',resources:'https://example.test/wiki,https://example.test/runbook'},'commerce');
 expect((await a.denied(s,'object',{name:'Commerce platform',resources:'invalid-url'},'commerce')).ok).toBe(false);const d=await a.cmd(s,'decision',{name:'Data ownership',context:'Shared tables',choice:'Per-service schema',consequences:'Explicit integration'});
 const g=await a.graph(s);expect(g.objects.find(x=>x.id==='commerce').resources).toHaveLength(2);expect(g.decisions.find(x=>x.id===d.id)).toMatchObject({context:'Shared tables',choice:'Per-service schema',consequences:'Explicit integration'});
});

test('Object history retains field values, deletions and cascade context across restarts', async ({atlas:a}) => {
  const s = await a.setup();
  const timeline = id => a.ok({op:'object-timeline',session:s,id});
  const parent = await a.cmd(s,'object',{name:'Catalog'});
  const child = await a.cmd(s,'object',{name:'Index',type:'App',parent:parent.id,summary:'Initial description'});
  await a.cmd(s,'object',{name:'Index service',summary:''},child.id);
  await a.cmd(s,'object',{name:'Index service'},child.id);
  const rejected = await a.denied(s,'object',{name:'',summary:'Invalid'},child.id);
  expect(rejected.ok).toBe(false);
  await a.cmd(s,'remove-object',{confirm:'true'},parent.id);
  await a.restart();

  const [removed, updated, created] = await timeline(child.id);
  expect((await timeline(child.id)).map(e => e.action)).toEqual(['Deleted','Updated','Created']);
  expect(created.changes).toEqual(expect.arrayContaining([
    {field:'name',before:null,after:'Index'}, {field:'parent',before:null,after:'Catalog'}
  ]));
  expect(updated.changes).toEqual(expect.arrayContaining([
    {field:'name',before:'Index',after:'Index service'}, {field:'displayed description',before:'Initial description',after:''}
  ]));
  expect(updated.changes).toHaveLength(2);
  expect(removed.changes).toContainEqual({field:'name',before:'Index service',after:null});
  const headers = await require('./http.cjs').login(a);
  const exported = await a.http('GET','/download/'+s.org+'/'+s.land+'/latest/history.csv?domain=default','',headers);
  expect(exported.text).toContain('Created object · Index');
  expect(exported.text).toContain('Deleted object · Catalog');
  expect(exported.text).toContain('Deleted object · Index service');
  expect(exported.text.match(/Updated object · Index service/g)).toHaveLength(1);
});
