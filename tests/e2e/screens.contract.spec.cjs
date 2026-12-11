const {test,expect}=require('./fixture.cjs');const {login}=require('./http.cjs');
const screens=[
 // The review entry point exposes the question and its decision alongside pinned diagrams.
 ['Overview',['Pinned views','Open questions','Which container calls the payment provider','Delegate payment authorization']],
 ['Diagrams',['Commerce context','Order processing','Level 2','Last edit']],
 ['Model objects',['Commerce platform','Object name','Apps','Stores','Components','Filters']],
 ['Model connections',['Places an order','Authorizes payment','Sender','Receiver','In flows']],
 ['Model viewer',['Model focus','data-object="commerce"','data-edge="shop"']],
 ['Flows',['Checkout','Steps','In diagram','Order processing']],
 ['Dependencies',['Object of focus','Incoming dependencies','Outgoing dependencies']],
 ['History',['Date and time','Source','Export CSV','Previous page']],
 ['Drafts',['Draft name','Contributors','Affected diagrams','Last edit']],
 ['Versions',['Version name','Captured','Create version']],
 ['Technologies',['Description','Website','Assigned to']],
 ['Ownership teams',['Assigned objects','Members']],
 ['Decision records',['Decision','Summary','Created']],
 ['Settings',['People','API credentials','Webhooks','Shared views']],
 ['Export',['Contents','Orientation','LLMS.TXT','OBJECTS.CSV']]
];
const requirement={Overview:'W05',Diagrams:'Q05','Model objects':'Q02','Model connections':'Q02','Model viewer':'Q03',Flows:'Q05',Dependencies:'Q04',History:'G06',Drafts:'V04',Versions:'V05',Technologies:'Q07','Ownership teams':'G01','Decision records':'G03',Settings:'W01',Export:'X05'};
// Check the overview a reader receives for each version, including workspaces saved before question capture.
test('Saved overviews preserve the questions and decision context from the review date', async ({atlas}) => {
  const s = await atlas.setup();
  const headers = await login(atlas);
  const overview = async version => (await atlas.http('GET','/?tab=Overview&v='+version,'',headers)).text;
  const decision = await atlas.cmd(s,'decision',{name:'Retry decision at capture'});
  const thread = await atlas.cmd(s,'comment',{name:'Review retry ownership?',diagram:'apps',decision:decision.id});
  await atlas.cmd(s,'comment',{name:'Use a different color',diagram:'apps',type:'Idea'});
  const snapshot = await atlas.cmd(s,'snapshot',{name:'Before review',notes:'Questions for review'});
  const draft = await atlas.cmd(s,'draft',{name:'Checkout changes'});
  await atlas.cmd(s,'resolve',{},thread.id);
  await atlas.cmd(s,'decision',{name:'Live retry decision'},decision.id);
  expect(await overview('latest')).not.toContain('Review retry ownership?');
  for (const version of [snapshot.id,draft.id]) {
    const saved = await overview(version);
    expect(saved).toContain('Review retry ownership?');
    expect(saved).toContain('Retry decision at capture');
    expect(saved).not.toContain('thread=');
    expect(saved).not.toContain('Use a different color');
  }
  await atlas.restart(db => { delete db.organizations[0].landscapes[0].versions[0].briefContext; });
  expect(await overview(snapshot.id)).toContain('Questions were not captured for this version');
});
for(const [screen,labels] of screens)test(requirement[screen]+' • authenticated screen renders '+screen,async({atlas:a})=>{
 const s=await a.setup(),h=await login(a),url='/?org='+s.org+'&land='+s.land+'&tab='+encodeURIComponent(screen);const r=await a.http('GET',url,'',h);expect(r.status).toBe(200);for(const label of labels)expect(r.text).toContain(label);
});
test('D05 Q07 Q08 • rendered nodes, technology label, dynamic group boundary and direction markers',async({atlas:a})=>{
 const s=await a.setup(),group=await a.cmd(s,'object',{name:'Deployment boundary',type:'Group'}),tech=await a.cmd(s,'taxonomy',{name:'DotNet',kind:'Technology'});for(const id of ['web','orders'])await a.cmd(s,'object',{name:id==='web'?'Storefront':'Order service',groups:group.id,tech:tech.id,icon:tech.id},id);
 await a.cmd(s,'connection',{name:'Submits order',from:'web',to:'orders',direction:'Bidirectional',shape:'Square'},'submit');const h=await login(a);const path='/?tab=Diagram&item=apps';let r=await a.http('GET',path,'',h);
 expect(r.text).toContain('Deployment boundary');expect(r.text).toContain('tech-icon');expect(r.text).toContain('marker-start="url(');
 const width=html=>Number(/class="group"><rect[^>]+width="([^"]+)"/.exec(html)[1]);const original=width(r.text);await a.cmd(s,'move',{diagram:'apps',object:'orders',x:'990'});r=await a.http('GET',path,'',h);expect(width(r.text)).toBeGreaterThan(original);
});
test('F05 C04 • shared flow resumes at specified step with active relationship and read-only controls',async({atlas:a})=>{
 const s=await a.setup();const l=await a.cmd(s,'share',{diagram:'apps',flow:'checkout',step:'1',limited:'true'}),r=await a.http('GET',l.secret);expect(r.text).toContain('Submit basket');expect(r.text).toContain('2 of 4');expect(r.text).not.toContain('Add step');expect(r.text).not.toContain('Add comment');
});

