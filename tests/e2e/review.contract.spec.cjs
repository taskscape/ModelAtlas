const {test, expect} = require('./fixture.cjs');
const {login} = require('./http.cjs');

async function workspace(atlas, s) {
  const headers = await login(atlas);
  return async (tab, item='', extra={}) => {
    const url = '/?' + new URLSearchParams({org:s.org,land:s.land,v:'latest',tab,item,...extra});
    const response = await atlas.http('GET',url,'',headers);
    expect(response.status).toBe(200);
    return response.text.replaceAll("&#xB7;","·");
  };
}

test('Generated C4 levels roll up lower connections, preserve peers and leave authored layouts intact', async ({atlas:a}) => {
  const s = await a.setup();
  const component = await a.cmd(s,'object',{name:'Card authorizer',type:'Component',parent:'web'});
  const nested = await a.cmd(s,'connection',{name:'Authorize from checkout',from:component.id,to:'payments'});
  const before = await a.graph(s);
  const open = await workspace(a,s);
  const landscape = await open('Model viewer');
  expect(landscape).toContain('data-object="commerce"');
  expect(landscape).not.toContain('data-object="web"');
  expect(landscape).not.toContain('data-edge="submit"');
  expect(landscape).toContain('aria-label="2 connections from Commerce platform to Payment provider"');
  expect(landscape).toContain('data-view-from="commerce" data-view-to="payments"');
  const app = await open('Model viewer','commerce');
  expect(app).toContain('data-object="web"');
  expect(app).toContain('data-edge="submit"');
  expect(app).not.toContain('data-object="'+component.id+'"');
  const detail = await open('Model viewer','web');
  expect(detail).toContain('aria-label="Model hierarchy"');
  expect(detail).toContain('data-object="'+component.id+'"');
  expect(detail).toContain('data-edge="'+nested.id+'"');
  expect(detail).toContain('data-object="payments"');
  expect(detail).not.toContain('data-object="db"');
  const flat = await open('Model viewer','',{levels:'all'});
  for (const o of before.objects) expect(flat).toContain('data-object="'+o.id+'"');
  expect(await a.graph(s)).toEqual(before);
});

test('Tag controls focus one hop, hide incident or individually tagged connections, and restore the graph', async ({atlas:a}) => {
  const s=await a.setup();
  const risk=await a.cmd(s,'taxonomy',{name:'Critical',kind:'Tag',color:'#ca3344',group:'Review'});
  const audit=await a.cmd(s,'taxonomy',{name:'Audited',kind:'Tag',color:'#245599',group:'Review'});
  await a.cmd(s,'object',{name:'Storefront',tags:risk.id},'web');
  await a.cmd(s,'batch-connections',{connections:'save',addTags:audit.id});
  const before=await a.graph(s);
  const states=await a.ok({op:'tags',session:s,diagram:'apps',actions:[
    'Tags','Pin Critical','Focus on Critical','Hide Critical','Clear perspective','Focus on Audited','Hide Audited','Clear perspective'
  ]});
  expect(states[1].pins).toEqual([risk.id]);
  expect(states[2].places.sort()).toEqual(['orders','web']);
  expect(states[2].edges).toEqual(['submit']);
  expect(states[2].neighbors).toEqual(['orders']);
  expect(states[3].places).not.toContain('web');
  expect(states[3].edges).toEqual(['save']);
  expect(states[5].places.sort()).toEqual(['db','orders']);
  expect(states[5].edges).toEqual(['save']);
  expect(states[6].edges).toEqual(['submit']);
  expect(states[7].places).toEqual(states[0].places);
  expect(await a.graph(s)).toEqual(before);
});

test('A limited share opens its pinned tags, including connection-only tags, and excludes unrelated taxonomy',async ({atlas:a})=>{
  const s=await a.setup();
  const first=await a.cmd(s,'taxonomy',{name:'Regulated',kind:'Tag',group:'Data',color:'#334455'});
  const second=await a.cmd(s,'taxonomy',{name:'Encrypted',kind:'Tag',group:'Data',color:'#116644'});
  await a.cmd(s,'taxonomy',{name:'Unrelated personnel tag',kind:'Tag',group:'Elsewhere',color:'#993333'});
  await a.cmd(s,'object',{name:'Customer',tags:first.id},'customer');
  await a.cmd(s,'batch-connections',{connections:'pay',addTags:second.id});
  const share=await a.cmd(s,'share',{diagram:'context',limited:'true',tags:first.id+','+second.id});
  const page=await a.http('GET','/share/'+share.id);
  expect(page.status).toBe(200);
  expect(page.text).toContain('aria-label="Pin Encrypted" aria-pressed="true"');
  expect(page.text).toContain('aria-label="Pin Regulated" aria-pressed="true"');
  expect(page.text).toContain('fill="#334455"');
  expect(page.text).toContain('stroke:#116644');
  expect(page.text).not.toContain('Unrelated personnel tag');
});

test('Draft review attributes shared connection, flow and layout edits to their diagrams and preserves the baseline', async ({atlas:a})=>{
  const s=await a.setup();
  const d=await a.cmd(s,'draft',{name:'Review checkout'});
  const branch={...s,version:d.id};
  await a.cmd(branch,'connection',{name:'Authorizes new payment',from:'commerce',to:'payments'},'pay');
  await a.cmd(branch,'step',{flow:'checkout',type:'Information',name:'Review completed'});
  await a.cmd(branch,'move',{diagram:'apps',object:'web',x:'126',y:'140'});
  const open=await workspace(a,s);
  const context=await open('Diagram','context',{v:d.id});
  expect(context).toContain('Connection changed · Authorizes new payment');
  expect(context).not.toContain('Flow changed · Checkout');
  const apps=await open('Diagram','apps',{v:d.id});
  expect(apps).toContain('Flow changed · Checkout');
  expect(apps).toContain('Moved · Storefront');
  expect(apps).toContain('View starting diagram');
  expect((await a.graph(s)).connections.find(e=>e.id==='pay').name).toBe('Authorizes payment');
});

test('Hiding a tagged child keeps its connections off the canvas when its ancestor is also placed', async ({atlas:a})=>{
  const s=await a.setup();
  const risk=await a.cmd(s,'taxonomy',{name:'Restricted',kind:'Tag',group:'Access'});
  await a.cmd(s,'object',{name:'Storefront',tags:risk.id},'web');
  await a.cmd(s,'place',{diagram:'context',object:'web',x:'200',y:'450'});
  const request=await a.cmd(s,'connection',{name:'Calls provider',from:'web',to:'payments',diagram:'context'});
  const before=await a.graph(s);
  const [whole,hidden,restored]=await a.ok({op:'tags',session:s,diagram:'context',actions:['Tags','Hide Restricted','Clear perspective']});
  expect(hidden.places).toContain('commerce');
  expect(hidden.places).not.toContain('web');
  expect(hidden.edges).not.toContain(request.id);
  expect(hidden.edges).toContain('pay');
  expect(restored).toEqual(whole);
  expect(await a.graph(s)).toEqual(before);
});
