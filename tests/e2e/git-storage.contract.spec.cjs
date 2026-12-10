const {test, expect} = require('./fixture.cjs');
const {execFileSync} = require('node:child_process');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');

// Exercise real Git transports. Remote runs own only the refs collected for this run.
function git(directory, args, input = '') {
  return execFileSync('git', args, {cwd: directory, input, encoding: 'utf8', timeout: 60000,
    env: {...process.env, GIT_TERMINAL_PROMPT:'0', GCM_INTERACTIVE:'never'}}).trim();
}

test('session branches isolate saves, squash changes and preserve overlapping records', async ({atlas}) => {
  test.setTimeout(300000);
  const {remote, branch: main} = await atlas.ok({op:'git-info'});
  const live = Boolean(process.env.ATLAS_GIT_TEST_REMOTE);
  const scratch = fs.mkdtempSync(path.join(os.tmpdir(), 'atlas-git-check-'));
  const owned = new Set([main]);
  const run = (...args) => git(scratch, args);
  const state = s => atlas.ok({op:'git-status',session:s});
  const wait = predicate => expect.poll(predicate, {timeout:75000, intervals:[250,500,1500]}).toBe(true);
  try {
    run('init','--quiet');
    if (!live) run('init','--bare',remote);
    else if (!run('ls-remote','--heads',remote)) {
      // GitHub protects its first/default branch. Bootstrap it with zero files, never test records.
      const tree = run('mktree');
      const commit = run('-c','user.name=ModelAtlas','-c','user.email=service@modelatlas.invalid',
        'commit-tree',tree,'-m','Empty test repository baseline');
      run('push',remote,commit+':refs/heads/main');
    }
    const original = await atlas.setup();
    const login = async () => ({...original, login: await atlas.ok({op:'git-login',user:original.user})});
    const a = await login(), b = await login(), c = await login();
    await atlas.cmd(original,'invite',{email:'private-invite@example.test',role:'Admin',deliver:'true'});
    const hook = await atlas.cmd(original,'hook',{name:'Private hook',url:'https://hook.example.test/'});
    await atlas.ok({op:'git-connect',session:a});
    async function open(session) {
      const result = await atlas.ok({op:'git-open',session});
      owned.add(result.branch);
      return result.branch;
    }
    const first = await open(a), second = await open(b), third = await open(c);
    expect(new Set([first,second,third]).size).toBe(3);
    // Concurrent edits in the same diagram also append to the same user's undo history.
    const edit = (session,id,name) => atlas.ok({op:'command',session,command:{action:'object',id,fields:{name}},historyDiagram:'context'});
    const label = async (s,id) => (await atlas.graph(s)).objects.find(o=>o.id===id).name;
    await edit(a,'customer','First save');
    await edit(a,'customer','Customer from A');
    await edit(b,'customer','Customer from B');
    await edit(c,'payments','Independent change from C');
    expect(await label(a,'customer')).toBe('Customer from A');
    expect(await label(b,'customer')).toBe('Customer from B');
    await wait(async () => !(await state(a)).pending);
    run('fetch',remote,first);
    expect(run('rev-list','--count','FETCH_HEAD')).toBe('3');
    const names = run('ls-tree','-r','--name-only','FETCH_HEAD');
    expect(names).toContain('/relationships/');
    expect(names).toContain('/object-history/');
    const exported = run('grep','-h','-e','.', 'FETCH_HEAD','--','model-atlas');
    for (const secret of ['architect@example.test','Test Architect','private-invite@example.test',hook.secret,'/join/','"role":','"password":'])
      expect(exported).not.toContain(secret);
    const end = s => atlas.ok({op:'git-end',login:s.login});
    await end(a);
    await wait(async () => !(await state(a)).branch);
    expect(await label(c,'customer')).toBe('Customer');
    await end(b);
    await wait(async () => (await state(b)).conflicts.includes(second));
    await end(c);
    await wait(async () => !(await state(c)).branch);
    const next = await login();
    await open(next);
    expect(await label(next,'customer')).toBe('Customer from A');
    expect(await label(next,'payments')).toBe('Independent change from C');
    expect((await state(next)).conflicts).toContain(second);
    run('fetch',remote,main);
    expect(run('rev-list','--count','FETCH_HEAD')).toBe('3');
    expect(run('ls-remote',remote,'refs/heads/'+second)).toContain(second);
    await end(next);
    await wait(async () => !(await state(next)).branch);
  } finally {
    try {
      if (live) {
        await atlas.stop();
        // Include branches opened just before an assertion or transport failure.
        for (const binding of Object.values(JSON.parse(atlas.persisted()).gitStores))
          for (const session of binding.branches) owned.add(session.name);
        const refs = [...owned].map(ref=>'refs/heads/'+ref);
        const found = run('ls-remote',remote,...refs).split(/\r?\n/).filter(Boolean).map(row=>row.split('\t')[1]);
        if (found.length) run('push',remote,...found.map(ref=>':'+ref));
        expect(run('ls-remote',remote,...refs)).toBe('');
      }
    } finally { fs.rmSync(scratch,{recursive:true,force:true}); }
  }
});