test('Q04 • focus resolves from deep link, direct relationships and distinct peer counts differ',async({atlas:a})=>{
 const s=await a.setup();await a.cmd(s,'connection',{name:'Second payment path',from:'commerce',to:'payments'});const h=await login(a),r=await a.http('GET','/?tab=Dependencies&item=commerce','',h);expect(r.text).toContain('2 direct connections');expect(r.text).toContain('1 peer</h2>');expect(r.text).toContain('Second payment path');
});
test('F06 • sequence exports preserve ordered request and reverse reply endpoints',async({atlas:a})=>{
 const s=await a.setup(),f=await a.cmd(s,'flow',{name:'Round trip',diagram:'apps'});for(const [name,reverse] of [['Send','false'],['Receive','true']])await a.cmd(s,'step',{name,flow:f.id,type:'Message',ref:'submit',reverse});
 const h=await login(a),path='/download/'+s.org+'/'+s.land+'/latest/';const txt=await a.http('GET',path+'text?scope='+f.id,'',h);expect(txt.text.split('\n')).toEqual(['Storefront → Order service: Send','Order service → Storefront: Receive']);
 for(const [fmt,arrow] of [['mermaid','->>'],['plantuml',' -> ']]){const r=await a.http('GET',path+fmt+'?scope='+f.id,'',h);const messages=r.text.split('\n').filter(l=>l.includes(arrow));const pair=l=>l.split(':')[0].split(arrow);expect(pair(messages[0])).toEqual(pair(messages[1]).reverse());}
});
test('F04 F05 • actual Blazor events follow an alternate branch, enter a linked flow and return to the originating step',async({atlas:a})=>{
 const s=await a.setup(),f=await a.cmd(s,'flow',{name:'Actual component round trip',diagram:'context'}),b=await a.cmd(s,'step',{name:'Choose outcome',type:'Alternate',flow:f.id});
 await a.cmd(s,'step',{flow:f.id,name:'Use app detail',type:'Go to flow',ref:'checkout',branch:b.id,path:'Success'});await a.cmd(s,'step',{flow:f.id,name:'Display failure',type:'Information',detail:'Manual review',branch:b.id,path:'Failure'});
 const frames=await a.ok({op:'play',session:s,flow:f.id,actions:['Success','Open linked flow','Next','Return to calling flow','Restart','Failure']});
 expect(frames[1].text).toContain('Use app detail');expect(frames[2].diagram).toBe('apps');expect(frames[3].active).toBe('submit');expect(frames[4]).toMatchObject({diagram:'context',active:'checkout'});expect(frames.at(-1).text).toContain('Manual review');
});
test('F01 F02 F05 • actual Blazor events advance, reverse and restart the presented sequence',async({atlas:a})=>{
 const s=await a.setup();const frames=await a.ok({op:'play',session:s,flow:'checkout',actions:['Next','Next','Back','Restart']});expect(frames.map(x=>x.active)).toEqual(['','submit','save','submit','']);expect(frames.at(-1).text).toContain('Checkout begins');
});
test('C02 C03 • workspace discussion inventory locates a thread from another diagram',async({atlas:a})=>{
 const s=await a.setup();await a.cmd(s,'comment',{name:'@Test Architect Inspect the connection',type:'Question',diagram:'apps'});const r=await a.http('GET','/?tab=Comments','',await login(a));expect(r.text).toContain('Inspect the connection');expect(r.text).toContain('Order processing');expect(r.text).toContain('Mentions');
});
test('D03 • diagram catalog links resolve to each diagram in the selected version',async({atlas:a})=>{
 const s=await a.setup(),h=await login(a);
 const draft=await a.cmd(s,'draft',{name:'Navigation draft'});
 for(const version of ['latest',draft.id]){
  const base='/?org='+s.org+'&land='+s.land+'&v='+version;
  const catalog=await a.http('GET',base+'&tab=Diagrams','',h);
  const links=[...catalog.text.matchAll(/<a class="rowname" href="([^"]+)">([^<]+)<\/a>/g)];
  expect(links.map(match=>match[2]).sort()).toEqual(['Commerce context','Order processing']);
  for(const [,encoded,name] of links){
   const url=encoded.replaceAll('&amp;','&');
   expect(url).toBe(base+'&tab=Diagram&item='+(name==='Commerce context'?'context':'apps'));
   const diagram=await a.http('GET',url,'',h);
   expect(diagram.status).toBe(200);
   expect(diagram.text).toContain('<h1>'+name+'</h1>');
   expect(diagram.text).toContain('data-testid="canvas"');
  }
 }
});
test('D03 • normal startup serves the exact Blazor script referenced by the page',async({atlas:a})=>{
 const page=await a.http('GET','/signin');
 const script=page.text.match(/<script src="([^"]*\/blazor\.web[^"]*\.js)"[^>]*><\/script>/);
 expect(script).toBeTruthy();
 const url=new URL(script[1],'http://localhost/');
 const response=await a.http('GET',url.pathname);
 expect(response.status).toBe(200);
 expect(response.headers['Content-Type'][0]).toMatch(/javascript/i);
 expect(response.bytes.length).toBeGreaterThan(100000);
});

