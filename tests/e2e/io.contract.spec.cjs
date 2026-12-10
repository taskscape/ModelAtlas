const {test,expect}=require('./fixture.cjs');const {login}=require('./http.cjs');
test('W03 • actual sign-in issues authenticated cookie and rejects missing CSRF',async({atlas:a})=>{
 await a.setup();const h=await login(a);const r=await a.http('GET','/','',h);expect(r.status).toBe(200);expect(r.text).toContain('Pinned views');
 const bad=await a.raw({op:'http',method:'POST',url:'/account/login',body:'email=test',headers:{'Content-Type':'application/x-www-form-urlencoded'}});expect(bad.ok?bad.value.status:bad.status).toBeGreaterThanOrEqual(400);
});
const formats=[['json','landscape','"objects"'],['objects.csv','landscape','"Customer"'],['connections.csv','landscape','"Places an order"'],['md','landscape','# Architecture landscape'],['html','landscape','<h1>Architecture landscape</h1>'],['llms.txt','landscape','## Connections'],['svg','context','<svg'],['png','context','PNG'],['pdf','landscape','%PDF'],['text','checkout','Storefront → Order service'],['mermaid','checkout','sequenceDiagram'],['plantuml','checkout','@enduml'],['history.csv','landscape','"Action"'],['audit.csv','landscape','Signed in']];
const formatId={json:'X03','objects.csv':'X03','connections.csv':'X03',svg:'X04',png:'X04',md:'X05',html:'X05','llms.txt':'X05',pdf:'X05',text:'F06',mermaid:'F06',plantuml:'F06','history.csv':'G06','audit.csv':'G07'};
for(const [format,scope,marker] of formats)test(formatId[format]+' • download '+format,async({atlas:a})=>{
 const s=await a.setup(),h=await login(a);const r=await a.http('GET','/download/'+s.org+'/'+s.land+'/latest/'+format+'?scope='+scope,'',h);expect(r.status).toBe(200);expect(r.text).toContain(marker);expect(r.headers['Content-Disposition'][0]).toContain('attachment');
 if(format==='png')expect(r.bytes.subarray(0,8).toString('hex')).toBe('89504e470d0a1a0a');if(format==='json')expect(JSON.parse(r.text).objects).toHaveLength(6);
});
test('C07 G07 • viewer exports inventory while audit and unauthenticated download denied',async({atlas:a})=>{
 const s=await a.setup();await a.participant(s);const v=await login(a,'viewer@example.test');const base='/download/'+s.org+'/'+s.land+'/latest/';
 expect((await a.http('GET',base+'objects.csv','',v)).status).toBe(200);expect((await a.http('GET',base+'audit.csv','',v)).status).toBe(403);expect((await a.http('GET',base+'json')).status).toBe(401);
});
test('C04 C05 C06 • public and historical renders, protected gates and revocation',async({atlas:a})=>{
 const s=await a.setup(),v=await a.cmd(s,'snapshot',{name:'Old',notes:'Record'});await a.cmd(s,'comment',{name:'Internal discussion only',diagram:'context'});
 const share=(protection,version='latest')=>a.cmd(s,'share',{diagram:'context',limited:'true',version,protection,password:'link-secret'});const live=await share('Public'),historical=await share('Public',v.id),pass=await share('Password'),org=await share('Organization sign-in');
 await a.cmd(s,'object',{name:'Renamed commerce'},'commerce');
 expect((await a.http('GET',live.secret)).text).toContain('Renamed commerce');expect((await a.http('GET',live.secret)).text).not.toContain('Internal discussion only');expect((await a.http('GET',historical.secret)).text).toContain('Commerce platform');
 expect((await a.http('GET',pass.secret)).text).toContain('Protected diagram');expect((await a.http('GET',org.secret)).text).toContain('Organization sign-in required');
 await a.cmd(s,'revoke-share',{},live.id);expect((await a.http('GET',live.secret)).text).toContain('Shared view unavailable');await a.cmd(s,'settings',{name:'Example',sharing:'false'});expect((await a.http('GET',historical.secret)).text).toContain('Shared view unavailable');
});
test('A01 A02 • version scoped REST, writable vs read-only and key revocation',async({atlas:a})=>{
 const s=await a.setup(),key=await a.cmd(s,'key',{name:'Reader'}),edit=await a.cmd(s,'key',{name:'Editor',write:'true'});const h={Authorization:'Bearer '+key.secret},writer={'X-API-Key':edit.secret,'Content-Type':'application/json'},base='/v1/landscapes/'+s.land+'/versions/latest/';
 for(const resource of ['objects','connections','diagrams','flows']){const r=await a.http('GET',base+resource,'',h);expect(r.status).toBe(200);expect(JSON.parse(r.text).length).toBeGreaterThan(0);}
 const cmd=JSON.stringify({action:'object',id:'',fields:{name:'From API'}});expect((await a.http('POST',base+'commands',cmd,{...h,'Content-Type':'application/json'})).status).toBe(403);
 expect((await a.http('POST',base+'commands',cmd,writer)).status).toBe(200);expect((await a.graph(s)).objects.at(-1).name).toBe('From API');
 expect((await a.http('GET',base.replace(s.land,'different')+'objects','',h)).status).toBe(403);await a.cmd(s,'revoke-key',{},key.id);expect((await a.http('GET',base+'objects','',h)).status).toBe(401);
});
test('X01 X02 X06 A03 • YAML ingestion, idempotent namespaces and prune isolation',async({atlas:a})=>{
 const s=await a.setup(),diagrams=(await a.graph(s)).diagrams.length;const payload=(ns,rows)=>JSON.stringify({namespace:ns,modelObjects:rows});
 await a.cmd(s,'import',{payload:'namespace: team-a\nmodelObjects:\n  - id: service\n    name: Inventory\n    type: system\n'});
 await a.cmd(s,'import',{payload:payload('team-a',[{id:'service',name:'Inventory updated',type:'system'}])});await a.cmd(s,'import',{payload:payload('team-b',[{id:'service',name:'Shipping',type:'system'}])});
 let g=await a.graph(s);expect(g.diagrams).toHaveLength(diagrams);expect(g.objects.map(x=>x.name)).toEqual(expect.arrayContaining(['Shipping','Inventory updated']));expect(g.objects).toHaveLength(8);
 await a.cmd(s,'import',{payload:payload('team-a',[]),prune:'true'});g=await a.graph(s);expect(g.objects).toHaveLength(7);expect(g.objects.at(-1).name).toBe('Shipping');
 expect((await a.denied(s,'import',{payload:JSON.stringify(g)})).ok).toBe(false);expect((await a.denied(s,'import',{payload:payload('bad',[{id:'bad',type:'app',name:'Invalid',parentId:'missing'}])})).ok).toBe(false);expect((await a.graph(s)).objects).toHaveLength(7);
});
test('A03 • HTTP background import returns job ID and exposes success or failure',async({atlas:a})=>{
 const s=await a.setup(),k=await a.cmd(s,'key',{name:'Writer',write:'true'}),h={Authorization:'Bearer '+k.secret,'Content-Type':'application/json'},base='/v1/landscapes/'+s.land+'/versions/latest/import';
 for(const [body,wanted] of [['{"modelObjects":[{"id":"worker","name":"Imported worker","type":"system"}]}','completed'],['{}','failed']]){
  const started=await a.http('POST',base,body,h);expect(started.status).toBe(202);const job=JSON.parse(started.text);await expect.poll(async()=>JSON.parse((await a.http('GET',base+'/'+job.id,'',h)).text).status).toBe(wanted);
 }expect((await a.graph(s)).objects.at(-1).name).toBe('Imported worker');
});
test('A04 • persisted webhook outbox records create/update/delete with before and after',async({atlas:a})=>{
 const s=await a.setup();const h=await a.cmd(s,'hook',{name:'Events',url:'https://subscriber.example.test/ice'});const e=await a.cmd(s,'object',{name:'Event target'});await a.cmd(s,'object',{name:'New name'},e.id);await a.cmd(s,'remove-object',{confirm:'true'},e.id);
 await a.restart();const events=(await a.meta(s)).deliveries.map(x=>JSON.parse(x.payload));expect(events.map(x=>x.operation)).toEqual(['created','updated','deleted']);expect(events[1]).toMatchObject({subscriptionId:h.id,resourceId:e.id,before:{name:'Event target'},after:{name:'New name'}});expect(h.secret.length).toBeGreaterThan(30);
});
test('A05 • MCP discovery, reads and write control at organization and key',async({atlas:a})=>{
 const s=await a.setup(),k=await a.cmd(s,'key',{name:'Assistant',write:'true'}),h={Authorization:'Bearer '+k.secret,'Content-Type':'application/json'};
 const send=(method,params={})=>a.http('POST','/mcp',JSON.stringify({jsonrpc:'2.0',id:1,method,params}),h);
 expect(JSON.parse((await send('initialize')).text).result.capabilities).toHaveProperty('tools');expect(JSON.parse((await send('tools/list')).text).result.tools.map(x=>x.name)).toContain('read_model');
 const r=await send('tools/call',{name:'read_model',arguments:{resource:'objects'}});expect(JSON.parse(JSON.parse(r.text).result.content[0].text)).toHaveLength(6);
 const change={name:'change_model',arguments:{action:'object',id:'',fields:{name:'Assistant-created'}}};expect((await send('tools/call',change)).status).toBe(403);await a.cmd(s,'settings',{name:'Example',sharing:'true',mcpWrite:'true'});expect((await send('tools/call',change)).status).toBe(200);expect((await a.graph(s)).objects.at(-1).name).toBe('Assistant-created');
});
