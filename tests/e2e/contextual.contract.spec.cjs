const {test, expect} = require('./fixture.cjs');
const {login} = require('./http.cjs');
const byId = (rows, id) => rows.find(row => row.id === id);
const pageUrl = (s, tab, item='') => '/?' + new URLSearchParams({org:s.org, land:s.land, v:s.version, tab, item});

test('Editing a shared connection preserves both diagrams, their layouts and the message that uses it', async ({atlas:a}) => {
  const s = await a.setup();
  const second = await a.cmd(s, 'duplicate-diagram', {name:'Operations view'}, 'apps');
  const g = await a.graph(s);
  const added = await a.cmd(s,'object',{name:'Archive'});
  const renamed = 'Long connection name ' + 'with detail '.repeat(15);
  await a.cmd(s, 'connection', {name:renamed, from:'orders', to:added.id, shape:'Curved'}, 'submit');
  await a.cmd(s, 'object', {name:'Archive service'}, added.id);
  const after = await a.graph(s);
  for (const id of ['apps',second.id]) {
    const original = byId(g.diagrams,id), updated = byId(after.diagrams,id);
    expect(updated.places.filter(p=>p.object!==added.id)).toEqual(original.places);
    expect(updated.edges).toEqual(original.edges);
    const placement = updated.places.find(p=>p.object===added.id);
    expect(original.places.every(p=>Math.abs(p.x-placement.x)>=180 || Math.abs(p.y-placement.y)>=66)).toBe(true);
  }
  expect(byId(after.diagrams,'context')).toEqual(byId(g.diagrams,'context'));
  expect(after.flows).toEqual(g.flows);
  const history=await a.ok({op:'object-timeline',session:s,id:added.id});
  expect(history.map(e=>e.action)).toEqual(['Updated','Created']);
  const draft=await a.cmd(s,'draft',{name:'Archive changes'});
  await a.cmd({...s,version:draft.id}, 'object', {name:'Draft archive'}, added.id);
  expect(await a.ok({op:'object-timeline',session:s,id:added.id})).toEqual(history);
  await a.restart();
  const headers=await login(a);
  for (const tab of ['Flow','Diagram','Dependencies']) {
    const view=await a.http('GET',pageUrl(s,tab,tab==='Flow'?'checkout':tab==='Dependencies'?added.id:'apps'),'',headers);
    expect(view.status).toBe(200);
    expect(view.text).toContain(tab==='Dependencies'?'Incoming dependencies':'data-edge="submit"');
    expect(view.text).toContain(tab==='Dependencies'?'Edit connection':renamed.trim());
  }
  const svg=await a.http('GET','/download/'+s.org+'/'+s.land+'/latest/svg?scope=apps','',headers);
  expect(svg.status).toBe(200);expect(svg.text).toContain(renamed.trim());expect(svg.text).not.toMatch(/NaN|Infinity/);
});

test('Parallel, reversed and self connections have independent finite routes after edits', async ({atlas:a}) => {
  const s=await a.setup(), headers=await login(a);
  const source = 'customer', target = 'commerce';
  for(const [name,from,to] of [['Sends again',source,target],['Acknowledges',target,source],['Retries',source,source]]){
    await a.cmd(s,'connection',{name,from,to,diagram:'context'});
  }
  const svg=await a.http('GET','/download/'+s.org+'/'+s.land+'/latest/svg?scope=context','',headers);
  expect(svg.status).toBe(200);
  const paths=Array.from(svg.text.matchAll(/<path d="([^"]+)"/g), match=>match[1]);
  expect(paths).toHaveLength(5);expect(new Set(paths).size).toBe(5);
  expect(paths.some(path=>path.includes(' C'))).toBe(true);
  expect(paths.join(' ')).not.toMatch(/NaN|Infinity/);
  const view=byId((await a.graph(s)).diagrams,'context');
  const labels=[...svg.text.matchAll(/<text x="([^"]+)" y="([^"]+)" text-anchor="middle" font-size="11">([^<]+)<\/text>/g)];
  expect(labels).toHaveLength(paths.length);
  for (const [,x,y,label] of labels) {
    const half=label.length*3.8+4;
    expect(view.places.some(p=>Number(x)+half>p.x && Number(x)-half<p.x+180 && Number(y)+3>p.y && Number(y)-12<p.y+66)).toBe(false);
  }
});