test('Q02 • a viewer can follow a component link through its parent app without creation controls', async ({atlas}) => {
  const session = await atlas.setup();
  const component = await atlas.cmd(session, 'object', {name:'Basket validator', type:'Component', parent:'orders'});
  await atlas.participant(session);
  const headers = await login(atlas, 'viewer@example.test');
  const response = await atlas.http('GET', '/?tab=Model%20objects&item=' + component.id, '', headers);
  expect(response.status).toBe(200);
  const catalog = response.text.match(/<table class="catalog">[\s\S]*?<\/table>/)[0];
  expect(catalog).toContain('aria-label="Collapse Commerce platform"');
  expect(catalog).toContain('aria-label="Collapse Order service"');
  expect(catalog).toContain('Basket validator');
  expect(catalog).not.toContain('aria-label="Add component"');
});

test('D03 • drill controls follow object type, working version and share scope', async ({atlas}) => {
  const session = await atlas.setup();
  const owner = await login(atlas);
  const draft = await atlas.cmd(session, 'draft', {name:'Component design'});
  const component = await atlas.cmd({...session, version:draft.id}, 'diagram', {name:'Storefront internals', level:'Component', parent:'web'});
  const leaf = await atlas.cmd({...session, version:draft.id}, 'object', {name:'Basket validator', type:'Component', parent:'web', diagram:component.id});
  const screen = async (version, diagram, headers = owner) =>
    (await atlas.http('GET', '/?tab=Diagram&v=' + version + '&item=' + diagram, '', headers)).text;
  const context = await screen('latest', 'context');
  expect(context).toContain('aria-label="Zoom into Commerce platform"');
  expect(context).not.toContain('aria-label="Zoom into Customer"');
  expect(await screen(draft.id, 'apps')).toContain('aria-label="Choose diagrams for Storefront (1)"');
  expect(await screen('latest', 'apps')).not.toContain('Storefront internals');
  const terminal = await screen(draft.id, component.id);
  expect(terminal).toContain('data-object="' + leaf.id + '"');
  expect(terminal).not.toContain('aria-label="Zoom into Basket validator"');

  await atlas.participant(session);
  const viewer = await screen('latest', 'context', await login(atlas, 'viewer@example.test'));
  expect(viewer).toContain('aria-label="Zoom into Commerce platform"');
  expect(viewer).not.toContain('class="zoom-create"');
  for (const limited of [true, false]) {
    const share = await atlas.cmd(session, 'share', {diagram:'context', limited:String(limited)});
    const html = (await atlas.http('GET', share.secret)).text;
    expect(html.includes('aria-label="Zoom into Commerce platform"')).toBe(!limited);
    expect(html).not.toContain('class="zoom-create"');
  }
});

test('Canvas coordinates preserve fractional and negative positions across regional settings and exports', async ({atlas}) => {
  const s = await atlas.setup(), headers = await login(atlas);
  await atlas.cmd(s,'move',{object:'customer',diagram:'context',x:'-150.5',y:'-20.25'});
  const html = (await atlas.http('GET','/?tab=Diagram&item=context','',headers)).text;
  expect(html).toContain('translate(-150.5 -20.25)');
  expect(html).toContain('x="164.75"');
  const svg = (await atlas.http('GET','/download/'+s.org+'/'+s.land+'/latest/svg?scope=context','',headers)).text;
  expect(svg).toMatch(/viewBox="-186\.5 -68\.25 /);
});

test('A reused component relationship attaches to its nearest visible ancestor independently of placement order', async ({atlas}) => {
  const s = await atlas.setup(), headers = await login(atlas);
  const component = await atlas.cmd(s,'object',{name:'Payment adapter',type:'Component',parent:'web'});
  await atlas.cmd(s,'place',{diagram:'context',object:'web',x:'200',y:'450'});
  const edge = await atlas.cmd(s,'connection',{name:'Capture funds',from:component.id,to:'payments',diagram:'context'});
  const html = (await atlas.http('GET','/?tab=Diagram&item=context','',headers)).text;
  const route = document => document.split('data-edge="'+edge.id+'"')[1].match(/<path d="([^"]+)"/)[1];
  expect(route(html)).toBe('M290 450 L645 196');
  await atlas.cmd(s,'unplace',{diagram:'context',object:'web'});
  const upper = (await atlas.http('GET','/?tab=Diagram&item=context','',headers)).text;
  expect(route(upper)).toMatch(/^M480 163 Q[0-9. -]+ 555 163$/);
});