test('new logins read external commits, service writes publish and disconnect preserves local membership', async ({atlas}) => {
  test.skip(Boolean(process.env.ATLAS_GIT_TEST_REMOTE),'This test uses a local clone to edit published data.');
  test.setTimeout(80000);
  const {remote,branch} = await atlas.ok({op:'git-info'});
  git(os.tmpdir(),['init','--bare',remote]);
  const s = await atlas.setup(), viewer = await atlas.participant(s,'Viewer');
  const login = async session => ({...session,login:await atlas.ok({op:'git-login',user:session.user})});
  const owner = await login(s), guest = await login(viewer);
  expect((await atlas.raw({op:'git-connect',session:guest})).ok).toBe(false);
  await atlas.ok({op:'git-connect',session:owner});
  await atlas.ok({op:'git-open',session:owner});
  const clone = fs.mkdtempSync(path.join(os.tmpdir(),'atlas-git-author-'));
  try {
    git(clone,['clone','--branch',branch,remote,'.']);
    const object = git(clone,['ls-files','*/objects/id-customer.json']);
    const record = JSON.parse(fs.readFileSync(path.join(clone,object),'utf8'));
    record.name = 'Edited outside ModelAtlas';
    fs.writeFileSync(path.join(clone,object),JSON.stringify(record,null,2)+'\n');
    git(clone,['add',object]);
    git(clone,['-c','user.name=Test','-c','user.email=test@example.invalid','commit','-m','External edit']);
    git(clone,['push','origin',branch]);
    await atlas.ok({op:'git-open',session:guest});
    const label = async session => (await atlas.graph(session)).objects.find(o=>o.id==='customer').name;
    expect(await label(guest)).toBe(record.name);
    expect(await label(owner)).toBe('Customer');
    // Background clients publish independently of both browser logins.
    await atlas.cmd(s,'object',{name:'Service edit'},'payments');
    await expect.poll(()=>git(remote,['log','-1','--format=%s',branch]),{timeout:50000}).toContain('Merge ModelAtlas session');
    await expect.poll(()=>JSON.parse(atlas.persisted()).gitStores[s.org].branches.every(b=>b.login && b.pushed===b.head)).toBe(true);
    await atlas.ok({op:'git-disconnect',session:owner});
    expect(await label(s)).toBe(record.name);
    expect((await atlas.meta(viewer)).role).toBe('Viewer');
    expect((await atlas.graph(s)).objects.find(o=>o.id==='payments').name).toBe('Service edit');
  } finally { fs.rmSync(clone,{recursive:true,force:true}); }
});

test('failed pushes survive restart and idle logout waits for remote publication', async ({atlas}) => {
  test.skip(Boolean(process.env.ATLAS_GIT_TEST_REMOTE),'Outage simulation uses a disposable local remote.');
  test.setTimeout(150000);
  const {remote,branch} = await atlas.ok({op:'git-info'});
  git(os.tmpdir(),['init','--bare',remote]);
  const s = await atlas.setup();
  s.login = await atlas.ok({op:'git-login',user:s.user});
  await atlas.ok({op:'git-connect',session:s});
  await atlas.ok({op:'git-open',session:s});
  const state = () => atlas.ok({op:'git-status',session:s});
  await expect.poll(async ()=>(await state()).pending).toBe(false);
  fs.renameSync(remote,remote+'.offline');
  await atlas.cmd(s,'object',{name:'Survives offline restart'},'customer');
  await expect.poll(async ()=>(await state()).error).toContain('Push failed');
  await atlas.restart();
  expect((await state()).pending).toBe(true);
  expect((await atlas.graph(s)).objects.find(o=>o.id==='customer').name).toBe('Survives offline restart');
  // Resume with an expired durable login while the remote is still unreachable.
  await atlas.restart(db=>{db.logins[s.login].active='2000-01-01T00:00:00Z';});
  await expect.poll(()=>Object.hasOwn(JSON.parse(atlas.persisted()).logins,s.login)).toBe(false);
  expect((await state()).pending).toBe(true);
  fs.renameSync(remote+'.offline',remote);
  await expect.poll(async ()=>(await state()).branch,{timeout:60000}).toBe('');
  expect(git(remote,['log','-1','--format=%s',branch])).toContain('Merge ModelAtlas session');
});
