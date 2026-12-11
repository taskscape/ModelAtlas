const {test, expect} = require('./fixture.cjs');
const {login} = require('./http.cjs');
const {execFileSync} = require('node:child_process');

// Download the same authenticated attachment as the workspace so these checks include version and access resolution.
function download(atlas, session, headers, version = 'latest', scope = 'commerce') {
  return atlas.http('GET', `/download/${session.org}/${session.land}/${version}/system-brief?scope=${scope}`, '', headers);
}

test('A saved brief retains its decisions, questions, owners and diagram text after live changes and restart', async ({atlas}) => {
  const session = await atlas.setup();
  const headers = await login(atlas);
  const rationale = await atlas.cmd(session, 'decision', {name:'Use a dedicated store', related:'db,save,checkout', choice:'Protect order writes.'});
  const version = await atlas.cmd(session, 'snapshot', {name:'Design review', notes:'Review copy'});
  const first = await download(atlas, session, headers, version.id);
  expect(first.status).toBe(200);
  for (const text of ['Design review', version.id, 'Use a dedicated store', 'Protect order writes.', 'Commerce engineering', 'Which container calls the payment provider'])
    expect(first.text).toContain(text);
  await atlas.cmd(session, 'resolve', {}, 'payment-question');
  await atlas.cmd(session, 'comment', {name:'Which queue receives receipts?', diagram:'apps'});
  await atlas.cmd(session, 'team', {name:'Fulfilment engineering'}, 'commerce-team');
  await atlas.cmd(session, 'object', {name:'Revised storefront'}, 'web');
  await atlas.cmd(session, 'decision', {name:'Revised store rationale', related:'db'}, rationale.id);
  await atlas.restart();
  const live = await download(atlas, session, headers);
  expect(live.status).toBe(200);
  for (const text of ['Which queue receives receipts?', 'Fulfilment engineering', 'Revised storefront', 'Revised store rationale'])
    expect(live.text).toContain(text);
  expect(live.text).not.toContain('Which container calls the payment provider');
  expect((await download(atlas, session, headers, version.id)).text).toBe(first.text);
});

test('The brief excludes unrelated decisions and private discussion detail and handles a pre-brief snapshot', async ({atlas}) => {
  const session = await atlas.setup();
  const headers = await login(atlas);
  await atlas.cmd(session, 'decision', {name:'Provider internal rationale', related:'payments'});
  await atlas.cmd(session, 'reply', {comment:'payment-question', text:'Private discussion reply'});
  await atlas.cmd(session, 'comment', {name:'Unpublished idea', type:'Idea', diagram:'apps'});
  const version = await atlas.cmd(session, 'snapshot', {name:'Older version', notes:'Legacy model'});
  // Removing the optional record recreates the persisted shape of a snapshot made before brief capture existed.
  await atlas.restart(db => { delete db.organizations[0].landscapes[0].versions[0].briefContext; });
  const result = await download(atlas, session, headers, version.id);
  expect(result.status).toBe(200);
  expect(result.text).toContain('Questions were not captured for this version');
  for (const text of ['Which container calls the payment provider', 'Provider internal rationale', 'Private discussion reply', 'Unpublished idea', 'Commerce engineering'])
    expect(result.text).not.toContain(text);
  expect((await download(atlas, session, {}, version.id)).status).toBe(401);
  expect((await download(atlas, session, headers, 'latest', 'orders')).status).toBe(400);
});

test('A Git round trip preserves the captured questions and owner names of an exported version', async ({atlas}) => {
  // Use only the disposable local repository so publishing this regression fixture cannot affect an external remote.
  test.skip(Boolean(process.env.ATLAS_GIT_TEST_REMOTE), 'Local Git fixture');
  const session = await atlas.setup();
  const headers = await login(atlas);
  const snapshot = await atlas.cmd(session, 'snapshot', {name:'Reviewed checkout', notes:'Frozen questions'});
  const expected = await download(atlas, session, headers, snapshot.id);
  expect(expected.status).toBe(200);
  await atlas.cmd(session, 'resolve', {}, 'payment-question');
  await atlas.cmd(session, 'team', {name:'New team name'}, 'commerce-team');
  const {remote} = await atlas.ok({op:'git-info'});
  execFileSync('git', ['init','--bare','--quiet',remote]);
  const owner = {...session, login:await atlas.ok({op:'git-login', user:session.user})};
  await atlas.ok({op:'git-connect', session:owner});
  await atlas.ok({op:'git-disconnect', session:owner});
  expect((await download(atlas, session, headers, snapshot.id)).text).toBe(expected.text);
});
