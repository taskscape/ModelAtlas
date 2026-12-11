const {test,expect}=require('./fixture.cjs');const {login}=require('./http.cjs');const {createHmac}=require('node:crypto');
test('A02 • OpenAPI describes actual auth, version scope, format and async import',async({atlas:a})=>{const r=await a.http('GET','/v1/openapi.json');expect(r.status).toBe(200);const spec=JSON.parse(r.text);expect(spec.openapi).toBe('3.1.0');expect(spec.paths['/v1/landscapes/{land}/versions/{version}/import'].post.responses).toHaveProperty('202');expect(spec.components.securitySchemes.apiKey.name).toBe('X-API-Key');});
test('A04 • real dispatcher signs exact transmitted payload and acknowledges delivery',async({atlas:a})=>{
 const s=await a.setup(),h=await a.cmd(s,'hook',{name:'Receiver',url:'https://hook.example.test/receive'});await a.cmd(s,'connection',{name:'Event test',from:'customer',to:'payments'});await a.ok({op:'tick'});
 const sent=(await a.ok({op:'outgoing'})).find(x=>x.url==='https://hook.example.test/receive');expect(JSON.parse(sent.body).collection).toBe('model-connection');const stamp=sent.headers['X-IcePanel-Timestamp'];expect(sent.headers['X-IcePanel-Signature']).toBe(createHmac('sha256',h.secret).update(stamp+'.'+sent.body).digest('hex'));expect((await a.meta(s)).deliveries).toHaveLength(0);
});
for(const [mode,needle] of [['display','short'],['detailed','detailed'],['summary','selected architecture']])test('A06 • opt-in '+mode+' generation sends selected model context to configured provider',async({atlas:a})=>{
 const s=await a.setup(),req={op:'ai',session:s,ids:['web','orders'],mode};expect((await a.raw(req)).status).toBe(403);expect(await a.ok({op:'outgoing'})).toHaveLength(0);await a.cmd(s,'preferences',{ai:'true',cursors:'false'});
 expect(await a.ok(req)).toBe('Generated fixture description');const sent=(await a.ok({op:'outgoing'}))[0],body=JSON.parse(sent.body),data=JSON.parse(body.messages[1].content);expect(body.messages[0].content).toContain(needle);expect(data.objects.map(o=>o.Name)).toEqual(['Storefront','Order service']);expect(data.edges.some(e=>e.Name==='Submits order')).toBe(true);
});
const sources=[
 ['Mermaid','C4Container\nPerson(buyer, "Online buyer")\nSystem_Boundary(warehouse, "Warehouse") {\nContainer(worker, "Picking worker", "C#")\n}\nRel(buyer, worker, "Requests pick")'],
 ['Sketch',JSON.stringify({name:'Design',nodes:[{id:'buyer',name:'Online buyer',type:'Actor'},{id:'warehouse',name:'Warehouse',type:'System'},{id:'worker',name:'Picking worker',type:'App',parent:'warehouse'}],links:[{from:'buyer',to:'worker',name:'Requests pick'}]})]
];
for(const [format,source] of sources)test('A07 • authorized '+format+' creates model identities, containment, named connection and authored view',async({atlas:a})=>{
 const s=await a.setup(),k=await a.cmd(s,'key',{name:'Agent',write:'true'});const url='/v1/landscapes/'+s.land+'/versions/latest/commands';const r=await a.http('POST',url,JSON.stringify({action:'diagram-from-source',id:'',fields:{name:'Warehouse picking',source,format}}),{Authorization:'Bearer '+k.secret,'Content-Type':'application/json'});expect(r.status,r.text).toBe(200);const id=JSON.parse(r.text).id;
 const g=await a.graph(s),view=g.diagrams.find(d=>d.id===id),worker=g.objects.find(x=>x.name==='Picking worker');expect(worker.parent).toBe(g.objects.find(x=>x.name==='Warehouse').id);/* A C4 container boundary scopes its children; the legacy sketch places all supplied nodes. */ expect(view.places).toHaveLength(format==='Mermaid'?2:3);expect(g.connections.find(e=>e.id===view.edges[0])).toMatchObject({name:'Requests pick',to:worker.id});
 const bad=await a.denied(s,'diagram-from-source',{name:'Bad',format:'Mermaid',source:'Unknown(x,"unrecognized")'});expect(bad.ok).toBe(false);expect((await a.graph(s)).diagrams).toHaveLength(3);
});
test('W03 • existing account requests matching-domain organization and admin admits it',async({atlas:a})=>{
 const s=await a.setup();await a.cmd(s,'settings',{name:'Origin',sharing:'true',joinDomain:'example.test'});
 const who=await a.ok({op:'register',email:'another@example.test'}),personal=await a.ok({op:'session',email:'another@example.test'});
 await a.cmd(personal,'join-request',{target:s.org});expect((await a.raw({op:'graph',session:{...s,user:who}})).status).toBe(403);await a.cmd(s,'review-join',{approve:'true'},who);expect((await a.meta({...s,user:who})).role).toBe('Viewer');
});
test('W03 C05 • trusted SAML gateway identity is distinct from password authentication',async({atlas:a})=>{
 const s=await a.setup(),l=await a.cmd(s,'share',{diagram:'context',protection:'Single sign-on',limited:'true'}),ordinary=await login(a);
 expect((await a.http('GET',l.secret,'',ordinary)).text).toContain('Single sign-on required');
 expect((await a.http('GET','/account/federated','',{'X-Atlas-Verified-Email':'architect@example.test'})).status).toBe(403);
 await a.cmd(s,'settings',{name:'Federated organization',ssoDomains:'example.test',sharing:'true'});const r=await a.http('GET','/account/federated','',{'X-Atlas-Gateway':'fixture-only-gateway-secret-32-characters','X-Atlas-Verified-Email':'architect@example.test'});expect(r.status).toBe(302);const Cookie=r.headers['Set-Cookie'][0].split(';')[0];
 expect((await a.http('GET',l.secret,'',{Cookie})).text).toContain('Read-only view');
});
test('V06 • Friday UTC scheduler policy skips non-Friday and disabled schedules',async({atlas:a})=>{
 const s=await a.setup();const due=date=>a.ok({op:'due',date,session:s});expect(await due('2026-12-11T00:00:00Z')).toBe(false);await a.cmd(s,'schedule',{weekly:'true'});expect(await due('2026-12-11T00:00:00Z')).toBe(true);expect(await due('2026-12-12T00:00:00Z')).toBe(false);
});
test('C06 • embedding policy allows HTTPS parents and limited share omits unrelated objects',async({atlas:a})=>{
 const s=await a.setup(),l=await a.cmd(s,'share',{diagram:'context',limited:'true'});const page=await a.http('GET',l.secret);expect(page.headers['Content-Security-Policy'].join(';')).toMatch(/frame-ancestors[^;]*https:/);expect(page.text).not.toContain('Orders database');
});
test('W02 • invite queued for mail remains revocable before delivery',async({atlas:a})=>{
 const s=await a.setup(),v=await a.cmd(s,'invite',{email:'mail@example.test',role:'Viewer',deliver:'true',billing:'true'});await a.cmd(s,'revoke-invite',{},v.id);expect((await a.raw({op:'register',email:'mail@example.test',invite:v.secret.split('/').pop()})).status).toBe(403);
});