test('A duplicated C4 branch owns its views and flows and can be undone and restored together', async ({atlas:a})=>{
  const s=await a.setup(), before=await a.graph(s);
  const fields={objects:'commerce',nested:'true',name:'Wholesale',diagram:'context'};
  const copy=await a.ok({op:'command',session:s,historyDiagram:'context',command:{action:'duplicate-objects',fields}});
  const g=await a.graph(s), context=byId(g.diagrams,'context'), place=context.places.find(p=>p.object===copy.id);
  const view=byId(g.diagrams,place.zoom), children=g.objects.filter(o=>o.parent===copy.id);
  expect(view.parent).toBe(copy.id);expect(children).toHaveLength(3);
  expect(view.places.map(p=>p.object).sort()).toEqual(children.map(o=>o.id).sort());
  expect(context.places.slice(0,3)).toEqual(before.diagrams[0].places);
  expect(before.diagrams[0].places.every(p=>Math.abs(p.x-place.x)>=180||Math.abs(p.y-place.y)>=66)).toBe(true);
  const copied=g.flows.find(f=>f.diagram===view.id);
  for(const step of copied.steps.filter(st=>st.type==='Message')) {
    expect(view.edges).toContain(step.ref);
    const edge=byId(g.connections,step.ref);
    expect(children.map(o=>o.id)).toEqual(expect.arrayContaining([edge.from,edge.to]));
  }
  expect(copied.steps.map(st=>st.id)).not.toEqual(before.flows[0].steps.map(st=>st.id));
  const history=(await a.meta(s)).editorHistory.find(h=>h.diagram==='context').entries[0].id;
  await a.cmd(s,'undo-edit',{diagram:'context'},history);
  expect((await a.graph(s)).objects).toEqual(before.objects);
  await a.cmd(s,'redo-edit',{diagram:'context'},history);
  expect((await a.graph(s)).flows).toEqual(g.flows);
  const shallow=await a.cmd(s,'duplicate-objects',{objects:copy.id});
  expect(byId((await a.graph(s)).objects,shallow.id).name).toBe('Wholesale (copy)');
  expect((await a.denied(await a.participant(s),'duplicate-objects',fields)).status).toBe(403);
});

test('Repository checks count a shared file once, preserve known failures across throttling, and respect editor access',async({atlas:a})=>{
  const s=await a.setup(), url='https://github.com/acme/tools/blob/main/Archive.cs', api='https://api.github.com/repos/acme/tools';
  for (const [id,name] of [['commerce','Commerce platform'],['customer','Customer']])
    await a.cmd(s,'object',{name,link:url+'?token=redacted#L5'},id);
  await a.ok({op:'source-response',url,status:404});
  await a.ok({op:'watch-links',session:s,id:'commerce',enable:true});
  await a.ok({op:'check-due'});
  let meta=await a.meta(s);
  expect(meta.sourceChecks[url]).toMatchObject({confirmed:'Missing',result:'Missing'});
  expect(Object.keys(meta.sourceChecks)).toEqual([url]);expect(meta.sourceWatches.commerce).toBeTruthy();
  expect((await a.ok({op:'source-requests'})).map(r=>r.url)).toEqual([api,url]);
  const headers=await login(a);
  const count=async()=> (await a.http('GET',pageUrl(s,'Diagram','context'),'',headers)).text.match(/Inaccuracies \((\d+)\)/)[1];
  expect(await count()).toBe('1');
  const comment=await a.cmd(s,'comment',{name:'Stale service',type:'Inaccuracy',diagram:'context'});
  expect(await count()).toBe('2');
  await a.cmd(s,'resolve',{},comment.id);
  await a.ok({op:'source-response',url:api,status:429});
  await a.ok({op:'check-links',session:s,id:'commerce'});
  expect((await a.meta(s)).sourceChecks[url]).toMatchObject({confirmed:'Missing',result:'Unverified'});
  expect((await a.raw({op:'check-links',session:await a.participant(s),id:'commerce'})).status).toBe(403);
  await a.ok({op:'source-response',url:api,status:200});
  await a.ok({op:'source-response',url,status:200});
  await a.ok({op:'check-links',session:s,id:'customer'});
  await a.restart();expect(await count()).toBe('0');
});