test('W01 W02 • Free seat limit and Growth import monthly boundary',async({atlas:a})=>{
 const s=await a.setup('Free');expect((await a.denied(s,'invite',{email:'editor@example.test',role:'Editor'})).status).toBe(409);const viewer=await a.participant(s);expect((await a.meta(viewer)).role).toBe('Viewer');
 await a.cmd(s,'settings',{name:'Paid organization',plan:'Growth',sharing:'true'});const key=await a.cmd(s,'key',{name:'Import',write:'true'});const h={Authorization:'Bearer '+key.secret,'Content-Type':'application/json'},url='/v1/landscapes/'+s.land+'/versions/latest/import';
 for(let i=0;i<5;i++)expect((await a.http('POST',url,JSON.stringify({modelObjects:[]}),h)).status).toBe(202);
 expect((await a.http('POST',url,JSON.stringify({modelObjects:[]}),h)).status).toBe(429);expect((await a.http('GET',url.replace('/import','/export'),'',h)).status).toBe(200);
});
test('X01 X03 • database alias, namespace parent, named tag groups and technology mappings',async({atlas:a})=>{
 const s=await a.setup();const payload={namespace:'source',tagGroups:[{id:'kind',name:'Kinds'}],tags:[{id:'persist',groupId:'kind',color:'blue',name:'Persistent'}],modelObjects:[{id:'ops',type:'domain',name:'Operations'},{id:'parent',type:'system',name:'ERP',parentId:'ops'},{id:'db',type:'database',name:'Ledger',parentId:'parent',technologyIds:['sql'],icon:{technologyId:'sql'},tagIds:['persist']}]};
 await a.cmd(s,'import',{payload:JSON.stringify(payload)});const g=await a.graph(s),obj=g.objects.find(x=>x.name==='Ledger');expect(obj.type).toBe('Store');expect(obj.domain).toBe(g.domains.find(x=>x.name==='Operations').id);expect(obj.tech).toEqual([obj.icon]);expect(g.tagGroups[0].name).toBe('Kinds');expect(g.taxonomy.find(t=>t.id===obj.tags[0]).group).toBe('Kinds');
});
test('C01 • saved JSON survives process recreation without plaintext passwords or API tokens',async({atlas:a})=>{
 const s=await a.setup();const k=await a.cmd(s,'key',{name:'Durable',write:'true'});await a.restart();const actual=await a.http('GET','/v1/landscapes/'+s.land+'/versions/latest/objects','',{Authorization:'Bearer '+k.secret});expect(actual.status).toBe(200);const h=await login(a);expect((await a.http('GET','/','',h)).text).toContain('Pinned views');
 const data=await a.persisted();expect(data).not.toContain('Test-password-123');expect(data).not.toContain(k.secret);expect(JSON.parse(data).users[0].password.length).toBeGreaterThan(30);
});
test('G04 A01 • API decision lifecycle names map to the register and enforce finality',async({atlas:a})=>{
 const s=await a.setup(),k=await a.cmd(s,'key',{name:'Writer',write:'true'});const base='/v1/landscapes/'+s.land+'/versions/latest/',headers={Authorization:'Bearer '+k.secret,'Content-Type':'application/json'};const r=await a.http('POST',base+'commands',JSON.stringify({action:'decision',id:'',fields:{name:'Use a queue',status:'accepted'}}),headers);expect(r.status).toBe(200);
 // Inspect the decision created through the API, independently of the approved starter decision.
 expect(JSON.parse((await a.http('GET',base+'decisions','',headers)).text).find(d=>d.name==='Use a queue').status).toBe('accepted');expect((await a.graph(s)).decisions.find(d=>d.name==='Use a queue').status).toBe('Approved');
});
test('W01 W03 • paid organization federated-domain limits are enforced',async({atlas:a})=>{
 const s=await a.setup('Growth');expect((await a.denied(s,'settings',{name:'Growth',ssoDomains:'one.test,two.test'})).status).toBe(409);
 await a.cmd(s,'settings',{name:'Scale org',plan:'Scale',ssoDomains:'one.test,two.test'});expect((await a.denied(s,'settings',{name:'Downgrade',plan:'Free'})).status).toBe(409);
});