test('Detaching one relationship removes only its local message steps and undo restores them',async({atlas:a})=>{
  const s=await a.setup();
  const copy=await a.cmd(s,'duplicate-diagram',{name:'Second order view',flows:'true'},'apps');
  const before=await a.graph(s);
  const fields={diagram:'apps',confirm:'true'};
  await a.ok({op:'command',session:s,historyDiagram:'apps',command:{action:'detach-connection',id:'submit',fields}});
  const detached=await a.graph(s);
  expect(byId(detached.diagrams,'apps').edges).not.toContain('submit');
  expect(byId(detached.diagrams,copy.id)).toEqual(byId(before.diagrams,copy.id));
  expect(byId(detached.connections,'submit')).toEqual(byId(before.connections,'submit'));
  expect(byId(detached.flows,'checkout').steps.map(st=>st.name)).toEqual(['Checkout begins','Write order','Order recorded']);
  expect(detached.flows.find(f=>f.diagram===copy.id)).toEqual(before.flows.find(f=>f.diagram===copy.id));
  const history=(await a.meta(s)).editorHistory.find(h=>h.diagram==='apps').entries[0].id;
  await a.cmd(s,'undo-edit',{diagram:'apps'},history);
  expect((await a.graph(s)).flows).toEqual(before.flows);
  expect((await a.denied(s,'remove-connection',{},'submit')).ok).toBe(false);
  await a.cmd(s,'remove-connection',{confirm:'true'},'submit');
  const removed=await a.graph(s);
  expect(removed.connections.some(e=>e.id==='submit')).toBe(false);
  expect(removed.diagrams.every(d=>!d.edges.includes('submit'))).toBe(true);
  expect(removed.flows.every(f=>!f.steps.some(st=>st.ref==='submit'))).toBe(true);
  expect(removed.diagrams.map(d=>d.places)).toEqual(before.diagrams.map(d=>d.places));
  const caller=await a.cmd(s,'flow',{name:'Master flow',diagram:'context'});
  await a.cmd(s,'step',{name:'Call detail',type:'Go to flow',flow:caller.id,ref:'checkout'});
  await a.cmd(s,'step',{name:'Return',type:'Conclusion',flow:caller.id});
  expect((await a.denied(await a.participant(s),'remove-flow',{confirm:'true'},'checkout')).status).toBe(403);
  await a.cmd(s,'remove-flow',{confirm:'true'},'checkout');
  expect(byId((await a.graph(s)).flows,caller.id).steps.map(st=>st.name)).toEqual(['Return']);
  const play=await a.ok({op:'play',session:s,flow:caller.id,actions:[]});
  expect(play[0].text).toContain('Return');
});

test('Moving an app to a different system keeps projected relationships readable on existing views',async({atlas:a})=>{
  const s=await a.setup();
  const target=await a.cmd(s,'object',{name:'Fulfilment'});
  const branch=await a.cmd(s,'object',{name:'Invoice adapter',type:'Component',parent:'web'});
  const e=await a.cmd(s,'connection',{name:'Sends invoice',from:branch.id,to:'payments',diagram:'context'});
  const before=await a.graph(s);
  await a.cmd(s,'object',{name:'Storefront',parent:target.id},'web');
  const g=await a.graph(s), view=byId(g.diagrams,'context');
  expect(view.edges).toContain(e.id);
  expect(view.places.slice(0,3)).toEqual(byId(before.diagrams,'context').places);
  expect(view.places.some(p=>p.object===branch.id)).toBe(true);
  expect(g.flows).toEqual(before.flows);
});

test('Dragging a path group, cloning it and deleting the copy preserve nested playback references',async({atlas:a})=>{
  const s=await a.setup(), flow=(await a.cmd(s,'flow',{name:'Approval',diagram:'apps'})).id;
  const add=async(name,type,extra={})=>(await a.cmd(s,'step',{name,type,flow,...extra})).id;
  const op=(step,operation,extra={})=>a.cmd(s,'step-operation',{flow,step,operation,...extra});
  const group=await add('Result','Alternate');
  await add('Approved','Information',{branch:group,path:'Yes'});
  const more=await add('Reviewers','Parallel',{branch:group,path:'Review'});
  const hidden=await add('Notify compliance','Information',{branch:more,path:'Legal'});
  const first=await add('Explain','Introduction');
  await op(first,'Move before',{before:group});
  const steps=async()=>byId((await a.graph(s)).flows,flow).steps;
  expect((await steps()).map(st=>st.name)).toEqual(['Explain','Result','Approved','Reviewers','Notify compliance']);
  const defaultPath=await a.ok({op:'play',session:s,flow,actions:['Next','Next']});
  expect(defaultPath.at(-1).text).toMatch(/3\s+of\s+3/);expect(defaultPath.at(-1).text).not.toContain('Notify compliance');
  const review=await a.ok({op:'play',session:s,flow,actions:['Next','Review','Next']});
  expect(review.at(-1).text).toContain('Notify compliance');
  expect((await a.denied(s,'step-operation',{flow,step:group,operation:'Move before',before:hidden})).ok).toBe(false);
  await op(group,'Duplicate');
  const copied=(await steps()).slice(5);
  expect(copied.map(st=>st.name)).toEqual(['Result','Approved','Reviewers','Notify compliance']);
  expect(copied[3].branch).toBe(copied[2].id);
  await op(copied[0].id,'Remove');
  expect(await steps()).toHaveLength(5);
});
